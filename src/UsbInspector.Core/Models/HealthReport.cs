namespace UsbInspector.Core.Models;

public enum FindingSeverity
{
    /// <summary>Works, but could be better.</summary>
    Tip,

    /// <summary>Works in a reduced way.</summary>
    Warning,

    /// <summary>Does not work.</summary>
    Problem,
}

/// <summary>Something worth the user's attention, with what it means and what to do next.</summary>
public sealed class Finding
{
    public required FindingSeverity Severity { get; init; }
    public required string Title { get; init; }
    public required string Explanation { get; init; }
    public required string NextStep { get; init; }

    /// <summary>The device or port the finding is about, when it is about one.</summary>
    public UsbNode? Node { get; init; }

    public bool IsProblem => Severity == FindingSeverity.Problem;
    public bool IsWarning => Severity == FindingSeverity.Warning;
    public bool IsTip => Severity == FindingSeverity.Tip;
}

/// <summary>One kind of check and what it found. An empty list means the check passed.</summary>
public sealed record HealthCheck(string Name, string PassedText, IReadOnlyList<Finding> Findings)
{
    public bool Passed => Findings.Count == 0;
    public bool Failed => !Passed;

    /// <summary>The outcome in one line.</summary>
    public string Result => Findings.Count switch
    {
        0 => PassedText,
        1 => Findings[0].Title + ".",
        _ => $"{Findings.Count} findings.",
    };
}

public sealed record HealthReport(IReadOnlyList<HealthCheck> Checks)
{
    /// <summary>Everything found, most serious first.</summary>
    public List<Finding> Findings { get; } =
        Checks.SelectMany(c => c.Findings).OrderByDescending(f => f.Severity).ToList();

    /// <summary>Findings that mean something is not working as it should. Tips are not counted.</summary>
    public int IssueCount => Findings.Count(f => f.Severity != FindingSeverity.Tip);

    public IEnumerable<Finding> For(IEnumerable<UsbNode> nodes)
    {
        var set = nodes.ToHashSet();
        return Findings.Where(f => f.Node is not null && set.Contains(f.Node));
    }
}
