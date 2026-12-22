using System.Text;
using UltraNote.Desktop.Editing;
using UltraNote.Desktop.Exporting;
using UltraNote.Desktop.Tests.Support;

namespace UltraNote.Desktop.Tests;

public sealed class ExportAndImagesTests
{
    private const string Pixel = "iVBORw0KGgo=";

    private static void OneNote(TestApp app) => app.Write("A.md", "Trip: day 1?\n\ntext\n");

    [Theory]
    [InlineData(ExportKind.PaginatedPdf, ".pdf")]
    [InlineData(ExportKind.Png, ".png")]
    [InlineData(ExportKind.Text, ".txt")]
    public void An_export_writes_what_is_on_screen(ExportKind kind, string extension) => TestApp.Run(OneNote, async app =>
    {
        app.Editor.Type("Trip: day 1?\n\njust typed\n");
        app.Shell.Answer = Path.Combine(app.OtherFolder, "out" + extension);
        Directory.CreateDirectory(app.OtherFolder);
        await File.WriteAllTextAsync(app.Shell.Answer, "old");
        await app.Model.Export.ExportAsync(kind);

        Assert.Equal([$"save Trip- day 1-{extension} {extension}"], app.Shell.Questions);
        Assert.Equal($"{kind}: Trip: day 1?\n\njust typed\n", await File.ReadAllTextAsync(app.Shell.Answer));
        Assert.Equal(kind, app.Model.Export.LastKind);
        Assert.Null(app.Model.Export.Error);
        Assert.Single(Directory.GetFiles(app.OtherFolder));
    });

    [Fact]
    public void Markdown_without_images_is_one_file() => TestApp.Run(OneNote, async app =>
    {
        Directory.CreateDirectory(app.OtherFolder);
        app.Shell.Answer = Path.Combine(app.OtherFolder, "mine.md");
        await app.Model.Export.ExportAsync(ExportKind.Markdown);
        Assert.Equal("Trip: day 1?\n\ntext\n", await File.ReadAllTextAsync(app.Shell.Answer));
    });

    [Fact]
    public void Markdown_with_images_goes_to_a_new_folder() => TestApp.Run(
        app =>
        {
            app.Write("A.md", "Trip\n\n![](attachments/photo.png)\n");
            app.Write("attachments/photo.png", "png");
        },
        async app =>
        {
            Directory.CreateDirectory(Path.Combine(app.OtherFolder, "Trip")); // Taken: never replaced.
            app.Shell.Answer = app.OtherFolder;
            await app.Model.Export.ExportAsync(ExportKind.Markdown);
            Assert.Equal(["folder Export here"], app.Shell.Questions);
            Assert.True(File.Exists(Path.Combine(app.OtherFolder, "Trip 2", "Trip.md")));
            Assert.True(File.Exists(Path.Combine(app.OtherFolder, "Trip 2", "attachments", "photo.png")));
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(app.OtherFolder, "Trip")));
        });

    [Fact]
    public void Progress_shows_after_half_a_second_and_a_second_export_waits() => TestApp.Run(OneNote, async app =>
    {
        var export = app.Model.Export;
        var work = new TaskCompletionSource();
        app.Exporter.Work = () => work.Task;
        Directory.CreateDirectory(app.OtherFolder);
        app.Shell.Answer = Path.Combine(app.OtherFolder, "out.pdf");
        var exporting = export.ExportAsync(ExportKind.PaginatedPdf);
        await UiThread.Until(() => export.ProgressText.Length > 0);
        await UiThread.Until(() => !app.Model.Commands[Commands.AppCommand.Print].CanRun);
        Assert.False(export.ShowsProgress);
        await export.ExportAsync(ExportKind.Png);
        Assert.Single(app.Shell.Questions);

        app.Time.Advance(TimeSpan.FromMilliseconds(500));
        await UiThread.Until(() => export.ShowsProgress);
        Assert.Equal("Exporting “Trip: day 1?”…", export.ProgressText);
        work.SetResult();
        await exporting;
        Assert.False(export.ShowsProgress);
        Assert.True(export.CanExport);
    });

    [Fact]
    public void A_failure_says_why_and_a_cancel_says_nothing() => TestApp.Run(OneNote, async app =>
    {
        await app.Model.Export.ExportAsync(ExportKind.Png);
        Assert.Null(app.Model.Export.Error);

        app.Shell.Answer = Path.Combine(app.OtherFolder, "out.png");
        app.Exporter.Work = () => throw new ExportFailedException(ExportFailure.ImageTooTall, "for the log");
        await app.Model.Export.ExportAsync(ExportKind.Png);
        Assert.Equal(
            "The note could not be exported. This note is too long to export as one image. Export it as PDF instead.", app.Model.Export.Error);
        Assert.False(app.Model.Export.IsBusy);
    });

    [Fact]
    public void Print_and_copy_take_the_whole_note() => TestApp.Run(OneNote, async app =>
    {
        await app.Model.Commands[Commands.AppCommand.Print].RunAsync();
        Assert.Equal("Trip: day 1?\n\ntext\n", app.Exporter.Printed);
        await app.Model.Commands[Commands.AppCommand.CopyMarkdown].RunAsync();
        Assert.Equal("Trip: day 1?\n\ntext\n", app.Shell.Copied);
    });

    [Fact]
    public void A_pasted_image_is_stored_and_a_bad_one_explained() => TestApp.Run(OneNote, async app =>
    {
        Assert.Equal("attachments/shot.png", await app.Model.Images.SaveAsync("shot.png", "image/png", Pixel));
        Assert.True(app.Exists("attachments/shot.png"));
        await Assert.ThrowsAsync<Core.AttachmentException>(() => app.Model.Images.SaveAsync("notes.txt", "text/plain", Pixel));
        Assert.StartsWith("“notes.txt” is not a supported image", app.Model.Notes.Message, StringComparison.Ordinal);
    });

    [Fact]
    public void Dropped_images_go_in_one_after_the_other() => TestApp.Run(OneNote, async app =>
    {
        Directory.CreateDirectory(app.OtherFolder);
        string[] files = [.. new[] { "one.png", "bad.txt", "two.jpg" }.Select(name => Path.Combine(app.OtherFolder, name))];
        foreach (var file in files)
        {
            await File.WriteAllBytesAsync(file, Encoding.UTF8.GetBytes("data"));
        }
        await app.Model.Images.InsertAsync(files, new EditorPosition(3, 4));
        Assert.Equal([("attachments/one.png", new EditorPosition(3, 4)), ("attachments/two.jpg", null)], app.Editor.Images);
        Assert.NotNull(app.Model.Notes.Message);
    });

    [Fact]
    public void Picking_an_image_can_be_cancelled() => TestApp.Run(OneNote, async app =>
    {
        Assert.Null(await app.Model.Images.PickAsync());
        app.Shell.Answer = Path.Combine(app.OtherFolder, "a.png");
        Directory.CreateDirectory(app.OtherFolder);
        await File.WriteAllTextAsync(app.Shell.Answer, "png");
        Assert.Equal("attachments/a.png", await app.Model.Images.PickAsync());
        Assert.Contains(".heic", app.Shell.Questions[0], StringComparison.Ordinal);
    });

    [Fact]
    public void Find_searches_while_typing() => TestApp.Run(OneNote, async app =>
    {
        var find = app.Model.Find;
        await find.NextCommand.RunAsync();
        Assert.True(find.IsVisible);
        app.Editor.FindableText = "text";
        find.Query = "TEX";
        Assert.True(find.IsFound);
        find.Query = "nope";
        Assert.True(find.ShowsNotFound);
        await find.PreviousCommand.RunAsync();
        Assert.Equal(("nope", true), app.Editor.Searches[^1]);
        await find.CloseCommand.RunAsync();
        Assert.False(find.IsVisible);
        Assert.False(find.ShowsNotFound);
        Assert.Equal(1, app.Editor.FocusCount);
    });
}
