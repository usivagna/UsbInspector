using UsbInspector.Core.Models;

namespace UsbInspector_App.ViewModels;

/// <summary>A single label/value pair shown in the inspector.</summary>
public sealed class DetailRow(string label, string? value, string? hint = null)
{
    public string Label { get; } = label;

    public string Value { get; } = string.IsNullOrWhiteSpace(value) ? "Not reported" : value;

    /// <summary>What the label means, shown on demand.</summary>
    public string? Hint { get; } = hint;

    public bool HasHint => !string.IsNullOrEmpty(Hint);

    /// <summary>Something the user should know about this value, always shown beneath it.</summary>
    public string? Note { get; init; }

    public bool HasNote => !string.IsNullOrEmpty(Note);

    /// <summary>When set, the value is a link that selects this item.</summary>
    public Selection? Target { get; init; }

    public bool IsLink => Target is not null;
    public bool IsText => Target is null;

    /// <summary>When set, the row is marked with this protocol's colour.</summary>
    public UsbProtocol Protocol { get; init; }

    public bool HasProtocol => Protocol != UsbProtocol.Unknown;
}

/// <summary>A titled group of rows in the inspector.</summary>
public sealed record DetailSection(string Title, IReadOnlyList<DetailRow> Rows);
