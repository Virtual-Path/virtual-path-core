namespace VirtualPathCore.Models;

/// <summary>
/// One validation finding produced by plant / equipment library / scenario validators.
/// <paramref name="Code"/> is a stable machine-readable snake_case key and
/// <paramref name="Path"/> points at the offending field (JSON-style, e.g. <c>zones[0].lines[0].stations[1].id</c>).
/// </summary>
public sealed record ValidationIssue(string Code, string Path, string Message);
