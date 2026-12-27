using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SettingsManager;

/// <summary>Applies the settings that are saved on the server, so they reach every app.</summary>
public sealed class Applier : IHostedService, IDisposable
{
    private const string Client = "emby"; // what jellyfin-web calls itself here
    private static readonly Guid PrefsId = "usersettings".GetMD5();

    private static readonly HomeSectionType[] DefaultSections =
    [
        HomeSectionType.SmallLibraryTiles, HomeSectionType.Resume, HomeSectionType.ResumeAudio, HomeSectionType.ResumeBook,
        HomeSectionType.LiveTv, HomeSectionType.NextUp, HomeSectionType.LatestMedia
    ];

    private readonly IUserManager _users;
    private readonly IDisplayPreferencesManager _prefs;
    private readonly ISessionManager _sessions;
    private readonly ILogger<Applier> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Dictionary<Guid, Dictionary<string, Mark>>? _marks;

    public Applier(IUserManager users, IDisplayPreferencesManager prefs, ISessionManager sessions, ILogger<Applier> logger)
    {
        _users = users;
        _prefs = prefs;
        _sessions = sessions;
        _logger = logger;
    }

    public static Setting[] Settings { get; } = LoadSettings();

    private static string MarksPath => Path.Combine(Plugin.Instance!.DataFolderPath, "before.json");

    public static Rule? RuleFor(Setting setting, Guid user)
    {
        PluginConfiguration config = Plugin.Instance!.Configuration;
        return config.ExcludedUsers.Any(x => Guid.TryParse(x, out Guid id) && id == user)
            ? null
            : config.Rules.FirstOrDefault(r => r.Id == setting.Id && setting.Accepts(r.Value));
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Plugin.Instance!.ConfigurationChanged += OnConfigurationChanged;
        _sessions.SessionStarted += OnSessionStarted;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Plugin.Instance!.ConfigurationChanged -= OnConfigurationChanged;
        _sessions.SessionStarted -= OnSessionStarted;
        return Task.CompletedTask;
    }

    public void Dispose() => _lock.Dispose();

    public async Task ApplyAsync(Guid userId)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            User? user = _users.GetUserById(userId);
            if (user == null)
            {
                return;
            }

            _marks ??= LoadMarks();
            Dictionary<string, Mark> marks = _marks.TryGetValue(userId, out var known) ? new(known) : [];
            foreach (IGrouping<string, Setting> store in Settings.GroupBy(s => s.Store))
            {
                Setting[] touched = store.Where(s => RuleFor(s, userId) != null || marks.ContainsKey(s.Id)).ToArray();
                if (touched.Length > 0 && store.Key is ("config" or "policy" or "prefs"))
                {
                    await ApplyStoreAsync(store.Key, user, touched, marks).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task ApplyStoreAsync(string store, User user, Setting[] settings, Dictionary<string, Mark> marks)
    {
        var dto = _users.GetUserDto(user);
        object? target = store switch { "config" => dto.Configuration, "policy" => dto.Policy, _ => null };
        DisplayPreferences? prefs = target == null ? _prefs.GetDisplayPreferences(user.Id, PrefsId, Client) : null;
        Dictionary<string, string?>? custom = target == null ? _prefs.ListCustomItemDisplayPreferences(user.Id, PrefsId, Client) : null;

        var changes = new List<(string Key, string? Value)>();
        bool marked = false;
        foreach (Setting s in settings)
        {
            string? current = target != null ? Read(target, s.Key) : ReadPref(prefs!, custom!, s.Key);
            Mark? mark = marks.GetValueOrDefault(s.Id);
            (string? value, Mark? next) = Rules.Decide(RuleFor(s, user.Id), current, mark);
            if (value != current)
            {
                changes.Add((s.Key, value));
            }

            if (next != mark)
            {
                marked = true;
                if (next == null)
                {
                    marks.Remove(s.Id);
                }
                else
                {
                    marks[s.Id] = next;
                }
            }
        }

        // First, so the old values are never lost if saving the user fails.
        if (marked)
        {
            SaveMarks(user.Id, marks);
        }

        if (changes.Count == 0)
        {
            return;
        }

        if (target == null)
        {
            WritePrefs(user.Id, prefs!, custom!, changes);
            return;
        }

        foreach ((string key, string? value) in changes)
        {
            Write(target, key, value);
        }

        await (store == "config"
            ? _users.UpdateConfigurationAsync(user.Id, dto.Configuration)
            : _users.UpdatePolicyAsync(user.Id, dto.Policy)).ConfigureAwait(false);
    }

    private static string? Read(object target, string key) => target.GetType().GetProperty(key)!.GetValue(target) switch
    {
        null => string.Empty,
        bool b => b ? "true" : "false",
        var v => Convert.ToString(v, CultureInfo.InvariantCulture)
    };

    private static void Write(object target, string key, string? value)
    {
        PropertyInfo property = target.GetType().GetProperty(key)!;
        Type type = property.PropertyType;
        property.SetValue(target, type.IsEnum ? Enum.Parse(type, value!) : Convert.ChangeType(value, type, CultureInfo.InvariantCulture));
    }

    // Jellyfin keeps some of these in columns and the rest as text, see its DisplayPreferencesController.
    private static string? ReadPref(DisplayPreferences prefs, Dictionary<string, string?> custom, string key) => key switch
    {
        "skipForwardLength" => prefs.SkipForwardLength.ToString(CultureInfo.InvariantCulture),
        "skipBackLength" => prefs.SkipBackwardLength.ToString(CultureInfo.InvariantCulture),
        "tvhome" => prefs.TvHome,
        _ when key.StartsWith("homesection", StringComparison.Ordinal) =>
            prefs.HomeSections.LastOrDefault(h => h.Order == SectionOrder(key))?.Type.ToString().ToLowerInvariant(),
        _ => custom.GetValueOrDefault(key)
    };

    private void WritePrefs(Guid userId, DisplayPreferences prefs, Dictionary<string, string?> custom, List<(string Key, string? Value)> changes)
    {
        var sections = prefs.HomeSections.GroupBy(h => h.Order).ToDictionary(g => g.Key, g => g.Last().Type);
        bool sectionsChanged = false;
        foreach ((string key, string? value) in changes)
        {
            switch (key)
            {
                case "skipForwardLength": prefs.SkipForwardLength = int.Parse(value!, CultureInfo.InvariantCulture); break;
                case "skipBackLength": prefs.SkipBackwardLength = int.Parse(value!, CultureInfo.InvariantCulture); break;
                case "tvhome": prefs.TvHome = value; break;
                case var _ when key.StartsWith("homesection", StringComparison.Ordinal):
                    sectionsChanged = true;
                    int order = SectionOrder(key);
                    // Jellyfin never deletes a stored section, so "was never chosen" is written as jellyfin-web's default.
                    sections[order] = value != null ? Enum.Parse<HomeSectionType>(value, true) : order < DefaultSections.Length ? DefaultSections[order] : HomeSectionType.None;
                    break;
                default:
                    if (value == null)
                    {
                        custom.Remove(key);
                    }
                    else
                    {
                        custom[key] = value;
                    }

                    _prefs.SetCustomItemDisplayPreferences(userId, PrefsId, Client, custom);
                    break;
            }
        }

        if (sectionsChanged)
        {
            prefs.HomeSections.Clear();
            foreach ((int position, HomeSectionType type) in sections)
            {
                prefs.HomeSections.Add(new HomeSection { Order = position, Type = type });
            }
        }

        _prefs.UpdateDisplayPreferences(prefs);
    }

    private static int SectionOrder(string key) => int.Parse(key.AsSpan("homesection".Length), CultureInfo.InvariantCulture);

    private void OnConfigurationChanged(object? sender, BasePluginConfiguration e) =>
        Run(async () =>
        {
            foreach (Guid id in _users.GetUsersIds().ToArray())
            {
                await TryApplyAsync(id).ConfigureAwait(false);
            }
        });

    // Apps that never load the web page get their settings when they connect.
    private void OnSessionStarted(object? sender, SessionEventArgs e)
    {
        if (e.SessionInfo.UserId != Guid.Empty)
        {
            Run(() => TryApplyAsync(e.SessionInfo.UserId));
        }
    }

    private async Task TryApplyAsync(Guid userId)
    {
        try
        {
            await ApplyAsync(userId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not apply the settings of user {UserId}", userId);
        }
    }

    private static void Run(Func<Task> work) => _ = Task.Run(work);

    private static Dictionary<Guid, Dictionary<string, Mark>> LoadMarks() => File.Exists(MarksPath)
        ? JsonSerializer.Deserialize<Dictionary<Guid, Dictionary<string, Mark>>>(File.ReadAllText(MarksPath))!
        : [];

    private void SaveMarks(Guid userId, Dictionary<string, Mark> marks)
    {
        _marks![userId] = new(marks);
        Directory.CreateDirectory(Plugin.Instance!.DataFolderPath);
        string temp = MarksPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_marks));
        File.Move(temp, MarksPath, true);
    }

    private static Setting[] LoadSettings()
    {
        using Stream json = typeof(Applier).Assembly.GetManifestResourceStream(typeof(Applier).Namespace + ".settings.json")!;
        return Rules.Load(json);
    }
}
