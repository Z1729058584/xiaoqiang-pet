namespace XiaoQiangPet.Models;

public sealed class AppSettings
{
    public string SkinId { get; set; } = "xiaoqiang";
    public bool SoundEnabled { get; set; } = true;
    public double Volume { get; set; } = 0.45;
    public bool AlwaysOnTop { get; set; } = true;
    public bool MovementEnabled { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool AiChatEnabled { get; set; } = true;
    public bool VoiceEnabled { get; set; } = true;
    public bool VoiceSpeakEnabled { get; set; } = true;
    /// <summary>Prefer Alibaba Cloud NLS one-shot ASR when credentials are configured.</summary>
    public bool UseAliyunSpeech { get; set; } = true;
    public string AliyunSpeechAppKey { get; set; } = "TvPDeLcct4L5B7yS";

    public AppSettings Clone() => new()
    {
        SkinId = SkinId,
        SoundEnabled = SoundEnabled,
        Volume = Volume,
        AlwaysOnTop = AlwaysOnTop,
        MovementEnabled = MovementEnabled,
        StartWithWindows = StartWithWindows,
        AiChatEnabled = AiChatEnabled,
        VoiceEnabled = VoiceEnabled,
        VoiceSpeakEnabled = VoiceSpeakEnabled,
        UseAliyunSpeech = UseAliyunSpeech,
        AliyunSpeechAppKey = AliyunSpeechAppKey
    };

    public void Normalize()
    {
        SkinId = string.IsNullOrWhiteSpace(SkinId) ? "xiaoqiang" : SkinId.Trim();
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0, 1) : 0.45;
        AliyunSpeechAppKey = string.IsNullOrWhiteSpace(AliyunSpeechAppKey)
            ? "TvPDeLcct4L5B7yS"
            : AliyunSpeechAppKey.Trim();
    }
}
