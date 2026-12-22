using System.Diagnostics;
using SoundNation.Audio.Import;

namespace SoundNation.Audio.Tests.Import;

/// <summary>
/// Decodes damaged files. Whatever the damage, the result must be a sound or a
/// <see cref="SoundDecodeException"/>, and it must come soon. The random numbers are the same in every run.
/// </summary>
public sealed class MutationTests
{
    private const int Cases = 200;

    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(20);

    [Theory]
    [InlineData("wav")]
    [InlineData("opus-mono.opus")]
    [InlineData("opus-stereo.opus")]
    [InlineData("opus-51.opus")]
    [InlineData("vorbis-22k-mono.ogg")]
    [InlineData("vorbis-44k.ogg")]
    public void DamagedFilesNeverCrashOrHang(string name)
    {
        var original = name == "wav"
            ? WavFile.Create(tag: 0xFFFE, channels: 6, bits: 24, new byte[18 * 3000], subFormat: 1, channelMask: 0x3F, extraChunk: true)
            : CorpusFiles.Read(name);
        var decoded = 0;
        for (var seed = 0; seed < Cases; seed++)
        {
            var file = Mutate(original, new Random(seed), isOgg: name != "wav");
            decoded += DecodesInTime(file, $"{name}, seed {seed}") ? 1 : 0;
        }

        // Otherwise the damage never got past the first check.
        Assert.InRange(decoded, Cases / 20, Cases - 1);
    }

    private static bool DecodesInTime(byte[] file, string description)
    {
        // A thread of its own: a decoder that hangs could not be stopped, and the test must still end.
        var result = Task.Factory.StartNew(
            () =>
            {
                try
                {
                    return CorpusFiles.Decode(file).Clip.FrameCount > 0;
                }
                catch (SoundDecodeException)
                {
                    return false;
                }
            },
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        var clock = Stopwatch.StartNew();
        try
        {
            Assert.True(result.Wait(TimeLimit, TestContext.Current.CancellationToken), $"{description}: still decoding after {clock.Elapsed}.");
        }
        catch (AggregateException exception)
        {
            Assert.Fail($"{description}: {exception.InnerException}");
        }

        return result.Result;
    }

    private static byte[] Mutate(byte[] original, Random random, bool isOgg)
    {
        // Damage inside the pages with their checksums made right, or the checksums would catch it all.
        if (isOgg && random.Next(4) != 0)
        {
            var pages = OggFile.Pages(original);
            for (var i = random.Next(1, 4); i > 0; i--)
            {
                var page = pages[random.Next(pages.Count)];
                Damage(page, random);
                OggFile.WithChecksum(page);
            }

            return OggFile.Join(pages);
        }

        var file = original.ToArray();
        Damage(file, random);
        return random.Next(4) == 0 ? file[..random.Next(file.Length)] : file;
    }

    private static void Damage(byte[] data, Random random)
    {
        // Half the time near the beginning, where the headers are.
        var range = random.Next(2) == 0 ? Math.Min(data.Length, 120) : data.Length;
        switch (random.Next(4))
        {
            case 0:
                data[random.Next(range)] = (byte)random.Next(256);
                break;
            case 1:
                data[random.Next(range)] ^= (byte)(1 << random.Next(8));
                break;
            case 2:
                for (var i = random.Next(2, 20); i > 0; i--)
                {
                    data[random.Next(range)] = (byte)random.Next(256);
                }

                break;
            default:
                var from = random.Next(range);
                var length = Math.Min(random.Next(1, 64), data.Length - from);
                data.AsSpan(from, length).Fill(random.Next(2) == 0 ? (byte)0 : (byte)255);
                break;
        }
    }
}
