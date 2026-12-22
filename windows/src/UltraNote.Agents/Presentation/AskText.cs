using System.Globalization;

namespace UltraNote.Agents;

/// <summary>
/// A user-facing text as a key and its arguments. <see cref="ToString(CultureInfo)"/> formats it from
/// <see cref="AskTexts"/>; an app with its own string table can look <see cref="Key"/> up there instead.
/// </summary>
public sealed class AskText(string key, params object[] arguments)
{
    public string Key { get; } = key;
    public IReadOnlyList<object> Arguments { get; } = arguments;

    public string Format(string template, CultureInfo culture) => string.Format(culture, template, [.. Arguments]);

    /// <summary>Brazilian Portuguese for a Portuguese <paramref name="culture"/>, else English.</summary>
    public string ToString(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return Format(AskTexts.For(culture)[Key], culture);
    }

    public override string ToString() => ToString(CultureInfo.CurrentUICulture);
}

/// <summary>Ask AI's texts by key, as <see cref="string.Format(string, object[])"/> templates.</summary>
public static class AskTexts
{
    public static readonly IReadOnlyDictionary<string, string> English = new Dictionary<string, string>
    {
        ["AskErrorNotInstalled"] = "{0} is not installed on this computer. Install it, or set its path in Settings.",
        ["AskErrorInstallationIncomplete"] = "The {0} installation is incomplete: npm skipped its install script. Reinstall it, then try again.",
        ["AskErrorNotLoggedIn"] = "You are not logged in to {0}. Log in, then try again.",
        ["AskErrorUsageLimit"] = "{0} usage limit reached.",
        ["AskErrorUsageLimitResets"] = "{0} usage limit reached. It resets at {1:t}.",
        ["AskErrorModelUnavailable"] = "The {0} model chosen in Settings is not available.",
        ["AskErrorTimedOut"] = "{0} did not answer in time. Try again.",
        ["AskErrorProcessExited"] = "{0} stopped unexpectedly. Try again.",
        ["AskErrorEmptyAnswer"] = "{0} gave an empty answer. Try again.",
        ["AskErrorBusy"] = "Still answering the previous request.",
        ["AskErrorOther"] = "The request failed. Try again.",
        ["AskErrorDetail"] = "{0}",
        ["AskStatusNotInstalled"] = "Install {0}, then check again",
        ["AskStatusInstallationIncomplete"] = "Reinstall {0} and allow its install script, then check again",
        ["AskStatusLogInClaude"] = "Run `claude` in Terminal and log in",
        ["AskStatusLogInCodex"] = "Run `codex login` in Terminal",
        ["AskStatusLoggedIn"] = "{0} · logged in",
        ["AskStatusLoginNotConfirmed"] = "{0} · login not confirmed",
        ["AskEffortLow"] = "Low",
        ["AskEffortMedium"] = "Medium",
        ["AskEffortHigh"] = "High",
        ["AskEffortExtraHigh"] = "Extra high",
        ["AskEffortMax"] = "Max",
        ["AskEffortOther"] = "{0}",
    };

    public static readonly IReadOnlyDictionary<string, string> Portuguese = new Dictionary<string, string>
    {
        ["AskErrorNotInstalled"] = "{0} não está instalado neste computador. Instale-o ou defina o caminho nas Configurações.",
        ["AskErrorInstallationIncomplete"] = "A instalação do {0} está incompleta: o npm pulou o script de instalação. Reinstale-o e tente de novo.",
        ["AskErrorNotLoggedIn"] = "Você não está conectado ao {0}. Faça login e tente de novo.",
        ["AskErrorUsageLimit"] = "Limite de uso do {0} atingido.",
        ["AskErrorUsageLimitResets"] = "Limite de uso do {0} atingido. Ele volta às {1:t}.",
        ["AskErrorModelUnavailable"] = "O modelo do {0} escolhido nas Configurações não está disponível.",
        ["AskErrorTimedOut"] = "{0} não respondeu a tempo. Tente de novo.",
        ["AskErrorProcessExited"] = "{0} parou inesperadamente. Tente de novo.",
        ["AskErrorEmptyAnswer"] = "{0} deu uma resposta vazia. Tente de novo.",
        ["AskErrorBusy"] = "Ainda respondendo ao pedido anterior.",
        ["AskErrorOther"] = "O pedido falhou. Tente de novo.",
        ["AskErrorDetail"] = "{0}",
        ["AskStatusNotInstalled"] = "Instale o {0} e verifique de novo",
        ["AskStatusInstallationIncomplete"] = "Reinstale o {0} permitindo o script de instalação e verifique de novo",
        ["AskStatusLogInClaude"] = "Execute `claude` no Terminal e faça login",
        ["AskStatusLogInCodex"] = "Execute `codex login` no Terminal",
        ["AskStatusLoggedIn"] = "{0} · conectado",
        ["AskStatusLoginNotConfirmed"] = "{0} · login não confirmado",
        ["AskEffortLow"] = "Baixo",
        ["AskEffortMedium"] = "Médio",
        ["AskEffortHigh"] = "Alto",
        ["AskEffortExtraHigh"] = "Extra alto",
        ["AskEffortMax"] = "Máximo",
        ["AskEffortOther"] = "{0}",
    };

    public static IReadOnlyDictionary<string, string> For(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return culture.TwoLetterISOLanguageName == "pt" ? Portuguese : English;
    }
}
