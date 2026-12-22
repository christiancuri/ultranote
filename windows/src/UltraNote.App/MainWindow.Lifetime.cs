using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using UltraNote.App.Editing;
using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Updating;
using UltraNote.Updates;

namespace UltraNote.App;

// Closing the window, signing out of Windows, and updates: nothing typed may be lost in any of them.
public sealed partial class MainWindow
{
    /// <summary>Windows calls an app hung after 5 s without an answer.</summary>
    private static readonly TimeSpan SessionEndTimeout = TimeSpan.FromSeconds(4);

    private Native.SubclassProc? _sessionEndHandler;
    private bool _isClosing;
    private bool _mayClose;

    internal void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        Activate();
        _ = Native.SetForegroundWindow(Handle);
    }

    private IUpdateService MakeUpdates()
    {
#if DEBUG
        if (_options.SimulatedUpdate is { } phase)
        {
            return new SelfTest.SimulatedUpdates(phase, () => DispatcherQueue.TryEnqueue(() => _ = CloseAsync()));
        }
#endif
        return _options.SelfTestDirectory is not null
            ? new NoUpdates()
            : new UpdateService(
                () => _model.SaveBeforeClosingAsync(),
                () => DispatcherQueue.TryEnqueue(() => _ = CloseAsync()),
                _options.UpdateFeed ?? UpdateFeed.DefaultUrl);
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs e)
    {
        if (!_mayClose)
        {
            e.Cancel = true;
            _ = CloseAsync();
        }
    }

    /// <summary>The one way out: saves, asks when that fails, hands a ready update over, stops the helpers, then closes.</summary>
    internal async Task CloseAsync()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            SavePlacement();
            if (_editor.State == EditorState.Loading && _editor.LastMarkdown is null)
            {
                _editor.Dispose(); // Nothing was ever shown, so nothing was typed: do not wait for the page.
            }

            var isSaved = await _model.SaveBeforeClosingAsync(isFinal: true);
            if (!isSaved && !await _dialogs.AskNowAsync(_model.AskCloseWithoutSaving(() => { })))
            {
                await StayOpenAsync();
                return;
            }

            // From here on nothing keeps the app open but an update the user asked for and will not get.
            if (isSaved && !_updates.ApplyOnExit() && _updates.IsRestarting)
            {
                await StayOpenAsync(); // Settings says why.
                return;
            }

            AppWindow.Hide(); // The rest is not worth waiting for.
            await _model.StopAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Program.ReportCrash(exception);
        }

        ReleaseAndClose();
    }

    private async Task StayOpenAsync()
    {
        _updates.CancelRestart();
        _isClosing = false;
        await _model.Notes.ReleaseHoldAsync();
    }

    private void ReleaseAndClose()
    {
        _isClosing = _mayClose = true;
        _clock.Stop();
        _updates.Dispose();
        _exporter.Dispose();
        _model.Dispose();
        _editor.Dispose();
        Close();
    }

    // Signing out, restarting and shutting down: the window gets no Closing event for them, only these two messages.

    private void InstallSessionEndHandler()
    {
        _sessionEndHandler = OnWindowMessage; // Kept: Windows holds only the pointer.
        if (!Native.SetWindowSubclass(Handle, _sessionEndHandler, 1, 0))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    private nint OnWindowMessage(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        switch (message)
        {
            case Native.WmQueryEndSession:
                if (SaveForSessionEnd())
                {
                    return 1;
                }

                // Windows then shows this app and the reason, and the user decides.
                Native.ShutdownBlockReasonCreate(window, _model.SessionEndReason);
                return 0;
            case Native.WmEndSession:
                if (wParam == 0)
                {
                    Native.ShutdownBlockReasonDestroy(window); // Cancelled.
                }

                return 0; // The process ends any moment now. No update: its installer would be killed halfway.
            default:
                return Native.DefSubclassProc(window, message, wParam, lParam);
        }
    }

    /// <summary>
    /// Saves before returning: after the answer to the message, Windows may end the process at any time. The save needs this
    /// thread, so its messages are handled meanwhile.
    /// </summary>
    private bool SaveForSessionEnd()
    {
        try
        {
            SavePlacement();
            var saving = _model.SaveBeforeClosingAsync();
            Native.PumpMessages(until: () => saving.IsCompleted, SessionEndTimeout);
            if (_model.MayEndSession(saving))
            {
                return true;
            }

            Guarded.Run(async () =>
            {
                if (await saving)
                {
                    Native.ShutdownBlockReasonDestroy(Handle); // Late, but on disk: nothing holds Windows up any more.
                }
            });
            return false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Program.ReportCrash(exception);
            return true;
        }
    }
}
