using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.SettingsManager;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Settings without a rule are left alone.</summary>
    public Rule[] Rules { get; set; } = [];

    public string[] ExcludedUsers { get; set; } = [];
}
