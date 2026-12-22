using UltraNote.Desktop.Localization;
using UltraNote.Desktop.Notes;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests;

/// <summary>After a failed save, the model saves by itself as soon as the file can be written.</summary>
public sealed class SaveRetryTests
{
    private static readonly TimeSpan First = NotesModel.SaveRetryDelays[0];

    private static void OneNote(TestApp app) => app.Write("A.md", "A\n");

    private static async Task FailToSaveAsync(TestApp app, string text)
    {
        app.Lock("A.md", true);
        app.Editor.Type(text);
        await app.AutosaveAsync();
        Assert.NotNull(app.Model.Notes.SaveError);
    }

    /// <summary>The lock is a folder's permission on the Mac: the test's folder could not be removed with it.</summary>
    private static void Test(Func<TestApp, Task> test) => TestApp.Run(OneNote, async app =>
    {
        try
        {
            await test(app);
        }
        finally
        {
            app.Lock("A.md", false);
        }
    });

    [Fact]
    public void A_failed_save_is_tried_again_with_the_latest_text() => Test(async app =>
    {
        await FailToSaveAsync(app, "A\n\none\n");
        await app.WaitAsync(First);
        Assert.NotNull(app.Model.Notes.SaveError);
        Assert.Equal("A\n", app.Read("A.md"));

        app.Lock("A.md", false);
        app.Editor.Type("A\n\none two\n"); // Its own save comes 300 ms after the last key; the retry is first.
        await app.WaitAsync(TimeSpan.FromMilliseconds(299));
        await app.Model.Notes.RetryFailedSaveAsync();
        Assert.Null(app.Model.Notes.SaveError);
        Assert.Equal("A\n\none two\n", app.Read("A.md"));
        Assert.Equal("A\n\none two\n", app.Editor.Text);
        Assert.Single(app.Editor.Loaded); // The page was never touched.
    });

    [Fact]
    public void The_waits_get_longer_and_the_last_one_repeats() => Test(async app =>
    {
        await FailToSaveAsync(app, "A\n\nheld\n");
        foreach (var delay in NotesModel.SaveRetryDelays.Append(NotesModel.SaveRetryDelays[^1]))
        {
            await app.WaitAsync(delay);
            Assert.NotNull(app.Model.Notes.SaveError);
        }
        app.Lock("A.md", false);
        await app.WaitAsync(NotesModel.SaveRetryDelays[^1] - TimeSpan.FromSeconds(1));
        Assert.NotNull(app.Model.Notes.SaveError);
        await app.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Null(app.Model.Notes.SaveError);
        Assert.Equal("A\n\nheld\n", app.Read("A.md"));

        // Saved: nothing runs any more, and the next failure starts again with the short wait.
        await FailToSaveAsync(app, "A\n\nheld again\n");
        app.Lock("A.md", false);
        await app.WaitAsync(First);
        Assert.Equal("A\n\nheld again\n", app.Read("A.md"));
    });

    [Fact]
    public void Activating_the_window_tries_at_once() => Test(async app =>
    {
        await app.Model.Notes.RetryFailedSaveAsync(); // Nothing failed: nothing to do.
        await FailToSaveAsync(app, "A\n\nmine\n");
        app.Lock("A.md", false);
        await Task.WhenAll(app.Model.Notes.RetryFailedSaveAsync(), app.Model.Notes.RetryFailedSaveAsync());
        Assert.Null(app.Model.Notes.SaveError);
        Assert.Equal("A\n\nmine\n", app.Read("A.md"));
    });

    [Fact]
    public void A_retry_never_overwrites_what_another_program_wrote() => Test(async app =>
    {
        await FailToSaveAsync(app, "A\n\nmine\n");
        app.Lock("A.md", false);
        app.Write("A.md", "A\n\ntheirs\n");
        await app.WaitAsync(First);

        Assert.Equal("A\n\ntheirs\n", app.Read("A.md"));
        Assert.Equal("A\n\nmine\n", app.Read("A (conflict).md"));
        Assert.Equal("“A” changed in another app. Your edits were saved as “A (conflict).md”.", app.Model.Notes.Message);
        Assert.Null(app.Model.Notes.SaveError);
        Assert.Equal("A (conflict).md", app.Model.Notes.SelectedId);
    });

    [Fact]
    public void A_key_pressed_while_the_note_was_opening_is_saved_by_the_retry() => TestApp.Run(
        app =>
        {
            app.Write("B.md", "B\n");
            app.Write("A.md", "A\n");
        },
        async app =>
        {
            app.Editor.AfterNextLoad = () => app.Editor.Type("Ax\n"); // Already in what the page answers after loading.
            await app.Model.Notes.SelectAsync("A.md");
            app.Lock("A.md", true);
            await app.AutosaveAsync();
            Assert.NotNull(app.Model.Notes.SaveError);
            app.Lock("A.md", false);
            await app.WaitAsync(First);
            Assert.Null(app.Model.Notes.SaveError);
            Assert.Equal("Ax\n", app.Read("Ax.md"));
        });

    [Fact]
    public void Text_that_must_not_replace_a_newer_file_still_goes_to_a_copy_after_a_failure() => Test(async app =>
    {
        app.Write("A.md", "A\n\ntheirs\n");
        // While that version loads, the file changes once more and the user types; then nothing can be written.
        app.Editor.AfterNextLoad = () =>
        {
            app.Write("A.md", "A\n\ntheirs, newer\n");
            app.Editor.AfterNextGet = () =>
            {
                app.Editor.Type("A\n\nmine\n");
                app.LockFolder(true);
            };
        };
        await app.Model.Notes.RefreshAsync();
        Assert.NotNull(app.Model.Notes.SaveError);

        app.LockFolder(false);
        await app.WaitAsync(First);
        Assert.Null(app.Model.Notes.SaveError);
        Assert.Equal("A\n\ntheirs, newer\n", app.Read("A.md"));
        Assert.Equal("A\n\nmine\n", app.Read(app.Model.Notes.SelectedId!));
        Assert.NotEqual("A.md", app.Model.Notes.SelectedId);
        Assert.NotNull(app.Model.Notes.Message);
    });

    [Fact]
    public void The_list_says_which_note_is_the_conflict_copy() => TestApp.Run(
        app =>
        {
            app.Write("Plan.md", "Plan\n\ntheirs\n");
            app.Write("Plan (conflict).md", "Plan\n\nmine\n");
            app.Write("Plan (conflict) 2.md", "Plan\n\nmine, later\n");
            app.Write("About (conflict) handling.md", "Plan\n");
        },
        app =>
        {
            Assert.All(app.Model.Sidebar.Rows, row => Assert.Equal("Plan", row.Title));
            Assert.Equal("", app.Row("Plan.md").ConflictText);
            Assert.Equal("", app.Row("About (conflict) handling.md").ConflictText);
            Assert.Equal("Conflict copy", app.Row("Plan (conflict).md").ConflictText);
            Assert.Equal("Conflict copy", app.Row("Plan (conflict) 2.md").ConflictText);
            app.Model.Strings.Apply(LanguageChoice.PortugueseBrazil);
            Assert.Equal("Cópia em conflito", app.Row("Plan (conflict).md").ConflictText);
            Assert.Equal("Plan\n\nmine\n", app.Read("Plan (conflict).md"));
            return Task.CompletedTask;
        });
}
