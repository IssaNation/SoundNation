using System.Buffers.Binary;
using SkiaSharp;
using SoundNation.App.Editor;
using SoundNation.App.Services;

namespace SoundNation.App.Tests;

/// <summary>
/// Pictures from anywhere become small PNG files, or a sentence that says why not.
/// </summary>
public sealed class PictureMakerTests
{
    // A GIF of 2 x 1 pixels with two frames: the first red and blue, the second blue and red.
    private static readonly byte[] AnimatedGif = Convert.FromHexString(
        "474946383961" + "0200010080" + "0000" + "FF00000000FF"
        + "21FF0B4E45545343415045322E300301000000"
        + "21F904000A000000" + "2C00000000020001000002" + "0244" + "0A00"
        + "21F904000A000000" + "2C00000000020001000002" + "020C" + "0A00" + "3B");

    internal static readonly PictureMaker Maker = new(MediaDecoders.InThisProcess().DrawPicture);

    [Theory]
    [InlineData(1000, 500, 256, 128)]
    [InlineData(300, 3000, 26, 256)]
    [InlineData(4000, 2, 256, 1)]
    [InlineData(40, 30, 40, 30)]
    public async Task APictureIsMadeToFitInItsProportions(int width, int height, int expectedWidth, int expectedHeight)
    {
        using var made = await MakeAsync(Encode(width, height, SKEncodedImageFormat.Png));

        Assert.Equal((expectedWidth, expectedHeight), (made.Width, made.Height));
        Assert.Equal(SKColors.Red, made.GetPixel(0, 0));
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public async Task EveryFormatBecomesAPng(SKEncodedImageFormat format)
    {
        using var made = await MakeAsync(Encode(1200, 900, format));

        Assert.Equal((256, 192), (made.Width, made.Height));
        AssertNear(SKColors.Red, made.GetPixel(10, 100));
        AssertNear(SKColors.Blue, made.GetPixel(245, 100));
    }

    [Fact]
    public async Task WhatIsSeeThroughStaysSo()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(600, 600, SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        using var made = await MakeAsync(data.ToArray());

        Assert.Equal(0, made.GetPixel(100, 100).Alpha);
    }

    [Fact]
    public async Task AnAnimationGivesItsFirstFrame()
    {
        using var made = await MakeAsync(AnimatedGif);

        Assert.Equal((2, 1), (made.Width, made.Height));
        Assert.Equal((SKColors.Red, SKColors.Blue), (made.GetPixel(0, 0), made.GetPixel(1, 0)));
    }

    // The picture is red on the left and blue on the right. Each note says how to turn it.
    [Theory]
    [InlineData(1, 256, 128, 10, 64)]
    [InlineData(2, 256, 128, 245, 64)]
    [InlineData(3, 256, 128, 245, 64)]
    [InlineData(4, 256, 128, 10, 64)]
    [InlineData(5, 128, 256, 64, 10)]
    [InlineData(6, 128, 256, 64, 10)]
    [InlineData(7, 128, 256, 64, 245)]
    [InlineData(8, 128, 256, 64, 245)]
    public async Task APhotoTakenOnItsSideStandsUpright(byte orientation, int width, int height, int redX, int redY)
    {
        using var made = await MakeAsync(WithOrientation(Encode(1024, 512, SKEncodedImageFormat.Jpeg), orientation));

        Assert.Equal((width, height), (made.Width, made.Height));
        AssertNear(SKColors.Red, made.GetPixel(redX, redY));
        AssertNear(SKColors.Blue, made.GetPixel(width - 1 - redX, height - 1 - redY));
    }

    [Fact]
    public async Task NothingButThePixelsIsKept()
    {
        var png = await Maker.MakeAsync(Open(WithOrientation(Encode(300, 200, SKEncodedImageFormat.Jpeg), 1)), CancellationToken.None);

        Assert.Equal(-1, png.AsSpan().IndexOf("Exif"u8));
        Assert.Equal(-1, png.AsSpan().IndexOf("eXIf"u8));
    }

    [Theory]
    [InlineData(8193, 1)]
    [InlineData(1, 8193)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public async Task TooManyPixelsAreRefusedFromTheHeader(int width, int height)
    {
        // Only a header: decoding it would fail with another sentence.
        await AssertRefusedAsync(PngHeader(width, height), width == int.MaxValue ? "" : "more than 8192 pixels");
    }

    [Fact]
    public async Task TheLargestPictureIsTaken()
    {
        using var made = await MakeAsync(Encode(8192, 8192, SKEncodedImageFormat.Png));

        Assert.Equal((256, 256), (made.Width, made.Height));
    }

    [Fact]
    public async Task AFileThatIsTooLargeIsNotReadToItsEnd()
    {
        var endless = new EndlessStream();

        var exception = await Assert.ThrowsAsync<PictureException>(
            () => Maker.MakeAsync(() => Task.FromResult<Stream>(endless), CancellationToken.None));

        Assert.Contains("larger than 20 MB", exception.Message, StringComparison.Ordinal);
        Assert.InRange(endless.Position, PictureMaker.MaxFileBytes, PictureMaker.MaxFileBytes + (1024 * 1024));
    }

    [Fact]
    public async Task WhatIsNoPictureIsRefused()
    {
        await AssertRefusedAsync([], "not a picture");
        await AssertRefusedAsync("RIFF but no picture at all, only words"u8.ToArray(), "not a picture");
        await AssertRefusedAsync("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray(), "not a picture");
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public async Task ADamagedPictureIsRefusedOrReadButNeverWorse(SKEncodedImageFormat format)
    {
        var file = Encode(400, 300, format);
        await AssertRefusedAsync(file[..(file.Length / 2)], "damaged");

        var random = new Random(7);
        for (var i = 0; i < 200; i++)
        {
            var damaged = (byte[])file.Clone();
            for (var change = 0; change < 5; change++)
            {
                damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            }

            try
            {
                using var made = await MakeAsync(damaged);
                Assert.InRange(made.Width, 1, 256);
                Assert.InRange(made.Height, 1, 256);
            }
            catch (PictureException)
            {
                // As it should be.
            }
        }
    }

    [Fact]
    public async Task AFileThatCannotBeReadIsRefused()
    {
        var exception = await Assert.ThrowsAsync<PictureException>(
            () => Maker.MakeAsync(() => throw new FileNotFoundException(), CancellationToken.None));

        Assert.Equal("This file could not be read.", exception.Message);
    }

    [Fact]
    public async Task CancellingDoesNotWaitForAFileThatHangs()
    {
        var never = new TaskCompletionSource<Stream>();
        using var cancellation = new CancellationTokenSource();
        var making = Maker.MakeAsync(() => never.Task, cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => making.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        never.SetResult(Stream.Null);
    }

    internal static Func<Task<Stream>> Open(byte[] file) => () => Task.FromResult<Stream>(new MemoryStream(file));

    /// <summary>
    /// Makes a picture that is red on the left and blue on the right.
    /// </summary>
    internal static byte[] Encode(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Red);
        using var paint = new SKPaint { Color = SKColors.Blue };
        canvas.DrawRect(width / 2f, 0, width, height, paint);
        canvas.Flush();
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    private static async Task<SKBitmap> MakeAsync(byte[] file)
    {
        var png = await Maker.MakeAsync(Open(file), TestContext.Current.CancellationToken);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], png[..4]);
        return SKBitmap.Decode(png);
    }

    private static async Task AssertRefusedAsync(byte[] file, string reason)
    {
        var exception = await Assert.ThrowsAsync<PictureException>(() => Maker.MakeAsync(Open(file), TestContext.Current.CancellationToken));
        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    private static void AssertNear(SKColor expected, SKColor actual) =>
        Assert.True(Math.Abs(expected.Red - actual.Red) + Math.Abs(expected.Green - actual.Green) + Math.Abs(expected.Blue - actual.Blue) < 30, $"{actual} is not {expected}.");

    private static byte[] PngHeader(int width, int height)
    {
        var file = new byte[8 + 25 + 12];
        ((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]).CopyTo(file);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(8), 13);
        "IHDR"u8.CopyTo(file.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(20), height);
        file[24] = 8;
        file[25] = 6;
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(29), Checksum(file.AsSpan(12, 17)));

        // The start of the pixels, which a decoder wants to see before it believes the header.
        "IDAT"u8.CopyTo(file.AsSpan(37));
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(41), Checksum("IDAT"u8));
        return file;
    }

    // The checksum of PNG.
    private static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        var sum = uint.MaxValue;
        foreach (var value in bytes)
        {
            sum ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                sum = (sum >> 1) ^ ((sum & 1) * 0xEDB88320);
            }
        }

        return ~sum;
    }

    // Puts the smallest possible Exif block after the start of a JPEG.
    private static byte[] WithOrientation(byte[] jpeg, byte orientation)
    {
        byte[] exif =
        [
            0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "MM\0*"u8, 0, 0, 0, 8,
            0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0,
        ];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }

    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => 1;

        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Position += count;
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
