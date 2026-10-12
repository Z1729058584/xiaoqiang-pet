using System.IO;
using System.Text.Json;

namespace XiaoQiangPet.Services;

public sealed record TvProgram(string Title, int? Year, string FilePath);

public static class TvProgramLibrary
{
    private static readonly string[] VideoExtensions =
    [
        ".mp4", ".wmv", ".avi", ".mkv", ".mov", ".mpg", ".mpeg", ".m4v"
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static string ProgramsDirectory { get; } = Path.Combine("D:\\", "XiaoQiangPet", "tv", "programs");

    public static void EnsureLibraryReady()
    {
        Directory.CreateDirectory(ProgramsDirectory);
        var readmePath = Path.Combine(ProgramsDirectory, "把视频放这里.txt");
        if (!File.Exists(readmePath))
        {
            File.WriteAllText(readmePath,
                """
                小强小电视会播放本文件夹里的本地视频。

                用法：
                1. 把你有权使用的视频文件放进本文件夹。
                2. 支持常见格式：mp4 / mkv / mov / avi / wmv 等（含 H.264 / H.265 HEVC）。
                3. 可选：复制 programs.example.json 为 programs.json，填写标题和年份。

                注意：程序不会内置或下载春晚等受版权保护的节目内容。
                """);
        }

        var examplePath = Path.Combine(ProgramsDirectory, "programs.example.json");
        if (!File.Exists(examplePath))
        {
            File.WriteAllText(examplePath,
                """
                {
                  "programs": [
                    { "file": "example-sketch.mp4", "title": "示例小品", "year": 2010 }
                  ]
                }
                """);
        }
    }

    public static IReadOnlyList<TvProgram> LoadPrograms()
    {
        EnsureLibraryReady();
        var catalog = TryLoadCatalog();
        var files = Directory.EnumerateFiles(ProgramsDirectory)
            .Where(path => VideoExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (catalog.Count > 0)
        {
            var byFile = files.ToDictionary(path => Path.GetFileName(path), path => path, StringComparer.OrdinalIgnoreCase);
            var fromCatalog = new List<TvProgram>();
            foreach (var entry in catalog)
            {
                if (string.IsNullOrWhiteSpace(entry.File)) continue;
                if (!byFile.TryGetValue(entry.File.Trim(), out var fullPath)) continue;
                var title = string.IsNullOrWhiteSpace(entry.Title)
                    ? Path.GetFileNameWithoutExtension(fullPath)
                    : entry.Title.Trim();
                fromCatalog.Add(new TvProgram(title, entry.Year, fullPath));
            }

            if (fromCatalog.Count > 0) return fromCatalog;
        }

        return files
            .Select(path => new TvProgram(Path.GetFileNameWithoutExtension(path), null, path))
            .ToList();
    }

    private static IReadOnlyList<CatalogEntry> TryLoadCatalog()
    {
        var catalogPath = Path.Combine(ProgramsDirectory, "programs.json");
        if (!File.Exists(catalogPath)) return [];

        try
        {
            var json = File.ReadAllText(catalogPath);
            var root = JsonSerializer.Deserialize<CatalogRoot>(json, JsonOptions);
            return root?.Programs ?? [];
        }
        catch
        {
            return [];
        }
    }

    private sealed class CatalogRoot
    {
        public List<CatalogEntry> Programs { get; set; } = [];
    }

    private sealed class CatalogEntry
    {
        public string? File { get; set; }
        public string? Title { get; set; }
        public int? Year { get; set; }
    }
}
