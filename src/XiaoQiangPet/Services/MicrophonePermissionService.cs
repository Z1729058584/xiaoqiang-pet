using System.Diagnostics;
using Windows.Devices.Enumeration;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace XiaoQiangPet.Services;

public enum MicrophonePermissionState
{
    Allowed,
    Denied,
    UserPromptRequired,
    Unknown
}

public sealed record MicrophonePermissionResult(
    MicrophonePermissionState State,
    string Message,
    bool OpenedSettings);

public static class MicrophonePermissionService
{
    public static MicrophonePermissionState Check()
    {
        try
        {
            var capability = AppCapability.Create("microphone");
            return Map(capability.CheckAccess());
        }
        catch (Exception ex)
        {
            VoiceLog.Write("AppCapability 检查麦克风失败，改用 DeviceAccessInformation。", ex);
            return CheckDeviceAccess();
        }
    }

    public static async Task<MicrophonePermissionResult> RequestAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var capability = AppCapability.Create("microphone");
            var current = capability.CheckAccess();
            VoiceLog.Write($"麦克风权限当前状态：{current}");

            if (current is AppCapabilityAccessStatus.Allowed)
            {
                return new MicrophonePermissionResult(
                    MicrophonePermissionState.Allowed,
                    "麦克风权限已允许。",
                    false);
            }

            if (current is AppCapabilityAccessStatus.UserPromptRequired)
            {
                var requested = await capability.RequestAccessAsync().AsTask(cancellationToken).ConfigureAwait(false);
                VoiceLog.Write($"麦克风权限请求结果：{requested}");
                if (requested is AppCapabilityAccessStatus.Allowed)
                {
                    return new MicrophonePermissionResult(
                        MicrophonePermissionState.Allowed,
                        "已获得麦克风权限。",
                        false);
                }
            }

            // 未打包桌宠通常没有独立应用身份，系统不会弹经典权限框；
            // 需要引导用户打开“麦克风隐私”并开启“允许桌面应用访问麦克风”。
            OpenPrivacySettings();
            var afterOpen = Map(capability.CheckAccess());
            if (afterOpen is MicrophonePermissionState.Allowed)
            {
                return new MicrophonePermissionResult(
                    MicrophonePermissionState.Allowed,
                    "麦克风权限已允许。",
                    true);
            }

            return new MicrophonePermissionResult(
                MicrophonePermissionState.Denied,
                "已打开“麦克风隐私”设置。请开启麦克风访问，并允许桌面应用使用麦克风，然后回到这里再点一次“麦克风权限”或“开始听”。",
                true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            VoiceLog.Write("请求麦克风权限失败。", ex);
            try
            {
                OpenPrivacySettings();
            }
            catch
            {
                // Fall through with combined message.
            }

            return new MicrophonePermissionResult(
                MicrophonePermissionState.Unknown,
                $"无法在应用内直接申请权限：{ex.Message}。请到 Windows 设置 > 隐私和安全性 > 麦克风，开启麦克风并允许桌面应用访问。",
                true);
        }
    }

    public static void OpenPrivacySettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });
            VoiceLog.Write("已打开系统麦克风隐私设置。");
        }
        catch (Exception ex)
        {
            VoiceLog.Write("打开麦克风隐私设置失败。", ex);
            throw new InvalidOperationException($"打不开麦克风隐私设置：{ex.Message}", ex);
        }
    }

    public static string Describe(MicrophonePermissionState state) => state switch
    {
        MicrophonePermissionState.Allowed => "已允许",
        MicrophonePermissionState.Denied => "已拒绝 / 未开启桌面应用麦克风",
        MicrophonePermissionState.UserPromptRequired => "需要用户授权",
        _ => "未知（可点“麦克风权限”检查）"
    };

    private static MicrophonePermissionState CheckDeviceAccess()
    {
        try
        {
            var access = DeviceAccessInformation.CreateFromDeviceClass(DeviceClass.AudioCapture);
            return access.CurrentStatus switch
            {
                DeviceAccessStatus.Allowed => MicrophonePermissionState.Allowed,
                DeviceAccessStatus.DeniedByUser or DeviceAccessStatus.DeniedBySystem => MicrophonePermissionState.Denied,
                _ => MicrophonePermissionState.Unknown
            };
        }
        catch (Exception ex)
        {
            VoiceLog.Write("DeviceAccessInformation 检查麦克风失败。", ex);
            return MicrophonePermissionState.Unknown;
        }
    }

    private static MicrophonePermissionState Map(AppCapabilityAccessStatus status) => status switch
    {
        AppCapabilityAccessStatus.Allowed => MicrophonePermissionState.Allowed,
        AppCapabilityAccessStatus.DeniedByUser or AppCapabilityAccessStatus.DeniedBySystem => MicrophonePermissionState.Denied,
        AppCapabilityAccessStatus.UserPromptRequired => MicrophonePermissionState.UserPromptRequired,
        _ => MicrophonePermissionState.Unknown
    };
}
