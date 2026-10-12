using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed class DocumentTaskService
{
    public const int MaxFileBytes = 32 * 1024 * 1024;
    public const int MaxFileCharacters = 120000;
    public const int MaxBatchCharacters = 300000;
    private readonly string _store;
    public DocumentTaskRecord? Current { get; private set; }

    public DocumentTaskService(string? store = null)
    {
        _store = store ?? Path.Combine(Environment.GetEnvironmentVariable("XIAOQIANG_DATA_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XiaoQiangPet"), "agent-tasks");
    }

    public static void ValidateDirectory(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path)) throw new IOException("请选择存在的完整目录路径。");
        RejectLinks(path);
    }

    private static void RejectLinks(string path)
    {
        for (var current = Path.GetFullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("此任务不读取或写入符号链接、联接目录及其他重解析点。");
    }

    public static Task<DocumentBatch> ScanAsync(string root, bool recursive, IProgress<string>? progress, CancellationToken token) => Task.Run(() =>
    {
        ValidateDirectory(root);
        root = Path.GetFullPath(root);
        var sources = new List<DocumentSource>();
        var notices = new List<string>();
        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((root, 0));
        var entries = 0;
        var characters = 0;
        while (pending.Count > 0 && entries < 1000)
        {
            var folder = pending.Pop();
            try
            {
                RejectLinks(folder.Path);
                foreach (var path in Directory.EnumerateFileSystemEntries(folder.Path))
                {
                    token.ThrowIfCancellationRequested();
                    if (++entries > 1000) break;
                    try
                    {
                        var full = Path.GetFullPath(path);
                        if (!full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            throw new IOException("路径超出授权目录。");
                        RejectLinks(full);
                        if (Directory.Exists(full))
                        {
                            if (recursive && folder.Depth < 8) pending.Push((full, folder.Depth + 1));
                            else notices.Add(recursive ? $"超过目录深度限制：{full}" : $"未扫描子目录（未勾选包含子文件夹）：{full}");
                            continue;
                        }
                        var extension = Path.GetExtension(full).ToLowerInvariant();
                        if (extension is not (".txt" or ".md" or ".docx" or ".doc" or ".xlsx" or ".pdf")) { notices.Add($"格式未支持：{full}"); continue; }
                        if (sources.Count >= 20 || characters >= MaxBatchCharacters) { notices.Add($"超过本轮资料额度：{full}"); continue; }
                        progress?.Report($"读取 {Path.GetFileName(full)}");
                        var source = ReadSource(full, $"S{sources.Count + 1}", Math.Min(MaxFileCharacters, MaxBatchCharacters - characters), notices, token);
                        if (source is null) continue;
                        characters += source.Text.Length;
                        sources.Add(source);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidDataException or DecoderFallbackException)
                    { notices.Add($"跳过 {path}：{ex.Message}"); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { notices.Add($"目录不可读 {folder.Path}：{ex.Message}"); }
        }
        token.ThrowIfCancellationRequested();
        if (entries >= 1000) notices.Add("扫描达到 1000 项上限，未覆盖全部目录。");
        return new DocumentBatch(root, sources, notices);
    }, token);

    public static Task<DocumentBatch> ScanFilesAsync(IReadOnlyList<string> paths, IProgress<string>? progress, CancellationToken token) => Task.Run(() =>
    {
        var sources = new List<DocumentSource>();
        var notices = new List<string>();
        var characters = 0;
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            if (sources.Count >= 20 || characters >= MaxBatchCharacters) { notices.Add($"超过本轮资料额度：{path}"); continue; }
            try
            {
                if (!Path.IsPathFullyQualified(path)) throw new IOException("请提供完整文件路径。");
                RejectLinks(path);
                progress?.Report($"读取 {Path.GetFileName(path)}");
                var source = ReadSource(Path.GetFullPath(path), $"S{sources.Count + 1}", Math.Min(MaxFileCharacters, MaxBatchCharacters - characters), notices, token);
                if (source is null) continue;
                characters += source.Text.Length;
                sources.Add(source);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or DecoderFallbackException)
            { notices.Add($"跳过 {path}：{ex.Message}"); }
        }
        return new DocumentBatch("用户选择的文件", sources, notices);
    }, token);

    private static DocumentSource? ReadSource(string full, string id, int limit, List<string> notices, CancellationToken token)
    {
        var extension = Path.GetExtension(full).ToLowerInvariant();
        if (extension is not (".txt" or ".md" or ".docx" or ".doc" or ".xlsx" or ".pdf")) { notices.Add($"格式未支持：{full}"); return null; }
        if (new FileInfo(full).Length > MaxFileBytes) { notices.Add($"文件超过 32 MB：{full}"); return null; }
        var bytes = ReadBounded(full, token);
        IReadOnlyList<DocumentSegment>? segments = null;
        string text;
        if (extension is ".xlsx" or ".pdf" or ".docx" or ".doc")
        {
            var formatNotices = new List<string>();
            var extracted = StructuredDocumentReader.Read(bytes, extension, formatNotices, token);
            notices.AddRange(formatNotices.Select(n => $"{full}：{n}"));
            var selected = new List<DocumentSegment>();
            var buffer = new StringBuilder();
            foreach (var segment in extracted)
            {
                var header = $"[{segment.Location}]\n";
                var remaining = limit - buffer.Length - header.Length - 1;
                if (remaining <= 0) { notices.Add($"正文已截断：{full}"); break; }
                var body = segment.Text.Length <= remaining ? segment.Text : segment.Text[..remaining];
                selected.Add(segment with { Text = body });
                buffer.Append(header).Append(body).Append('\n');
                if (body.Length < segment.Text.Length) { notices.Add($"正文已截断：{full}"); break; }
            }
            segments = selected;
            text = buffer.ToString();
        }
        else
        {
            text = ReadText(bytes);
            if (text.Length > limit) { text = text[..limit]; notices.Add($"正文已截断：{full}"); }
        }
        if (string.IsNullOrWhiteSpace(text)) { notices.Add($"没有可读取正文：{full}"); return null; }
        return new DocumentSource(id, full, text, Convert.ToHexString(SHA256.HashData(bytes)), segments);
    }

    private static byte[] ReadBounded(string path, CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        using var buffer = new MemoryStream();
        var block = new byte[8192];
        int read;
        while ((read = stream.Read(block)) > 0)
        {
            token.ThrowIfCancellationRequested();
            if (buffer.Length + read > MaxFileBytes) throw new IOException("读取期间文件超过 32 MB 限制。");
            buffer.Write(block, 0, read);
        }
        return buffer.ToArray();
    }

    private static string ReadText(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
        var text = reader.ReadToEnd();
        if (text.Contains('\0')) throw new InvalidDataException("内容为二进制数据。");
        return text;
    }

    internal static string ReadDocx(byte[] bytes)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes));
        var entry = archive.GetEntry("word/document.xml") ?? throw new InvalidDataException("DOCX 正文缺失。");
        if (entry.Length > 4 * 1024 * 1024) throw new InvalidDataException("DOCX 解压正文超过限制。");
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4 * 1024 * 1024 });
        var doc = XDocument.Load(reader);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        return string.Join("\n", doc.Descendants(w + "p").Select(p => string.Concat(p.Descendants(w + "t").Select(t => t.Value))));
    }

    public async Task<DocumentTaskRecord> RunAsync(DocumentBatch batch, string goal, string output, bool cloudConsent,
        Func<DocumentBatch, string, CancellationToken, Task<DocumentAnswer>> analyze, IProgress<string>? progress, CancellationToken token)
    {
        if (!cloudConsent) throw new InvalidOperationException("尚未授权发送资料正文至 DeepSeek。");
        if (batch.Sources.Count == 0 || string.IsNullOrWhiteSpace(goal) || goal.Length > 4000) throw new InvalidOperationException("请选择有效资料并填写不超过 4000 字的问题。");
        ValidateDirectory(output);
        Current = new DocumentTaskRecord { Root = batch.Root, Goal = goal, OutputDirectory = Path.GetFullPath(output) };
        var record = Current;
        try
        {
            token.ThrowIfCancellationRequested();
            SetState(record, "分析中", progress);
            var answer = await analyze(batch, goal, token).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            SetState(record, "核对引用", progress);
            record.Draft = BuildReport(batch, goal, answer);
            SetState(record, "待保存", progress);
            await SaveReportAsync(record, token);
            SetState(record, "已完成", progress);
        }
        catch (OperationCanceledException) { SetState(record, "已取消", progress); }
        catch (Exception ex)
        {
            record.Error = ex.Message;
            SetState(record, record.Draft.Length > 0 ? "保存失败" : "失败", progress);
        }
        return record;
    }

    public static string BuildReport(DocumentBatch batch, string goal, DocumentAnswer answer)
    {
        if (answer.Claims is null || answer.Claims.Count > 60) throw new InvalidDataException("模型返回的条目格式无效。");
        var report = new StringBuilder($"# 小强资料任务报告\n\n生成时间：{DateTimeOffset.Now:O}\n\n## 问题\n\n{goal}\n\n## 结果\n\n");
        foreach (var claim in answer.Claims)
        {
            var source = batch.Sources.SingleOrDefault(s => s.Id == claim.SourceId);
            if (source is null || string.IsNullOrWhiteSpace(claim.Text) || string.IsNullOrWhiteSpace(claim.Quote) ||
                (claim.Quote.Length < 2 && source.Segments is null) || !source.Text.Contains(claim.Quote, StringComparison.Ordinal))
                throw new InvalidDataException("模型引用无法在已读取正文中核对，未生成报告；请缩小问题范围后重试。");
            var locations = source.Segments?.Where(s => s.Text.Contains(claim.Quote, StringComparison.Ordinal)).Select(s => s.Location).ToArray();
            if (locations is { Length: 0 }) throw new InvalidDataException("引用仅匹配位置标记，未匹配实际单元格或页面正文。");
            var locator = locations is null ? string.Empty : "\n  原文位置：" + string.Join("、", locations.Take(5)) + (locations.Length > 5 ? "（还有其他匹配位置）" : "");
            report.AppendLine($"- {claim.Text} [{source.Id}]\n\n  原文：{claim.Quote}{locator}\n");
        }
        report.AppendLine($"## 未知与限制\n\n{answer.Unknown}\n\n引用已核对原文存在，不代表模型结论必然正确；重要结论请复核。资料为扫描时快照。\n\n## 来源\n");
        foreach (var source in batch.Sources) report.AppendLine($"- [{source.Id}] {source.Path}\n  SHA256：{source.Sha256}");
        if (batch.Notices.Count > 0) report.AppendLine("\n## 扫描范围说明\n\n" + string.Join("\n", batch.Notices.Select(n => "- " + n)));
        return report.ToString();
    }

    public async Task RetrySaveAsync(DocumentTaskRecord record, string output, CancellationToken token)
    {
        if (record.Draft.Length == 0) throw new InvalidOperationException("没有可恢复的报告草稿，请重新扫描并授权分析。");
        if (record.ReportPath.Length > 0 && File.Exists(record.ReportPath)) throw new InvalidOperationException("报告已存在，请先查看已有结果。");
        ValidateDirectory(output);
        record.OutputDirectory = output;
        await SaveReportAsync(record, token);
        record.Error = string.Empty;
        SetState(record, "已完成", null);
    }

    private static async Task SaveReportAsync(DocumentTaskRecord record, CancellationToken token)
    {
        if (!Guid.TryParseExact(record.Id, "N", out _)) throw new InvalidDataException("任务标识无效。");
        ValidateDirectory(record.OutputDirectory);
        var path = Path.Combine(record.OutputDirectory, $"小强资料报告-{record.Id}.md");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, record.Draft, new UTF8Encoding(false), token);
            var actual = await File.ReadAllTextAsync(temp, token);
            if (actual != record.Draft) throw new IOException("报告写入校验失败。");
            token.ThrowIfCancellationRequested();
            ValidateDirectory(record.OutputDirectory);
            File.Move(temp, path, false);
            record.ReportPath = path;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private void SetState(DocumentTaskRecord record, string state, IProgress<string>? progress)
    {
        if (!Guid.TryParseExact(record.Id, "N", out _)) throw new InvalidDataException("任务标识无效。");
        record.State = state;
        record.UpdatedAt = DateTimeOffset.Now;
        Directory.CreateDirectory(_store);
        var path = Path.Combine(_store, record.Id + ".json");
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(record));
        File.Move(temp, path, true);
        progress?.Report(state);
    }

    public IReadOnlyList<DocumentTaskRecord> LoadRecent()
    {
        if (!Directory.Exists(_store)) return [];
        var records = new List<DocumentTaskRecord>();
        foreach (var path in Directory.EnumerateFiles(_store, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).Take(30))
        {
            try
            {
                var record = JsonSerializer.Deserialize<DocumentTaskRecord>(File.ReadAllText(path));
                if (record is null || !Guid.TryParseExact(record.Id, "N", out _)) continue;
                record.Goal ??= string.Empty;
                record.Draft ??= string.Empty;
                record.Error ??= string.Empty;
                record.ReportPath ??= string.Empty;
                record.OutputDirectory ??= string.Empty;
                if (record.State is "分析中" or "核对引用" or "准备中") record.State = "已中断，需重新授权";
                records.Add(record);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return records;
    }
}
