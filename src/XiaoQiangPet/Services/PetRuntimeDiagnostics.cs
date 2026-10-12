using System.IO;
using System.Threading.Channels;

namespace XiaoQiangPet.Services;

public static class PetRuntimeDiagnostics
{
    private static readonly Channel<string> Events = Channel.CreateBounded<string>(
        new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private static readonly Task Writer = Task.Run(WriteEventsAsync);

    // Only state names and timings belong here, never chat, file contents or credentials.
    public static void Record(string message) => Events.Writer.TryWrite($"{DateTime.UtcNow:O} {message}");

    private static async Task WriteEventsAsync()
    {
        var root = Environment.GetEnvironmentVariable("XIAOQIANG_DATA_DIR") ??
                   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XiaoQiangPet");
        var directory = Path.Combine(root, "logs");
        var path = Path.Combine(directory, "pet-runtime.log");
        await foreach (var entry in Events.Reader.ReadAllAsync())
        {
            try
            {
                Directory.CreateDirectory(directory);
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                    File.Move(path, path + ".previous", true);
                await File.AppendAllTextAsync(path, entry + Environment.NewLine).ConfigureAwait(false);
            }
            catch (Exception) { /* Diagnostics must never interrupt the pet. */ }
        }
    }
}
