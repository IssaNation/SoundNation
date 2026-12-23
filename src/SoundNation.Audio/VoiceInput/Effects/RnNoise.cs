// A port to C# of the noise suppression in RNNoise 0.2 (https://github.com/xiph/rnnoise, commit
// 70f1d256acd4b34a572f999a05c87bf00b67730d), reduced to what it takes to run its "little" model. This file is made from
// denoise.c, denoise.h and dump_rnnoise_tables.c; the other files whose names begin with RnNoise name their own originals.
//
// Copyright (c) 2007-2017, 2024 Jean-Marc Valin
// Copyright (c) 2023 Amazon
// Copyright (c) 2017 Mozilla
// Copyright (c) 2018 Gregor Richards
// Copyright (c) 2005-2017 Xiph.Org Foundation
// Copyright (c) 2003-2004 Mark Borgerding
// SPDX-License-Identifier: BSD-3-Clause
//
// Redistribution and use in source and binary forms, with or without modification, are permitted provided that the
// following conditions are met:
//
// - Redistributions of source code must retain the above copyright notice, this list of conditions and the following
//   disclaimer.
//
// - Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following
//   disclaimer in the documentation and/or other materials provided with the distribution.
//
// - Neither the name of the Xiph.Org Foundation nor the names of its contributors may be used to endorse or promote
//   products derived from this software without specific prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS ``AS IS'' AND ANY EXPRESS OR IMPLIED WARRANTIES,
// INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
// DISCLAIMED. IN NO EVENT SHALL THE FOUNDATION OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL,
// EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF
// USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT,
// STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF
// ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// Noise suppression with the network and the method of RNNoise.
/// </summary>
/// <remarks>
/// Every 10 ms it takes the spectrum of the last 20 ms and has the network say how much of each of 32 bands is voice. The
/// bands are turned down accordingly, and between the harmonics of the voice the pitch filter takes out more. The network
/// hears one frame more than the one it decides about, which with the overlap of the spectra makes the delay of two frames.
/// </remarks>
internal sealed class RnNoise : INoiseSuppressor
{
    private const int FrameLength = INoiseSuppressor.FrameLength;
    private const int WindowLength = RnNoiseFft.Length;
    private const int BinCount = FrameLength + 1;
    private const int BandCount = 32;

    // RNNoise works with samples as large as those of 16-bit sound. Its constants depend on it.
    private const float FullScale = 32768;

    // Louder samples are cut to this, 36 dB over full scale. Without a limit the squares of squares inside would leave the
    // range of the numbers, and the network would never forget the result.
    private const float Loudest = 64 * FullScale;

    // Quieter samples, and gains below it, count as 0. Numbers that only go on halving would end as denormals, which take
    // the processor many times as long. At this size even the square of a square is still far from there.
    private const float Tiny = 1e-9f;

    private static readonly float[] Window = MakeWindow();
    private static readonly float[] CosineTable = MakeCosineTable();
    private static readonly float[] BandShare = MakeBandShare();

    // The imaginary part of sound.
    private static readonly float[] Silence = new float[WindowLength];

    private static bool _prepared;

    private readonly RnNoiseNetwork _network = new();
    private readonly RnNoisePitch _pitch = new();
    private readonly float[] _frame = new float[FrameLength];
    private readonly float[] _lastFrame = new float[FrameLength];
    private readonly float[] _overlap = new float[FrameLength];
    private readonly float[] _features = new float[RnNoiseNetwork.FeatureCount];
    private readonly float[] _gains = new float[BandCount];
    private readonly float[] _lastGains = new float[BandCount];

    private readonly float[] _window = new float[WindowLength];
    private readonly float[] _scratch = new float[WindowLength];
    private readonly float[] _binGains = new float[BinCount];

    // The frame that came last, and the one before it, which comes out next.
    private Analysis _current = new();
    private Analysis _delayed = new();

    private float _highPass0;
    private float _highPass1;

    /// <summary>The first and the last bin of each band; a band reaches from the middle of the one before to that of the one after.</summary>
    private static ReadOnlySpan<short> BandEdges =>
    [
        0, 2, 4, 6, 8, 10, 12, 15, 18, 21, 24, 28, 32, 36, 41, 47, 53,
        60, 68, 77, 87, 98, 110, 124, 140, 157, 176, 198, 223, 251, 282, 317, 356, 400,
    ];

    /// <summary>How likely the last frame was to have a voice in it, from 0 to 1. A silent frame has 0.</summary>
    internal float VoiceProbability { get; private set; }

    /// <summary>The gain of each band for the last frame that was not silent, as the network and the strength ask for it.</summary>
    internal ReadOnlySpan<float> Gains => _gains;

    /// <summary>
    /// Gets the network into memory. Called on the control side before the first <see cref="Process"/>, so that the capture thread never waits for the disk.
    /// </summary>
    public static void Prepare()
    {
        if (_prepared)
        {
            return;
        }

        // One frame of sound goes through all the weights, the tables and the code.
        Span<float> frame = stackalloc float[FrameLength];
        for (var i = 0; i < frame.Length; i += 2)
        {
            frame[i] = 0.5f;
        }

        new RnNoise().Process(frame, stackalloc float[FrameLength], strength: 1);
        _prepared = true;
    }

    /// <inheritdoc/>
    public void Reset()
    {
        _network.Reset();
        _pitch.Reset();
        _current.Reset();
        _delayed.Reset();
        Array.Clear(_lastFrame);
        Array.Clear(_overlap);
        Array.Clear(_gains);
        Array.Clear(_lastGains);
        (_highPass0, _highPass1) = (0, 0);
        VoiceProbability = 0;
    }

    /// <inheritdoc/>
    public void Process(ReadOnlySpan<float> input, Span<float> output, float strength)
    {
        HighPass(input[..FrameLength]);
        VoiceProbability = 0;
        if (Analyze())
        {
            VoiceProbability = _network.Process(_features, _gains);
            foreach (ref var gain in _gains.AsSpan())
            {
                // The strength is a floor under the gain: what it leaves of the noise is not a second signal that would have
                // to be aligned. In this form it changes nothing at all at 1.
                gain += (1 - strength) * (1 - gain);
            }

            FilterPitch(_delayed, _gains);
            Span<float> smoothed = stackalloc float[BandCount];
            SmoothGains(smoothed);

            // RNNoise turns off everything above 20 kHz.
            SpreadOverBins(smoothed, above: 1 - strength);
            RnNoiseMath.Scale(_delayed.Re.AsSpan(0, FrameLength), _binGains);
            RnNoiseMath.Scale(_delayed.Im.AsSpan(0, FrameLength), _binGains);
            _delayed.Re[FrameLength] *= _binGains[FrameLength];
            _delayed.Im[FrameLength] *= _binGains[FrameLength];
        }

        // Silence skips the network, so that it does not get used to it, but not the synthesis: the frame before still has
        // to come out.
        Synthesize(output[..FrameLength]);
        (_current, _delayed) = (_delayed, _current);
    }

    /// <summary>Takes out what is below the voice, and brings the samples to the size that RNNoise works with.</summary>
    private void HighPass(ReadOnlySpan<float> input)
    {
        var (state0, state1) = (_highPass0, _highPass1);
        for (var i = 0; i < _frame.Length; i++)
        {
            var x = Clean(Math.Clamp(input[i] * FullScale, -Loudest, Loudest));
            var y = x + state0;
            state0 = (float)(state1 + ((-2.0 * x) - (-1.99599f * (double)y)));
            state1 = (float)(x - (0.99600f * (double)y));
            _frame[i] = Clean(y);
        }

        (_highPass0, _highPass1) = (Clean(state0), Clean(state1));
    }

    private static float Clean(float value) => MathF.Abs(value) > Tiny ? value : 0;

    /// <summary>Works out the spectra of the new frame and of what was one pitch period earlier, and the network's features.</summary>
    /// <returns><see langword="false"/> when the frame is silent.</returns>
    private bool Analyze()
    {
        var current = _current;
        _lastFrame.CopyTo(_window);
        _frame.CopyTo(_window.AsSpan(FrameLength));
        _frame.CopyTo(_lastFrame);
        ToSpectrum(current.Re, current.Im);
        Correlate(current.Re, current.Im, current.Re, current.Im, current.Energy);

        var period = _pitch.Process(_frame, _window);
        ToSpectrum(current.PitchRe, current.PitchIm);
        Correlate(current.PitchRe, current.PitchIm, current.PitchRe, current.PitchIm, current.PitchEnergy);
        Correlate(current.Re, current.Im, current.PitchRe, current.PitchIm, current.PitchCorrelation);

        var total = 0f;
        var highest = -2f;
        var follower = -2f;
        Span<float> logarithms = stackalloc float[BandCount];
        for (var i = 0; i < BandCount; i++)
        {
            var energy = current.Energy[i];
            total += energy;
            current.PitchCorrelation[i] /= MathF.Sqrt(0.001f + (energy * current.PitchEnergy[i]));

            // No band is much below the ones before it: the spectrum falls off steeply only in recordings.
            var logarithm = Math.Max(highest - 7, Math.Max(follower - 1.5f, MathF.Log10(0.01f + energy)));
            logarithms[i] = logarithm;
            highest = Math.Max(highest, logarithm);
            follower = Math.Max(follower - 1.5f, logarithm);
        }

        if (total < 0.04f)
        {
            return false;
        }

        RnNoiseMath.Multiply(CosineTable, logarithms, _features.AsSpan(0, BandCount));
        _features[0] -= 12;
        _features[1] -= 4;
        RnNoiseMath.Multiply(CosineTable, current.PitchCorrelation, _features.AsSpan(BandCount, BandCount));
        _features[2 * BandCount] = 0.01f * (period - 300);
        return true;
    }

    /// <summary>
    /// Adds what the sound was one pitch period earlier, the more of it the more noise is in a band: a voice repeats itself and
    /// noise does not. The energy of each band stays the same.
    /// </summary>
    private void FilterPitch(Analysis frame, ReadOnlySpan<float> gains)
    {
        Span<float> amounts = stackalloc float[BandCount];
        for (var i = 0; i < BandCount; i++)
        {
            var correlation = frame.PitchCorrelation[i];
            var gain = gains[i];
            var amount = 1f;
            if (correlation <= gain)
            {
                var (correlation2, gain2) = (correlation * correlation, gain * gain);
                amount = MathF.Sqrt(Math.Clamp(correlation2 * (1 - gain2) / (0.001f + (gain2 * (1 - correlation2))), 0, 1));
            }

            amounts[i] = amount * MathF.Sqrt(frame.Energy[i] / (1e-8f + frame.PitchEnergy[i]));
        }

        SpreadOverBins(amounts, above: 0);
        AddProducts(frame.Re, frame.PitchRe, _binGains);
        AddProducts(frame.Im, frame.PitchIm, _binGains);

        Correlate(frame.Re, frame.Im, frame.Re, frame.Im, amounts);
        for (var i = 0; i < BandCount; i++)
        {
            amounts[i] = MathF.Sqrt(frame.Energy[i] / (1e-8f + amounts[i]));
        }

        // The original turns off everything above the bands here already. With a strength below 1 some of it stays.
        SpreadOverBins(amounts, above: 1);
        RnNoiseMath.Scale(frame.Re.AsSpan(0, FrameLength), _binGains);
        RnNoiseMath.Scale(frame.Im.AsSpan(0, FrameLength), _binGains);
    }

    /// <summary>Lets no gain fall faster than to 0.6 of the last one, which is like the echo of a small room and sounds natural.</summary>
    private void SmoothGains(Span<float> smoothed)
    {
        for (var i = 0; i < BandCount; i++)
        {
            smoothed[i] = Math.Max(_gains[i], 0.6f * _lastGains[i]);

            // Where the next frame is louder, the limit falls with it, so that a sudden noise does not come through.
            var change = (_delayed.Energy[i] + 0.001f) / (_current.Energy[i] + 0.001f);
            _lastGains[i] = Clean(Math.Min(1, smoothed[i] * change));
        }
    }

    /// <summary>Turns the delayed spectrum back into sound. Two windows that overlap by half add up to the frame.</summary>
    private void Synthesize(Span<float> output)
    {
        // The upper half of the spectrum mirrors the lower. A second transform forward, read backwards, is the way back.
        var (spectrumRe, spectrumIm) = (_delayed.Re, _delayed.Im);
        for (var i = BinCount; i < WindowLength; i++)
        {
            spectrumRe[i] = spectrumRe[WindowLength - i];
            spectrumIm[i] = -spectrumIm[WindowLength - i];
        }

        RnNoiseFft.Transform(spectrumRe, spectrumIm, _window, _scratch);
        const float Scale = WindowLength / FullScale;
        for (var i = 0; i < output.Length; i++)
        {
            output[i] = (_window[(WindowLength - i) % WindowLength] * Window[i] * Scale) + _overlap[i];
            _overlap[i] = _window[FrameLength - i] * Window[FrameLength + i] * Scale;
        }
    }

    /// <summary>The spectrum of <see cref="_window"/>. Only the lower half and the middle of it mean anything.</summary>
    private void ToSpectrum(Span<float> re, Span<float> im)
    {
        RnNoiseMath.Scale(_window, Window);
        RnNoiseFft.Transform(_window, Silence, re, im);
    }

    /// <summary>For each band, how much two spectra are alike. With the same one twice it is the energy.</summary>
    private static void Correlate(ReadOnlySpan<float> re, ReadOnlySpan<float> im, ReadOnlySpan<float> otherRe, ReadOnlySpan<float> otherIm, Span<float> bands)
    {
        Span<float> sums = stackalloc float[BandCount + 2];
        sums.Clear();
        var edges = BandEdges;
        for (var band = 0; band < edges.Length - 1; band++)
        {
            float falling = 0, rising = 0;
            for (var bin = edges[band]; bin < edges[band + 1]; bin++)
            {
                var product = (re[bin] * otherRe[bin]) + (im[bin] * otherIm[bin]);
                var share = BandShare[bin];
                falling += (1 - share) * product;
                rising += share * product;
            }

            sums[band] += falling;
            sums[band + 1] += rising;
        }

        // The bands at both ends have only one slope. The other weight makes up for the missing one.
        sums[1] = (sums[0] + sums[1]) * 2 / 3;
        sums[BandCount] = (sums[BandCount] + sums[BandCount + 1]) * 2 / 3;
        sums.Slice(1, BandCount).CopyTo(bands);
    }

    /// <summary>Makes a value for each bin, <see cref="_binGains"/>, from one for each band.</summary>
    /// <param name="bands">The values of the bands.</param>
    /// <param name="above">The value of the bins above the highest band.</param>
    private void SpreadOverBins(ReadOnlySpan<float> bands, float above)
    {
        var edges = BandEdges;
        _binGains.AsSpan(0, edges[1]).Fill(bands[0]);
        for (var band = 1; band < BandCount; band++)
        {
            for (var bin = edges[band]; bin < edges[band + 1]; bin++)
            {
                var share = BandShare[bin];
                _binGains[bin] = ((1 - share) * bands[band - 1]) + (share * bands[band]);
            }
        }

        _binGains.AsSpan(edges[BandCount]..edges[BandCount + 1]).Fill(bands[BandCount - 1]);
        _binGains.AsSpan(edges[BandCount + 1]).Fill(above);
    }

    private static void AddProducts(Span<float> values, ReadOnlySpan<float> others, ReadOnlySpan<float> factors)
    {
        var v = RnNoiseMath.Vectors(values[..FrameLength]);
        var o = RnNoiseMath.Vectors(others[..FrameLength]);
        var f = RnNoiseMath.Vectors(factors[..FrameLength]);
        for (var i = 0; i < v.Length; i++)
        {
            v[i] += o[i] * f[i];
        }
    }

    private static float[] MakeWindow()
    {
        var window = new float[WindowLength];
        for (var i = 0; i < FrameLength; i++)
        {
            var sine = Math.Sin(0.5 * Math.PI * (i + 0.5) / FrameLength);
            window[i] = window[WindowLength - 1 - i] = (float)Math.Sin(0.5 * Math.PI * sine * sine);
        }

        return window;
    }

    // One column for each band that goes in, as RnNoiseMath.Multiply wants it.
    private static float[] MakeCosineTable()
    {
        var table = new float[BandCount * BandCount];
        for (var i = 0; i < table.Length; i++)
        {
            var (band, wave) = (i / BandCount, i % BandCount);

            // The 22 is left from an RNNoise with 22 bands. The network was trained with it.
            table[i] = (float)(Math.Cos((band + 0.5) * wave * Math.PI / BandCount) * Math.Sqrt(wave == 0 ? 0.5 : 1) * Math.Sqrt(2.0 / 22));
        }

        return table;
    }

    // How far each bin is on its way from the middle of one band to that of the next.
    private static float[] MakeBandShare()
    {
        var edges = BandEdges;
        var shares = new float[edges[^1]];
        for (var band = 0; band < edges.Length - 1; band++)
        {
            for (var bin = edges[band]; bin < edges[band + 1]; bin++)
            {
                shares[bin] = (float)(bin - edges[band]) / (edges[band + 1] - edges[band]);
            }
        }

        return shares;
    }

    /// <summary>What is known about a frame: its spectrum, and that of the sound one pitch period earlier.</summary>
    private sealed class Analysis
    {
        // As long as the transform, although only the first half is kept in them.
        public float[] Re { get; } = new float[WindowLength];

        public float[] Im { get; } = new float[WindowLength];

        public float[] PitchRe { get; } = new float[WindowLength];

        public float[] PitchIm { get; } = new float[WindowLength];

        public float[] Energy { get; } = new float[BandCount];

        public float[] PitchEnergy { get; } = new float[BandCount];

        public float[] PitchCorrelation { get; } = new float[BandCount];

        public void Reset()
        {
            Array.Clear(Re);
            Array.Clear(Im);
            Array.Clear(PitchRe);
            Array.Clear(PitchIm);
            Array.Clear(Energy);
            Array.Clear(PitchEnergy);
            Array.Clear(PitchCorrelation);
        }
    }
}
