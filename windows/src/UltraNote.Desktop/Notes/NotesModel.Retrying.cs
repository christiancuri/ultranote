namespace UltraNote.Desktop.Notes;

/// <summary>
/// A failed save is tried again without the user: what held the file (an antivirus, a sync tool, another editor) is usually
/// gone soon. Each attempt is a normal save of the text then on screen, with the same check for changes made elsewhere: those
/// give a conflict copy and its message, never an overwrite.
/// </summary>
public sealed partial class NotesModel
{
    /// <summary>The waits between attempts; the last one repeats.</summary>
    internal static readonly TimeSpan[] SaveRetryDelays =
    [
        TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1),
    ];

    private CancellationTokenSource? _retrying;
    private bool _isRetryingNow;

    /// <summary>The window was activated: the user may have just closed the program that held the file.</summary>
    public async Task RetryFailedSaveAsync()
    {
        if (SaveError is null || _isRetryingNow)
        {
            return;
        }
        _isRetryingNow = true; // A file still held costs an attempt more than a second: they must not pile up.
        try
        {
            await Run(async _ =>
            {
                if (SaveError is not null) // Typing may have saved it meanwhile.
                {
                    await SaveOpenNoteAsync();
                }
            });
        }
        finally
        {
            _isRetryingNow = false;
        }
    }

    /// <summary>Follows <see cref="SaveError"/>.</summary>
    private void StartOrStopRetrying()
    {
        if (SaveError is null)
        {
            StopRetrying();
        }
        else if (_retrying is null)
        {
            _retrying = new CancellationTokenSource();
            _ = RetryRegularlyAsync(_retrying.Token);
        }
    }

    private void StopRetrying()
    {
        _retrying?.Cancel();
        _retrying?.Dispose();
        _retrying = null;
    }

    private async Task RetryRegularlyAsync(CancellationToken cancellationToken)
    {
        try
        {
            for (var attempt = 0; !cancellationToken.IsCancellationRequested; attempt++)
            {
                await Task.Delay(SaveRetryDelays[Math.Min(attempt, SaveRetryDelays.Length - 1)], _time, cancellationToken);
                await RetryFailedSaveAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // Saved, or the app is closing.
        }
    }
}
