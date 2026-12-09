# QuickWheel

An ultra-lightweight, minimalist dark-glass radial wheel menu for **Final Fantasy XIV (Dalamud API 15)** — built for zero idle overhead.

Launch Dalamud plugins, run slash commands, trigger native FFXIV commands & emotes, execute multi-action studio combos, and teleport seamlessly across regions or friends' estates with a single flick.

---

## Features

- **Direct Dalamud Plugin & Command Launcher**: Open any installed plugin's Main UI or Config UI, run any registered Dalamud slash command, or fire native FFXIV commands (`/gpose`, `/visor`, `/cpose`, `/sit`, emotes, etc.).
- **Multi-Action / Studio Combos**: Run multiple plugins or commands sequentially from a single wheel slice (e.g., open your entire GPose studio stack in one flick).
- **Concentric 2-Ring Teleport Atlas**:
  - **Inner Ring**: Automatically groups your character's unlocked Aetherytes by official FFXIV Region (`Home & Favs`, `La Noscea`, `The Black Shroud`, `Thanalan`, etc.) — **100% spoiler-free** (only shows regions your character has actually unlocked).
  - **Outer Ring**: Smoothly expands with all unlocked Aetherytes in that region and their live Gil costs, protected by an **Anti-Swipe Region Guard** & ring hysteresis.
- **Dedicated Friend Estate Atlas (2-Ring)**:
  - **Inner Ring**: Your curated favorite friends from Friend List.
  - **Outer Ring**: Displays each friend's scanned **Apartments** and **Private Estate** with Gil costs — selecting one automatically triggers Estate Teleportation without manually clicking through the in-game list.
- **Fast & Ergonomic Input**:
  - **Hold-to-Open & Release-to-Select** (with center cancel deadzone) or **Toggle** mode.
  - **Global Hotkey + Per-Ring Dedicated Hotkeys** (supports keyboard combos, `Middle Mouse`, `Mouse 4`, `Mouse 5`).
  - **Hover Auto-Switch Sub-Rings**, **Mouse Scroll** ring cycling, native **FFXIV Chat Box input detection**, **Disable in Combat / Duty**, and **Per-Ring Disable in GPose**.
- **Minimalist Dark Glass Customization**:
  - Supports **Native FFXIV Game Icons**, **FontAwesome icons**, and auto-monograms.
  - **Standard Dark Glass** & **Mini Compact (Icon-Only)** presets, custom accent colors, icon/label scaling, subtle Flick Guide, optional FFXIV UI sound effects, and **1-click Import / Export** (`QW1:...`).

---

## Installation (Dalamud Custom Repository)

1. Open **Dalamud Settings** (`/xlsettings`) → **Experimental** tab.
2. Under **Custom Plugin Repositories**, add:
   ```
   https://raw.githubusercontent.com/Helesthetic/QuickWheel/main/pluginmaster.json
   ```
3. Click the **Save** icon, open `/xlplugins`, search for **QuickWheel**, and install.

---

## Commands

| Command | Action |
| :--- | :--- |
| `/qwheel` | Open QuickWheel Settings & Ring Editor |
| `/wheel` | Toggle QuickWheel radial overlay |
| `/wheel config` | Open QuickWheel Settings |
| `/wheel <ring>` | Open a specific ring by name or number |

Default trigger hotkey: **`Alt + Q`** (fully customizable in `/qwheel` → **Hotkey & Behavior**).

---

## Building from Source

Requires **.NET 10 SDK** (`x64`) and local Dalamud API 15 reference assemblies placed in `lib/`:
- `Dalamud.dll`, `Dalamud.Common.dll`, `Dalamud.Bindings.ImGui.dll`
- `FFXIVClientStructs.dll`, `InteropGenerator.Runtime.dll`
- `Lumina.dll`, `Lumina.Excel.dll`, `Newtonsoft.Json.dll`

Run `build_plugin.bat` or:
```powershell
dotnet build QuickWheel.csproj -c Release -o out
```

---

## License

Released under the [MIT License](LICENSE).
