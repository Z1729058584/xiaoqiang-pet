namespace XiaoQiangPet.Services;

public sealed record PetVoiceCommand(
    string Name,
    string[] Keywords,
    Func<Task<string>> ExecuteAsync,
    bool RequiresExactIntent = false);

public sealed record PetVoiceCommandMatch(PetVoiceCommand Command, double Confidence);

public sealed class PetCommandRouter
{
    private static readonly string[] Fillers = ["小强", "请", "帮我", "一下"];

    public PetVoiceCommandMatch? Match(string text, IReadOnlyList<PetVoiceCommand> commands)
    {
        var normalized = StripFillers(Normalize(text));
        if (normalized.Length == 0) return null;

        PetVoiceCommand? best = null;
        var bestScore = 0.0;
        foreach (var command in commands)
        {
            var score = Score(normalized, command);
            if (score > bestScore)
            {
                best = command;
                bestScore = score;
            }
        }

        if (best is null) return null;
        var threshold = best.RequiresExactIntent ? 0.76 : 0.48;
        if (bestScore < threshold)
        {
            VoiceLog.Write($"指令未达阈值：最佳={best.Name} 分数={bestScore:0.00} 阈值={threshold:0.00} 文本={normalized}");
            return null;
        }

        VoiceLog.Write($"指令匹配：{best.Name} 分数={bestScore:0.00} 文本={normalized}");
        return new PetVoiceCommandMatch(best, bestScore);
    }

    private static double Score(string normalized, PetVoiceCommand command)
    {
        if (command.Name == "后空翻")
        {
            if (new[] { "不要", "别", "停止", "不能", "没有", "怎么", "为什么", "什么是" }.Any(normalized.Contains)) return 0;
            var request = normalized;
            foreach (var prefix in new[] { "给我", "来一个", "来个", "表演一个", "表演个", "表演", "你能", "你会", "可以", "你" })
                if (request.StartsWith(prefix, StringComparison.Ordinal)) request = request[prefix.Length..];
            request = request.TrimEnd('吗', '吧', '呀', '啊');
            return command.Keywords.Any(keyword => Normalize(keyword) == request) ? 1 : 0;
        }
        var best = 0.0;
        foreach (var keyword in command.Keywords.Select(Normalize).Where(keyword => keyword.Length > 0))
        {
            if (normalized == keyword) best = Math.Max(best, 1.0);
            else if (normalized.Contains(keyword)) best = Math.Max(best, Math.Min(0.92, 0.58 + keyword.Length * 0.035));
            else if (keyword.Contains(normalized) && normalized.Length >= 2) best = Math.Max(best, 0.55);
        }

        return best;
    }

    private static string StripFillers(string normalized)
    {
        var result = normalized;
        foreach (var filler in Fillers)
        {
            var token = Normalize(filler);
            if (token.Length == 0) continue;
            result = result.Replace(token, string.Empty, StringComparison.Ordinal);
        }
        return result;
    }

    private static string Normalize(string text)
    {
        Span<char> buffer = stackalloc char[text.Length];
        var index = 0;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch) || char.IsSymbol(ch)) continue;
            buffer[index++] = char.ToLowerInvariant(ch);
        }
        return new string(buffer[..index]);
    }
}
