using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests;

/// <summary>
/// Typing while the app takes a note out of the editor: every key is saved in the note it was typed in, or refused on screen.
/// </summary>
public sealed class EditHoldTests
{
    private static void TwoNotes(TestApp app)
    {
        app.Write("A.md", "A\n");
        app.Write("B.md", "B\n");
    }

    /// <summary>All the text on disk, the Trash included.</summary>
    private static string OnDisk(TestApp app) => string.Join('\n', app.Files().Where(file => file.EndsWith(".md", StringComparison.Ordinal))
        .Select(file => file.StartsWith(".trash/", StringComparison.Ordinal)
            ? File.ReadAllText(Directory.GetFiles(app.PathOf(".trash"), Path.GetFileName(file), SearchOption.AllDirectories)[0])
            : app.Read(file)));

    /// <summary>A key at every moment the page is asked something, from now on.</summary>
    private static void KeepTyping(TestApp app, string start)
    {
        var count = 0;
        void Key()
        {
            if (count < 20)
            {
                app.Editor.Type($"{start} {++count}");
            }
            app.Editor.AfterNextGet = Key;
        }
        Key();
        app.Editor.AfterNextLoad = () => app.Editor.AfterNextGet = null; // Then another note is on screen.
    }

    [Fact]
    public void Switching_saves_every_key_or_refuses_it() => TestApp.Run(TwoNotes, async app =>
    {
        KeepTyping(app, "A");
        await app.Model.Notes.SelectAsync("B.md");
        await app.AutosaveAsync();
        Assert.NotEmpty(app.Editor.Refused);
        Assert.Contains(app.Editor.Typed[^1], OnDisk(app), StringComparison.Ordinal);
        Assert.Equal("B\n", app.Read("B.md"));
        Assert.Equal("B\n", app.Editor.Text);
        Assert.False(app.Editor.IsHeld);
    });

    [Fact]
    public void A_new_note_refuses_keys_from_the_moment_it_is_asked_for() => TestApp.Run(TwoNotes, async app =>
    {
        var slow = app.Model.Notes.SetTagsAsync("B.md", ["t"]); // Something is running already.
        var creating = app.Model.Notes.NewNoteAsync();
        await UiThread.Until(() => app.Editor.IsHeld);
        app.Editor.Type("Shopping list");
        await Task.WhenAll(slow, creating);
        Assert.Equal(["Shopping list"], app.Editor.Refused);
        Assert.Equal("A\n", app.Read("A.md"));
        Assert.False(app.Editor.IsHeld);

        app.Editor.Type("Shopping list");
        await app.AutosaveAsync();
        Assert.Equal("Shopping list", app.Read("Shopping list.md"));
    });

    [Fact]
    public void The_trash_gets_every_key_that_was_not_refused() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.Type("A one");
        var trashing = app.Model.Notes.TrashNoteAsync("A.md");
        await UiThread.Until(() => app.Editor.IsHeld);
        app.Editor.Type("A one two");
        await trashing;
        Assert.Equal(["A one two"], app.Editor.Refused);
        Assert.Contains("A one", OnDisk(app), StringComparison.Ordinal);
        Assert.Equal("B\n", app.Editor.Text);
    });

    [Fact]
    public void Trashing_another_note_does_not_stop_the_typing() => TestApp.Run(TwoNotes, async app =>
    {
        var trashing = app.Model.Notes.TrashNoteAsync("B.md");
        app.Editor.Type("A more");
        await trashing;
        await app.AutosaveAsync();
        Assert.Empty(app.Editor.Refused);
        Assert.Equal("A more", app.Read("A more.md"));
    });

    [Fact]
    public void Two_commands_in_a_row_never_leave_a_gap() => TestApp.Run(TwoNotes, async app =>
    {
        Task? second = null;
        app.Editor.AfterNextLoad = () =>
        {
            second = app.Model.Notes.NewNoteAsync(); // Ctrl+N while B appears.
            app.Editor.WhenHeld = () => app.Editor.Type("Shopping list"); // B is still on screen.
        };
        await app.Model.Notes.SelectAsync("B.md");
        await second!;
        Assert.Equal(["Shopping list"], app.Editor.Refused);
        Assert.Equal("B\n", app.Read("B.md"));
        Assert.False(app.Editor.IsHeld);
        Assert.Equal("", app.Editor.Text);
    });

    [Fact]
    public void Every_failure_gives_the_note_back() => TestApp.Run(TwoNotes, async app =>
    {
        File.Delete(app.PathOf("B.md"));
        await app.Model.Notes.SelectAsync("B.md"); // Gone.
        Assert.False(app.Editor.IsHeld);

        app.Lock("A.md", true);
        try
        {
            app.Editor.Type("A\n\nunsaved\n");
            await app.Model.Notes.NewNoteAsync();
            Assert.False(app.Editor.IsHeld);
            await app.Model.Notes.TrashNoteAsync("A.md");
            Assert.False(app.Editor.IsHeld);
            Assert.False(await app.Model.Settings.UseFolderAsync(app.OtherFolder));
            Assert.False(app.Editor.IsHeld);
            Assert.False(await app.Model.SaveBeforeClosingAsync(isFinal: true));
            Assert.False(app.Editor.IsHeld);
            app.Editor.Type("A\n\nstill unsaved\n");
            Assert.Empty(app.Editor.Refused);
        }
        finally
        {
            app.Lock("A.md", false);
        }
    });

    [Fact]
    public void A_file_changed_outside_never_swallows_a_key() => TestApp.Run(app => app.Write("A.md", "A\n"), async app =>
    {
        app.Write("A.md", "A\n\ntheirs\n");
        app.Editor.AfterNextGet = () => app.Editor.Type("A\n\nmine\n");
        await app.Model.Notes.RefreshAsync();
        Assert.Equal(["A\n\nmine\n"], app.Editor.Refused);
        Assert.Equal("A\n\ntheirs\n", app.Editor.Text);
        Assert.False(app.Editor.IsHeld);
    });

    [Fact]
    public void After_the_last_save_the_window_takes_no_more_keys_unless_it_stays_open() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.Type("A last words");
        Assert.True(await app.Model.SaveBeforeClosingAsync(isFinal: true));
        Assert.Equal("A last words", app.Read("A last words.md"));
        Assert.True(app.Editor.IsHeld);
        await app.Model.Notes.ReleaseHoldAsync();
        Assert.False(app.Editor.IsHeld);

        Assert.True(await app.Model.SaveBeforeClosingAsync());
        Assert.False(app.Editor.IsHeld);
    });

    // Text the app cannot use

    [Fact]
    public void An_edit_whose_text_cannot_be_used_shows_the_save_bar_until_it_can() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.Type("A\n\nemoji cut in half\n");
        app.Editor.HasUnusableText = true;
        app.Editor.Send(app.Editor.Token, null);
        await app.Model.Notes.WhenIdleAsync();
        Assert.Equal("Your last changes are not saved yet. The editor sent a text that could not be read.", app.Model.Notes.SaveError);
        Assert.Null(app.Model.Notes.Message);
        Assert.False(await app.Model.SaveBeforeClosingAsync());
        await app.Model.Notes.SelectAsync("B.md");
        Assert.Equal("A.md", app.Model.Notes.SelectedId);

        app.Editor.HasUnusableText = false;
        await app.WaitAsync(UltraNote.Desktop.Notes.NotesModel.SaveRetryDelays[0]);
        Assert.Null(app.Model.Notes.SaveError);
        Assert.Equal("A\n\nemoji cut in half\n", app.Read("A.md"));
    });

    [Fact]
    public void An_unusable_message_does_not_matter_when_the_page_answers() => TestApp.Run(TwoNotes, async app =>
    {
        app.Editor.Type("A\n\nfine\n");
        app.Editor.Send(app.Editor.Token, null);
        await app.Model.Notes.WhenIdleAsync();
        Assert.Null(app.Model.Notes.SaveError);
        Assert.Equal("A\n\nfine\n", app.Read("A.md"));

        app.Editor.IsBroken = true;
        app.Editor.Send(app.Editor.Token, null);
        await app.Model.Notes.WhenIdleAsync();
        Assert.NotNull(app.Model.Notes.SaveError);
    });

    // Sign-out

    [Fact]
    public void Signing_out_waits_for_the_disk_but_not_for_a_dead_editor() => TestApp.Run(TwoNotes, async app =>
    {
        var model = app.Model;
        Assert.True(model.MayEndSession(Task.FromResult(true)));
        Assert.False(model.MayEndSession(Task.FromResult(false)));
        Assert.False(model.MayEndSession(Task.FromException<bool>(new IOException())));

        var answer = new TaskCompletionSource();
        app.Editor.Answer = answer.Task;
        var saving = model.SaveBeforeClosingAsync();
        await UiThread.Until(() => model.Notes.IsWaitingForEditor);
        Assert.True(model.MayEndSession(saving)); // The editor does not answer.
        answer.SetResult();
        Assert.True(await saving);

        app.Editor.Type("A\n\nslow disk\n");
        var checkedWhileWriting = false;
        app.Editor.AfterNextGet = () => SynchronizationContext.Current!.Post(
            _ =>
            {
                checkedWhileWriting = !model.Notes.IsIdle && !model.Notes.IsWaitingForEditor;
                Assert.Equal(!checkedWhileWriting, model.MayEndSession(new TaskCompletionSource<bool>().Task));
            },
            null);
        Assert.True(await model.SaveBeforeClosingAsync());
        Assert.True(checkedWhileWriting);
        Assert.Equal("UltraNote is still saving your last changes.", model.SessionEndReason);
    });
}
