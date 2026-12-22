using System.Text;
using System.Text.Json.Nodes;
using UltraNote.App.Exporting;
using UltraNote.Bridge;
using UltraNote.Bridge.Export;
using UltraNote.Core;

namespace UltraNote.App.SelfTest;

// Every export format, images in the exports, and the size of short notes.
internal sealed partial class SelfTestRunner
{
    private ExportRenderer Renderer(EditorResourceResolver resources)
    {
        var renderer = new ExportRenderer(new ExportRenderer.Configuration { Environment = app.WebViews, Resources = resources });
        renderer.PageLog += line => _pageLogs.Add(new JsonObject { ["view"] = "export", ["level"] = line.Level.ToWire(), ["message"] = line.Message });
        renderer.Diagnostic += message => _diagnostics.Add(new JsonObject { ["view"] = "export", ["message"] = message });
        return renderer;
    }

    private async Task RenderAsync(ExportRenderer renderer)
    {
        var start = _clock.Elapsed;
        await renderer.RenderAsync(SelfTestFixture.Markdown);
        _report["exportRenderSeconds"] = Seconds(_clock.Elapsed - start);
        var info = await renderer.DebugInfoAsync();
        _report["exportDebugInfo"] = info?.DeepClone();
        Check((int?)info?["mermaidRendered"] == 1 && (int?)info["mermaidFailed"] == 0, "the diagram was not rendered");
    }

    private async Task PaginatedPdfAsync(ExportRenderer renderer)
    {
        var data = await renderer.DataAsync(ExportFormat.PaginatedPdf);
        Write("export-paginated.pdf", data);
        var pdf = await SelfTestDocuments.ReadPdfAsync(data);
        var paper = PaperSize.ForRegion(System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName);
        _report["paginatedPDF"] = new JsonObject
        {
            ["pageCount"] = pdf.Pages.Count,
            ["paper"] = paper.Name,
            ["pageWidthPoints"] = pdf.WidthPoints,
            ["pageHeightPoints"] = pdf.HeightPoints,
            ["inkPerPage"] = new JsonArray([.. pdf.Pages.Select(page => (JsonNode)page.NotWhite)]),
            ["bytes"] = data.Length,
        };
        Check(Math.Abs(pdf.WidthPoints - paper.Width) < 1.5 && Math.Abs(pdf.HeightPoints - paper.Height) < 1.5, "the PDF pages are not of the region's paper");
        Check(pdf.Pages.Count > 1 && pdf.Pages.All(page => page.NotWhite > 100), "the paginated PDF has an empty page or only one");
    }

    private async Task ContinuousPdfAsync(ExportRenderer renderer)
    {
        var data = await renderer.DataAsync(ExportFormat.ContinuousPdf);
        Write("export-continuous.pdf", data);
        var pdf = await SelfTestDocuments.ReadPdfAsync(data);
        _report["continuousPDF"] = new JsonObject
        {
            ["pageCount"] = pdf.Pages.Count,
            ["widthPoints"] = pdf.WidthPoints,
            ["heightPoints"] = pdf.HeightPoints,
            ["bytes"] = data.Length,
        };
        Check(pdf.Pages.Count == 1, $"the continuous PDF has {pdf.Pages.Count} pages instead of 1");
        Check(Math.Abs(pdf.WidthPoints - 800) < 1.5, "the continuous PDF is not 800 points wide");
    }

    private async Task PngAsync(ExportRenderer renderer)
    {
        var data = await renderer.DataAsync(ExportFormat.Png);
        Write("export.png", data);
        var image = await SelfTestDocuments.ReadPngAsync(data);
        _report["png"] = new JsonObject { ["pixelWidth"] = image.Width, ["pixelHeight"] = image.Height, ["bytes"] = data.Length };
        Check(image.Width == 1600 && image.NotWhite > 1000, "the PNG is empty or not 1600 pixels wide");
    }

    private async Task TextAsync(ExportRenderer renderer)
    {
        var text = await renderer.TextAsync();
        Write("export.txt", Encoding.UTF8.GetBytes(text));
        var markdown = await renderer.DataAsync(ExportFormat.Markdown);
        Write("export.md", markdown);
        _report["text"] = new JsonObject { ["bytes"] = Encoding.UTF8.GetByteCount(text) };
        Check(text.Contains(SelfTestFixture.Sentinel, StringComparison.Ordinal), "the TXT export does not contain the sentinel");
        Check(markdown.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(SelfTestFixture.Markdown)), "the Markdown export differs from its source");
    }

    /// <summary>A note near the height cap is one image without gaps; one above it is refused with the reason.</summary>
    private async Task PngLimitsAsync(ExportRenderer renderer)
    {
        static string Paragraphs(int count) => string.Concat(Enumerable.Range(1, count).Select(line => $"Line {line}\n\n"));
        await renderer.RenderAsync(Paragraphs(420));
        var data = await renderer.PngAsync();
        Write("tall.png", data);
        var image = await SelfTestDocuments.ReadPngAsync(data);
        var error = ExportError.Busy;
        await renderer.RenderAsync(Paragraphs(700));
        try
        {
            await renderer.PngAsync();
        }
        catch (ExportException exception)
        {
            error = exception.Error;
        }

        _report["pngLimits"] = new JsonObject { ["tallPixelHeight"] = image.Height, ["tooTall"] = error.ToString() };
        Check(image.Height > 25_000, "the tall PNG is not tall");
        Check(error == ExportError.ImageTooTall, "a note above the height cap was not refused");
    }

    private async Task AttachmentsAsync()
    {
        var notes = Path.Combine(directory, "attachment-notes-" + Guid.NewGuid());
        var store = new AttachmentStore(notes);
        var path = store.Save(await SelfTestDocuments.RedPngAsync(240, 160), "red square.png", "image/png");
        var markdown = $"# Image note\n\nBefore the image.\n\n![]({path})\n\nAfter the image.\n";
        Write("attachment-note.md", Encoding.UTF8.GetBytes(markdown));
        using var renderer = Renderer(new EditorResourceResolver(App.EditorBundle, store.Directory));
        await renderer.RenderAsync(markdown);
        var png = await renderer.PngAsync();
        Write("attachment.png", png);
        var paginated = await renderer.PaginatedPdfAsync();
        Write("attachment-paginated.pdf", paginated);
        var continuous = await renderer.ContinuousPdfAsync();
        Write("attachment-continuous.pdf", continuous);
        var copied = MarkdownExport.Write(markdown, "Image note", store.Directory, Path.Combine(directory, "markdown-export-" + Guid.NewGuid())).Copied;

        await renderer.RenderAsync("# Short\n\nOne line.\n");
        var shortPng = await renderer.PngAsync();
        Write("short.png", shortPng);
        var shortImage = await SelfTestDocuments.ReadPngAsync(shortPng);
        var shortPdfData = await renderer.ContinuousPdfAsync();
        Write("short.pdf", shortPdfData);
        var shortPdf = await SelfTestDocuments.ReadPdfAsync(shortPdfData);

        var redInPng = (await SelfTestDocuments.ReadPngAsync(png)).Red;
        var redInPaginated = (await SelfTestDocuments.ReadPdfAsync(paginated)).Pages.Sum(page => page.Red);
        var continuousPages = (await SelfTestDocuments.ReadPdfAsync(continuous)).Pages;
        var redInContinuous = continuousPages.Sum(page => page.Red);
        _report["attachments"] = new JsonObject
        {
            ["attachmentPath"] = path,
            ["redPixelsInPNG"] = redInPng,
            ["redPixelsInPaginatedPDF"] = redInPaginated,
            ["redPixelsInContinuousPDF"] = redInContinuous,
            ["markdownFolderCopied"] = new JsonArray([.. copied.Select(item => (JsonNode)item)]),
            ["shortPNGPixelHeight"] = shortImage.Height,
            ["shortContinuousPDFPages"] = shortPdf.Pages.Count,
            ["shortContinuousPDFHeightPoints"] = shortPdf.HeightPoints,
        };
        Check(redInPng >= 20_000, "the image is not visible in the PNG");
        Check(redInPaginated >= 5000, "the image is not visible in the paginated PDF");
        Check(continuousPages.Count == 1, $"the continuous PDF with an image has {continuousPages.Count} pages instead of 1");
        Check(redInContinuous >= 5000, "the image is not visible in the continuous PDF");
        Check(copied.Count == 1 && copied[0] == path, "the Markdown folder export did not copy the attachment");
        Check(shortImage.Height < 600 && shortPdf.HeightPoints < 300 && shortPdf.Pages.Count == 1, "a short note exports taller than its content");
    }
}
