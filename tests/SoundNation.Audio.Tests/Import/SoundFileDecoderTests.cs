using SoundNation.Audio.Import;

namespace SoundNation.Audio.Tests.Import;

public sealed class SoundFileDecoderTests
{
    public static TheoryData<string> OneFilePerDecoder => ["wav", "vorbis-44k.ogg", "opus-stereo.opus", "mp3-cbr-44k.mp3", "aac-44k.m4a", "flac-24bit-96k-mono.flac"];

    [Theory]
    [InlineData("sound.mp3", true)]
    [InlineData("sound.opus", true)]
    [InlineData("SOUND.OGG", false)]
    [InlineData("sound", false)]
    [InlineData(null, false)]
    public void AWrongExtensionOnlyWarns(string? name, bool warns)
    {
        var sound = CorpusFiles.Decode(CorpusFiles.Read("vorbis-44k.ogg"), name);

        Assert.Equal(warns ? [SoundDecodeWarningKind.ExtensionMismatch] : [], sound.Warnings.Select(warning => warning.Kind));
    }

    [Fact]
    public void TheAnalysisDescribesTheSound()
    {
        var samples = new float[44_100 * 2];
        samples.AsSpan(44_100, 22_050).Fill(0.5f);

        var analysis = CorpusFiles.Decode(WavFile.FromFloats(samples, sampleRate: 44_100)).Analysis!;

        Assert.Equal((48_000, 44_100, 2, "WAV"), (analysis.FrameCount, analysis.SourceSampleRate, analysis.SourceChannels, analysis.SourceFormat));
        Assert.InRange(analysis.AudibleStartFrame, 23_900, 24_000);
        Assert.InRange(analysis.AudibleEndFrame, 36_000, 36_100);
        Assert.NotNull(analysis.IntegratedLufs);
        Assert.NotNull(analysis.TruePeakDbtp);
    }

    [Fact]
    public void MeasuringCanBeLeftOut() =>
        Assert.Null(CorpusFiles.Decode(WavFile.FromFloats([1, 1]), options: new SoundDecodeOptions { Measure = false }).Analysis);

    [Fact]
    public void ProgressRisesToOne()
    {
        var progress = new RecordedProgress();

        CorpusFiles.Decode(WavFile.FromFloats(new float[2 * 480_000]), options: new SoundDecodeOptions { Progress = progress });

        Assert.True(progress.Reports.Count > 10);
        Assert.Equal(progress.Reports.Distinct().Order(), progress.Reports);
        Assert.Equal(1, progress.Reports[^1]);
        Assert.All(progress.Reports.SkipLast(1), report => Assert.InRange(report, 0.01, 0.99));
    }

    [Fact]
    public void ASoundOverTheMaximumIsRefusedAndALongOneGetsAWarning()
    {
        // 8 kHz mono: 5 minutes are 4.8 MB.
        var file = WavFile.Create(tag: 1, channels: 1, bits: 8, new byte[8_000 * 301], sampleRate: 8_000);

        var refused = Assert.Throws<SoundDecodeException>(
            () => CorpusFiles.Decode(file, options: new SoundDecodeOptions { MaxDuration = TimeSpan.FromMinutes(5) }));
        var sound = CorpusFiles.Decode(file, options: new SoundDecodeOptions { Measure = false });

        Assert.Equal(SoundDecodeFailure.TooLong, refused.Failure);
        Assert.Contains("5:01", refused.Message, StringComparison.Ordinal);
        Assert.Equal(SoundDecodeWarningKind.LongSound, Assert.Single(sound.Warnings).Kind);
    }

    [Fact]
    public void TheMaximumHoldsForFilesThatDoNotTellTheirLength() => Assert.Equal(
        SoundDecodeFailure.TooLong,
        Assert.Throws<SoundDecodeException>(() => CorpusFiles.Decode(
            CorpusFiles.Read("opus-stereo.opus"),
            options: new SoundDecodeOptions { MaxDuration = TimeSpan.FromSeconds(0.9) })).Failure);

    [Fact]
    public void TheStreamMustBeSeekableAndStaysOpen()
    {
        var stream = new WatchedStream(WavFile.FromFloats([1, 1]));
        new SoundFileDecoder().Decode(stream, null, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(stream.IsDisposed);

        stream.Seekable = false;
        Assert.Throws<ArgumentException>(
            () => new SoundFileDecoder().Decode(stream, null, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [MemberData(nameof(OneFilePerDecoder))]
    [Trait("Category", "MediaFoundation")]
    public void AReadErrorIsPassedOn(string name)
    {
        var file = Open(name);
        var error = new IOException("The drive was removed.");
        file.WhenHalfDecoded = () => throw error;

        var thrown = Assert.Throws<IOException>(
            () => new SoundFileDecoder().Decode(file, null, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(error, thrown);
    }

    [Theory]
    [MemberData(nameof(OneFilePerDecoder))]
    [Trait("Category", "MediaFoundation")]
    public void DecodingCanBeCancelled(string name)
    {
        var file = Open(name);
        using var cancellation = new CancellationTokenSource();
        file.WhenHalfDecoded = cancellation.Cancel;

        Assert.ThrowsAny<OperationCanceledException>(() => new SoundFileDecoder().Decode(file, null, cancellationToken: cancellation.Token));
    }

    [Theory]
    [Trait("Category", "MediaFoundation")]
    [InlineData(0x01, 0x46)]
    [InlineData(0, 0)]
    public async Task AFlacHeaderWithTooSmallAMaximumDoesNotHang(byte high, byte low)
    {
        // Windows' own decoder never comes back from such a file.
        CorpusFiles.NeedWindowsCodec("FLAC");
        var file = CorpusFiles.Read("flac-16bit-22k-mono.flac");
        (file[10], file[11]) = (high, low);

        var sound = await Task.Run(() => CorpusFiles.Decode(file), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        Assert.Equal(24_000, sound.Clip.FrameCount);
    }

    [Fact]
    [Trait("Category", "MediaFoundation")]
    public void ManyFilesCanBeDecodedAtOnce()
    {
        CorpusFiles.NeedWindowsCodec("MP3");
        string[] names = ["mp3-cbr-44k.mp3", "aac-44k.m4a", "opus-stereo.opus", "vorbis-44k.ogg"];
        var files = names.Where(name => !name.EndsWith(".m4a", StringComparison.Ordinal) || MediaFoundationSupport.CanDecode("AAC"))
            .Select(CorpusFiles.Read).ToArray();
        var alone = files.Select(file => CorpusFiles.Decode(file).Clip.ToArray()).ToArray();

        Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = TestContext.Current.CancellationToken }, i =>
            Assert.Equal(alone[i % files.Length], CorpusFiles.Decode(files[i % files.Length]).Clip.ToArray()));
    }

    private static WatchedStream Open(string name)
    {
        var codec = Path.GetExtension(name) switch { ".mp3" => "MP3", ".m4a" => "AAC", ".flac" => "FLAC", _ => null };
        if (codec is not null)
        {
            CorpusFiles.NeedWindowsCodec(codec);
        }

        return new WatchedStream(name == "wav" ? WavFile.FromFloats(new float[200_000]) : CorpusFiles.Read(name));
    }

    private sealed class RecordedProgress : IProgress<double>
    {
        public List<double> Reports { get; } = [];

        public void Report(double value) => Reports.Add(value);
    }

    /// <summary>
    /// A file that does something once when half of it was read for decoding, after detection read
    /// the whole of these small files.
    /// </summary>
    private sealed class WatchedStream(byte[] file) : MemoryStream(file)
    {
        private long _read;

        public bool Seekable { get; set; } = true;

        public bool IsDisposed { get; private set; }

        public Action? WhenHalfDecoded { get; set; }

        public override bool CanSeek => Seekable;

        // The overload that takes a span calls this one, because this class is derived from MemoryStream.
        public override int Read(byte[] buffer, int offset, int count)
        {
            // In small pieces, as a slow drive delivers them.
            var read = base.Read(buffer, offset, Math.Min(count, 1000));
            var before = _read;
            _read += read;
            var half = Math.Min(Length, 256 * 1024) + (Length / 2);
            if (before < half && _read >= half)
            {
                WhenHalfDecoded?.Invoke();
            }

            return read;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
