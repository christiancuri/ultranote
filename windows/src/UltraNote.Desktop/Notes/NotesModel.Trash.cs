using UltraNote.Core;

namespace UltraNote.Desktop.Notes;

/// <summary>The Trash: deleted items wait in the notes folder's <c>.trash</c> for the days chosen in Settings.</summary>
public sealed partial class NotesModel
{
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(1);

    private CancellationTokenSource? _purging;
    private int? _trashRetentionDays = Settings.SettingsModel.DefaultTrashRetentionDays;
    private IReadOnlyList<TrashedNote> _trashedNotes = [];

    /// <summary>What is in the Trash, most recently deleted first.</summary>
    public IReadOnlyList<TrashedNote> TrashedNotes
    {
        get => _trashedNotes;
        private set
        {
            if (!_trashedNotes.SequenceEqual(value))
            {
                Set(ref _trashedNotes, value);
            }
        }
    }

    /// <summary>Days an item stays in the Trash; <c>null</c>: until it is emptied. A change applies at once.</summary>
    public int? TrashRetentionDays
    {
        get => _trashRetentionDays;
        set
        {
            if (Set(ref _trashRetentionDays, value))
            {
                _ = PurgeTrashAsync();
            }
        }
    }

    /// <summary>Reads the Trash again.</summary>
    public Task RefreshTrashAsync() => Run(_ => ReloadTrashAsync());

    /// <summary>
    /// Puts an item back. A note opens; for a folder, returns its path so the sidebar can show it.
    /// </summary>
    public async Task<string?> RestoreAsync(string trashedId)
    {
        _selection++;
        string? folder = null;
        await Run(async store =>
        {
            var before = _folders.ToHashSet(NotePath.Comparer);
            Note? note;
            try
            {
                note = await store.RestoreAsync(trashedId);
                await ReloadListAsync(store);
            }
            finally
            {
                await ReloadTrashAsync();
            }
            if (note is not null)
            {
                await OpenAsync(note.Id);
                return;
            }
            // The outermost folder that was not there before.
            folder = _folders.Where(path => !before.Contains(path)).MinBy(path => path.Length);
        });
        return folder;
    }

    public Task DeletePermanentlyAsync(string trashedId) => ChangeTrashAsync(store => store.DeletePermanentlyAsync(trashedId));

    public Task EmptyTrashAsync() => ChangeTrashAsync(store => store.EmptyTrashAsync());

    /// <summary>Deletes what is older than the retention. Runs when a folder opens and every hour.</summary>
    public Task PurgeTrashAsync() => Run(async store =>
    {
        if (_trashRetentionDays is { } days && await store.PurgeTrashAsync(days, _time.GetUtcNow()) > 0)
        {
            await ReloadTrashAsync();
        }
    });

    private Task ChangeTrashAsync(Func<NoteStore, Task> change) => Run(async store =>
    {
        try
        {
            await change(store);
        }
        finally
        {
            await ReloadTrashAsync(); // Part of it may be gone even after an error.
        }
    });

    private async Task ReloadTrashAsync()
    {
        if (_store is { } store)
        {
            TrashedNotes = await store.TrashedNotesAsync();
        }
    }

    /// <summary>For an app that stays open for days.</summary>
    private void StartTrashPurging()
    {
        _purging?.Cancel();
        _purging?.Dispose();
        _purging = new CancellationTokenSource();
        _ = PurgeRegularlyAsync(_purging.Token);
    }

    private async Task PurgeRegularlyAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                _ = PurgeTrashAsync(); // Not awaited: this starts inside an operation of the same queue.
                await Task.Delay(PurgeInterval, _time, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Another folder, or the app is closing.
        }
    }
}
