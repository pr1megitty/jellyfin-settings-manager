# Settings Manager for Jellyfin

Lets the admin decide the settings on every user's Display, Home, Playback and Subtitles pages, plus one subtitle look for everyone and two server limits.

Each setting is one of:

- **Leave alone**: the user decides. This is how everything starts.
- **Default**: set once, the user can change it afterwards.
- **Locked**: put back whenever it is changed.

Going back to **Leave alone** gives everyone their old value back, unless they changed it themselves. Do that before uninstalling. Single users can be left out.

## What it reaches

| Settings | Where |
|---|---|
| Saved with the account (languages, subtitle mode, home sections, next episode, limits) | Stored on the server, so every app that uses them |
| Saved on the device (burn-in, quality, theme, subtitle look) | Browsers and apps that show Jellyfin's web page |

A changed theme, language or display mode shows from the second time the page is opened.

Not included: settings per library (which libraries are on the home screen, their order and first tab), custom CSS text, the dashboard theme and the Google Cast version.

**Subtitle style** gives everyone one subtitle look in the web player, with a live preview and separate looks for computers and phones. Turn off the custom subtitle styles in Jellyfin Enhanced if you use it, because they are drawn on top.

## Needs

Jellyfin 12 and the File Transformation plugin.

## Install

1. Dashboard → Plugins → Manage Repositories → add `https://raw.githubusercontent.com/pr1megitty/jellyfin-settings-manager/main/manifest.json`
2. Install **Settings Manager** and restart Jellyfin.

## Build

    dotnet test tests/Rules.Tests.csproj
    dotnet publish src/Jellyfin.Plugin.SettingsManager.csproj -c Release -o out
