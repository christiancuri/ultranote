using System.Globalization;
using UltraNote.Desktop.ViewModels;

namespace UltraNote.Desktop.Localization;

/// <summary>The interface languages the app ships.</summary>
public enum UiLanguage
{
    English,
    PortugueseBrazil,
}

/// <summary>The language chosen in Settings. <see cref="System"/> follows the preferred languages of Windows.</summary>
public enum LanguageChoice
{
    System,
    PortugueseBrazil,
    English,
}

/// <summary>The names of the choices in <c>settings.json</c> and on the command line.</summary>
public static class LanguageNames
{
    public static string ToWire(this LanguageChoice choice) => choice switch
    {
        LanguageChoice.PortugueseBrazil => "pt-BR",
        LanguageChoice.English => "en",
        _ => "system",
    };

    /// <summary><c>null</c> for a name that is not one of them.</summary>
    public static LanguageChoice? Parse(string? name) => name?.ToUpperInvariant() switch
    {
        "PT-BR" => LanguageChoice.PortugueseBrazil,
        "EN" => LanguageChoice.English,
        "SYSTEM" => LanguageChoice.System,
        _ => null,
    };
}

/// <summary>
/// The texts in the language in use, switchable while the app runs: <see cref="Changed"/> tells the models and views to read
/// theirs again.
/// </summary>
public sealed partial class Strings : ObservableObject
{
    private readonly IReadOnlyList<string> _systemLanguages;

    /// <param name="systemLanguages">The user's languages, preferred first (BCP 47). Default: the language of the process.</param>
    public Strings(LanguageChoice choice = LanguageChoice.System, IReadOnlyList<string>? systemLanguages = null)
    {
        _systemLanguages = systemLanguages ?? [CultureInfo.CurrentUICulture.Name];
        Language = Resolve(choice, _systemLanguages);
    }

    /// <summary>Raised after <see cref="Language"/> changed.</summary>
    public event EventHandler? Changed;

    public UiLanguage Language { get; private set; }

    /// <summary><c>en</c> or <c>pt-BR</c>: what the editor's <c>locale</c> takes.</summary>
    public string LanguageTag => Language == UiLanguage.PortugueseBrazil ? "pt-BR" : "en";

    public CultureInfo Culture => CultureInfo.GetCultureInfo(Language == UiLanguage.PortugueseBrazil ? "pt-BR" : "en-US");

    public string this[StringKey key] => For(key, Language);

    public string Format(StringKey key, params object[] arguments) => string.Format(Culture, this[key], arguments);

    /// <summary>For XAML, where an enum is awkward: <c>{x:Bind Strings.Get('NewNote'), Mode=OneWay}</c>.</summary>
    public string Get(string key) => this[Enum.Parse<StringKey>(key)];

    public void Apply(LanguageChoice choice)
    {
        var next = Resolve(choice, _systemLanguages);
        if (next == Language)
        {
            return;
        }
        Language = next;
        Raise(string.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The first preferred language the app has (any Portuguese is pt-BR), else English.</summary>
    public static UiLanguage Resolve(LanguageChoice choice, IEnumerable<string> systemLanguages) => choice switch
    {
        LanguageChoice.English => UiLanguage.English,
        LanguageChoice.PortugueseBrazil => UiLanguage.PortugueseBrazil,
        _ => systemLanguages.Select(Shipped).FirstOrDefault(language => language is not null) ?? UiLanguage.English,
    };

    internal static string For(StringKey key, UiLanguage language)
    {
        var (english, portuguese) = AppTable.TryGetValue(key, out var text) || WindowTable.TryGetValue(key, out text) ? text : AITable[key];
        return language == UiLanguage.PortugueseBrazil ? portuguese : english;
    }

    private static UiLanguage? Shipped(string identifier) => identifier.Split('-', '_')[0].ToUpperInvariant() switch
    {
        "PT" => UiLanguage.PortugueseBrazil,
        "EN" => UiLanguage.English,
        _ => null,
    };
}
