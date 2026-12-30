using System.Text.Json;
using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>Local, user-supplied port labels; no storage contents are persisted.</summary>
public sealed class PortLayoutStore(string path)
{
    public Dictionary<string, PortAssignment> Load()
    {
        if (!File.Exists(path))
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }

        var saved = JsonSerializer.Deserialize<Dictionary<string, PortAssignment?>>(File.ReadAllText(path))
            ?? throw new InvalidDataException("The port layout is empty.");
        var result = new Dictionary<string, PortAssignment>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, assignment) in saved)
        {
            if (assignment is null || !Enum.IsDefined(assignment.Location) || assignment.Label is null
                || assignment.Label.Length > 80)
            {
                throw new InvalidDataException("The port layout contains an invalid label or location.");
            }

            result[key] = assignment;
        }

        return result;
    }

    public void Save(IReadOnlyDictionary<string, PortAssignment> assignments) => WholeFile.Write(path, JsonSerializer.Serialize(assignments));
}

internal static class WholeFile
{
    /// <summary>Replaces a file in one step, so that a crash or a full disk can't leave half of it behind.</summary>
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, text);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
