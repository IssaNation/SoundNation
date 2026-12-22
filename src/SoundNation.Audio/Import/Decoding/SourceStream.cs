namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// The part of the caller's stream that holds the sound, as the decoders see it: read-only, starting
/// after any leading tag.
/// </summary>
/// <remarks>
/// Decoders turn a failed read into errors of their own, or into the end of the file. This stream
/// remembers the original error, so that a disk or network problem is never reported as a damaged
/// file. It also ends a decoder that is still busy when the decoding is cancelled. Media Foundation
/// reads it from its own threads, so every access takes the lock.
/// </remarks>
internal sealed class SourceStream : Stream
{
    private readonly Lock _gate = new();
    private readonly Stream _inner;
    private readonly long _start;
    private readonly long _length;
    private readonly CancellationToken _cancellationToken;
    private long _position;
    private bool _closed;

    public SourceStream(Stream inner, long start, CancellationToken cancellationToken)
    {
        _inner = inner;
        _start = start;
        _length = Math.Max(0, inner.Length - start);
        _cancellationToken = cancellationToken;
    }

    /// <summary>Bytes that replace those of the file at a position, to correct a header.</summary>
    public (long Position, byte[] Bytes) Patch { get; init; } = (0, []);

    /// <summary>The first error of the caller's stream, if it had one.</summary>
    public Exception? Error { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => _length;

    public override long Position
    {
        get
        {
            lock (_gate)
            {
                return _position;
            }
        }

        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            _cancellationToken.ThrowIfCancellationRequested();

            // A damaged length can move the position far past the end.
            var count = (int)Math.Clamp(_length - _position, 0, buffer.Length);
            if (count == 0)
            {
                return 0;
            }

            try
            {
                _inner.Position = _start + _position;
                var read = _inner.Read(buffer[..count]);
                for (var i = 0; i < Patch.Bytes.Length; i++)
                {
                    var at = Patch.Position + i - _position;
                    if (at >= 0 && at < read)
                    {
                        buffer[(int)at] = Patch.Bytes[i];
                    }
                }

                _position += read;
                return read;
            }
            catch (Exception exception)
            {
                Error ??= exception;
                throw;
            }
        }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        lock (_gate)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => _length + offset,
            };
            if (target < 0)
            {
                throw new IOException("Cannot seek to before the beginning.");
            }

            return _position = target;
        }
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    // The caller's stream stays open: it is not ours.
    protected override void Dispose(bool disposing)
    {
        lock (_gate)
        {
            _closed = true;
        }

        base.Dispose(disposing);
    }
}
