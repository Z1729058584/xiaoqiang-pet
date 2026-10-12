using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed class ImageCreationService
{
    private readonly HttpClient _client;
    private readonly string _settingsPath;
    public ImageCreationService(HttpClient? client = null, string? root = null)
    {
        _client = client ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        root ??= Environment.GetEnvironmentVariable("XIAOQIANG_DATA_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XiaoQiangPet");
        _settingsPath = Path.Combine(root, "image-provider.json");
    }

    public ImageProviderSettings LoadSettings()
    {
        try
        {
            var value = JsonSerializer.Deserialize<ImageProviderSettings>(File.ReadAllText(_settingsPath)) ?? new();
            value.Normalize(); return value;
        }
        catch (FileNotFoundException) { return new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        { throw new InvalidDataException("图片服务配置无法读取，原文件未重置：" + ex.Message, ex); }
    }

    public void SaveSettings(ImageProviderSettings settings)
    {
        settings.Normalize(); ValidateSettings(settings, requireOutput: false);
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        var temp = _settingsPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, _settingsPath, true);
    }

    public async Task<ImageCreationResult> GenerateAsync(string apiKey, ImageProviderSettings settings, string userPrompt,
        string petName, string skinDescription, CancellationToken token)
    {
        ValidateSettings(settings, requireOutput: true);
        if (string.IsNullOrWhiteSpace(apiKey)) throw new InvalidOperationException("请配置图片服务 API Key。");
        var prompt = BuildPrompt(userPrompt, petName, skinDescription);
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.Endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                model = settings.Model,
                prompt,
                size = "1024x1024",
                n = 1,
                response_format = "b64_json"
            }), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        var body = await ReadLimitedAsync(response.Content, 48 * 1024 * 1024, timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            var message = TryReadError(body) ?? $"图片服务请求失败（HTTP {(int)response.StatusCode}）。";
            throw new InvalidOperationException(message.Length > 500 ? message[..500] : message);
        }
        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0 ||
            !data[0].TryGetProperty("b64_json", out var encoded) || encoded.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("图片服务没有返回 b64_json。请确认端点支持 OpenAI 兼容图片响应和 base64 输出。");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(encoded.GetString() ?? ""); }
        catch (FormatException ex) { throw new InvalidDataException("图片服务返回了无效的 base64 数据。", ex); }
        if (bytes.Length is < 32 or > 32 * 1024 * 1024) throw new InvalidDataException("生成图片大小异常，未保存。");
        var extension = DetectImage(bytes);
        Directory.CreateDirectory(settings.OutputDirectory);
        var safeName = string.Concat(petName.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        if (safeName.Length == 0) safeName = "pet";
        var path = Path.Combine(settings.OutputDirectory, $"{safeName}-美照-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}{extension}");
        var result = new ImageCreationResult(path, prompt, settings.Model, DateTimeOffset.Now);
        try
        {
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) await output.WriteAsync(bytes, token);
            await using var metadata = new FileStream(path + ".json", FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await JsonSerializer.SerializeAsync(metadata, result, new JsonSerializerOptions { WriteIndented = true }, token);
        }
        catch
        {
            try { if (File.Exists(path)) File.Delete(path); if (File.Exists(path + ".json")) File.Delete(path + ".json"); } catch { }
            throw;
        }
        return result;
    }

    public static string BuildPrompt(string userPrompt, string petName, string skinDescription)
    {
        var clean = string.Join(" ", (userPrompt ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length is < 1 or > 1000) throw new InvalidDataException("图片描述需为 1–1000 字。");
        var name = string.IsNullOrWhiteSpace(petName) ? "小强" : petName.Trim();
        return $"原创桌宠 IP 角色{name}。角色一致性：{skinDescription}。{clean}。主体清晰完整，面部和眼睛可辨认，画面自然，无文字、无水印、无额外肢体。";
    }

    private static void ValidateSettings(ImageProviderSettings settings, bool requireOutput)
    {
        settings.Normalize();
        if (!Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("图片服务端点必须是完整的 HTTPS 地址。");
        if (string.IsNullOrWhiteSpace(settings.Model)) throw new InvalidDataException("请填写图片模型名称。");
        if (requireOutput && (string.IsNullOrWhiteSpace(settings.OutputDirectory) || !Path.IsPathFullyQualified(settings.OutputDirectory)))
            throw new InvalidDataException("请选择完整的本地输出目录。");
    }

    private static string DetectImage(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ".png";
        if (bytes[0] == 0xFF && bytes[1] == 0xD8) return ".jpg";
        if (bytes.AsSpan().StartsWith("RIFF"u8) && bytes.AsSpan(8).StartsWith("WEBP"u8)) return ".webp";
        throw new InvalidDataException("返回内容不是受支持的 PNG、JPEG 或 WebP 图片，未保存。");
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpContent content, int max, CancellationToken token)
    {
        if (content.Headers.ContentLength > max) throw new InvalidDataException("图片服务响应超过 48 MB 限制。");
        await using var input = await content.ReadAsStreamAsync(token);
        using var output = new MemoryStream(); var buffer = new byte[81920]; int read;
        while ((read = await input.ReadAsync(buffer, token)) > 0)
        {
            if (output.Length + read > max) throw new InvalidDataException("图片服务响应超过 48 MB 限制。");
            await output.WriteAsync(buffer.AsMemory(0, read), token);
        }
        return output.ToArray();
    }

    private static string? TryReadError(byte[] body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.TryGetProperty("error", out var error))
                return error.ValueKind == JsonValueKind.String ? error.GetString() : error.TryGetProperty("message", out var message) ? message.GetString() : null;
        }
        catch (JsonException) { }
        return null;
    }
}
