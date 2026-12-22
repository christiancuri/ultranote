using System.Buffers;
using System.Text;

namespace UltraNote.Agents;

/// <summary>
/// Splits a byte stream into newline-terminated lines (<c>\n</c>, with an optional <c>\r</c> before it). It works on bytes,
/// so a UTF-8 character cut between two reads is never decoded in halves. Empty lines are dropped. A line longer than
/// <paramref name="maxLineLength"/> is discarded rather than buffered without bound.
/// </summary>
internal sealed class LineSplitter(int maxLineLength = 64 * 1024 * 1024)
{
    private ArrayBufferWriter<byte> _buffer = new();
    private bool _discarding;

    /// <summary>Appends <paramref name="chunk"/> and returns the lines it completed.</summary>
    public List<byte[]> Append(ReadOnlySpan<byte> chunk)
    {
        var lines = new List<byte[]>();
        for (int newline; (newline = chunk.IndexOf((byte)'\n')) >= 0; chunk = chunk[(newline + 1)..])
        {
            if (_discarding)
            {
                _discarding = false;
                continue;
            }
            _buffer.Write(chunk[..newline]);
            if (TakeLine() is { } line)
            {
                lines.Add(line);
            }
        }
        if (!_discarding)
        {
            _buffer.Write(chunk);
            if (_buffer.WrittenCount > maxLineLength)
            {
                _discarding = true;
                _buffer = new ArrayBufferWriter<byte>(); // Gives the memory back.
            }
        }
        return lines;
    }

    /// <summary>The unterminated tail at end of stream, if any.</summary>
    public byte[]? Finish()
    {
        var line = _discarding ? null : TakeLine();
        _discarding = false;
        return line;
    }

    private byte[]? TakeLine()
    {
        var line = _buffer.WrittenSpan;
        if (line.EndsWith("\r"u8))
        {
            line = line[..^1];
        }
        var result = line.IsEmpty ? null : line.ToArray();
        _buffer.ResetWrittenCount();
        return result;
    }
}

/// <summary>Keeps the last <paramref name="capacity"/> bytes written (stderr diagnostics).</summary>
internal sealed class TailBuffer(int capacity)
{
    private byte[] _data = [];

    public string Text => Encoding.UTF8.GetString(_data);

    public void Append(ReadOnlySpan<byte> chunk)
    {
        if (chunk.Length >= capacity)
        {
            _data = chunk[^capacity..].ToArray();
            return;
        }
        var kept = Math.Min(_data.Length, capacity - chunk.Length);
        _data = [.. _data.AsSpan(_data.Length - kept), .. chunk];
    }
}
