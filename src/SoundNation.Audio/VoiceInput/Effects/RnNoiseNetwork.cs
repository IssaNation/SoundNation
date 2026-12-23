// Made from rnn.c, nnet.c, nnet_arch.h, vec.h and vec_avx.h of RNNoise, see RnNoise.cs.
// Copyright (c) 2008-2011 Octasic Inc.
// Copyright (c) 2012-2017 Jean-Marc Valin
// Copyright (c) 2017-2019 Mozilla
// Copyright (c) 2023 Amazon
// SPDX-License-Identifier: BSD-3-Clause

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using static SoundNation.Audio.VoiceInput.Effects.RnNoiseWeights;

namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// The neural network of <see cref="RnNoise"/>: from the features of a frame to the gain of each band. It has two
/// convolutions over the last three frames, and then three recurrent layers (GRU).
/// </summary>
internal sealed class RnNoiseNetwork
{
    public const int FeatureCount = 65;

    private const int Conv1Inputs = 3 * FeatureCount;
    private const int Conv1Outputs = 128;
    private const int Units = 384;

    // What the convolutions see: the last three frames of their inputs, the newest at the end.
    private readonly float[] _conv1Input = new float[Conv1Inputs];
    private readonly float[] _conv2Input = new float[Units];

    // The output of the second convolution and the states of the three recurrent layers. Each layer's input is what is
    // before its own state, and the last layer sees all of it.
    private readonly float[] _states = new float[4 * Units];

    // For the recurrent layers: z (how much of the state stays), r (how much of it the new value sees) and h (the new value).
    private readonly float[] _zrh = new float[3 * Units];
    private readonly float[] _recurrent = new float[3 * Units];

    private readonly byte[] _quantized = new byte[Units];
    private readonly int[] _sums = new int[3 * Units];

    public void Reset()
    {
        Array.Clear(_conv1Input);
        Array.Clear(_conv2Input);
        Array.Clear(_states);
    }

    /// <summary>Works out the gain of each band, from 0 to 1.</summary>
    /// <returns>How likely it is that somebody speaks, from 0 to 1.</returns>
    public float Process(ReadOnlySpan<float> features, Span<float> gains)
    {
        _conv1Input.AsSpan(FeatureCount).CopyTo(_conv1Input);
        features.CopyTo(_conv1Input.AsSpan(Conv1Inputs - FeatureCount));
        _conv2Input.AsSpan(Conv1Outputs).CopyTo(_conv2Input);
        var newest = _conv2Input.AsSpan(Units - Conv1Outputs);
        RnNoiseMath.Multiply(Conv1.Weights, _conv1Input, newest);
        Add(newest, Conv1.Bias);
        Tanh(newest);

        var state = _states.AsSpan(0, Units);
        Multiply(Conv2, _conv2Input, state);
        Tanh(state);
        for (var i = 0; i < Grus.Length; i++)
        {
            Remember(Grus[i].Input, Grus[i].Recurrent, _states.AsSpan(i * Units, Units), _states.AsSpan((i + 1) * Units, Units));
        }

        RnNoiseMath.Multiply(Gains.Weights, _states, gains);
        Add(gains, Gains.Bias);
        Sigmoid(gains);

        Span<float> voice = [RnNoiseMath.Dot(Voice.Weights, _states) + Voice.Bias[0], 0, 0, 0];
        Sigmoid(voice);
        return voice[0];
    }

    /// <summary>One step of a recurrent layer.</summary>
    private void Remember(QuantizedLayer inputLayer, QuantizedLayer recurrentLayer, ReadOnlySpan<float> input, Span<float> state)
    {
        Multiply(inputLayer, input, _zrh);
        Multiply(recurrentLayer, state, _recurrent);
        var gates = _zrh.AsSpan(0, 2 * Units);
        Add(gates, _recurrent);
        Sigmoid(gates);

        // The reset gate r works on the product with the state, not on the state before it.
        var z = RnNoiseMath.Vectors(_zrh.AsSpan(0, Units));
        var r = RnNoiseMath.Vectors(_zrh.AsSpan(Units, Units));
        var h = RnNoiseMath.Vectors(_zrh.AsSpan(2 * Units, Units));
        var recurrent = RnNoiseMath.Vectors(_recurrent.AsSpan(2 * Units, Units));
        for (var i = 0; i < h.Length; i++)
        {
            h[i] += recurrent[i] * r[i];
        }

        Tanh(_zrh.AsSpan(2 * Units, Units));
        var states = RnNoiseMath.Vectors(state);
        for (var i = 0; i < states.Length; i++)
        {
            states[i] = (z[i] * states[i]) + ((Vector128<float>.One - z[i]) * h[i]);
        }
    }

    /// <summary>A layer's weights times its input, which is from -1 to 1, plus its bias.</summary>
    private void Multiply(QuantizedLayer layer, ReadOnlySpan<float> input, Span<float> output)
    {
        Quantize(input);
        Sum(layer);

        var sums = MemoryMarshal.Cast<int, Vector128<int>>(_sums);
        var scale = RnNoiseMath.Vectors(layer.Scale);
        var bias = RnNoiseMath.Vectors(layer.Bias);
        var results = RnNoiseMath.Vectors(output);
        for (var i = 0; i < results.Length; i++)
        {
            results[i] = (Vector128.ConvertToSingle(sums[i]) * scale[i]) + bias[i];
        }

        if (layer.HasDiagonal)
        {
            var diagonal = RnNoiseMath.Vectors(layer.Diagonal);
            var values = RnNoiseMath.Vectors(input);
            for (var i = 0; i < results.Length; i++)
            {
                results[i] += diagonal[i] * values[i % values.Length];
            }
        }
    }

    /// <summary>
    /// The input as whole numbers from 0 to 254: 127 steps for 1, and 127 added, because the processor multiplies numbers
    /// without a sign by ones with a sign. The layer's bias takes the 127 back.
    /// </summary>
    private void Quantize(ReadOnlySpan<float> input)
    {
        var values = RnNoiseMath.Vectors(input);
        var results = MemoryMarshal.Cast<byte, Vector128<byte>>(_quantized.AsSpan());
        var steps = Vector128.Create(127f);

        // The conversion cuts off the fraction, so the half makes it round.
        var shift = Vector128.Create(127.5f);
        for (var i = 0; i < results.Length; i++)
        {
            var part = values.Slice(4 * i, 4);
            var low = Vector128.Narrow(Vector128.ConvertToInt32((part[0] * steps) + shift), Vector128.ConvertToInt32((part[1] * steps) + shift));
            var high = Vector128.Narrow(Vector128.ConvertToInt32((part[2] * steps) + shift), Vector128.ConvertToInt32((part[3] * steps) + shift));
            results[i] = Vector128.Narrow(low, high).AsByte();
        }
    }

    /// <summary>For each output, the sum of the products of its weights and their quantized inputs.</summary>
    /// <remarks>
    /// <para>
    /// More than half of the time goes here, so it works with pointers. It uses SSSE3, which every PC has that runs Native AOT
    /// programs for x64. AVX2 would need a build that starts only on PCs with AVX2: Native AOT decides
    /// <see cref="Avx2.IsSupported"/> when it compiles, not on the user's PC.
    /// </para>
    /// <para>
    /// The products of two neighbours are added with saturation at 16 bits. RNNoise with AVX2 does the same, because its
    /// instruction works like this one. It can happen at 1 % of the pairs of weights, and only with large inputs.
    /// </para>
    /// </remarks>
    private unsafe void Sum(QuantizedLayer layer)
    {
        fixed (byte* inputs = _quantized)
        fixed (int* sums = _sums)
        fixed (sbyte* weights = layer.Weights)
        fixed (ushort* index = layer.Index)
        {
            var block = weights;
            var next = index;
            for (var output = 0; output < layer.Outputs; output += 8)
            {
                Vector128<int> sum0 = default, sum1 = default;
                for (var end = next + 1 + *next; ++next < end;)
                {
                    var values = Vector128.Create(*(int*)(inputs + *next)).AsByte();
                    sum0 += Sse2.MultiplyAddAdjacent(Ssse3.MultiplyAddAdjacent(values, Vector128.Load(block)), Vector128<short>.One);
                    sum1 += Sse2.MultiplyAddAdjacent(Ssse3.MultiplyAddAdjacent(values, Vector128.Load(block + 16)), Vector128<short>.One);
                    block += QuantizedLayer.BlockLength;
                }

                sum0.Store(sums + output);
                sum1.Store(sums + output + 4);
            }
        }
    }

    private static void Add(Span<float> values, ReadOnlySpan<float> others)
    {
        var v = RnNoiseMath.Vectors(values);
        var o = RnNoiseMath.Vectors(others[..values.Length]);
        for (var i = 0; i < v.Length; i++)
        {
            v[i] += o[i];
        }
    }

    // The two activations are quotients of polynomials that come close to the real functions, and the network was made for
    // them. RNNoise with AVX2 has the processor estimate the division, with an error of up to 0.0004 that is not the same on
    // every processor. Here it is a true division, as in RNNoise without AVX2.
    private static void Tanh(Span<float> values)
    {
        foreach (ref var x in RnNoiseMath.Vectors(values))
        {
            var square = x * x;
            var numerator = ((((0.60863042f * square) + Vector128.Create(96.39235687f)) * square) + Vector128.Create(952.52801514f)) * x;
            var denominator = (((11.88600922f * square) + Vector128.Create(413.36801147f)) * square) + Vector128.Create(952.72399902f);
            x = Vector128.Clamp(numerator / denominator, -Vector128<float>.One, Vector128<float>.One);
        }
    }

    private static void Sigmoid(Span<float> values)
    {
        foreach (ref var x in RnNoiseMath.Vectors(values))
        {
            var square = x * x;
            var numerator = ((((0.00950985f * square) + Vector128.Create(6.02452230f)) * square) + Vector128.Create(238.13200378f)) * x;
            var denominator = (((0.74287558f * square) + Vector128.Create(103.34200287f)) * square) + Vector128.Create(952.72399902f);
            x = Vector128.Clamp(Vector128.Create(0.5f) + (numerator / denominator), Vector128<float>.Zero, Vector128<float>.One);
        }
    }
}
