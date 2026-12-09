using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LabArchive.Scene;

/// <summary>JSON persistence for <see cref="SceneDocument"/>.</summary>
public static class SceneSerializer
{
    public const string SchemaVersionProperty = "schemaVersion";

    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public static JsonSerializerOptions CreateOptions() => new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static string Serialize(SceneDocument document) =>
        JsonSerializer.Serialize(document, Options);

    public static SceneDocument Deserialize(string json)
    {
        SceneDocument document = JsonSerializer.Deserialize<SceneDocument>(json, Options)
            ?? throw new JsonException("The scene document is empty.");

        if (document.SchemaVersion > SceneDocument.CurrentSchemaVersion)
        {
            throw new JsonException(
                $"Scene schema version {document.SchemaVersion} is newer than supported version {SceneDocument.CurrentSchemaVersion}.");
        }

        return document;
    }

    public static void Save(string path, SceneDocument document) =>
        File.WriteAllText(path, Serialize(document), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    public static SceneDocument Load(string path) =>
        Deserialize(File.ReadAllText(path, Encoding.UTF8));
}
