using System.Reflection;
using Microsoft.UI.Xaml;
using UltraNote.App.Editing;
using UltraNote.Desktop.Diagnostics;
using UltraNote.Desktop.Launch;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Settings;
using UltraNote.Desktop.Storage;
using Windows.System.UserProfile;

namespace UltraNote.App;

/// <summary>The application: reads the settings, makes what every window shares and opens the main window.</summary>
public partial class App : Application
{
    private readonly LaunchOptions _options;
    private MainWindow? _window;

    internal App(LaunchOptions options, AppPaths paths)
    {
        _options = options;
        Settings = new SettingsStore(Path.Combine(paths.DataRoot, SettingsStore.FileName));
        Strings = new Strings(
            options.Language ?? LanguageNames.Parse(Settings.GetString(SettingKeys.Language)) ?? LanguageChoice.System,
            [.. GlobalizationPreferences.Languages]);
        WebViews = new WebViewEnvironment(Path.Combine(paths.DataRoot, WebViewEnvironment.FolderName), Strings.LanguageTag);
        Current = this;
        UnhandledException += (_, e) =>
        {
            Program.ReportCrash(e.Exception);
            e.Handled = false;
        };
        try
        {
            InitializeComponent();
        }
        catch (Exception exception)
        {
            Program.ReportCrash(exception);
            throw;
        }
    }

    public static new App? Current { get; private set; }

    /// <summary>The editor bundle, copied next to the program by the build.</summary>
    public static string EditorBundle => Path.Combine(AppContext.BaseDirectory, "editor");

    /// <summary>Without the commit that the build appends.</summary>
    public static string Version { get; } =
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public SettingsStore Settings { get; }

    /// <summary>The texts, shared by the models, the views and the editor's host.</summary>
    public Strings Strings { get; }

    /// <summary>The one WebView2 environment: the editor and the exports share its browser process.</summary>
    public WebViewEnvironment WebViews { get; }

    internal void BringToFront() => _window?.DispatcherQueue.TryEnqueue(() => _window.BringToFront());

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow(this, _options);
            _window.Activate();
            _ = _window.StartAsync();
        }
        catch (Exception exception)
        {
            Program.ReportCrash(exception);
            throw;
        }
    }
}
