namespace UltraNote.Desktop.Localization;

/// <summary>The texts of Ask AI and Settings › AI.</summary>
public sealed partial class Strings
{
    private static readonly Dictionary<StringKey, (string English, string Portuguese)> AITable = new()
    {
        // Settings › AI
        [StringKey.AIEnable] = ("Enable AI features", "Ativar recursos de IA"),
        [StringKey.AIAbout] = ("Ask AI uses the Claude Code or Codex app installed on this PC, with your own subscription. Nothing goes through an UltraNote server.", "O Perguntar à IA usa o Claude Code ou o Codex instalado neste PC, com a sua própria assinatura. Nada passa por um servidor do UltraNote."),
        [StringKey.AIAnsweredBy] = ("Answered by", "Respondido por"),
        [StringKey.AIAnswers] = ("Answers", "Respostas"),
        [StringKey.AIModel] = ("Model", "Modelo"),
        [StringKey.AIModelNotListed] = ("{0} (not listed)", "{0} (não listado)"),
        [StringKey.AILoadingModels] = ("Loading models…", "Carregando modelos…"),
        [StringKey.AIModelListUnreadable] = ("The model list could not be read.", "Não foi possível ler a lista de modelos."),
        [StringKey.AIEffort] = ("Effort", "Esforço"),
        [StringKey.AIEffortDefault] = ("Default", "Padrão"),
        [StringKey.AIEffortLow] = ("Low", "Baixo"),
        [StringKey.AIEffortMedium] = ("Medium", "Médio"),
        [StringKey.AIEffortHigh] = ("High", "Alto"),
        [StringKey.AIEffortExtraHigh] = ("Extra high", "Extra alto"),
        [StringKey.AIEffortMax] = ("Max", "Máximo"),
        [StringKey.AIFastMode] = ("Fast mode", "Modo rápido"),
        [StringKey.AIFastModeHelp] = ("Faster output, uses more of your plan.", "Respostas mais rápidas, usa mais do seu plano."),
        [StringKey.AIIncludeNote] = ("Include the whole note as context", "Incluir a nota inteira como contexto"),
        [StringKey.AIIncludeNoteHelp] = ("The note is sent with your request so answers fit it. Turn off to send only the selection.", "A nota vai junto com o pedido para que as respostas combinem com ela. Desative para enviar só a seleção."),
        [StringKey.AIAdvanced] = ("Advanced", "Avançado"),
        [StringKey.AIClaudePath] = ("Claude Code path", "Caminho do Claude Code"),
        [StringKey.AICodexPath] = ("Codex path", "Caminho do Codex"),
        [StringKey.AIFoundAutomatically] = ("Found automatically", "Encontrado automaticamente"),
        [StringKey.AIPathHelp] = ("Leave empty to find the CLI automatically.", "Deixe vazio para encontrar a CLI automaticamente."),
        [StringKey.AICheckAgain] = ("Check again", "Verificar de novo"),
        [StringKey.AIChecking] = ("Checking {0}…", "Verificando {0}…"),
        [StringKey.AINotCheckedYet] = ("Not checked yet", "Ainda não verificado"),
        [StringKey.AILoggedIn] = ("logged in", "conectado"),
        [StringKey.AILoginNotConfirmed] = ("login not confirmed", "login não confirmado"),
        [StringKey.AIInstall] = ("Install {0}, then check again", "Instale o {0} e verifique de novo"),
        [StringKey.AILogInClaude] = ("Run `claude` in Terminal and log in", "Execute `claude` no Terminal e faça login"),
        [StringKey.AILogInCodex] = ("Run `codex login` in Terminal", "Execute `codex login` no Terminal"),

        // Ask AI errors
        [StringKey.AIErrorDisabled] = ("AI features are turned off in Settings.", "Os recursos de IA estão desativados nas Configurações."),
        [StringKey.AIErrorNotInstalled] = ("{0} is not installed on this PC. Install it, or set its path in Settings.", "{0} não está instalado neste PC. Instale-o ou defina o caminho nas Configurações."),
        [StringKey.AIErrorNotLoggedIn] = ("You are not logged in to {0}. Log in, then try again.", "Você não está conectado ao {0}. Faça login e tente de novo."),
        [StringKey.AIErrorTimeout] = ("{0} did not answer in time. Try again.", "{0} não respondeu a tempo. Tente de novo."),
        [StringKey.AIErrorEmptyAnswer] = ("{0} gave an empty answer. Try again.", "{0} deu uma resposta vazia. Tente de novo."),
        [StringKey.AIErrorStopped] = ("{0} stopped unexpectedly. Try again.", "{0} parou inesperadamente. Tente de novo."),
        [StringKey.AIErrorLimit] = ("{0} usage limit reached.", "Limite de uso do {0} atingido."),
        [StringKey.AIErrorLimitUntil] = ("{0} usage limit reached. It resets at {1}.", "Limite de uso do {0} atingido. Ele volta às {1}."),
        [StringKey.AIErrorBusy] = ("Still answering the previous request.", "Ainda respondendo ao pedido anterior."),
        [StringKey.AIErrorModel] = ("The {0} model chosen in Settings is not available.", "O modelo do {0} escolhido nas Configurações não está disponível."),
        [StringKey.AIErrorUnreadable] = ("The answer could not be read. Try again.", "Não foi possível ler a resposta. Tente de novo."),
        [StringKey.AIErrorFailed] = ("The request failed. Try again.", "O pedido falhou. Tente de novo."),
    };
}
