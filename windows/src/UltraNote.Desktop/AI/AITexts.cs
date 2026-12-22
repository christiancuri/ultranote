using UltraNote.Desktop.Localization;

namespace UltraNote.Desktop.AI;

/// <summary>The AI texts that neither <see cref="StringKey"/> nor <c>AskTexts</c> has: what only the Windows app says.</summary>
public enum AITextKey
{
    ConversationWindow,
    ConversationWindowHelp,
    ConversationNone,
    ConversationMinutes,
    ConversationOneHour,
    ConversationHours,
    ChooseProgram,
    CheckFailed,
}

public static class AITexts
{
    private static readonly Dictionary<AITextKey, (string English, string Portuguese)> Table = new()
    {
        [AITextKey.ConversationWindow] = ("Remember the conversation for", "Lembrar a conversa por"),
        [AITextKey.ConversationWindowHelp] = ("How long after an answer a follow-up still knows what was said before.", "Por quanto tempo após uma resposta um novo pedido ainda sabe o que foi dito antes."),
        [AITextKey.ConversationNone] = ("Don't remember", "Não lembrar"),
        [AITextKey.ConversationMinutes] = ("{0} minutes", "{0} minutos"),
        [AITextKey.ConversationOneHour] = ("1 hour", "1 hora"),
        [AITextKey.ConversationHours] = ("{0} hours", "{0} horas"),
        [AITextKey.ChooseProgram] = ("Choose the {0} program", "Escolha o programa do {0}"),
        [AITextKey.CheckFailed] = ("{0} could not be checked. Try again.", "Não foi possível verificar o {0}. Tente de novo."),
    };

    public static string Get(AITextKey key, Strings strings, params object[] arguments)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return string.Format(strings.Culture, For(key, strings.Language), arguments);
    }

    internal static string For(AITextKey key, UiLanguage language) =>
        language == UiLanguage.PortugueseBrazil ? Table[key].Portuguese : Table[key].English;
}
