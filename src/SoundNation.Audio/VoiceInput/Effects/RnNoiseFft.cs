// Made from kiss_fft.c and _kiss_fft_guts.h of RNNoise, see RnNoise.cs: only the length it needs, and with vectors.
// Copyright (c) 2003-2004 Mark Borgerding
// Lots of modifications by Jean-Marc Valin
// Copyright (c) 2005-2008 Xiph.Org Foundation
// Copyright (c) 2008 CSIRO
// SPDX-License-Identifier: BSD-3-Clause

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// The Fourier transform of 960 points for <see cref="RnNoise"/>, divided by 960.
/// </summary>
/// <remarks>Real and imaginary parts are in arrays of their own, so four points can be worked out at once.</remarks>
internal static class RnNoiseFft
{
    /// <summary>The number of points.</summary>
    public const int Length = 960;

    // The third and the fifth roots of one.
    private static readonly float Sine3 = (float)Math.Sin(-2 * Math.PI / 3);
    private static readonly float Cosine5 = (float)Math.Cos(-2 * Math.PI / 5);
    private static readonly float Sine5 = (float)Math.Sin(-2 * Math.PI / 5);
    private static readonly float CosineTwo5 = (float)Math.Cos(-4 * Math.PI / 5);
    private static readonly float SineTwo5 = (float)Math.Sin(-4 * Math.PI / 5);

    // From the last stage to the first: 960 = 5 * 3 * 4 * 4 * 4. The first radix 4 has no factors and is a loop of its own.
    private static readonly Stage[] Stages = [new(4, 4), new(4, 16), new(3, 64), new(5, 192)];

    // Where each input value goes, so that the stages can work in place.
    private static readonly short[] Order = MakeOrder();

    /// <summary>Transforms <see cref="Length"/> points. Input and output do not overlap.</summary>
    public static void Transform(ReadOnlySpan<float> inputRe, ReadOnlySpan<float> inputIm, Span<float> re, Span<float> im)
    {
        re = re[..Length];
        im = im[..Length];
        for (var i = 0; i < Order.Length; i++)
        {
            var place = Order[i];
            re[place] = inputRe[i] * (1f / Length);
            im[place] = inputIm[i] * (1f / Length);
        }

        FirstStage(re, im);
        foreach (var stage in Stages)
        {
            var size = stage.Radix * stage.Length;
            for (var start = 0; start < Length; start += size)
            {
                var partRe = RnNoiseMath.Vectors(re.Slice(start, size));
                var partIm = RnNoiseMath.Vectors(im.Slice(start, size));
                switch (stage.Radix)
                {
                    case 3:
                        Radix3(partRe, partIm, stage);
                        break;
                    case 4:
                        Radix4(partRe, partIm, stage);
                        break;
                    default:
                        Radix5(partRe, partIm, stage);
                        break;
                }
            }
        }
    }

    private static void FirstStage(Span<float> re, Span<float> im)
    {
        for (var i = 0; i <= re.Length - 4; i += 4)
        {
            var r = re.Slice(i, 4);
            var m = im.Slice(i, 4);
            var (sumRe, sumIm) = (r[0] + r[2], m[0] + m[2]);
            var (differenceRe, differenceIm) = (r[0] - r[2], m[0] - m[2]);
            var (oddSumRe, oddSumIm) = (r[1] + r[3], m[1] + m[3]);
            var (oddDifferenceRe, oddDifferenceIm) = (r[1] - r[3], m[1] - m[3]);
            r[0] = sumRe + oddSumRe;
            m[0] = sumIm + oddSumIm;
            r[2] = sumRe - oddSumRe;
            m[2] = sumIm - oddSumIm;
            r[1] = differenceRe + oddDifferenceIm;
            m[1] = differenceIm - oddDifferenceRe;
            r[3] = differenceRe - oddDifferenceIm;
            m[3] = differenceIm + oddDifferenceRe;
        }
    }

    private static void Radix4(Span<Vector128<float>> re, Span<Vector128<float>> im, Stage stage)
    {
        var length = re.Length / 4;
        var re0 = re[..length];
        var re1 = re.Slice(length, length);
        var re2 = re.Slice(2 * length, length);
        var re3 = re.Slice(3 * length, length);
        var im0 = im[..length];
        var im1 = im.Slice(length, length);
        var im2 = im.Slice(2 * length, length);
        var im3 = im.Slice(3 * length, length);
        for (var i = 0; i < length; i++)
        {
            stage.Turn(1, i, re1[i], im1[i], out var aRe, out var aIm);
            stage.Turn(2, i, re2[i], im2[i], out var bRe, out var bIm);
            stage.Turn(3, i, re3[i], im3[i], out var cRe, out var cIm);

            var (sumRe, sumIm) = (re0[i] + bRe, im0[i] + bIm);
            var (differenceRe, differenceIm) = (re0[i] - bRe, im0[i] - bIm);
            var (oddSumRe, oddSumIm) = (aRe + cRe, aIm + cIm);
            var (oddDifferenceRe, oddDifferenceIm) = (aRe - cRe, aIm - cIm);
            re0[i] = sumRe + oddSumRe;
            im0[i] = sumIm + oddSumIm;
            re2[i] = sumRe - oddSumRe;
            im2[i] = sumIm - oddSumIm;
            re1[i] = differenceRe + oddDifferenceIm;
            im1[i] = differenceIm - oddDifferenceRe;
            re3[i] = differenceRe - oddDifferenceIm;
            im3[i] = differenceIm + oddDifferenceRe;
        }
    }

    private static void Radix3(Span<Vector128<float>> re, Span<Vector128<float>> im, Stage stage)
    {
        var sine = Vector128.Create(Sine3);
        var length = re.Length / 3;
        var re0 = re[..length];
        var re1 = re.Slice(length, length);
        var re2 = re.Slice(2 * length, length);
        var im0 = im[..length];
        var im1 = im.Slice(length, length);
        var im2 = im.Slice(2 * length, length);
        for (var i = 0; i < length; i++)
        {
            stage.Turn(1, i, re1[i], im1[i], out var aRe, out var aIm);
            stage.Turn(2, i, re2[i], im2[i], out var bRe, out var bIm);

            var (sumRe, sumIm) = (aRe + bRe, aIm + bIm);
            var (differenceRe, differenceIm) = ((aRe - bRe) * sine, (aIm - bIm) * sine);
            var (middleRe, middleIm) = (re0[i] - (sumRe * 0.5f), im0[i] - (sumIm * 0.5f));
            re0[i] += sumRe;
            im0[i] += sumIm;
            re1[i] = middleRe - differenceIm;
            im1[i] = middleIm + differenceRe;
            re2[i] = middleRe + differenceIm;
            im2[i] = middleIm - differenceRe;
        }
    }

    private static void Radix5(Span<Vector128<float>> re, Span<Vector128<float>> im, Stage stage)
    {
        var cosine1 = Vector128.Create(Cosine5);
        var sine1 = Vector128.Create(Sine5);
        var cosine2 = Vector128.Create(CosineTwo5);
        var sine2 = Vector128.Create(SineTwo5);
        var length = re.Length / 5;
        var re0 = re[..length];
        var re1 = re.Slice(length, length);
        var re2 = re.Slice(2 * length, length);
        var re3 = re.Slice(3 * length, length);
        var re4 = re.Slice(4 * length, length);
        var im0 = im[..length];
        var im1 = im.Slice(length, length);
        var im2 = im.Slice(2 * length, length);
        var im3 = im.Slice(3 * length, length);
        var im4 = im.Slice(4 * length, length);
        for (var i = 0; i < length; i++)
        {
            stage.Turn(1, i, re1[i], im1[i], out var aRe, out var aIm);
            stage.Turn(2, i, re2[i], im2[i], out var bRe, out var bIm);
            stage.Turn(3, i, re3[i], im3[i], out var cRe, out var cIm);
            stage.Turn(4, i, re4[i], im4[i], out var dRe, out var dIm);

            var (outerSumRe, outerSumIm) = (aRe + dRe, aIm + dIm);
            var (outerDifferenceRe, outerDifferenceIm) = (aRe - dRe, aIm - dIm);
            var (innerSumRe, innerSumIm) = (bRe + cRe, bIm + cIm);
            var (innerDifferenceRe, innerDifferenceIm) = (bRe - cRe, bIm - cIm);
            var (firstRe, firstIm) = (re0[i], im0[i]);
            re0[i] = firstRe + (outerSumRe + innerSumRe);
            im0[i] = firstIm + (outerSumIm + innerSumIm);

            var (evenRe, evenIm) = (firstRe + ((outerSumRe * cosine1) + (innerSumRe * cosine2)), firstIm + ((outerSumIm * cosine1) + (innerSumIm * cosine2)));
            var (oddRe, oddIm) = ((outerDifferenceIm * sine1) + (innerDifferenceIm * sine2), (outerDifferenceRe * sine1) + (innerDifferenceRe * sine2));
            re1[i] = evenRe - oddRe;
            im1[i] = evenIm + oddIm;
            re4[i] = evenRe + oddRe;
            im4[i] = evenIm - oddIm;

            (evenRe, evenIm) = (firstRe + ((outerSumRe * cosine2) + (innerSumRe * cosine1)), firstIm + ((outerSumIm * cosine2) + (innerSumIm * cosine1)));
            (oddRe, oddIm) = ((innerDifferenceIm * sine1) - (outerDifferenceIm * sine2), (outerDifferenceRe * sine2) - (innerDifferenceRe * sine1));
            re2[i] = evenRe + oddRe;
            im2[i] = evenIm + oddIm;
            re3[i] = evenRe - oddRe;
            im3[i] = evenIm - oddIm;
        }
    }

    private static short[] MakeOrder()
    {
        // The digits of the number, in the mixed base 5, 3, 4, 4, 4, turned around.
        var order = new short[Length];
        for (var i = 0; i < order.Length; i++)
        {
            order[i] = (short)((i % 5 * 192) + (i / 5 % 3 * 64) + (i / 15 % 4 * 16) + (i / 60 % 4 * 4) + (i / 240));
        }

        return order;
    }

    /// <summary>One stage: it makes transforms of <c>radix * length</c> points from <c>radix</c> ones of <c>length</c> points each.</summary>
    private sealed class Stage
    {
        // For each part but the first, one after the other, the factor of each of its points.
        private readonly Vector128<float>[] _re;
        private readonly Vector128<float>[] _im;

        public Stage(int radix, int length)
        {
            Radix = radix;
            Length = length;
            var re = new float[(radix - 1) * length];
            var im = new float[re.Length];
            for (var i = 0; i < re.Length; i++)
            {
                var phase = -2 * Math.PI * ((i / length) + 1) * (i % length) / (radix * length);
                re[i] = (float)Math.Cos(phase);
                im[i] = (float)Math.Sin(phase);
            }

            _re = RnNoiseMath.Vectors(re).ToArray();
            _im = RnNoiseMath.Vectors(im).ToArray();
        }

        public int Radix { get; }

        public int Length { get; }

        /// <summary>Multiplies four points of a part by their factors.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Turn(int part, int index, Vector128<float> re, Vector128<float> im, out Vector128<float> turnedRe, out Vector128<float> turnedIm)
        {
            index += (part - 1) * (Length / Vector128<float>.Count);
            var factorRe = _re[index];
            var factorIm = _im[index];
            turnedRe = (re * factorRe) - (im * factorIm);
            turnedIm = (re * factorIm) + (im * factorRe);
        }
    }
}
