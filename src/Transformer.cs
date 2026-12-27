using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.SettingsManager;

public class PatchRequestPayload
{
    [JsonPropertyName("contents")]
    public string? Contents { get; set; }
}

public static class Transformer
{
    private const string Marker = "id=\"settings-manager\"";

    /// <summary>
    /// Called by File Transformation for files matching "index.html". Anything that is not a real
    /// HTML page (or already has the script) is returned exactly as received.
    /// </summary>
    public static string Inject(PatchRequestPayload payload)
    {
        string? original = payload.Contents;
        if (string.IsNullOrEmpty(original) || original.Contains(Marker, StringComparison.Ordinal))
        {
            return original!;
        }

        // First in the page and not deferred: the settings must be in place before Jellyfin reads them.
        string tag = "<script " + Marker + " src=\"../SettingsManager/client.js?v=" + typeof(Transformer).Module.ModuleVersionId.ToString("N") + "\"></script>";
        int index = original.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
        return index < 0 ? original : original.Insert(index + "<head>".Length, tag);
    }
}
