using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace XiaoQiangPet.Services;

internal sealed class EdgePageReader
{
    private static readonly string? ExecutablePath = FindExecutable();

    public bool IsAvailable => ExecutablePath is not null;

    public async Task<string?> TryRenderAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (ExecutablePath is null) return null;

        var profileDirectory = Path.Combine(
            Path.GetTempPath(),
            "XiaoQiangPet",
            "edge-profile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profileDirectory);

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ExecutablePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            }
        };
        process.StartInfo.ArgumentList.Add("--headless=new");
        process.StartInfo.ArgumentList.Add("--disable-gpu");
        process.StartInfo.ArgumentList.Add("--disable-extensions");
        process.StartInfo.ArgumentList.Add("--disable-sync");
        process.StartInfo.ArgumentList.Add("--disable-background-networking");
        process.StartInfo.ArgumentList.Add("--no-first-run");
        process.StartInfo.ArgumentList.Add("--no-default-browser-check");
        process.StartInfo.ArgumentList.Add("--incognito");
        process.StartInfo.ArgumentList.Add("--virtual-time-budget=7000");
        process.StartInfo.ArgumentList.Add("--dump-dom");
        process.StartInfo.ArgumentList.Add($"--user-data-dir={profileDirectory}");
        process.StartInfo.ArgumentList.Add(uri.AbsoluteUri);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var registration = timeout.Token.Register(() => TryKill(process));

        try
        {
            if (!process.Start()) return null;
            var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var output = await outputTask;
            await errorTask;
            return process.ExitCode == 0 && output.Contains("<html", StringComparison.OrdinalIgnoreCase)
                ? output
                : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            TryKill(process);
            try { Directory.Delete(profileDirectory, recursive: true); }
            catch { }
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (process.Id > 0 && !process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch { }
    }

    private static string? FindExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe",
                null,
                null) as string
        };
        return candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
    }
}
