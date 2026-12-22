using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace UltraNote.App.Editing;

/// <summary>
/// The Windows spell checker, the one the web view underlines words with. The context menu asks it directly: WebView2 lists
/// its spelling suggestions without their text.
/// </summary>
internal static class SpellingSuggestions
{
    private const int MostSuggestions = 5;

    /// <summary>
    /// Corrections of <paramref name="word"/> in the given languages, best first; empty when a language knows the word.
    /// </summary>
    public static Task<IReadOnlyList<string>> ForAsync(string word, IReadOnlyList<string> languages) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var perLanguage = new List<List<string>>();
            foreach (var checker in Checkers(languages))
            {
                var suggestions = Read(checker.Suggest(word));
                if (suggestions.Contains(word))
                {
                    return []; // Suggest answers the word itself when it is spelled right.
                }

                perLanguage.Add(suggestions);
            }

            // Interleaved, so that a second language is not hidden behind the first.
            var longest = perLanguage.Select(list => list.Count).DefaultIfEmpty().Max();
            return [.. Enumerable.Range(0, longest)
                .SelectMany(index => perLanguage.Where(list => index < list.Count).Select(list => list[index]))
                .Distinct()
                .Take(MostSuggestions)];
        });

    /// <summary>Adds the word to the user's Windows dictionary.</summary>
    public static Task AddAsync(string word, IReadOnlyList<string> languages) => Task.Run(() =>
    {
        foreach (var checker in Checkers(languages))
        {
            checker.Add(word);
        }
    });

    private static List<ISpellChecker> Checkers(IReadOnlyList<string> languages)
    {
        try
        {
            var factory = (ISpellCheckerFactory)new SpellCheckerFactory();
            return [.. languages
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(factory.IsSupported)
                .Select(factory.CreateSpellChecker)];
        }
        catch (COMException)
        {
            return []; // No spell checker on this Windows: no underlined words either.
        }
    }

    private static List<string> Read(IEnumString words)
    {
        var list = new List<string>();
        var next = new string[1];
        while (words.Next(1, next, 0) == 0)
        {
            list.Add(next[0]);
        }

        return list;
    }

    [ComImport, Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")]
    private class SpellCheckerFactory;

    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        IEnumString SupportedLanguages();

        [return: MarshalAs(UnmanagedType.Bool)]
        bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);

        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string LanguageTag();

        [return: MarshalAs(UnmanagedType.IUnknown)]
        object Check([MarshalAs(UnmanagedType.LPWStr)] string text);

        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);

        void Add([MarshalAs(UnmanagedType.LPWStr)] string word);
    }
}
