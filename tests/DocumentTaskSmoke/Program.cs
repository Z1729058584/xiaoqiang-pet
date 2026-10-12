using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using XiaoQiangPet;
using XiaoQiangPet.Models;
using XiaoQiangPet.Services;
using ClosedXML.Excel;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;

internal static class Program
{
    private static int _count;
    static void Check(bool value, string label)
    {
        if (!value) throw new Exception(label);
        Console.WriteLine("PASS " + label); _count++;
    }
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--inspect")
        {
            var inspected = DocumentTaskService.ScanAsync(args[1], true, null, CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine(JsonSerializer.Serialize(new { sources = inspected.Sources.Select(s => new { s.Path, characters = s.Text.Length, segments = s.Segments?.Count }), inspected.Notices }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            using var resources = new ChatResourceService();
            foreach (var source in inspected.Sources)
            {
                var read = resources.ReadResourcesAsync($"读取\"{source.Path}\"", null, CancellationToken.None).GetAwaiter().GetResult();
                Check(read.SucceededCount == 1 && read.FailedCount == 0, "chat entry reads " + Path.GetFileName(source.Path));
            }
            return;
        }
        var root = Path.Combine(Path.GetTempPath(), "XiaoQiangTaskTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            RunAsync(root).GetAwaiter().GetResult();
            StructuredFormats(root).GetAwaiter().GetResult();
            Environment.SetEnvironmentVariable("XIAOQIANG_DATA_DIR", Path.Combine(root, "ui-data"));
            var app = new Application();
            var window = new DocumentTaskWindow(new CredentialService());
            var content = (FrameworkElement)window.Content;
            foreach (var (width, height) in new[] { (820, 640), (640, 520) })
            {
                content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                var capture = Path.Combine(Environment.CurrentDirectory, $"task-panel-{width}.png");
                using var output = File.Create(capture); encoder.Save(output);
                Check(content.ActualWidth > width - 60 && content.ActualWidth <= width, "task panel renders " + width);
                var cancel = (FrameworkElement)window.FindName("CancelButton");
                var position = cancel.TranslatePoint(new Point(0, 0), content);
                Check(position.Y >= 0 && position.Y + cancel.ActualHeight <= content.ActualHeight, "stop control always visible " + width);
            }
            window.CloseForExit(); app.Shutdown();
            Console.WriteLine($"DOCUMENT_TASK_SMOKE_OK {_count}; no API calls or foreground windows.");
        }
        finally { Directory.Delete(root, true); }
    }
    static async Task RunAsync(string root)
    {
        var input = Directory.CreateDirectory(Path.Combine(root, "input")).FullName;
        var output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        var store = Path.Combine(root, "records");
        var textPath = Path.Combine(input, "中文资料.txt");
        await File.WriteAllTextAsync(textPath, "合同到期日是2027年1月1日。\n负责人是小强。", Encoding.UTF8);
        await File.WriteAllTextAsync(Path.Combine(input, "notes.md"), "预算是100元。");
        await File.WriteAllTextAsync(Path.Combine(input, "unsupported.pdf"), "binary");
        await File.WriteAllTextAsync(Path.Combine(input, "broken.docx"), "not a zip");
        var nested = Directory.CreateDirectory(Path.Combine(input, "nested")).FullName;
        await File.WriteAllTextAsync(Path.Combine(nested, "child.txt"), "子目录资料");
        using (var archive = ZipFile.Open(Path.Combine(input, "sample.docx"), ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(archive.CreateEntry("word/document.xml").Open());
            writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>交付日期是周五。</w:t></w:r></w:p></w:body></w:document>");
        }
        var batch = await DocumentTaskService.ScanAsync(input, false, null, CancellationToken.None);
        Check(batch.Sources.Count == 3, "txt md docx supported without recursive scan");
        Check(batch.Notices.Any(n => n.Contains("broken.docx")), "broken docx skipped with reason");
        Check(batch.Notices.Any(n => n.Contains("unsupported.pdf")), "unsupported files disclosed");
        Check(batch.Sources.All(s => s.Sha256.Length == 64), "sources carry snapshot hashes");
        Check(batch.Sources.Any(s => s.Text.Contains("交付日期是周五")), "docx paragraphs extracted");
        var recursive = await DocumentTaskService.ScanAsync(input, true, null, CancellationToken.None);
        Check(recursive.Sources.Count == 4, "explicit recursive scope");
        try { await DocumentTaskService.ScanAsync(input, false, null, new CancellationToken(true)); throw new Exception("not cancelled"); }
        catch (OperationCanceledException) { Check(true, "scan cancellation"); }
        var service = new DocumentTaskService(store);
        var calls = 0;
        Task<DocumentAnswer> Analyze(DocumentBatch b, string goal, CancellationToken token)
        {
            calls++;
            return Task.FromResult(new DocumentAnswer([new DocumentClaim("负责人为小强。", b.Sources.Single(s => s.Path == textPath).Id, "负责人是小强")], "没有其他时间信息。"));
        }
        try { await service.RunAsync(batch, "负责人是谁", output, false, Analyze, null, CancellationToken.None); throw new Exception("missing consent accepted"); }
        catch (InvalidOperationException) { Check(calls == 0, "cloud consent required before model invocation"); }
        var record = await service.RunAsync(batch, "负责人是谁", output, true, Analyze, null, CancellationToken.None);
        Check(record.State == "已完成" && File.Exists(record.ReportPath), "complete task produces report");
        Check((await File.ReadAllTextAsync(record.ReportPath)).Contains(textPath), "report includes real source path");
        Check(service.LoadRecent().Any(r => r.Id == record.Id && r.State == "已完成"), "task state persisted");
        var previous = await File.ReadAllTextAsync(record.ReportPath);
        try { await service.RetrySaveAsync(record, output, CancellationToken.None); throw new Exception("duplicate save accepted"); }
        catch (InvalidOperationException) { Check(await File.ReadAllTextAsync(record.ReportPath) == previous, "completed report not overwritten"); }
        var fabricated = await service.RunAsync(batch, "test", output, true,
            (_, _, _) => Task.FromResult(new DocumentAnswer([new DocumentClaim("伪造", "S999", "不存在")], "")), null, CancellationToken.None);
        Check(fabricated.State == "失败" && fabricated.ReportPath.Length == 0, "fabricated source blocked");
        var quote = await service.RunAsync(batch, "test", output, true,
            (b, _, _) => Task.FromResult(new DocumentAnswer([new DocumentClaim("伪造", b.Sources[0].Id, "不存在的引文")], "")), null, CancellationToken.None);
        Check(quote.State == "失败", "fabricated quote blocked");
        var cancelled = await service.RunAsync(batch, "test", output, true, Analyze, null, new CancellationToken(true));
        Check(cancelled.State == "已取消", "task cancellation persisted");
        var failed = await service.RunAsync(batch, "test", output, true,
            (_, _, _) => throw new IOException("simulated model outage"), null, CancellationToken.None);
        Check(failed.State == "失败" && failed.Error.Contains("outage"), "model failure surfaced");
        var saveFailure = await service.RunAsync(batch, "负责人是谁", output, true,
            (b, g, t) => { Directory.Delete(output, true); return Analyze(b, g, t); }, null, CancellationToken.None);
        Check(saveFailure.State == "保存失败" && saveFailure.Draft.Length > 0, "save failure preserves draft");
        Directory.CreateDirectory(output);
        var restored = new DocumentTaskService(store).LoadRecent().Single(r => r.Id == saveFailure.Id);
        var callsBefore = calls;
        await service.RetrySaveAsync(restored, output, CancellationToken.None);
        Check(File.Exists(restored.ReportPath) && calls == callsBefore, "restart save recovery without another model call");
        await File.WriteAllTextAsync(Path.Combine(store, "bad.json"), "{broken");
        Check(service.LoadRecent().Count >= 5, "corrupt history skipped");
        var interrupted = new DocumentTaskRecord { State = "分析中", Goal = "pending" };
        await File.WriteAllTextAsync(Path.Combine(store, interrupted.Id + ".json"), JsonSerializer.Serialize(interrupted));
        Check(service.LoadRecent().Single(r => r.Id == interrupted.Id).State.Contains("需重新授权"), "interrupted analysis never auto uploads on restart");
        var large = Path.Combine(input, "large.txt");
        await File.WriteAllTextAsync(large, new string('A', 130000));
        var bounded = await DocumentTaskService.ScanAsync(input, false, null, CancellationToken.None);
        Check(bounded.Sources.Single(s => s.Path == large).Text.Length == DocumentTaskService.MaxFileCharacters && bounded.Notices.Any(n => n.Contains("截断")), "truncation disclosed");
        var selected = await DocumentTaskService.ScanFilesAsync([textPath, textPath, Path.Combine(input, "missing.docx")], null, CancellationToken.None);
        Check(selected.Sources.Count == 1 && selected.Notices.Any(n => n.Contains("missing.docx")), "file selection deduplicates and reports missing files");
        var longPath = Path.Combine(input, "larger-than-old-limit.txt");
        await File.WriteAllTextAsync(longPath, new string('C', 3 * 1024 * 1024));
        var oldLimit = await DocumentTaskService.ScanFilesAsync([longPath], null, CancellationToken.None);
        Check(oldLimit.Sources.Count == 1, "files larger than old 2 MB limit are read within new bounds");
        await File.WriteAllTextAsync(Path.Combine(input, "too-large.txt"), new string('B', DocumentTaskService.MaxFileBytes + 1));
        var tooLarge = await DocumentTaskService.ScanAsync(input, false, null, CancellationToken.None);
        Check(tooLarge.Notices.Any(n => n.Contains("超过 32 MB")), "oversize file excluded before upload");
        try { DocumentTaskService.ValidateDirectory("relative-directory"); throw new Exception("relative scope accepted"); }
        catch (IOException) { Check(true, "relative authorization scope rejected"); }
        var badId = new DocumentTaskRecord { Id = "../outside", Draft = "payload", OutputDirectory = output };
        try { await service.RetrySaveAsync(badId, output, CancellationToken.None); throw new Exception("invalid task id accepted"); }
        catch (InvalidDataException) { Check(true, "task id traversal rejected before writing"); }
        var collision = new DocumentTaskRecord { Draft = "new content", OutputDirectory = output };
        var collisionPath = Path.Combine(output, $"小强资料报告-{collision.Id}.md");
        await File.WriteAllTextAsync(collisionPath, "existing content");
        try { await service.RetrySaveAsync(collision, output, CancellationToken.None); throw new Exception("collision overwritten"); }
        catch (IOException) { Check(await File.ReadAllTextAsync(collisionPath) == "existing content", "atomic publish does not overwrite collisions"); }
        Check(!Directory.EnumerateFiles(output, "*.tmp").Any(), "failed publish cleans temporary files");
        var handler = new ModelHandler();
        var model = new DeepSeekService(new HttpClient(handler));
        var modelAnswer = await model.AnalyzeDocumentsAsync("test-key", batch, "负责人是谁", CancellationToken.None);
        Check(modelAnswer.Claims.Count == 1, "model response parsed without live API");
        using (var request = JsonDocument.Parse(handler.Body!))
        {
            Check(request.RootElement.GetProperty("thinking").GetProperty("type").GetString() == "disabled", "document request uses existing model compatibility mode");
            var userPayload = JsonDocument.Parse(request.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            Check(userPayload.RootElement.GetProperty("documents")[0].TryGetProperty("content", out _), "authorized text included in model payload");
            Check(!userPayload.RootElement.GetProperty("documents")[0].TryGetProperty("path", out _), "full local paths not sent to model");
        }
        var longSource = new DocumentSource("S1", "long.txt", new string('X', 25000) + "TAIL_FACT", "test");
        var parts = DeepSeekService.SplitDocumentBatch(new DocumentBatch(root, [longSource], []));
        Check(parts.Count >= 3 && parts.Last().Sources.Any(s => s.Text.Contains("TAIL_FACT")), "long document tail reaches an analysis batch");
        Check(parts.All(p => p.Sources.Sum(s => s.Text.Length) <= 12000 && p.Sources.Select(s => s.Id).Distinct().Count() == p.Sources.Count), "bounded model batches have unique source IDs");
        var segmentedHandler = new ModelHandler { TargetQuote = "TAIL_FACT" };
        var segmentedModel = new DeepSeekService(new HttpClient(segmentedHandler));
        var segmentedAnswer = await segmentedModel.AnalyzeDocumentsAsync("test-key", new DocumentBatch(root, [longSource], []), "find tail", CancellationToken.None);
        Check(segmentedHandler.Calls == parts.Count && segmentedAnswer.Claims.Single().Quote == "TAIL_FACT", "every part analyzed and final part fact returned without live API");
    }

    static async Task StructuredFormats(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "formats")).FullName;
        var xlsx = Path.Combine(folder, "多工作表.xlsx");
        using (var workbook = new XLWorkbook())
        {
            var first = workbook.Worksheets.Add("预算");
            first.Cell("A1").Value = "负责人是小强";
            first.Cell("B2").Value = 100;
            first.Cell("F2").Value = 7;
            first.Cell("C2").FormulaA1 = "B2*2";
            workbook.Worksheets.Add("交付").Cell("D3").Value = "交付时间为十月";
            workbook.SaveAs(xlsx, new SaveOptions { EvaluateFormulasBeforeSaving = true });
        }
        // Remove only a formula cache in an isolated test workbook; production never edits source files.
        using (var zip = ZipFile.Open(xlsx, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            System.Xml.Linq.XDocument doc;
            using (var stream = entry.Open()) doc = System.Xml.Linq.XDocument.Load(stream);
            System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var row = doc.Descendants(ns + "row").First();
            row.Add(new System.Xml.Linq.XElement(ns + "c", new System.Xml.Linq.XAttribute("r", "E1"), new System.Xml.Linq.XElement(ns + "f", "1+2")));
            entry.Delete();
            using var destination = zip.CreateEntry("xl/worksheets/sheet1.xml").Open(); doc.Save(destination);
        }
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(600, 800).AddText("First page owner: XiaoQiang", 12, new PdfPoint(40, 700), font);
        builder.AddPage(600, 800).AddText("Second page budget: 300 dollars", 12, new PdfPoint(40, 700), font);
        builder.AddPage(600, 800);
        await File.WriteAllBytesAsync(Path.Combine(folder, "pages.pdf"), builder.Build());
        var beforeHash = System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(xlsx));
        var batch = await DocumentTaskService.ScanAsync(folder, false, null, CancellationToken.None);
        Check(batch.Sources.Count == 2, "xlsx and text PDF accepted");
        var excel = batch.Sources.Single(s => s.Path == xlsx);
        Check(excel.Text.Contains("负责人是小强") && excel.Text.Contains("交付时间为十月"), "multiple worksheets read");
        Check(excel.Segments!.Any(s => s.Location.Contains("C2") && s.Text == "200"), "formula cached result used");
        Check(batch.Notices.Any(n => n.Contains("E1") && n.Contains("缺少缓存")), "missing formula cache disclosed without recalculation");
        Check(beforeHash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(xlsx))), "workbook remains unchanged");
        var pdf = batch.Sources.Single(s => s.Path.EndsWith(".pdf"));
        Check(pdf.Segments!.Count == 2 && pdf.Segments[1].Location == "第 2 页", "PDF page positions preserved");
        Check(batch.Notices.Any(n => n.Contains("第 3 页") && n.Contains("OCR")), "blank or image-only page disclosed");
        var report = DocumentTaskService.BuildReport(batch, "test", new DocumentAnswer([
            new DocumentClaim("负责人是小强", excel.Id, "负责人是小强"),
            new DocumentClaim("Budget 300", pdf.Id, "300 dollars")], ""));
        Check(report.Contains("预算") && report.Contains("A1") && report.Contains("第 2 页"), "report locations computed from source quotes");
        var digitReport = DocumentTaskService.BuildReport(batch, "test", new DocumentAnswer([new DocumentClaim("数量为7", excel.Id, "7")], ""));
        Check(digitReport.Contains("F2"), "single-character cell value can be cited");
        try { DocumentTaskService.BuildReport(batch, "test", new DocumentAnswer([new DocumentClaim("fake", excel.Id, "工作表「预算」")], "")); throw new Exception("metadata quote accepted"); }
        catch (InvalidDataException) { Check(true, "location labels cannot masquerade as source content"); }
        await File.WriteAllTextAsync(Path.Combine(folder, "old.xls"), "unsupported");
        await File.WriteAllTextAsync(Path.Combine(folder, "broken.xlsx"), "broken");
        var invalid = await DocumentTaskService.ScanAsync(folder, false, null, CancellationToken.None);
        Check(invalid.Notices.Any(n => n.Contains("old.xls") && n.Contains("格式未支持")), "legacy XLS explicitly unsupported");
        Check(invalid.Notices.Any(n => n.Contains("broken.xlsx")), "corrupt workbook skipped");
        using var resources = new ChatResourceService();
        foreach (var source in batch.Sources)
        {
            var read = await resources.ReadResourcesAsync($"读取\"{source.Path}\"", null, CancellationToken.None);
            Check(read.SucceededCount == 1 && read.FailedCount == 0, "chat entry reads generated " + Path.GetExtension(source.Path));
        }
        foreach (var filename in new[] { "encrypted.pdf", "owner-encrypted.pdf" })
        {
            var encryptedFixture = Path.Combine(Environment.CurrentDirectory, "tests", "fixtures", filename);
            Check(File.Exists(encryptedFixture), "encryption fixture present " + filename);
            try { StructuredDocumentReader.Read(await File.ReadAllBytesAsync(encryptedFixture), ".pdf", [], CancellationToken.None); throw new Exception("encrypted PDF accepted"); }
            catch (InvalidDataException ex) { Check(ex.Message.Contains("加密"), "encrypted PDF reported clearly"); }
        }
    }
}

sealed class ModelHandler : HttpMessageHandler
{
    public string? Body { get; private set; }
    public string TargetQuote { get; init; } = "负责人是小强";
    public int Calls { get; private set; }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Body = await request.Content!.ReadAsStringAsync(token);
        Calls++;
        using var requestJson = JsonDocument.Parse(Body);
        using var inputJson = JsonDocument.Parse(requestJson.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
        var claims = inputJson.RootElement.GetProperty("documents").EnumerateArray()
            .Where(d => d.GetProperty("content").GetString()!.Contains(TargetQuote))
            .Select(d => new { text = TargetQuote, sourceId = d.GetProperty("id").GetString(), quote = TargetQuote }).ToArray();
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                choices = new[] { new { finish_reason = "stop", message = new { content = JsonSerializer.Serialize(new { claims, unknown = "" }) } } }
            }))
        };
    }
}
