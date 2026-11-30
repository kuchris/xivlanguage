# XivLanguage

<p align="center">
  <img src="images/icon.png" alt="XivLanguage JEDF icon" width="96">
</p>

Dalamud plugin for choosing the JEDF client language reported to the FFXIV server while continuing to use your current game localization.

## Install

Add this URL in `/xlsettings` → **Experimental** → **Custom Plugin Repositories**.

```text
https://raw.githubusercontent.com/kuchris/DalamudPlugins/main/repo.json
```

Enable the repository and install **XivLanguage** from `/xlplugins`.

## Usage

Open the language window from the XivLanguage entry in Dalamud or with `/xivlang ui`. Select a language to apply it, or select **Use the game client's language** to restore the default.

| Command | Effect |
| --- | --- |
| `/xivlang ui` | Open the language window |
| `/xivlang j` | Submit Japanese as your reported language |
| `/xivlang e` | Submit English as your reported language |
| `/xivlang d` | Submit German as your reported language |
| `/xivlang f` | Submit French as your reported language |
| `/xivlang off` | Restore the game client's language |
| `/xivlang status` | Show the saved preference |

The preference applies to your characters on this Dalamud installation and is reapplied on character login. A fresh installation starts with `off`.

## Build and test

Build with `dotnet build -c Release` using Dalamud API 15. In `/xlsettings` → Experimental → Dev Plugin Locations, add the built `XivLanguage.dll`. Then enable XivLanguage under Dev Tools in `/xlplugins`.

On an English client, run `/xivlang j` and have a second player reopen your Search Info. Check that the underline moves to J and that your menus are still in English. Run `/xivlang off` and repeat to check that the underline returns to E.

The native setter was checked against game build `2026.11.03.0000.0000`. The server-side display requires verification from a second client.
