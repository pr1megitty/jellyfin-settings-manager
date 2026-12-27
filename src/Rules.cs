using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.SettingsManager;

public class Rule
{
    public string Id { get; set; } = string.Empty;

    /// <summary>True: put back whenever it differs. False: set once, the user may change it.</summary>
    public bool Locked { get; set; }

    public string Value { get; set; } = string.Empty;
}

/// <summary>What a setting was before the plugin touched it, and what the plugin last set.</summary>
public record Mark(string? Before, string Applied);

public record Setting(string Id, string Page, string Store, string Key, string Label, string Type, string[][]? Options = null, int Min = 0, int Max = 0)
{
    public bool Accepts(string? value) => value != null && Type switch
    {
        "bool" => value is "true" or "false",
        "select" => Options!.Any(o => o[0] == value),
        "number" => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) && n >= Min && n <= Max,
        "culture" => Regex.IsMatch(value, "^[a-zA-Z-]{0,12}$"),
        "color" => Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$"),
        "subtitle" => IsSubtitleStyle(value),
        _ => false
    };

    /// <summary>The same six fields as PR1ME's subtitle style. They end up in a style sheet, so nothing else gets through.</summary>
    private static bool IsSubtitleStyle(string value)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(value);
            JsonElement s = doc.RootElement;
            return s.GetProperty("scale").GetDouble() is >= 0.6 and <= 2
                && s.GetProperty("lift").GetDouble() is >= 0 and <= 0.45
                && s.GetProperty("color").GetString() is "white" or "yellow" or "gray"
                && s.GetProperty("outline").GetString() is "off" or "thin" or "normal"
                && s.GetProperty("shadow").ValueKind is JsonValueKind.True or JsonValueKind.False
                && s.GetProperty("background").ValueKind is JsonValueKind.True or JsonValueKind.False
                && s.EnumerateObject().Count() == 6;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }
}

public static class Rules
{
    public static Setting[] Load(Stream json) =>
        JsonSerializer.Deserialize<Setting[]>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    /// <summary>
    /// The value a setting should have now. client.js has the same rules for settings kept on the device.
    /// Without a rule, the old value comes back unless the user has changed it since.
    /// </summary>
    public static (string? Value, Mark? Mark) Decide(Rule? rule, string? current, Mark? mark)
    {
        if (rule == null)
        {
            return (mark != null && current == mark.Applied ? mark.Before : current, null);
        }

        if (mark == null)
        {
            return (rule.Value, new Mark(current, rule.Value));
        }

        bool set = rule.Locked || (mark.Applied != rule.Value && current == mark.Applied);
        return (set ? rule.Value : current, mark with { Applied = rule.Value });
    }
}
