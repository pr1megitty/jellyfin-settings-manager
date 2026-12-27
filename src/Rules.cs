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
        _ => false
    };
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
