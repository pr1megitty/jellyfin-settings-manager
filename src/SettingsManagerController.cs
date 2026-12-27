using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SettingsManager;

[ApiController]
[Authorize]
[Route("SettingsManager")]
public class SettingsManagerController : ControllerBase
{
    private readonly Applier _applier;

    public SettingsManagerController(Applier applier) => _applier = applier;

    [HttpGet("client.js")]
    [AllowAnonymous]
    public ActionResult ClientScript()
    {
        Response.Headers.CacheControl = "public, max-age=31536000"; // the page asks for a new address after every build
        return File(typeof(Plugin).Assembly.GetManifestResourceStream(typeof(Plugin).Namespace + ".web.client.js")!, "application/javascript; charset=utf-8");
    }

    [HttpGet("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult Settings() => new JsonResult(Applier.Settings, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

    /// <summary>Puts the caller's server-side settings in place and returns the rules their browser has to apply.</summary>
    [HttpGet("Mine")]
    public async Task<ActionResult> Mine()
    {
        if (!Guid.TryParse(User.Claims.FirstOrDefault(c => c.Type == "Jellyfin-UserId")?.Value, out Guid me) || me == Guid.Empty)
        {
            return Unauthorized();
        }

        await _applier.ApplyAsync(me).ConfigureAwait(false);
        Response.Headers.CacheControl = "no-store";
        return new JsonResult(
            Applier.Settings
                .Where(s => s.Store is "device" or "userDevice" or "quality" or "look" or "style")
                .Select(s => Applier.RuleFor(s, me))
                .Where(r => r != null)
                .ToDictionary(r => r!.Id, r => new { locked = r!.Locked, value = r.Value }),
            new System.Text.Json.JsonSerializerOptions());
    }
}
