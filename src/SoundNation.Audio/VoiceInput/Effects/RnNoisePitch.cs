// Made from pitch.c, pitch.h and celt_lpc.c of RNNoise, see RnNoise.cs.
// Copyright (c) 2007-2008 CSIRO
// Copyright (c) 2007-2010 Xiph.Org Foundation
// Written by Jean-Marc Valin
// SPDX-License-Identifier: BSD-3-Clause

namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// Finds the pitch of the voice for <see cref="RnNoise"/>: after how many samples the sound repeats itself.
/// </summary>
/// <remarks>
/// The search works on every second sample, so its indices and periods are half as large as the ones at 48 kHz.
/// </remarks>
internal sealed class RnNoisePitch
{
    private const int MinPeriod = 60;
    private const int MaxPeriod = 768;
    private const int Window = 2 * INoiseSuppressor.FrameLength;

    // At half the rate.
    private const int HalfMinPeriod = MinPeriod / 2;
    private const int HalfMaxPeriod = MaxPeriod / 2;
    private const int HalfWindow = Window / 2;

    // The search leaves out the shortest periods: what looks like one is found as a part of a longer one.
    private const int Lags = (MaxPeriod - (3 * MinPeriod)) / 2;

    private readonly float[] _history = new float[MaxPeriod + Window];
    private readonly float[] _half = new float[(MaxPeriod + Window) / 2];
    private readonly float[] _quarterWindow = new float[HalfWindow / 2];
    private readonly float[] _quarter = new float[(HalfWindow + Lags) / 2];
    private readonly float[] _correlation = new float[Lags];
    private readonly float[] _energy = new float[HalfMaxPeriod + 1];
    private int _lastPeriod;
    private float _lastGain;

    public void Reset()
    {
        Array.Clear(_history);
        _lastPeriod = 0;
        _lastGain = 0;
    }

    /// <summary>Takes the next frame, and gives the last two frames as they were one period of the pitch earlier.</summary>
    /// <returns>The period in samples.</returns>
    public int Process(ReadOnlySpan<float> frame, Span<float> earlier)
    {
        _history.AsSpan(frame.Length).CopyTo(_history);
        frame.CopyTo(_history.AsSpan(_history.Length - frame.Length));

        HalveRate();
        var period = RemoveDoubling((MaxPeriod - Search()) / 2);
        _history.AsSpan(MaxPeriod - period, Window).CopyTo(earlier);
        return period;
    }

    /// <summary>Makes <see cref="_half"/>: every second sample, with the resonances of the voice flattened.</summary>
    private void HalveRate()
    {
        var x = _history;
        var half = _half;
        half[0] = ((x[1] * 0.5f) + x[0]) * 0.5f;
        for (var i = 1; i < half.Length; i++)
        {
            half[i] = (((x[(2 * i) - 1] + x[(2 * i) + 1]) * 0.5f) + x[2 * i]) * 0.5f;
        }

        Span<float> autocorrelation = stackalloc float[5];
        for (var lag = 0; lag < autocorrelation.Length; lag++)
        {
            autocorrelation[lag] = RnNoiseMath.Dot(half.AsSpan(0, half.Length - lag), half.AsSpan(lag));
        }

        // A noise floor at -40 dB, and a window over the lags.
        autocorrelation[0] *= 1.0001f;
        for (var lag = 1; lag < autocorrelation.Length; lag++)
        {
            autocorrelation[lag] -= autocorrelation[lag] * (0.008f * lag) * (0.008f * lag);
        }

        Span<float> lpc = stackalloc float[4];
        Predict(autocorrelation, lpc);
        var weight = 1f;
        for (var i = 0; i < lpc.Length; i++)
        {
            weight *= 0.9f;
            lpc[i] *= weight;
        }

        // With one more zero.
        const float Zero = 0.8f;
        var c0 = lpc[0] + Zero;
        var c1 = lpc[1] + (Zero * lpc[0]);
        var c2 = lpc[2] + (Zero * lpc[1]);
        var c3 = lpc[3] + (Zero * lpc[2]);
        var c4 = Zero * lpc[3];
        float x1 = 0, x2 = 0, x3 = 0, x4 = 0, x5 = 0;
        foreach (ref var value in half.AsSpan())
        {
            var current = value;
            value = current + (c0 * x1) + (c1 * x2) + (c2 * x3) + (c3 * x4) + (c4 * x5);
            (x5, x4, x3, x2, x1) = (x4, x3, x2, x1, current);
        }
    }

    /// <summary>The coefficients that predict a sample from the ones before it (Levinson-Durbin).</summary>
    private static void Predict(ReadOnlySpan<float> autocorrelation, Span<float> lpc)
    {
        lpc.Clear();
        var error = autocorrelation[0];
        if (error == 0)
        {
            return;
        }

        for (var i = 0; i < lpc.Length; i++)
        {
            var sum = autocorrelation[i + 1];
            for (var j = 0; j < i; j++)
            {
                sum += lpc[j] * autocorrelation[i - j];
            }

            var reflection = -sum / error;
            lpc[i] = reflection;
            for (var j = 0; j < (i + 1) / 2; j++)
            {
                var (first, last) = (lpc[j], lpc[i - 1 - j]);
                lpc[j] = first + (reflection * last);
                lpc[i - 1 - j] = last + (reflection * first);
            }

            error -= reflection * reflection * error;

            // 30 dB of gain are enough.
            if (error < 0.001f * autocorrelation[0])
            {
                break;
            }
        }
    }

    /// <summary>Looks for the place in the history that is most like the last two frames.</summary>
    /// <returns>The place in samples from the start of the history.</returns>
    private int Search()
    {
        ReadOnlySpan<float> window = _half.AsSpan(HalfMaxPeriod);
        for (var i = 0; i < _quarterWindow.Length; i++)
        {
            _quarterWindow[i] = window[2 * i];
        }

        for (var i = 0; i < _quarter.Length; i++)
        {
            _quarter[i] = _half[2 * i];
        }

        // Roughly first, with every fourth sample.
        var correlation = _correlation.AsSpan(0, Lags / 2);
        for (var lag = 0; lag < correlation.Length; lag++)
        {
            correlation[lag] = RnNoiseMath.Dot(_quarterWindow, _quarter.AsSpan(lag));
        }

        var (best, second) = FindBest(correlation, _quarter, _quarterWindow.Length);

        // Then around the two best places, with every second one.
        correlation = _correlation;
        correlation.Clear();
        for (var lag = 0; lag < correlation.Length; lag++)
        {
            if (Math.Abs(lag - (2 * best)) <= 2 || Math.Abs(lag - (2 * second)) <= 2)
            {
                correlation[lag] = Math.Max(-1, RnNoiseMath.Dot(window, _half.AsSpan(lag)));
            }
        }

        (best, _) = FindBest(correlation, _half, HalfWindow);
        var offset = best > 0 && best < correlation.Length - 1
            ? Refine(correlation[best - 1], correlation[best], correlation[best + 1])
            : 0;
        return (2 * best) - offset;
    }

    /// <summary>The two lags whose correlation is highest for the energy there.</summary>
    private static (int Best, int Second) FindBest(ReadOnlySpan<float> correlation, ReadOnlySpan<float> samples, int length)
    {
        var (best, second) = (0, 1);
        var (bestScore, secondScore) = (-1f, -1f);
        var (bestEnergy, secondEnergy) = (0f, 0f);
        var energy = 1 + RnNoiseMath.Dot(samples[..length], samples);
        for (var lag = 0; lag < correlation.Length; lag++)
        {
            if (correlation[lag] > 0)
            {
                // Made smaller, so that the square stays within the range of the numbers.
                var score = correlation[lag] * 1e-12f;
                score *= score;
                if (score * secondEnergy > secondScore * energy)
                {
                    if (score * bestEnergy > bestScore * energy)
                    {
                        (second, secondScore, secondEnergy) = (best, bestScore, bestEnergy);
                        (best, bestScore, bestEnergy) = (lag, score, energy);
                    }
                    else
                    {
                        (second, secondScore, secondEnergy) = (lag, score, energy);
                    }
                }
            }

            energy += (samples[lag + length] * samples[lag + length]) - (samples[lag] * samples[lag]);
            energy = Math.Max(1, energy);
        }

        return (best, second);
    }

    /// <summary>To which side of three neighbours the true peak lies: -1, 0 or 1.</summary>
    private static int Refine(float before, float peak, float after)
    {
        if (after - before > 0.7f * (peak - before))
        {
            return 1;
        }

        return before - after > 0.7f * (peak - after) ? -1 : 0;
    }

    /// <summary>
    /// The search may have found two or more periods instead of one. Looks for a shorter one that fits almost as well, and
    /// rather for one like in the last frame.
    /// </summary>
    /// <returns>The period in samples.</returns>
    private int RemoveDoubling(int found)
    {
        found = Math.Min(found, HalfMaxPeriod - 1);
        var lastPeriod = _lastPeriod / 2;
        ReadOnlySpan<float> window = _half.AsSpan(HalfMaxPeriod);

        // The energy of the window as it was each number of samples earlier.
        var total = RnNoiseMath.Dot(window, window);
        _energy[0] = total;
        var running = total;
        for (var i = 1; i < _energy.Length; i++)
        {
            var entering = _half[HalfMaxPeriod - i];
            var leaving = _half[HalfMaxPeriod + HalfWindow - i];
            running = running + (entering * entering) - (leaving * leaving);
            _energy[i] = Math.Max(0, running);
        }

        var period = found;
        var bestCorrelation = Correlate(found);
        var bestEnergy = _energy[found];
        var foundGain = Gain(bestCorrelation, total, bestEnergy);
        var bestGain = foundGain;

        // For each divisor, the multiple of the shorter period at which the sound has to repeat itself too.
        ReadOnlySpan<int> check = [0, 0, 3, 2, 3, 2, 5, 2, 3, 2, 3, 2, 5, 2, 3, 2];
        for (var divisor = 2; divisor < check.Length; divisor++)
        {
            var shorter = ((2 * found) + divisor) / (2 * divisor);
            if (shorter < HalfMinPeriod)
            {
                break;
            }

            int other;
            if (divisor == 2)
            {
                other = shorter + found > HalfMaxPeriod ? found : found + shorter;
            }
            else
            {
                other = ((2 * check[divisor] * found) + divisor) / (2 * divisor);
            }

            var correlation = 0.5f * (Correlate(shorter) + Correlate(other));
            var energy = 0.5f * (_energy[shorter] + _energy[other]);
            var gain = Gain(correlation, total, energy);
            var continuity = Math.Abs(shorter - lastPeriod) switch
            {
                <= 1 => _lastGain,
                2 when 5 * divisor * divisor < found => 0.5f * _lastGain,
                _ => 0,
            };

            // Very short periods need more, because neighbouring samples are always alike. The original has a third, stricter
            // step for periods below twice the minimum, which it never reaches.
            var threshold = shorter < 3 * HalfMinPeriod
                ? Math.Max(0.4f, (0.85f * foundGain) - continuity)
                : Math.Max(0.3f, (0.7f * foundGain) - continuity);
            if (gain > threshold)
            {
                (period, bestCorrelation, bestEnergy, bestGain) = (shorter, correlation, energy, gain);
            }
        }

        bestCorrelation = Math.Max(0, bestCorrelation);
        var pitchGain = bestEnergy <= bestCorrelation ? 1 : bestCorrelation / (bestEnergy + 1);
        _lastGain = Math.Min(pitchGain, bestGain);
        _lastPeriod = Math.Max(MinPeriod, (2 * period) + Refine(Correlate(period - 1), Correlate(period), Correlate(period + 1)));
        return _lastPeriod;
    }

    private static float Gain(float correlation, float energy, float earlierEnergy) =>
        correlation / MathF.Sqrt(1 + (energy * earlierEnergy));

    /// <summary>How much the window is like itself some samples earlier.</summary>
    private float Correlate(int lag) => RnNoiseMath.Dot(_half.AsSpan(HalfMaxPeriod), _half.AsSpan(HalfMaxPeriod - lag));
}
