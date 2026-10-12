using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace XiaoQiangPet.Services;

public sealed class AliyunNlsSpeechService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private readonly object _tokenLock = new();
    private string? _cachedToken;
    private DateTimeOffset _tokenExpireAt = DateTimeOffset.MinValue;

    public async Task<string> RecognizePcmAsync(
        string appKey,
        string accessKeyId,
        string accessKeySecret,
        byte[] pcm16kMono,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(appKey))
            throw new AliyunSpeechException("请先在设置中填写阿里云 AppKey。");
        if (string.IsNullOrWhiteSpace(accessKeyId) || string.IsNullOrWhiteSpace(accessKeySecret))
            throw new AliyunSpeechException("请先在设置中填写阿里云 AccessKey ID 和 AccessKey Secret。");
        if (pcm16kMono.Length < 3200)
            throw new AliyunSpeechException("录音太短，请再说久一点。");

        var token = await GetTokenAsync(accessKeyId.Trim(), accessKeySecret.Trim(), cancellationToken).ConfigureAwait(false);
        var url =
            "https://nls-gateway-cn-shanghai.aliyuncs.com/stream/v1/asr" +
            $"?appkey={Uri.EscapeDataString(appKey.Trim())}" +
            "&format=pcm&sample_rate=16000" +
            "&enable_punctuation_prediction=true" +
            "&enable_inverse_text_normalization=true" +
            "&enable_voice_detection=false";

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.TryAddWithoutValidation("X-NLS-Token", token);
        request.Content = new ByteArrayContent(pcm16kMono);
        request.Content.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");

        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var root = document.RootElement;
        var status = root.TryGetProperty("status", out var statusNode) && statusNode.TryGetInt32(out var statusValue)
            ? statusValue
            : (int)response.StatusCode;

        // Aliyun success status is 20000000
        if (status != 20000000)
        {
            var message = root.TryGetProperty("message", out var messageNode)
                ? messageNode.GetString()
                : body;
            VoiceLog.Write($"阿里云识别失败 status={status}");
            throw new AliyunSpeechException($"阿里云识别失败：{message}");
        }

        var text = root.TryGetProperty("result", out var resultNode)
            ? resultNode.GetString()?.Trim() ?? string.Empty
            : string.Empty;
        VoiceLog.Write(text.Length == 0
            ? "阿里云识别完成，但没有文本。"
            : $"阿里云识别完成。长度={text.Length}");
        return text;
    }

    private async Task<string> GetTokenAsync(string accessKeyId, string accessKeySecret, CancellationToken cancellationToken)
    {
        lock (_tokenLock)
        {
            if (_cachedToken is not null && DateTimeOffset.UtcNow < _tokenExpireAt.AddMinutes(-30))
            {
                return _cachedToken;
            }
        }

        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["AccessKeyId"] = accessKeyId,
            ["Action"] = "CreateToken",
            ["Format"] = "JSON",
            ["RegionId"] = "cn-shanghai",
            ["SignatureMethod"] = "HMAC-SHA1",
            ["SignatureNonce"] = Guid.NewGuid().ToString("N"),
            ["SignatureVersion"] = "1.0",
            ["Timestamp"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
            ["Version"] = "2019-02-28"
        };

        var canonicalized = string.Join("&", parameters.Select(pair =>
            $"{PercentEncode(pair.Key)}={PercentEncode(pair.Value)}"));
        var stringToSign = $"GET&{PercentEncode("/")}&{PercentEncode(canonicalized)}";
        var signature = Sign(stringToSign, accessKeySecret + "&");
        var url = "https://nls-meta.cn-shanghai.aliyuncs.com/?" + canonicalized +
                  "&Signature=" + PercentEncode(signature);

        using var response = await Http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            VoiceLog.Write($"阿里云 Token 获取失败 HTTP={(int)response.StatusCode}");
            throw new AliyunSpeechException($"获取阿里云 Token 失败：{TrimError(body)}");
        }

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("Token", out var tokenNode) ||
            !tokenNode.TryGetProperty("Id", out var idNode))
        {
            throw new AliyunSpeechException($"获取阿里云 Token 失败：{TrimError(body)}");
        }

        var token = idNode.GetString() ?? throw new AliyunSpeechException("阿里云 Token 为空。");
        var expireUnix = tokenNode.TryGetProperty("ExpireTime", out var expireNode) && expireNode.TryGetInt64(out var expireValue)
            ? expireValue
            : DateTimeOffset.UtcNow.AddHours(24).ToUnixTimeSeconds();

        lock (_tokenLock)
        {
            _cachedToken = token;
            _tokenExpireAt = DateTimeOffset.FromUnixTimeSeconds(expireUnix);
        }

        VoiceLog.Write("阿里云 Token 已刷新。");
        return token;
    }

    private static string Sign(string stringToSign, string key)
    {
        using var hmac = new HMACSHA1(Encoding.UTF8.GetBytes(key));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign)));
    }

    private static string PercentEncode(string value) =>
        Uri.EscapeDataString(value)
            .Replace("+", "%20", StringComparison.Ordinal)
            .Replace("*", "%2A", StringComparison.Ordinal)
            .Replace("%7E", "~", StringComparison.Ordinal);

    private static string TrimError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("Message", out var message))
            {
                return message.GetString() ?? body;
            }
        }
        catch
        {
            // Fall through.
        }

        return body.Length <= 180 ? body : body[..180];
    }
}

public sealed class AliyunSpeechException(string message, Exception? innerException = null)
    : Exception(message, innerException);
