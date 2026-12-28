using System.Text.Json;
using System.Text.Json.Serialization;
using UsbInspector.Core.Models;

namespace UsbInspector.Core.Services;

/// <summary>Saves a USB snapshot as JSON and opens it again, so one PC's USB setup can be inspected on another.</summary>
public static class SnapshotExporter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate, // the models' lists have no setters
        Converters = { new JsonStringEnumConverter(), new ByteArrayHexConverter() },
    };

    public static string ToJson(UsbSnapshot snapshot) => JsonSerializer.Serialize(snapshot, Options);

    /// <summary>Reads a snapshot back. Throws <see cref="InvalidDataException"/> with a readable message when it isn't one.</summary>
    public static UsbSnapshot FromJson(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(nameof(UsbSnapshot.HostControllers), out _)
                && document.RootElement.Deserialize<UsbSnapshot>(Options) is { } snapshot)
            {
                return snapshot;
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The file is damaged or isn't a USB Inspector snapshot.", ex);
        }

        throw new InvalidDataException("The file isn't a USB Inspector snapshot.");
    }

    /// <summary>Writes raw descriptor bytes as an uppercase hex string rather than base64.</summary>
    private sealed class ByteArrayHexConverter : JsonConverter<byte[]>
    {
        public override byte[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => Convert.FromHexString(reader.GetString() ?? string.Empty);

        public override void Write(Utf8JsonWriter writer, byte[] value, JsonSerializerOptions options)
            => writer.WriteStringValue(Convert.ToHexString(value));
    }
}
