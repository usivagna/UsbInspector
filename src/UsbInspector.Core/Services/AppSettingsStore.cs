using System.Text.Json;
using System.Text.Json.Serialization;
using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>Keeps the user's choices in a file of their own.</summary>
public sealed class AppSettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>What was saved, or the defaults when there is nothing usable. Choices are quicker to make again than a damaged file is to repair.</summary>
    public AppSettings Load()
    {
        try
        {
            AppSettings? saved = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
            return saved is { KnownProblems: not null } && Enum.IsDefined(saved.NotificationLevel) ? saved : new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings) => WholeFile.Write(path, JsonSerializer.Serialize(settings, Options));
}
