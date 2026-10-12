using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace XiaoQiangPet.Services;

public sealed class ChatBrowserService
{
    private readonly Action<Uri> _launch;
    private string? _pendingPrefix;
    private DateTimeOffset _pendingAt;

    public void ResetSession() => _pendingPrefix = null;

    public static bool IsNonAction(string text) => Regex.IsMatch(text,
        @"不要|不用|无需|别(?:帮|替|给|去|用|打开|搜|查)|先不|暂不|取消|算了|如何|怎么(?:用|让|打开|搜|查)|能不能(?:打开|搜索)|能否支持|能做到吗|^(?:你)?(?:会|能|可以).*(?:吗|么)[?？]*$");

    public static bool HasBrowserIntent(string text) => !IsNonAction(text) && Regex.IsMatch(text,
        @"(?:浏览器|百度|必应|搜索结果页).*(?:搜|查|找|打开|弹出)|(?:搜|查|找|打开|弹出).*(?:浏览器|百度|必应|搜索结果页)|(?:打开|开启).*(?:https?://|www\.|网址|网站|链接)");

    public ChatBrowserService(Action<Uri>? launch = null)
    {
        _launch = launch ?? (uri =>
        {
            using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        });
    }

    public AgentToolExecution? TryExecute(string input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsNonAction(input)) { ResetSession(); return null; }
        var text = Regex.Replace(input.Trim(), @"^(?:(?:能不能帮我|可以帮我|请你|请|帮我|给我|替我|麻烦你|小强(?=[，,\s]|帮我|请|用|去|在|打开|搜|查))[，,\s]*)+", "");
        var pending = _pendingPrefix;
        ResetSession();
        if (pending is not null && DateTimeOffset.UtcNow - _pendingAt < TimeSpan.FromMinutes(2) &&
            text.Length is > 0 and <= 1000 && !Regex.IsMatch(text, @"[？?。\r\n]|^(?:读取|查看|帮|请|打开|关闭|我|你|在|访问|用|去|搜|查|浏览器)"))
            text = pending + text;
        var search = Regex.Match(text,
            @"^(?:(?:(?:打开|用|使用|去|在)\s*)?(?:默认)?(?<engine>浏览器|百度|必应)\s*(?:帮我|去|中|里|上)?\s*(?:搜索|搜一下|搜一搜|搜搜|搜|查询|查一下|查查)|(?:搜索|搜一下|搜一搜|搜搜|搜))\s*[:：]?\s*(?<query>.*)$");
        Uri? target = null;
        string name;
        if (search.Success)
        {
            var query = CleanTarget(search.Groups["query"].Value);
            if (query.Length == 0 || query is "这个" or "那个")
                return Ask(search.Groups["engine"].Value == "百度" ? "百度搜索 " : "浏览器搜索 ", "你想搜索什么关键词？");
            if (query.Length > 1000) return AgentToolExecution.Failure("浏览器搜索", "搜索词过长，请缩短后重试。");
            var engine = search.Groups["engine"].Value == "百度" ? "https://www.baidu.com/s?wd=" : "https://www.bing.com/search?q=";
            target = new Uri(engine + Uri.EscapeDataString(query));
            name = "浏览器搜索";
        }
        else
        {
            var open = Regex.Match(text,
                @"^(?:(?:用|在|使用)\s*(?:默认)?浏览器\s*)?打开\s*(?:(?:这个|一下|一个)?(?:网址|网站|链接)\s*[:：]?\s*)?(?<url>\S*)\s*$");
            if (!open.Success) return null;
            var url = CleanTarget(open.Groups["url"].Value);
            if (url.Length == 0 || url is "这个" or "那个") return Ask("打开 ", "你想打开哪个网址？请提供网址。");
            // Never pass file paths, custom protocols or arbitrary commands to the shell.
            if (!url.Contains('.') && !url.Contains("://")) return null;
            if (!url.Contains("://")) url = "https://" + url;
            if (!Uri.TryCreate(url, UriKind.Absolute, out target) ||
                target.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(target.Host) ||
                !string.IsNullOrEmpty(target.UserInfo) || Regex.IsMatch(url, @"[\s\\]"))
                return AgentToolExecution.Failure("打开网址", "请输入完整的 http/https 网址；不支持文件协议或带账号密码的网址。");
            name = "打开网址";
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            _launch(target);
            var message = $"已向默认浏览器提交{(name == "浏览器搜索" ? "搜索" : "打开")}请求：{target.AbsoluteUri}\n这不代表页面已加载，也未读取网页内容。";
            return new AgentToolExecution(name, true, true,
                System.Text.Json.JsonSerializer.Serialize(new { launched = true, page_verified = false, url = target.AbsoluteUri }),
                message, [new AgentEvidence("浏览器请求", name, target.AbsoluteUri)]);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            return AgentToolExecution.Failure(name, $"浏览器启动失败：{ex.Message}");
        }
    }

    private AgentToolExecution Ask(string prefix, string message)
    {
        _pendingPrefix = prefix;
        _pendingAt = DateTimeOffset.UtcNow;
        return AgentToolExecution.Failure("需要补充目标", message);
    }

    private static string CleanTarget(string value) => value.Trim().Trim('`', '"', '“', '”', '‘', '’', '<', '>').TrimEnd('。', '，');

    public AgentToolExecution ExecuteRequested(string arguments, string userInput, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasBrowserIntent(userInput))
            return AgentToolExecution.Failure("浏览器操作", "本轮没有明确的浏览器操作请求，未执行。");
        try
        {
            using var doc = JsonDocument.Parse(arguments);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            string Read(string key) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()! : string.Empty;
            var action = Read("action");
            var target = CleanTarget(Read("target"));
            if (action is not ("search" or "open"))
                return AgentToolExecution.Failure("浏览器操作", "浏览器工具动作无效。");
            if (target.Length > 0 && !userInput.Contains(target, StringComparison.OrdinalIgnoreCase))
                return AgentToolExecution.Failure("浏览器操作", "目标不是用户原话中的网址或关键词，请明确要打开或搜索的内容。");
            if (action == "search" && !Regex.IsMatch(userInput, @"搜|查|找") ||
                action == "open" && !Regex.IsMatch(userInput, @"打开|开启|弹出"))
                return AgentToolExecution.Failure("浏览器操作", "本轮没有授权这个动作。");
            var prefix = action == "open" ? "打开 " :
                Regex.IsMatch(userInput, @"百度.{0,6}(?:搜索|搜|查|找)") ? "百度搜索 " : "浏览器搜索 ";
            ResetSession();
            return TryExecute(prefix + target, cancellationToken) ?? AgentToolExecution.Failure("浏览器操作", "无法确定有效目标，请提供完整网址或搜索关键词。");
        }
        catch (JsonException)
        {
            return AgentToolExecution.Failure("浏览器操作", "浏览器工具参数不是有效 JSON。");
        }
    }
}
