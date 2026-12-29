using System.Text;

namespace CoolhandLabs.Internal;

/// <summary>
/// Accumulates bytes up to a cap, dropping (or partially truncating) anything beyond it instead of
/// growing without bound. Thread-safe: a capture can be finalized by a timer while the host reads.
/// </summary>
internal sealed class CappedBuffer
{
    /// <summary>Upper bound on captured or decompressed bodies, as coolhand-node's <c>MAX_DECOMPRESSED_BYTES</c>.</summary>
    public const int MaxBytes = 50 * 1024 * 1024;

    private readonly int _maxBytes;
    private readonly Action? _onTruncate;
    private readonly MemoryStream _buffer = new();
    private readonly object _lock = new();
    private bool _truncated;

    public CappedBuffer(int maxBytes, Action? onTruncate = null)
    {
        _maxBytes = maxBytes;
        _onTruncate = onTruncate;
    }

    public void Push(ReadOnlySpan<byte> chunk)
    {
        // An empty chunk carries no data, so it can't overflow the cap.
        if (chunk.Length == 0) return;
        var truncatedNow = false;
        lock (_lock)
        {
            var remaining = _maxBytes - (int)_buffer.Length;
            if (remaining <= 0)
            {
                truncatedNow = MarkTruncated();
            }
            else if (chunk.Length > remaining)
            {
                _buffer.Write(chunk.Slice(0, remaining));
                truncatedNow = MarkTruncated();
            }
            else
            {
                _buffer.Write(chunk);
            }
        }
        if (truncatedNow && _onTruncate is not null)
        {
            try
            {
                _onTruncate();
            }
            catch
            {
                // a logging callback must never break capture
            }
        }
    }

    public void Push(byte[] chunk, int offset, int length) => Push(new ReadOnlySpan<byte>(chunk, offset, length));

    private bool MarkTruncated()
    {
        if (_truncated) return false;
        _truncated = true;
        return true;
    }

    /// <summary>True once a chunk overflowed the cap (there was more data than fit).</summary>
    public bool IsTruncated
    {
        get
        {
            lock (_lock) return _truncated;
        }
    }

    public int Size
    {
        get
        {
            lock (_lock) return (int)_buffer.Length;
        }
    }

    public byte[] ToArray()
    {
        lock (_lock) return _buffer.ToArray();
    }

    /// <summary>The captured bytes as text; a cap that cut the body mid-character does not leave a stray U+FFFD.</summary>
    public string Text()
    {
        lock (_lock) return DecodeCapturedText(_buffer.ToArray(), _truncated);
    }

    /// <summary>
    /// UTF-8 text from captured bytes. When <paramref name="truncated"/> (a size cap cut the bytes off), an
    /// incomplete character at the very end is dropped instead of becoming U+FFFD; invalid bytes elsewhere
    /// still decode to U+FFFD. Only the captured copy changes, never what the host receives.
    /// </summary>
    public static string DecodeCapturedText(byte[] bytes, bool truncated) =>
        Encoding.UTF8.GetString(bytes, 0, truncated ? CompleteLength(bytes) : bytes.Length);

    /// <summary>Length of <paramref name="bytes"/> without a trailing, valid-so-far but unfinished UTF-8 sequence.</summary>
    private static int CompleteLength(byte[] bytes)
    {
        var end = bytes.Length;
        // A sequence is at most 4 bytes, so its lead byte is one of the last 3 (an unfinished one is at most 3 long).
        for (var back = 1; back <= 3 && back <= end; back++)
        {
            var b = bytes[end - back];
            if ((b & 0xC0) == 0x80) continue; // continuation byte: keep looking for its lead
            var needed = b switch
            {
                >= 0xC2 and <= 0xDF => 2,
                >= 0xE0 and <= 0xEF => 3,
                >= 0xF0 and <= 0xF4 => 4,
                _ => 0, // ASCII or an invalid lead byte: nothing is pending
            };
            if (needed <= back) return end;
            // The byte after the lead has a narrower range for some leads (no overlongs, surrogates or > U+10FFFF).
            if (back >= 2)
            {
                var second = bytes[end - back + 1];
                var (low, high) = b switch
                {
                    0xE0 => (0xA0, 0xBF),
                    0xED => (0x80, 0x9F),
                    0xF0 => (0x90, 0xBF),
                    0xF4 => (0x80, 0x8F),
                    _ => (0x80, 0xBF),
                };
                if (second < low || second > high) return end;
            }
            return end - back;
        }
        return end;
    }
}
