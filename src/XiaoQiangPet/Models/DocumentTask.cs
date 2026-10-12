namespace XiaoQiangPet.Models;

public sealed record DocumentSegment(string Location, string Text);
public sealed record DocumentSource(string Id, string Path, string Text, string Sha256, IReadOnlyList<DocumentSegment>? Segments = null);
public sealed record DocumentBatch(string Root, IReadOnlyList<DocumentSource> Sources, IReadOnlyList<string> Notices);
public sealed record DocumentClaim(string Text, string SourceId, string Quote);
public sealed record DocumentAnswer(IReadOnlyList<DocumentClaim> Claims, string Unknown);

public sealed class DocumentTaskRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Goal { get; set; } = string.Empty;
    public string Root { get; set; } = string.Empty;
    public string OutputDirectory { get; set; } = string.Empty;
    public string State { get; set; } = "准备中";
    public string Error { get; set; } = string.Empty;
    public string Draft { get; set; } = string.Empty;
    public string ReportPath { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}
