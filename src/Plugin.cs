using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.SettingsManager;

/// <summary>
/// Lets the admin decide the Display, Home, Playback and Subtitles settings of every user. Settings that
/// live in the browser are applied by a script injected through the File Transformation plugin.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    private static readonly Guid PluginGuid = Guid.Parse("77858310-5d41-4248-a9f5-5722ae59951b");
    private static readonly Guid TransformGuid = Guid.Parse("bc78b724-9a42-498b-acf5-1366e7e09e1f");
    private static int _registering;

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;

        // File Transformation may load after this plugin, so retry until it shows up.
        if (Interlocked.Exchange(ref _registering, 1) == 0)
        {
            _ = Task.Run(RegisterAsync);
        }
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Settings Manager";

    public override Guid Id => PluginGuid;

    public override string Description => "Set or lock the Display, Home, Playback and Subtitles settings of every user.";

    public IEnumerable<PluginPageInfo> GetPages()
    {
        yield return new PluginPageInfo
        {
            Name = "SettingsManager",
            EmbeddedResourcePath = GetType().Namespace + ".web.configPage.html"
        };
    }

    private static async Task RegisterAsync()
    {
        for (int attempt = 0; attempt < 120; attempt++)
        {
            if (TryRegisterTransformation())
            {
                return;
            }

            await Task.Delay(2000).ConfigureAwait(false);
        }

        Console.Error.WriteLine("[Settings Manager] File Transformation plugin not found. Is it installed?");
    }

    private static bool TryRegisterTransformation()
    {
        try
        {
            Assembly? assembly = AssemblyLoadContext.All
                .SelectMany(x => x.Assemblies)
                .FirstOrDefault(x => x.FullName?.Contains(".FileTransformation", StringComparison.Ordinal) ?? false);
            MethodInfo? method = assembly?.GetTypes().FirstOrDefault(t => t.Name == "PluginInterface")?.GetMethod("RegisterTransformation");
            if (method == null)
            {
                return false;
            }

            string json = JsonSerializer.Serialize(new
            {
                id = TransformGuid,
                fileNamePattern = "index.html",
                callbackAssembly = typeof(Plugin).Assembly.FullName,
                callbackClass = typeof(Transformer).FullName,
                callbackMethod = nameof(Transformer.Inject)
            });

            method.Invoke(null, new[] { BuildPayload(json, method.GetParameters()[0].ParameterType) });
            Console.WriteLine("[Settings Manager] RegisterTransformation succeeded.");
            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[Settings Manager] RegisterTransformation attempt failed: " + (ex.InnerException?.Message ?? ex.Message));
            return false;
        }
    }

    private static object BuildPayload(string json, Type parameterType)
    {
        if (parameterType == typeof(string))
        {
            return json;
        }

        // Newtonsoft JObject, which File Transformation takes.
        MethodInfo? parse = parameterType.GetMethod("Parse", new[] { typeof(string) });
        return parse != null
            ? parse.Invoke(null, new object[] { json })!
            : JsonSerializer.Deserialize(json, parameterType)!;
    }
}

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<Applier>();
        serviceCollection.AddHostedService(p => p.GetRequiredService<Applier>());
    }
}
