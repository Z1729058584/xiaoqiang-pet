using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace XiaoQiangPet.Services;

public sealed class DesktopActionService
{
    private const int SwRestore = 9;
    private const int VkMenu = 0x12;
    private const int VkA = 0x41;
    private const int VkMediaNextTrack = 0xB0;
    private const int KeyEventKeyUp = 0x0002;

    public DesktopActionResult OpenWeChat()
    {
        if (TryActivateWeChatWindow())
        {
            return DesktopActionResult.Success("微信窗口找到了。");
        }

        var executable = FindWeChatExecutable();
        if (executable is null)
        {
            return DesktopActionResult.Failure("没找到微信。可以先手动打开一次。");
        }

        try
        {
            Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true });
            return DesktopActionResult.Success("微信启动中，稍等它露面。");
        }
        catch
        {
            return DesktopActionResult.Failure("微信启动失败了。");
        }
    }

    public DesktopActionResult StartWeChatScreenshot()
    {
        var openResult = OpenWeChat();
        if (!openResult.Succeeded) return openResult;

        try
        {
            Thread.Sleep(280);
            SendAltA();
            return DesktopActionResult.Success("微信截图工具叫出来了。");
        }
        catch
        {
            return DesktopActionResult.Failure("截图快捷键没发出去。");
        }
    }

    public DesktopActionResult NextMusic()
    {
        try
        {
            keybd_event(VkMediaNextTrack, 0, 0, UIntPtr.Zero);
            keybd_event(VkMediaNextTrack, 0, KeyEventKeyUp, UIntPtr.Zero);
            return DesktopActionResult.Success("下一首。");
        }
        catch
        {
            return DesktopActionResult.Failure("切歌失败了。");
        }
    }

    public DesktopActionResult CreateDesktopFolder()
    {
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var folder = NextAvailableFolder(desktop, "小强新建文件夹");
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{folder}\"") { UseShellExecute = true });
            return DesktopActionResult.Success($"文件夹建好了：{Path.GetFileName(folder)}");
        }
        catch
        {
            return DesktopActionResult.Failure("文件夹创建失败了。");
        }
    }

    private static string NextAvailableFolder(string parent, string baseName)
    {
        var candidate = Path.Combine(parent, baseName);
        if (!Directory.Exists(candidate) && !File.Exists(candidate)) return candidate;

        for (var index = 2; index < 1000; index++)
        {
            candidate = Path.Combine(parent, $"{baseName} {index}");
            if (!Directory.Exists(candidate) && !File.Exists(candidate)) return candidate;
        }

        return Path.Combine(parent, $"{baseName} {DateTime.Now:yyyyMMdd-HHmmss}");
    }

    private static void SendAltA()
    {
        keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
        keybd_event(VkA, 0, 0, UIntPtr.Zero);
        keybd_event(VkA, 0, KeyEventKeyUp, UIntPtr.Zero);
        keybd_event(VkMenu, 0, KeyEventKeyUp, UIntPtr.Zero);
    }

    private static bool TryActivateWeChatWindow()
    {
        var handle = IntPtr.Zero;
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (!IsLikelyWeChatProcess(process)) continue;
                handle = process.MainWindowHandle;
                if (handle != IntPtr.Zero) break;
            }
            catch
            {
                // Some system processes deny metadata access.
            }
        }

        if (handle == IntPtr.Zero)
        {
            handle = FindWindowByTitle(["微信", "WeChat"]);
        }

        if (handle == IntPtr.Zero) return false;
        ShowWindow(handle, SwRestore);
        SetForegroundWindow(handle);
        return true;
    }

    private static bool IsLikelyWeChatProcess(Process process)
    {
        var name = process.ProcessName;
        return name.Equals("WeChat", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Weixin", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("WeChat", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Weixin", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindWeChatExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tencent", "WeChat", "WeChat.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Tencent", "WeChat", "WeChat.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tencent", "WeChat", "WeChat.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Tencent", "WeChat", "WeChat.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "WeChat", "WeChat.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static IntPtr FindWindowByTitle(string[] titleParts)
    {
        var matched = IntPtr.Zero;
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle)) return true;
            var builder = new StringBuilder(256);
            GetWindowText(handle, builder, builder.Capacity);
            var title = builder.ToString();
            if (titleParts.Any(part => title.Contains(part, StringComparison.OrdinalIgnoreCase)))
            {
                matched = handle;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return matched;
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr handle, int command);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scanCode, int flags, UIntPtr extraInfo);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maxCount);

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr lParam);
}

public sealed record DesktopActionResult(bool Succeeded, string Message)
{
    public static DesktopActionResult Success(string message) => new(true, message);

    public static DesktopActionResult Failure(string message) => new(false, message);
}
