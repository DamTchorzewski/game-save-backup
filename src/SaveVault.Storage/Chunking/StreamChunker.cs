using System.Buffers;

namespace SaveVault.Storage.Chunking;

/// <summary>Reads a stream and hands out its content-defined chunks one by one, with a buffer of 2 × max size.</summary>
internal sealed class StreamChunker : IDisposable
{
    private readonly Stream _stream;
    private readonly FastCdc _cdc;
    private readonly byte[] _buffer;
    private int _start;
    private int _end;
    private bool _eof;

    public StreamChunker(Stream stream, FastCdc cdc)
    {
        _stream = stream;
        _cdc = cdc;
        _buffer = ArrayPool<byte>.Shared.Rent(cdc.Options.MaxSize * 2);
    }

    /// <summary>The next chunk, valid until the next call; empty at the end of the stream.</summary>
    public async ValueTask<ReadOnlyMemory<byte>> NextAsync(CancellationToken cancellationToken)
    {
        if (_end - _start < _cdc.Options.MaxSize && !_eof)
        {
            // Move the unread tail to the front, then fill the rest of the buffer.
            Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
            _end -= _start;
            _start = 0;
            while (_end < _buffer.Length)
            {
                var read = await _stream.ReadAsync(_buffer.AsMemory(_end), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    _eof = true;
                    break;
                }

                _end += read;
            }
        }

        if (_start == _end)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        var length = _cdc.Cut(_buffer.AsSpan(_start, _end - _start));
        var chunk = _buffer.AsMemory(_start, length);
        _start += length;
        return chunk;
    }

    public void Dispose() => ArrayPool<byte>.Shared.Return(_buffer);
}
