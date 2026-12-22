using System.Text.RegularExpressions;
using UltraNote.Core;
using UltraNote.Desktop.Localization;

namespace UltraNote.Desktop.Tests;

public sealed partial class LocalizationTests
{
    public static TheoryData<StringKey> Keys => [.. Enum.GetValues<StringKey>()];

    private static Strings English => new(LanguageChoice.English);

    [Theory]
    [MemberData(nameof(Keys))]
    public void Every_text_exists_in_both_languages_with_the_same_placeholders(StringKey key)
    {
        var english = Strings.For(key, UiLanguage.English);
        var portuguese = Strings.For(key, UiLanguage.PortugueseBrazil);
        Assert.False(string.IsNullOrWhiteSpace(english));
        Assert.False(string.IsNullOrWhiteSpace(portuguese));
        Assert.Equal(Placeholders(english), Placeholders(portuguese));
        Assert.Equal(english.EndsWith('…'), portuguese.EndsWith('…'));
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void No_text_talks_about_the_Mac(StringKey key)
    {
        foreach (var language in Enum.GetValues<UiLanguage>())
        {
            Assert.DoesNotMatch(@"\bMac\b|Finder|[⌘⌥⇧]|Recycle|Lixeira|Ajustes", Strings.For(key, language));
        }
    }

    [Theory]
    [InlineData(LanguageChoice.System, "pt-PT,en-US", UiLanguage.PortugueseBrazil)]
    [InlineData(LanguageChoice.System, "fr-FR,pt-BR", UiLanguage.PortugueseBrazil)]
    [InlineData(LanguageChoice.System, "en-GB,pt-BR", UiLanguage.English)]
    [InlineData(LanguageChoice.System, "ja-JP", UiLanguage.English)]
    [InlineData(LanguageChoice.English, "pt-BR", UiLanguage.English)]
    [InlineData(LanguageChoice.PortugueseBrazil, "en-US", UiLanguage.PortugueseBrazil)]
    public void The_language_follows_Windows_unless_chosen(LanguageChoice choice, string system, UiLanguage expected) =>
        Assert.Equal(expected, new Strings(choice, system.Split(',')).Language);

    [Theory]
    [InlineData(-5, "now")]
    [InlineData(30, "now")]
    [InlineData(60, "1 minute ago")]
    [InlineData(59 * 60, "59 minutes ago")]
    [InlineData(3600, "1 hour ago")]
    [InlineData(3 * 3600, "3 hours ago")] // Yesterday at 23:00, seen at 02:00.
    [InlineData(10 * 3600, "yesterday")]
    [InlineData(3 * 86400, "3 days ago")]
    [InlineData(8 * 86400, "last week")]
    [InlineData(20 * 86400, "2 weeks ago")]
    [InlineData(40 * 86400, "last month")]
    [InlineData(100 * 86400, "3 months ago")]
    [InlineData(400 * 86400, "last year")]
    [InlineData(800 * 86400, "2 years ago")]
    public void Dates_read_like_speech(int secondsAgo, string expected)
    {
        var now = new DateTimeOffset(2026, 12, 22, 2, 0, 0, TimeSpan.FromHours(-3));
        Assert.Equal(expected, RelativeTime.Format(now.AddSeconds(-secondsAgo).ToUniversalTime(), now, English));
    }

    [Fact]
    public void Errors_are_worded_for_people()
    {
        Assert.Equal("The disk is full.", ErrorText.For(new IOException("x", unchecked((int)0x80070070)), English));
        Assert.Equal("“Plan” cannot be moved into itself.", ErrorText.For(new InvalidMoveException("Work/Plan.md"), English));
        Assert.Equal(
            "The image is too large (25.1 MB; the limit is 25 MB).",
            ErrorText.For(new AttachmentException(AttachmentErrorKind.TooLarge, "x", bytes: AttachmentStore.DefaultMaxBytes + 1, limit: AttachmentStore.DefaultMaxBytes), English));
        Assert.Equal("Something went wrong. Try again.", ErrorText.For(new InvalidOperationException("internal"), English));
    }

    private static string[] Placeholders(string text) => [.. Placeholder().Matches(text).Select(match => match.Value).Order(StringComparer.Ordinal)];

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex Placeholder();
}
