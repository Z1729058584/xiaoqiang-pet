namespace XiaoQiangPet.Models;

public sealed class ImageProviderSettings
{
    public string Endpoint { get; set; } = "";
    public string Model { get; set; } = "";
    public string OutputDirectory { get; set; } = "";
    public void Normalize()
    {
        Endpoint = Endpoint.Trim(); Model = Model.Trim(); OutputDirectory = OutputDirectory.Trim();
        if (Endpoint.Length > 500) Endpoint = "";
        if (Model.Length > 100) Model = "";
        if (OutputDirectory.Length > 1000) OutputDirectory = "";
    }
}

public sealed record ImageCreationResult(string Path, string Prompt, string Model, DateTimeOffset CreatedAt);

