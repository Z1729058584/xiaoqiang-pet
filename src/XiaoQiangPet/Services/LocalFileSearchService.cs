using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace XiaoQiangPet.Services;

internal sealed class LocalFileSearchService
{
    private const int MaxDepth = 10;
    private const int MaxDirectories = 3_000;
    private const int MaxFiles = 50_000;
    private const int MaxResults = 40;
    private const int MaxContentCandidates = 500;
    private const int MaxContentBytes = 2 * 1024 * 1024;

    private static readonly HashSet<string> SkippedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Windows", "Program Files",
        "Program Files (x86)", "ProgramData", "AppData", "node_modules", ".git", ".vs"
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml",
        ".ini", ".config", ".cs", ".xaml", ".js", ".ts", ".jsx", ".tsx", ".html",
        ".htm", ".css", ".sql", ".bat", ".cmd", ".ps1", ".py", ".java", ".cpp", ".h"
    };

    public IReadOnlyList<string> GetDefaultRoots()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            @"D:\outputs"
        };
        return roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Task<LocalFileSearchResult> SearchAsync(
        string query,
        IReadOnlyList<string> requestedRoots,
        IProgress<string>? progress,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        var plan = SearchPlan.Create(query);
        if (!plan.HasCriteria)
        {
            return LocalFileSearchResult.Failure("请告诉我要找的文件名、类型或内容关键词。");
        }

        var roots = requestedRoots
            .Where(Directory.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (roots.Length == 0) roots = GetDefaultRoots().ToArray();
        if (roots.Length == 0) return LocalFileSearchResult.Failure("没有找到可搜索的文件夹。");

        var queue = new Queue<(string Path, int Depth)>();
        foreach (var root in roots) queue.Enqueue((root, 0));

        var matches = new List<LocalFileMatch>();
        var contentCandidates = new List<FileInfo>();
        var stopwatch = Stopwatch.StartNew();
        var directoryCount = 0;
        var fileCount = 0;
        var truncated = false;

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (directoryCount >= MaxDirectories || fileCount >= MaxFiles || stopwatch.Elapsed > TimeSpan.FromSeconds(14))
            {
                truncated = true;
                break;
            }

            var current = queue.Dequeue();
            directoryCount++;
            if (directoryCount == 1 || directoryCount % 150 == 0)
            {
                progress?.Report($"正在搜索文件：已检查 {fileCount:N0} 个文件");
            }

            FileInfo[] files;
            DirectoryInfo[] directories;
            try
            {
                var info = new DirectoryInfo(current.Path);
                files = info.EnumerateFiles().ToArray();
                directories = current.Depth < MaxDepth ? info.EnumerateDirectories().ToArray() : [];
            }
            catch (UnauthorizedAccessException) { continue; }
            catch (IOException) { continue; }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                fileCount++;
                var score = plan.ScoreFileName(file.Name);
                if (score > 0)
                {
                    matches.Add(new LocalFileMatch(file.FullName, file.Length, file.LastWriteTime, "文件名", score));
                }
                else if (contentCandidates.Count < MaxContentCandidates &&
                         file.Length is > 0 and <= MaxContentBytes &&
                         TextExtensions.Contains(file.Extension))
                {
                    contentCandidates.Add(file);
                }
            }

            foreach (var directory in directories)
            {
                if (ShouldSkip(directory)) continue;
                queue.Enqueue((directory.FullName, current.Depth + 1));
            }
        }

        if (matches.Count < 15 && plan.ContentNeedles.Count > 0)
        {
            progress?.Report($"正在搜索文件内容：候选 {contentCandidates.Count:N0} 个");
            foreach (var file in contentCandidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var content = ReadText(file.FullName);
                    var score = plan.ScoreContent(content);
                    if (score > 0)
                    {
                        matches.Add(new LocalFileMatch(file.FullName, file.Length, file.LastWriteTime, "正文", score));
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        }

        var selected = matches
            .GroupBy(match => match.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(match => match.Score).First())
            .OrderByDescending(match => match.Score)
            .ThenByDescending(match => match.ModifiedAt)
            .Take(MaxResults)
            .ToArray();

        var builder = new StringBuilder();
        builder.AppendLine($"搜索关键词：{query}");
        builder.AppendLine($"搜索范围：{string.Join("；", roots)}");
        builder.AppendLine($"检查数量：{directoryCount:N0} 个文件夹，{fileCount:N0} 个文件");
        if (selected.Length == 0)
        {
            builder.AppendLine("没有找到匹配项。可尝试提供更准确的文件名、扩展名或所在文件夹。");
        }
        else
        {
            builder.AppendLine($"找到 {selected.Length} 个结果：");
            foreach (var match in selected)
            {
                builder.AppendLine($"[{match.MatchKind}匹配] {match.Path} | {FormatBytes(match.Size)} | {match.ModifiedAt:yyyy-MM-dd HH:mm}");
            }
        }
        if (truncated) builder.AppendLine("[搜索达到时间或数量上限，结果可能不完整] ");

        return new LocalFileSearchResult(true, builder.ToString().TrimEnd(), selected.Length, truncated, null);
    }, cancellationToken);

    private static bool ShouldSkip(DirectoryInfo directory)
    {
        if (SkippedDirectoryNames.Contains(directory.Name)) return true;
        try
        {
            return directory.Attributes.HasFlag(FileAttributes.Hidden) ||
                   directory.Attributes.HasFlag(FileAttributes.System) ||
                   directory.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch
        {
            return true;
        }
    }

    private static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(936).GetString(bytes); }
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / 1024d / 1024d:0.##} MB",
        >= 1024 => $"{bytes / 1024d:0.##} KB",
        _ => $"{bytes} B"
    };

    private sealed record LocalFileMatch(string Path, long Size, DateTime ModifiedAt, string MatchKind, int Score);

    private sealed class SearchPlan
    {
        private static readonly Regex NoiseRegex = new(
            @"帮我|请|麻烦|给我|查找|搜索|搜一下|找一下|找找|电脑里面|电脑里|电脑上|本地|这个文件夹|文件夹里面|里面|一个文件|个东西|东西|最近的|最新的",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public required IReadOnlyList<string> NameNeedles { get; init; }
        public required IReadOnlyList<string> ContentNeedles { get; init; }
        public required IReadOnlySet<string> Extensions { get; init; }
        public bool PreferRecent { get; init; }
        public bool HasCriteria => NameNeedles.Count > 0 || ContentNeedles.Count > 0 || Extensions.Count > 0;

        public static SearchPlan Create(string query)
        {
            var nameNeedles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var contentNeedles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cleaned = NoiseRegex.Replace(query, " ");
            foreach (var token in Regex.Split(cleaned, @"[\s,，。；;、:：]+"))
            {
                var value = token.Trim('"', '\'', '“', '”', '。', '？', '?');
                if (value.Length < 2 || value is "文件" or "文档") continue;
                nameNeedles.Add(value);
                contentNeedles.Add(value);
            }

            AddConcept(query, "小强", nameNeedles, contentNeedles, "小强", "xiaoqiang");
            AddConcept(query, "安装包", nameNeedles, contentNeedles, "setup", "安装");
            AddConcept(query, "说明", nameNeedles, contentNeedles, "readme", "使用说明", "说明");
            AddConcept(query, "报告", nameNeedles, contentNeedles, "report", "报告");

            if (query.Contains("图片") || query.Contains("照片"))
                extensions.UnionWith([".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp"]);
            if (query.Contains("视频")) extensions.UnionWith([".mp4", ".mkv", ".avi", ".mov", ".wmv"]);
            if (query.Contains("音乐") || query.Contains("歌曲") || query.Contains("音频"))
                extensions.UnionWith([".mp3", ".wav", ".flac", ".aac", ".m4a"]);
            if (query.Contains("文档")) extensions.UnionWith([".docx", ".doc", ".pdf", ".txt", ".md"]);

            return new SearchPlan
            {
                NameNeedles = nameNeedles.ToArray(),
                ContentNeedles = contentNeedles.ToArray(),
                Extensions = extensions,
                PreferRecent = query.Contains("最近") || query.Contains("最新")
            };
        }

        public int ScoreFileName(string fileName)
        {
            var score = 0;
            foreach (var needle in NameNeedles)
            {
                if (fileName.Contains(needle, StringComparison.OrdinalIgnoreCase)) score += 20 + Math.Min(needle.Length, 12);
            }
            if (Extensions.Contains(Path.GetExtension(fileName))) score += 12;
            if (PreferRecent && score > 0) score += 2;
            return score;
        }

        public int ScoreContent(string content)
        {
            var score = 0;
            foreach (var needle in ContentNeedles)
            {
                if (content.Contains(needle, StringComparison.OrdinalIgnoreCase)) score += 8;
            }
            return score;
        }

        private static void AddConcept(
            string query,
            string concept,
            ISet<string> names,
            ISet<string> contents,
            params string[] alternatives)
        {
            if (!query.Contains(concept, StringComparison.OrdinalIgnoreCase)) return;
            foreach (var alternative in alternatives)
            {
                names.Add(alternative);
                contents.Add(alternative);
            }
        }
    }
}

internal sealed record LocalFileSearchResult(bool Succeeded, string Content, int MatchCount, bool Truncated, string? Error)
{
    public static LocalFileSearchResult Failure(string error) => new(false, string.Empty, 0, false, error);
}
