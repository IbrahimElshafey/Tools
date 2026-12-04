namespace AlRajhiParser.Core;

/// <summary>The open/closed seam: a new output format is a new implementation, not a Core change.</summary>
public interface IReportRenderer
{
    Task<string> RenderAsync(ReportModel model, string outputPath, CancellationToken ct);
}
