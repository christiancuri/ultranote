using System.Text;

namespace UltraNote.Core;

/// <summary>
/// The bytes of a note as text, and back. Notes are UTF-8; files made by other programs may be UTF-16 with a byte order mark
/// (old Notepad, PowerShell) or in the Windows code page. <c>shared/vectors/notes</c> keeps the macOS app equal.
/// </summary>
internal static class NoteEncoding
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Windows-1252 for bytes 80 to 9F, the only ones where it differs from Latin-1. The five it leaves undefined (81 8D 8F 90 9D)
    /// are the control characters of the same number, so every byte has its own character.
    /// </summary>
    private const string Windows1252 =
        "\u20AC\u0081\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u008D\u017D\u008F"
        + "\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178";

    private static ReadOnlySpan<byte> Utf8Mark => [0xEF, 0xBB, 0xBF];

    private static ReadOnlySpan<byte> Utf16LittleEndianMark => [0xFF, 0xFE];

    private static ReadOnlySpan<byte> Utf16BigEndianMark => [0xFE, 0xFF];

    /// <summary>What a byte order mark says (the mark is dropped); else UTF-8; else, for bytes that are not UTF-8, Windows-1252.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(Utf16LittleEndianMark))
        {
            return Encoding.Unicode.GetString(bytes[2..]);
        }
        if (bytes.StartsWith(Utf16BigEndianMark))
        {
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        }
        try
        {
            return StrictUtf8.GetString(bytes.StartsWith(Utf8Mark) ? bytes[Utf8Mark.Length..] : bytes);
        }
        catch (DecoderFallbackException)
        {
            return string.Create(bytes.Length, bytes, (text, source) =>
            {
                for (var index = 0; index < source.Length; index++)
                {
                    text[index] = source[index] is >= 0x80 and <= 0x9F ? Windows1252[source[index] - 0x80] : (char)source[index];
                }
            });
        }
    }

    /// <summary>
    /// <paramref name="text"/> in the encoding of the byte order mark of the bytes it replaces, with that mark; else UTF-8 without
    /// one.
    /// </summary>
    public static byte[] Encode(string text, byte[]? replaced)
    {
        var old = replaced.AsSpan();
        return old.StartsWith(Utf16LittleEndianMark) ? [.. Utf16LittleEndianMark, .. Encoding.Unicode.GetBytes(text)]
            : old.StartsWith(Utf16BigEndianMark) ? [.. Utf16BigEndianMark, .. Encoding.BigEndianUnicode.GetBytes(text)]
            : old.StartsWith(Utf8Mark) ? [.. Utf8Mark, .. Encoding.UTF8.GetBytes(text)]
            : Encoding.UTF8.GetBytes(text);
    }
}
