using System.IO;
using System.Text.Json;
using XiaoQiangPet.Models;

namespace XiaoQiangPet.Services;

public sealed class SettingsService
{
    private readonly string _directory;
    private readonly object _saveGate = new();
    private string? _pendingJson;
    private Task? _writer;

    public SettingsService()
    {
        _directory = Environment.GetEnvironmentVariable("XIAOQIANG_DATA_DIR") ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XiaoQiangPet");
    }

    private string FilePath => Path.Combine(_directory, "settings.json");

    public AppData Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppData();
            var json = File.ReadAllText(FilePath);
            var data = JsonSerializer.Deserialize<AppData>(json) ?? new AppData();
            data.Normalize();
            return data;
        }
        catch
        {
            return new AppData();
        }
    }

    public void Save(AppSettings settings, PetSnapshot pet, PetProfile profile, BehaviorPreferences behavior)
        => SaveAsync(settings, pet, profile, behavior).GetAwaiter().GetResult();

    public Task SaveAsync(AppSettings settings, PetSnapshot pet, PetProfile profile, BehaviorPreferences behavior)
    {
        // Capture mutable UI-owned models before handing disk work to the worker.
        string json;
        try
        {
            json = JsonSerializer.Serialize(
                new AppData { SchemaVersion = 3, Settings = settings, Pet = pet, Profile = profile, Behavior = behavior },
                new JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception exception)
        {
            PetRuntimeDiagnostics.Record($"save-snapshot-failed={exception.GetType().Name}");
            return Task.CompletedTask;
        }
        lock (_saveGate)
        {
            _pendingJson = json;
            return _writer ??= Task.Run(DrainSavesAsync);
        }
    }

    private async Task DrainSavesAsync()
    {
        while (true)
        {
            string json;
            lock (_saveGate)
            {
                if (_pendingJson is null)
                {
                    _writer = null;
                    return;
                }
                json = _pendingJson;
                _pendingJson = null;
            }
            var started = System.Diagnostics.Stopwatch.StartNew();
            await WriteSnapshotAsync(json).ConfigureAwait(false);
            if (started.ElapsedMilliseconds > 100)
                PetRuntimeDiagnostics.Record($"save-ms={started.ElapsedMilliseconds}");
        }
    }

    private async Task WriteSnapshotAsync(string json)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            var temporary = FilePath + ".tmp";
            await File.WriteAllTextAsync(temporary, json).ConfigureAwait(false);
            File.Move(temporary, FilePath, true);
        }
        catch (Exception exception)
        {
            PetRuntimeDiagnostics.Record($"save-failed={exception.GetType().Name}");
        }
    }

}

public sealed class AppData
{
    public int SchemaVersion { get; set; } = 3;
    public AppSettings Settings { get; set; } = new();
    public PetSnapshot Pet { get; set; } = new();
    public PetProfile Profile { get; set; } = new();
    public BehaviorPreferences Behavior { get; set; } = new();

    public void Normalize()
    {
        SchemaVersion = 3;
        Settings ??= new AppSettings();
        Pet ??= new PetSnapshot();
        Profile ??= new PetProfile();
        Behavior ??= new BehaviorPreferences();
        Settings.Normalize();
        Settings.SkinId = PetSkinService.NormalizeSkinId(Settings.SkinId);
        Pet.Normalize();
        Profile.Normalize();
        Behavior.Normalize();
    }
}
