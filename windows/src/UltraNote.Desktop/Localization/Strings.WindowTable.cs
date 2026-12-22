namespace UltraNote.Desktop.Localization;

/// <summary>The texts of the window, its editor host and the updates.</summary>
public sealed partial class Strings
{
    private static readonly Dictionary<StringKey, (string English, string Portuguese)> WindowTable = new()
    {
        // Updates
        [StringKey.VersionValue] = ("Version {0}", "Versão {0}"),
        [StringKey.Updates] = ("Updates", "Atualizações"),
        [StringKey.UpdatesNotAvailable] = ("This copy was not installed by the UltraNote setup, so it does not update itself.", "Esta cópia não foi instalada pelo instalador do UltraNote e por isso não se atualiza sozinha."),
        [StringKey.UpdateChecking] = ("Checking for updates…", "Procurando atualizações…"),
        [StringKey.UpdateUpToDate] = ("UltraNote is up to date. Last checked: {0}.", "O UltraNote está atualizado. Última verificação: {0}."),
        [StringKey.UpdateDownloading] = ("Downloading version {0}: {1}%", "Baixando a versão {0}: {1}%"),
        [StringKey.UpdateReady] = ("Version {0} is ready. It is installed when you restart or close UltraNote.", "A versão {0} está pronta. Ela é instalada quando você reinicia ou fecha o UltraNote."),
        [StringKey.UpdateCheckFailed] = ("Could not check for updates. Check your internet connection and try again.", "Não foi possível procurar atualizações. Verifique sua conexão com a internet e tente de novo."),
        [StringKey.UpdateDownloadFailed] = ("The update could not be downloaded. Try again later.", "Não foi possível baixar a atualização. Tente de novo mais tarde."),
        [StringKey.UpdatePackageDamaged] = ("The download was damaged and was discarded. Try again.", "O download chegou danificado e foi descartado. Tente de novo."),
        [StringKey.UpdateNotesNotSaved] = ("The update was not installed because your last changes could not be saved.", "A atualização não foi instalada porque suas últimas alterações não puderam ser salvas."),
        [StringKey.UpdateInstallFailed] = ("The updater could not start. The update is still ready; try again.", "Não foi possível iniciar o atualizador. A atualização continua pronta; tente de novo."),
        [StringKey.RestartToUpdate] = ("Restart to update", "Reiniciar para atualizar"),

        // The window
        [StringKey.About] = ("About", "Sobre"),
        [StringKey.Appearance] = ("Appearance", "Aparência"),
        [StringKey.NotesFolderSection] = ("Notes", "Notas"),
        [StringKey.Back] = ("Back", "Voltar"),
        [StringKey.More] = ("More", "Mais"),
        [StringKey.ShowSidebar] = ("Show or hide the sidebar", "Mostrar ou ocultar a barra lateral"),
        [StringKey.ResizeSidebar] = ("Resize the sidebar", "Redimensionar a barra lateral"),
        [StringKey.NotesList] = ("Notes", "Notas"),
        [StringKey.ClearFilter] = ("Clear filter", "Limpar filtro"),
        [StringKey.FilterByTag] = ("Filter by tag", "Filtrar por tag"),
        [StringKey.FolderNamed] = ("Folder {0}", "Pasta {0}"),
        [StringKey.Expand] = ("Expand", "Expandir"),
        [StringKey.Collapse] = ("Collapse", "Recolher"),
        [StringKey.DropInFolder] = ("Move into “{0}”", "Mover para “{0}”"),
        [StringKey.DropUnderNote] = ("Move under “{0}”", "Mover para dentro de “{0}”"),
        [StringKey.DropTopLevel] = ("Move to the top level", "Mover para o nível superior"),
        [StringKey.SuggestedTags] = ("Tags in use", "Tags em uso"),
        [StringKey.Dismiss] = ("Dismiss", "Dispensar"),
        [StringKey.EditorNotResponding] = ("The editor is not responding.", "O editor não está respondendo."),
        [StringKey.NoteText] = ("Note text", "Texto da nota"),
        [StringKey.Cut] = ("Cut", "Recortar"),
        [StringKey.Copy] = ("Copy", "Copiar"),
        [StringKey.CopyLink] = ("Copy link", "Copiar link"),
        [StringKey.Paste] = ("Paste", "Colar"),
        [StringKey.PastePlain] = ("Paste as plain text", "Colar como texto sem formatação"),
        [StringKey.SelectAll] = ("Select all", "Selecionar tudo"),
        [StringKey.AddToDictionary] = ("Add to dictionary", "Adicionar ao dicionário"),
        [StringKey.RuntimeTitle] = ("The editor needs Microsoft Edge WebView2", "O editor precisa do Microsoft Edge WebView2"),
        [StringKey.RuntimeText] = ("This component of Windows is missing. Install it, then try again. Your notes are safe on disk.", "Este componente do Windows não está instalado. Instale-o e tente de novo. Suas notas estão seguras no disco."),
        [StringKey.RuntimeDownload] = ("Download WebView2", "Baixar o WebView2"),
        [StringKey.EditorStoppedTitle] = ("The editor stopped working", "O editor parou de funcionar"),
        [StringKey.EditorStoppedText] = ("Your text up to the last moment is kept and comes back with the editor.", "O texto digitado até o último momento foi guardado e volta com o editor."),
    };
}
