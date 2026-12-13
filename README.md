# QuickWheel

An ultra-lightweight, minimalist dark-glass radial wheel menu for **Final Fantasy XIV (Dalamud API 15)** — built for zero idle overhead.

Launch Dalamud plugins, run slash commands, trigger native FFXIV commands & emotes, execute multi-action studio combos, and teleport seamlessly across regions or friends' estates with a single flick.

---

## Features

- **Direct Dalamud Plugin, Command & Visual FFXIV Pickers**: Open any installed plugin's Main UI or Config UI, run any registered Dalamud slash command, fire native FFXIV commands (`/gpose`, `/visor`, `/cpose`, `/sit`), or pick **Emotes, Mounts, Minions, and Fashion Accessories** visually with native icons and an *Unlocked only* filter.
- **Multi-Action / Studio Combos**: Run multiple plugins or commands sequentially from a single wheel slice (e.g., open your entire GPose studio stack in one flick).
- **Concentric 2-Ring Teleport Atlas (Expansion-Colored & Spoiler-Free)**:
  - **Inner Ring**: Automatically groups unlocked Aetherytes by official FFXIV Region tinted with each expansion's official logo color (**ARR** Cyan, **HW** Glacial Blue, **SB** Crimson Red, **ShB** Royal Violet, **EW** Lunar Silver, **DT** Sunburst Amber).
  - **Outer Ring**: Smoothly expands with **Main Cities pinned at 12 o'clock**, City vs. Crystal icons, live Gil costs, Anti-Swipe Guard, and Auto-Hide Outer Ring.
- **Dedicated Friend Estate Atlas (2-Ring)**:
  - **Inner Ring**: Curated friends with custom per-friend icons and automatic **Cross-World / Cross-Region Auto-Mute**.
  - **Outer Ring**: Displays each friend's **Apartments** and **Private Estate** with icons & Gil costs for 1-flick auto-teleport.
- **Concentric 2-Ring Job / Gearset Atlas**:
  - **Inner Ring**: Roles (*Tank, Healer, Melee DPS, Phys Ranged, Caster DPS, Crafter, Gatherer*) with native Role Icons.
  - **Outer Ring**: Your saved FFXIV Gearsets with native Job Icons & `iLvl`.
- **Keyboard, Mouse & Gamepad / Controller Support**:
  - **Hold-to-Open** or **Toggle** mode, **Per-Ring Isolated Dedicated Hotkeys**, **Mouse Scroll** cycling, native **FFXIV Chat Box detection**, **Disable in Combat / Duty**, and **Per-Ring Disable in GPose**.
  - **Controller Tab**: Dual-backend **XInput + DirectInput** support with Live Stick Tester, configurable Trigger Combos, Deadzone, Invert Y, and optional **Hover Stick to Auto-Execute** (with outer progress arc).
- **6 Wheel Themes, Custom Colors & 2K/4K Auto-Scale**:
  - **Obsidian Glass**, **FFXIV Hydaelyn**, **Solution Nine**, **Frost Light**, **Sakura Plum**, **Stealth Outline**, **Custom Theme**, **Per-Ring Accent Colors**, seamless anti-aliased slices, silky fade-in/out, **2K/4K & DPI Auto-Scaling**, and **1-click Import / Export** (`QW1:...`).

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
