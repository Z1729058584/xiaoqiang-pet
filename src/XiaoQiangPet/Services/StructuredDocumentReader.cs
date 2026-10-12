using System.Globalization;
using System.IO;
using System.IO.Compression;
using ClosedXML.Excel;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using XiaoQiangPet.Models;
using NPOI.HWPF;
using NPOI.HWPF.Extractor;
using NPOI.POIFS.FileSystem;

namespace XiaoQiangPet.Services;

public static class StructuredDocumentReader
{
    public static IReadOnlyList<DocumentSegment> Read(byte[] bytes, string extension, List<string> notices, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            return extension switch
            {
                ".doc" or ".docx" => ReadWord(bytes, notices),
                ".xlsx" => ReadExcel(bytes, notices, token),
                ".pdf" => ReadPdf(bytes, notices, token),
                _ => throw new InvalidDataException("未支持的文档类型。")
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidDataException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var encrypted = ex.GetType().Name.Contains("Encrypt", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase);
            throw new InvalidDataException(encrypted ? "文件已加密，本版不支持解密，请提供未加密副本。" : "文件损坏或格式无法解析：" + ex.Message, ex);
        }
    }

    private static IReadOnlyList<DocumentSegment> ReadWord(byte[] bytes, List<string> notices)
    {
        string text;
        if (bytes.AsSpan().StartsWith(new byte[] { 0xD0, 0xCF, 0x11, 0xE0 }))
        {
            using var input = new MemoryStream(bytes);
            var fs = new POIFSFileSystem(input);
            if (fs.Root.HasEntry("EncryptedPackage") || fs.Root.HasEntry("EncryptionInfo"))
                throw new InvalidDataException("Word 文档已加密，请提供未加密副本。");
            if (!fs.Root.HasEntry("WordDocument")) throw new InvalidDataException("文件是 OLE 容器，但不是可读取的旧 Word 文档。");
            var document = new HWPFDocument(fs);
            var extractor = new WordExtractor(document);
            text = extractor.Text;
            notices.Add("按文件内容识别为旧 Word DOC 格式读取，不依赖文件名扩展名；未修改原文件。");
        }
        else text = DocumentTaskService.ReadDocx(bytes);
        return text.Replace('\r', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select((p, i) => new DocumentSegment($"段落 {i + 1}", p.Replace('\a', '\t').Trim())).Where(s => s.Text.Length > 0).ToArray();
    }

    private static IReadOnlyList<DocumentSegment> ReadExcel(byte[] bytes, List<string> notices, CancellationToken token)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0xD0, 0xCF, 0x11, 0xE0 }))
            throw new InvalidDataException("Excel 可能已加密或不是 XLSX 格式，请提供未加密的 XLSX 副本。");
        // Check ZIP expansion before allowing the object model to load the workbook.
        using (var zip = new ZipArchive(new MemoryStream(bytes)))
        {
            if (zip.Entries.Count > 2000 || zip.Entries.Any(e => e.Length > 16 * 1024 * 1024) || zip.Entries.Sum(e => e.Length) > 32 * 1024 * 1024)
                throw new InvalidDataException("Excel 解压内容超过安全限制。");
        }
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var segments = new List<DocumentSegment>();
        var cells = 0;
        var characters = 0;
        foreach (var sheet in workbook.Worksheets.Take(50))
        {
            token.ThrowIfCancellationRequested();
            if (sheet.Visibility != XLWorksheetVisibility.Visible) notices.Add($"包含隐藏工作表：{sheet.Name}");
            foreach (var cell in sheet.CellsUsed(XLCellsUsedOptions.AllContents))
            {
                token.ThrowIfCancellationRequested();
                if (++cells > 10000 || characters >= 120000)
                { notices.Add("Excel 达到 10000 个单元格或 120000 字符的解析上限，后续内容未读取。"); return segments; }
                var location = $"工作表「{sheet.Name}」单元格 {cell.Address.ToStringRelative()}";
                // CachedValue never evaluates formulas, including external references.
                var value = cell.CachedValue;
                if (cell.HasFormula)
                {
                    if (value.IsBlank) { notices.Add($"公式缺少缓存结果：{location}，未计算公式。"); continue; }
                    notices.Add($"公式使用文件内缓存值（可能过期）：{location}");
                }
                var text = value.ToString(CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(text)) continue;
                segments.Add(new DocumentSegment(location, text));
                characters += text.Length;
            }
        }
        if (workbook.Worksheets.Count > 50) notices.Add("仅处理前 50 个工作表。");
        return segments;
    }

    private static IReadOnlyList<DocumentSegment> ReadPdf(byte[] bytes, List<string> notices, CancellationToken token)
    {
        using var pdf = PdfDocument.Open(bytes);
        if (pdf.IsEncrypted) throw new InvalidDataException("PDF 已加密，本版不支持解密，请提供未加密副本。");
        var result = new List<DocumentSegment>();
        var characters = 0;
        for (var number = 1; number <= Math.Min(pdf.NumberOfPages, 200); number++)
        {
            token.ThrowIfCancellationRequested();
            var text = ContentOrderTextExtractor.GetText(pdf.GetPage(number));
            if (string.IsNullOrWhiteSpace(text)) { notices.Add($"第 {number} 页没有可提取文字，可能为空白或扫描页；本版不支持 OCR。"); continue; }
            result.Add(new DocumentSegment($"第 {number} 页", text));
            characters += text.Length;
            if (characters >= 120000) { notices.Add("PDF 达到 120000 字符解析上限，后续页面未读取。"); break; }
        }
        if (pdf.NumberOfPages > 200) notices.Add("PDF 仅处理前 200 页。");
        return result;
    }
}
