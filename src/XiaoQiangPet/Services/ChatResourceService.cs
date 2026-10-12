using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace XiaoQiangPet.Services;

public sealed class ChatResourceService : IDisposable
{
    private const int MaxResources = 3;
    private const int MaxDownloadBytes = 2 * 1024 * 1024;
    private const int MaxCharactersPerResource = 60_000;
    private const int MaxContextCharacters = 100_000;
    private const int MaxDirectoryEntries = 200;
    private const int MaxRedirects = 3;

    private static readonly Regex UrlRegex = new(
        @"https?://[^\s\""'<>]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex QuotedPathRegex = new(
        "[\\\"“](?<path>[A-Za-z]:[\\\\/][^\\\"”\\r\\n]+)[\\\"”]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex DrivePathRegex = new(
        @"(?<path>[A-Za-z]:[\\/][^\r\n]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlNoiseRegex = new(
        @"<(script|style|noscript|svg)\b[^>]*>[\s\S]*?</\1>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlTagRegex = new(
        @"<[^>]+>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ExcessWhitespaceRegex = new(
        @"[ \t\f\v]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ExcessLinesRegex = new(
        @"(\r?\n\s*){3,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AnchorRegex = new(
        @"<a\b[^>]*href\s*=\s*(?:""(?<href>[^""]+)""|'(?<href>[^']+)'|(?<href>[^\s>]+))[^>]*>(?<text>[\s\S]*?)</a>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HttpClient Client = CreateClient();
    private readonly WebView2PageReader _webViewPageReader = new();
    private readonly EdgePageReader _edgePageReader = new();
    private readonly LocalFileSearchService _fileSearch = new();
    private string? _lastUrl;
    private string? _lastPath;
    private ResourceKind? _lastResourceKind;

    static ChatResourceService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public Task<ChatResourceResult> ReadExplicitResourcesAsync(
        string userInput,
        CancellationToken cancellationToken) => ReadResourcesAsync(userInput, null, cancellationToken);

    public void ResetSession()
    {
        _lastUrl = null;
        _lastPath = null;
        _lastResourceKind = null;
    }

    public async Task<ChatResourceResult> ReadResourcesAsync(
        string userInput,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        var references = ExtractReferences(userInput).Take(MaxResources).ToList();
        if (references.All(reference => reference.Kind != ResourceKind.Url) && ShouldReuseLastUrl(userInput))
        {
            references.Insert(0, new ResourceReference(ResourceKind.Url, _lastUrl!));
        }
        if (references.All(reference => reference.Kind != ResourceKind.Path) && ShouldReuseLastPath(userInput))
        {
            references.Add(new ResourceReference(ResourceKind.Path, _lastPath!));
        }

        var sections = new List<string>();
        var succeeded = 0;
        var failed = 0;
        var contextLength = 0;
        var operationCount = 0;
        var statusParts = new List<string>();
        var handledReferences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var hasUrl = references.Any(reference => reference.Kind == ResourceKind.Url);
        if (ShouldSearchFiles(userInput, hasUrl))
        {
            var roots = references
                .Where(reference => reference.Kind == ResourceKind.Path && Directory.Exists(reference.Value))
                .Select(reference => reference.Value)
                .ToList();
            if (roots.Count == 0 && _lastResourceKind == ResourceKind.Path && Directory.Exists(_lastPath))
            {
                roots.Add(_lastPath!);
            }
            if (roots.Count == 0) roots.AddRange(_fileSearch.GetDefaultRoots());

            var query = ExtractFileSearchQuery(userInput, references);
            progress?.Report("正在准备本地文件搜索……");
            var search = await _fileSearch.SearchAsync(query, roots, progress, cancellationToken);
            operationCount++;
            if (search.Succeeded)
            {
                succeeded++;
                AppendSection($"[本地文件搜索结果]\n{search.Content}", sections, ref contextLength);
                statusParts.Add($"找到 {search.MatchCount} 个文件");
                if (roots.Count > 0)
                {
                    _lastPath = roots[0];
                    _lastResourceKind = ResourceKind.Path;
                }
            }
            else
            {
                failed++;
                AppendSection($"[本地文件搜索失败]\n{search.Error}", sections, ref contextLength);
                statusParts.Add("文件搜索失败");
            }

            foreach (var reference in references.Where(reference =>
                         reference.Kind == ResourceKind.Path && Directory.Exists(reference.Value)))
            {
                handledReferences.Add(reference.Value);
            }
        }

        foreach (var reference in references)
        {
            if (handledReferences.Contains(reference.Value)) continue;
            cancellationToken.ThrowIfCancellationRequested();
            operationCount++;
            ResourceReadResult result;
            try
            {
                if (reference.Kind == ResourceKind.Url)
                {
                    progress?.Report("正在打开网页……");
                    result = await ReadUrlAsync(reference.Value, userInput, progress, cancellationToken);
                    if (result.Succeeded)
                    {
                        _lastUrl = reference.Value;
                        _lastResourceKind = ResourceKind.Url;
                    }
                }
                else
                {
                    progress?.Report(Directory.Exists(reference.Value) ? "正在读取文件夹……" : "正在读取文件……");
                    result = await ReadPathAsync(reference.Value, cancellationToken);
                    if (result.Succeeded)
                    {
                        _lastPath = reference.Value;
                        _lastResourceKind = ResourceKind.Path;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result = ResourceReadResult.Failure(reference.DisplayName, FriendlyError(ex));
            }

            if (result.Succeeded) succeeded++;
            else failed++;

            AppendSection(result.ToPromptSection(), sections, ref contextLength);
        }

        if (operationCount == 0) return ChatResourceResult.Empty;
        var status = statusParts.Count > 0
            ? string.Join("，", statusParts)
            : failed == 0
                ? $"已读取 {succeeded} 个资源"
                : $"已读取 {succeeded} 个资源，{failed} 个失败";
        return new ChatResourceResult(
            string.Join("\n\n", sections),
            operationCount,
            succeeded,
            failed,
            status);
    }

    private static void AppendSection(
        string section,
        ICollection<string> sections,
        ref int contextLength)
    {
        var remaining = MaxContextCharacters - contextLength;
        if (remaining <= 0) return;
        if (section.Length > remaining) section = section[..remaining] + "\n[总内容已截断]";
        sections.Add(section);
        contextLength += section.Length;
    }

    private bool ShouldReuseLastUrl(string input) =>
        _lastUrl is not null &&
        _lastResourceKind == ResourceKind.Url &&
        !ContainsLocalResourceWords(input) &&
        Regex.IsMatch(input, @"网页|网站|网址|链接|里面|其中|继续|详细|内容|下一页", RegexOptions.IgnoreCase);

    private bool ShouldReuseLastPath(string input) =>
        _lastPath is not null &&
        _lastResourceKind == ResourceKind.Path &&
        !Regex.IsMatch(input, @"网页|网站|网址|链接", RegexOptions.IgnoreCase) &&
        Regex.IsMatch(input, @"文件|文件夹|本地|路径|里面|其中|继续|内容", RegexOptions.IgnoreCase);

    private bool ShouldSearchFiles(string input, bool hasUrl)
    {
        if (!Regex.IsMatch(input, @"找|搜索|查找|搜一下|找一下", RegexOptions.IgnoreCase)) return false;
        if (hasUrl || Regex.IsMatch(input, @"网页|网站|网址|链接|站内", RegexOptions.IgnoreCase)) return false;
        return _lastResourceKind != ResourceKind.Url || ContainsLocalResourceWords(input);
    }

    private static bool ContainsLocalResourceWords(string input) =>
        Regex.IsMatch(input, @"文件|文件夹|本地|电脑|磁盘|硬盘|路径|桌面|文档|下载", RegexOptions.IgnoreCase);

    private static string ExtractFileSearchQuery(string input, IEnumerable<ResourceReference> references)
    {
        var query = UrlRegex.Replace(input, " ");
        foreach (var reference in references.Where(reference => reference.Kind == ResourceKind.Path))
        {
            query = query.Replace(reference.Value, " ", StringComparison.OrdinalIgnoreCase);
        }
        var command = Regex.Match(query, @"(?:查找|搜索|搜一下|找一下|找找|找)(?<query>.+)", RegexOptions.IgnoreCase);
        if (command.Success) query = command.Groups["query"].Value;
        return query.Trim(' ', '，', ',', '。', '.', '？', '?', '！', '!');
    }

    private static IEnumerable<ResourceReference> ExtractReferences(string input)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in UrlRegex.Matches(input))
        {
            var value = TrimReference(match.Value);
            if (Uri.TryCreate(value, UriKind.Absolute, out _) && found.Add(value))
            {
                yield return new ResourceReference(ResourceKind.Url, value);
            }
        }

        foreach (Match match in QuotedPathRegex.Matches(input))
        {
            var value = match.Groups["path"].Value.Trim();
            if (found.Add(value)) yield return new ResourceReference(ResourceKind.Path, value);
        }

        var unquotedInput = QuotedPathRegex.Replace(input, " ");
        foreach (Match match in DrivePathRegex.Matches(UrlRegex.Replace(unquotedInput, string.Empty)))
        {
            var value = NormalizePathCandidate(match.Groups["path"].Value);
            if (found.Add(value)) yield return new ResourceReference(ResourceKind.Path, value);
        }
    }

    private static string NormalizePathCandidate(string candidate)
    {
        candidate = TrimReference(candidate.Trim());
        if (File.Exists(candidate) || Directory.Exists(candidate)) return Path.GetFullPath(candidate);

        // Strip only recognizable prose suffixes, never shorten a missing file to its parent.
        var suffix = Regex.Match(candidate, @"(?:[，,；;]\s*(?:帮我|请|读取|查看|访问|看看|找|搜索)|\s+(?:的内容|里面|帮我|请|读取|查看|访问|看看)|的内容$)");
        return suffix.Success ? candidate[..suffix.Index].TrimEnd() : candidate;
    }

    private static string TrimReference(string value) => value.Trim().TrimEnd(
        '.', ',', ';', ':', '!', '?', ')', ']', '}', '。', '，', '；', '：', '！', '？', '）', '】', '》');

    private static async Task<ResourceReadResult> ReadPathAsync(string path, CancellationToken cancellationToken)
    {
        if (Directory.Exists(path)) return await ReadDirectoryAsync(path, cancellationToken);
        if (!File.Exists(path)) return ResourceReadResult.Failure(path, "找不到这个文件或文件夹。");

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".doc" or ".docx" or ".pdf" or ".xlsx")
        {
            var batch = await DocumentTaskService.ScanFilesAsync([path], null, cancellationToken);
            var notices = string.Join("\n", batch.Notices);
            return batch.Sources.Count == 0 ? ResourceReadResult.Failure(path, notices) :
                ResourceReadResult.Success(path, batch.Sources[0].Text + (notices.Length > 0 ? "\n[读取说明]\n" + notices : string.Empty));
        }
        if (IsUnsupportedBinaryExtension(extension))
        {
            var info = new FileInfo(path);
            return ResourceReadResult.Failure(path, $"文件存在，大小 {FormatBytes(info.Length)}，但当前不能解析这种二进制格式（{extension}）。");
        }

        return await ReadTextFileAsync(path, cancellationToken);
    }

    private static Task<ResourceReadResult> ReadDirectoryAsync(string path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = new DirectoryInfo(path);
        var entries = directory.EnumerateFileSystemInfos()
            .OrderByDescending(entry => entry is DirectoryInfo)
            .ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxDirectoryEntries + 1)
            .ToArray();
        var truncated = entries.Length > MaxDirectoryEntries;
        var builder = new StringBuilder();
        foreach (var entry in entries.Take(MaxDirectoryEntries))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry is DirectoryInfo)
            {
                builder.AppendLine($"[文件夹] {entry.Name}");
            }
            else if (entry is FileInfo file)
            {
                builder.AppendLine($"[文件] {file.Name} ({FormatBytes(file.Length)}, {file.LastWriteTime:yyyy-MM-dd HH:mm})");
            }
        }
        if (truncated) builder.AppendLine($"[仅显示前 {MaxDirectoryEntries} 项]");
        return ResourceReadResult.Success(path, builder.ToString().TrimEnd());
    }, cancellationToken);

    private static async Task<ResourceReadResult> ReadTextFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var readLength = (int)Math.Min(stream.Length, MaxDownloadBytes);
        var bytes = new byte[readLength];
        var offset = 0;
        while (offset < readLength)
        {
            var count = await stream.ReadAsync(bytes.AsMemory(offset, readLength - offset), cancellationToken);
            if (count == 0) break;
            offset += count;
        }

        var content = DecodeText(bytes.AsSpan(0, offset));
        if (LooksBinary(content))
        {
            return ResourceReadResult.Failure(path, $"文件存在，大小 {FormatBytes(stream.Length)}，但内容看起来是二进制数据。");
        }

        var truncated = stream.Length > MaxDownloadBytes || content.Length > MaxCharactersPerResource;
        content = Truncate(content, MaxCharactersPerResource);
        if (truncated) content += "\n[文件内容已截断]";
        return ResourceReadResult.Success(path, content);
    }

    private static Task<ResourceReadResult> ReadDocxAsync(string path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var archive = ZipFile.OpenRead(path);
        var entry = archive.GetEntry("word/document.xml");
        if (entry is null) return ResourceReadResult.Failure(path, "这个 DOCX 中没有找到正文。");
        using var stream = entry.Open();
        var document = XDocument.Load(stream, LoadOptions.None);
        XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var paragraphs = document.Descendants(word + "p")
            .Select(paragraph => string.Concat(paragraph.Descendants(word + "t").Select(text => text.Value)))
            .Where(text => !string.IsNullOrWhiteSpace(text));
        var content = Truncate(string.Join(Environment.NewLine, paragraphs), MaxCharactersPerResource);
        return content.Length == 0
            ? ResourceReadResult.Failure(path, "这个 DOCX 没有可读取的文字正文。")
            : ResourceReadResult.Success(path, content);
    }, cancellationToken);

    private async Task<ResourceReadResult> ReadUrlAsync(
        string value,
        string userInput,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return ResourceReadResult.Failure(value, "网址格式无效，只支持 http 和 https。");
        }

        var explore = ShouldExploreWebsite(userInput);
        var firstPage = await ReadPageAsync(uri, explore, progress, cancellationToken);
        var pages = new List<WebPageResult> { firstPage };
        if (explore)
        {
            var links = SelectContentLinks(firstPage, userInput, 2);
            foreach (var link in links)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report($"正在查看站内页面：{Truncate(link.Text, 28)}");
                try
                {
                    pages.Add(await ReadPageAsync(link.Uri, false, progress, cancellationToken));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // One broken child page should not discard the useful pages already read.
                }
            }
        }

        var builder = new StringBuilder();
        builder.AppendLine($"已查看 {pages.Count} 个网页页面。");
        foreach (var page in pages)
        {
            builder.AppendLine();
            builder.AppendLine($"[页面: {page.Title}] {page.Uri.AbsoluteUri}");
            builder.AppendLine(Truncate(page.Content, 30_000));
        }
        return ResourceReadResult.Success(firstPage.Uri.AbsoluteUri, builder.ToString().TrimEnd());
    }

    private async Task<WebPageResult> ReadPageAsync(
        Uri initialUri,
        bool forceDynamicRender,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        var current = initialUri;
        for (var redirect = 0; redirect <= MaxRedirects; redirect++)
        {
            await EnsurePublicUriAsync(current, cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.UserAgent.ParseAdd("XiaoQiangPet/2.5 (+desktop-pet)");
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (IsRedirect(response.StatusCode))
            {
                if (redirect == MaxRedirects || response.Headers.Location is null)
                {
                    throw new InvalidOperationException("网页重定向次数过多。");
                }
                current = response.Headers.Location.IsAbsoluteUri
                    ? response.Headers.Location
                    : new Uri(current, response.Headers.Location);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"网页返回 {(int)response.StatusCode} {response.ReasonPhrase}。");
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? string.Empty;
            if (!IsTextContentType(mediaType))
            {
                var contentType = string.IsNullOrEmpty(mediaType) ? "非文本内容" : mediaType;
                throw new InvalidDataException($"网址可以访问，但返回的是 {contentType}，当前不能解析。");
            }

            var bytes = await ReadLimitedContentAsync(response.Content, cancellationToken);
            var encoding = ResolveEncoding(response.Content.Headers.ContentType?.CharSet);
            var rawContent = encoding.GetString(bytes.Data);
            var isHtml = mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) ||
                         rawContent.Contains("<html", StringComparison.OrdinalIgnoreCase);
            IReadOnlyList<WebLink> links = isHtml ? ExtractLinks(rawContent, current) : Array.Empty<WebLink>();
            var content = isHtml ? ExtractHtmlText(rawContent) : rawContent;

            if (isHtml && _edgePageReader.IsAvailable &&
                (forceDynamicRender || LooksLikeDynamicShell(rawContent, content)))
            {
                progress?.Report("正在渲染动态网页内容……");
                var renderedHtml = await _webViewPageReader.TryRenderAsync(current, cancellationToken) ??
                                   await _edgePageReader.TryRenderAsync(current, cancellationToken);
                if (!string.IsNullOrWhiteSpace(renderedHtml))
                {
                    var renderedText = ExtractHtmlText(renderedHtml);
                    if (renderedText.Length >= Math.Max(250, content.Length * 0.7)) content = renderedText;
                    links = MergeLinks(links, ExtractLinks(renderedHtml, current));
                }
            }

            content = Truncate(content.Trim(), MaxCharactersPerResource);
            if (bytes.Truncated) content += "\n[网页内容已截断]";
            if (content.Length == 0) throw new InvalidDataException("网页可以访问，但没有提取到可读正文。");

            var title = ExtractTitle(rawContent);
            if (string.IsNullOrWhiteSpace(title)) title = current.Host;
            return new WebPageResult(current, title, content, links);
        }

        throw new InvalidOperationException("网页访问失败。");
    }

    private static bool ShouldExploreWebsite(string input) => Regex.IsMatch(
        input,
        @"里面|其中|详细|内容|继续|深入|具体|页面|文章|新闻|产品|服务|价格|下一页|链接",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool LooksLikeDynamicShell(string html, string extractedText) =>
        extractedText.Length < 1_500 ||
        html.Contains("__NEXT_DATA__", StringComparison.OrdinalIgnoreCase) ||
        html.Contains("__NUXT__", StringComparison.OrdinalIgnoreCase) ||
        html.Contains("data-reactroot", StringComparison.OrdinalIgnoreCase) ||
        Regex.IsMatch(html, @"id\s*=\s*['""](?:root|app)['""]", RegexOptions.IgnoreCase);

    private static IReadOnlyList<WebLink> SelectContentLinks(WebPageResult page, string input, int count)
    {
        var terms = ExtractWebTerms(input);
        return page.Links
            .Where(link => string.Equals(link.Uri.Host, page.Uri.Host, StringComparison.OrdinalIgnoreCase))
            .Where(IsLikelyContentLink)
            .Select(link => new
            {
                Link = link,
                Score = ScoreLink(link, terms)
            })
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Link.Text.Length)
            .Select(item => item.Link)
            .DistinctBy(link => link.Uri.AbsoluteUri, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .ToArray();
    }

    private static IReadOnlyList<string> ExtractWebTerms(string input)
    {
        var value = UrlRegex.Replace(input, " ");
        value = Regex.Replace(
            value,
            @"帮我|请|打开|访问|查看|看看|网页|网站|网址|链接|里面|其中|详细|内容|继续|深入|具体|页面|一下|这个|中的|站内",
            " ",
            RegexOptions.IgnoreCase);
        return Regex.Split(value, @"[\s,，。；;、:：的和与]+")
            .Select(term => term.Trim())
            .Where(term => term.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static int ScoreLink(WebLink link, IReadOnlyList<string> terms)
    {
        var score = Math.Min(link.Text.Length, 24) + Math.Min(link.Uri.AbsolutePath.Count(character => character == '/'), 4) * 2;
        foreach (var term in terms)
        {
            if (link.Text.Contains(term, StringComparison.OrdinalIgnoreCase)) score += 60;
            if (link.Uri.AbsolutePath.Contains(term, StringComparison.OrdinalIgnoreCase)) score += 35;
        }
        return score;
    }

    private static bool IsLikelyContentLink(WebLink link)
    {
        if (link.Uri.AbsolutePath is "" or "/") return false;
        if (Regex.IsMatch(link.Uri.AbsolutePath, @"\.(png|jpe?g|gif|webp|svg|css|js|zip|rar|7z|pdf|mp3|mp4)$", RegexOptions.IgnoreCase))
            return false;
        var combined = link.Text + " " + link.Uri.AbsolutePath;
        return !Regex.IsMatch(
            combined,
            @"登录|注册|退出|隐私|条款|cookie|login|sign.?in|sign.?up|logout|privacy|terms",
            RegexOptions.IgnoreCase);
    }

    private static IReadOnlyList<WebLink> ExtractLinks(string html, Uri baseUri)
    {
        var links = new List<WebLink>();
        foreach (Match match in AnchorRegex.Matches(html))
        {
            var href = WebUtility.HtmlDecode(match.Groups["href"].Value.Trim());
            if (href.Length == 0 || href.StartsWith('#') || href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
                href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || href.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!Uri.TryCreate(baseUri, href, out var uri) || uri.Scheme is not ("http" or "https")) continue;
            var builder = new UriBuilder(uri) { Fragment = string.Empty };
            var text = ExtractHtmlText(match.Groups["text"].Value);
            if (string.IsNullOrWhiteSpace(text)) text = builder.Uri.Segments.LastOrDefault()?.Trim('/') ?? builder.Uri.Host;
            links.Add(new WebLink(builder.Uri, Truncate(text, 120)));
        }
        return links
            .DistinctBy(link => link.Uri.AbsoluteUri, StringComparer.OrdinalIgnoreCase)
            .Take(250)
            .ToArray();
    }

    private static IReadOnlyList<WebLink> MergeLinks(
        IReadOnlyList<WebLink> first,
        IReadOnlyList<WebLink> second) => first
        .Concat(second)
        .DistinctBy(link => link.Uri.AbsoluteUri, StringComparer.OrdinalIgnoreCase)
        .Take(250)
        .ToArray();

    private static string ExtractTitle(string html)
    {
        var match = Regex.Match(html, @"<title\b[^>]*>(?<title>[\s\S]*?)</title>", RegexOptions.IgnoreCase);
        return match.Success ? Truncate(ExtractHtmlText(match.Groups["title"].Value), 160) : string.Empty;
    }

    private static async Task EnsurePublicUriAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri.IsLoopback || uri.HostNameType == UriHostNameType.Unknown)
        {
            throw new InvalidOperationException("不允许访问本机或无效地址。");
        }

        var addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken);
        if (addresses.Length == 0 || addresses.Any(IsPrivateAddress))
        {
            throw new InvalidOperationException("不允许访问本机、局域网或保留地址。");
        }
    }

    private static bool IsPrivateAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast)
        {
            return true;
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC;
        }

        var octets = address.GetAddressBytes();
        return octets[0] is 0 or 10 or 127 or >= 224 ||
               octets[0] == 169 && octets[1] == 254 ||
               octets[0] == 172 && octets[1] is >= 16 and <= 31 ||
               octets[0] == 192 && octets[1] == 168 ||
               octets[0] == 100 && octets[1] is >= 64 and <= 127;
    }

    private static async Task<LimitedBytes> ReadLimitedContentAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > MaxDownloadBytes)
        {
            throw new InvalidOperationException($"网页内容超过 {FormatBytes(MaxDownloadBytes)} 限制。");
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var memory = new MemoryStream();
        var buffer = new byte[64 * 1024];
        var truncated = false;
        while (memory.Length <= MaxDownloadBytes)
        {
            var count = await stream.ReadAsync(buffer, cancellationToken);
            if (count == 0) break;
            var remaining = MaxDownloadBytes - (int)memory.Length;
            if (count > remaining)
            {
                memory.Write(buffer, 0, remaining);
                truncated = true;
                break;
            }
            memory.Write(buffer, 0, count);
        }
        return new LimitedBytes(memory.ToArray(), truncated);
    }

    private static string ExtractHtmlText(string html)
    {
        html = Regex.Replace(html, @"<!--[\s\S]*?-->", string.Empty);
        html = HtmlNoiseRegex.Replace(html, string.Empty);
        html = Regex.Replace(html, @"<(br|/p|/div|/li|/h[1-6]|/tr)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        html = HtmlTagRegex.Replace(html, " ");
        html = WebUtility.HtmlDecode(html);
        html = ExcessWhitespaceRegex.Replace(html, " ");
        return ExcessLinesRegex.Replace(html, "\n\n").Trim();
    }

    private static Encoding ResolveEncoding(string? charset)
    {
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try { return Encoding.GetEncoding(charset.Trim('"', '\'')); }
            catch { }
        }
        return Encoding.UTF8;
    }

    private static string DecodeText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes[3..]);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(936).GetString(bytes); }
    }

    private static bool LooksBinary(string content)
    {
        if (content.Length == 0) return false;
        var sample = content.AsSpan(0, Math.Min(content.Length, 4096));
        var controls = 0;
        foreach (var character in sample)
        {
            if (character == '\0') return true;
            if (char.IsControl(character) && character is not ('\r' or '\n' or '\t')) controls++;
        }
        return controls > sample.Length / 20;
    }

    private static bool IsUnsupportedBinaryExtension(string extension) => extension is
        ".exe" or ".dll" or ".bin" or ".zip" or ".7z" or ".rar" or ".pdf" or
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or
        ".mp3" or ".wav" or ".flac" or ".mp4" or ".avi" or ".mkv" or
        ".xlsx" or ".xls" or ".pptx" or ".ppt" or ".pfx" or ".p12" or ".pem" or ".key";

    private static bool IsTextContentType(string mediaType) => string.IsNullOrEmpty(mediaType) ||
        mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
        mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
        mediaType.Contains("xml", StringComparison.OrdinalIgnoreCase) ||
        mediaType.Contains("javascript", StringComparison.OrdinalIgnoreCase);

    private static bool IsRedirect(HttpStatusCode statusCode) => (int)statusCode is 301 or 302 or 303 or 307 or 308;

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(18) };
    }

    public void Dispose() => _webViewPageReader.Dispose();

    private static string FriendlyError(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "没有读取权限。",
        IOException => "文件或网页暂时无法读取。",
        HttpRequestException => ex.Message.StartsWith("网页返回", StringComparison.Ordinal)
            ? ex.Message
            : "网页连接失败。",
        TaskCanceledException => "访问超时。",
        InvalidDataException => ex.Message,
        _ => ex.Message
    };

    private static string Truncate(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];

    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / 1024d / 1024d:0.##} MB",
        >= 1024 => $"{bytes / 1024d:0.##} KB",
        _ => $"{bytes} B"
    };

    private enum ResourceKind { Path, Url }

    private sealed record WebPageResult(
        Uri Uri,
        string Title,
        string Content,
        IReadOnlyList<WebLink> Links);

    private sealed record WebLink(Uri Uri, string Text);

    private sealed record ResourceReference(ResourceKind Kind, string Value)
    {
        public string DisplayName => Value;
    }

    private sealed record ResourceReadResult(bool Succeeded, string Source, string Content, string? Error)
    {
        public static ResourceReadResult Success(string source, string content) => new(true, source, content, null);
        public static ResourceReadResult Failure(string source, string error) => new(false, source, string.Empty, error);

        public string ToPromptSection() => Succeeded
            ? $"[资料来源: {Source}]\n{Content}"
            : $"[资料读取失败: {Source}]\n{Error}";
    }

    private sealed record LimitedBytes(byte[] Data, bool Truncated);
}

public sealed record ChatResourceResult(
    string Context,
    int ReferenceCount,
    int SucceededCount,
    int FailedCount,
    string Status)
{
    public static ChatResourceResult Empty { get; } = new(string.Empty, 0, 0, 0, "未发现资源");
}
