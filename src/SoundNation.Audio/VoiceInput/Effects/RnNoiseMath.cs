// The loops that several parts of the RNNoise port share. After pitch.h and vec.h of RNNoise, see RnNoise.cs.
// Copyright (c) 2007-2008 CSIRO
// Copyright (c) 2007-2009 Xiph.Org Foundation, written by Jean-Marc Valin
// Copyright (c) 2018-2019 Mozilla
// Copyright (c) 2023 Amazon
// SPDX-License-Identifier: BSD-3-Clause

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// Sums and products of number rows for <see cref="RnNoise"/>.
/// </summary>
/// <remarks>
/// Vectors of 128 bits, which every PC has, and no fused multiply-add, so the result does not depend on what else the
/// processor can do.
/// </remarks>
internal static class RnNoiseMath
{
    /// <summary>The rows as vectors of four. What is left over at the end is not part of it.</summary>
    public static Span<Vector128<float>> Vectors(Span<float> values) => MemoryMarshal.Cast<float, Vector128<float>>(values);

    /// <inheritdoc cref="Vectors(Span{float})"/>
    public static ReadOnlySpan<Vector128<float>> Vectors(ReadOnlySpan<float> values) => MemoryMarshal.Cast<float, Vector128<float>>(values);

    /// <summary>The sum of the products of two rows of the same length.</summary>
    public static float Dot(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        var a = Vectors(left);
        var b = Vectors(right[..left.Length]);
        Vector128<float> sum0 = default, sum1 = default, sum2 = default, sum3 = default;
        var i = 0;
        for (; i <= a.Length - 4; i += 4)
        {
            sum0 += a[i] * b[i];
            sum1 += a[i + 1] * b[i + 1];
            sum2 += a[i + 2] * b[i + 2];
            sum3 += a[i + 3] * b[i + 3];
        }

        for (; i < a.Length; i++)
        {
            sum0 += a[i] * b[i];
        }

        var sum = Vector128.Sum(sum0 + sum1 + (sum2 + sum3));
        for (i *= Vector128<float>.Count; i < left.Length; i++)
        {
            sum += left[i] * right[i];
        }

        return sum;
    }

    /// <summary>Multiplies each value by the factor at its place. The length is a multiple of four.</summary>
    public static void Scale(Span<float> values, ReadOnlySpan<float> factors)
    {
        var v = Vectors(values);
        var f = Vectors(factors[..values.Length]);
        for (var i = 0; i < v.Length; i++)
        {
            v[i] *= f[i];
        }
    }

    /// <summary>
    /// A matrix times a row of values. The matrix holds one column after the other, and its columns are as long as the
    /// result: a multiple of 16.
    /// </summary>
    public static void Multiply(ReadOnlySpan<float> matrix, ReadOnlySpan<float> input, Span<float> output)
    {
        var weights = Vectors(matrix[..(input.Length * output.Length)]);
        var results = Vectors(output);
        for (var row = 0; row <= results.Length - 4; row += 4)
        {
            Vector128<float> sum0 = default, sum1 = default, sum2 = default, sum3 = default;
            var position = row;
            for (var column = 0; column < input.Length; column++)
            {
                var value = Vector128.Create(input[column]);
                var part = weights.Slice(position, 4);
                sum0 += part[0] * value;
                sum1 += part[1] * value;
                sum2 += part[2] * value;
                sum3 += part[3] * value;
                position += results.Length;
            }

            results[row] = sum0;
            results[row + 1] = sum1;
            results[row + 2] = sum2;
            results[row + 3] = sum3;
        }
    }
}
