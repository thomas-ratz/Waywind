# Waywind

A free FFXIV map plugin for Dalamud, forked from [Gratis](https://github.com/t3sco/Gratis) by t3sco.
The name is a nod to the Highwind.

Waywind keeps everything Gratis does (a flat, resizable map with search, lenses, FATEs, travel
offers and a Quest Log beside the map) and adds:

- **Unlocks panel** in the Quest Log: every unlock (classes and jobs, features, dungeons, trials,
  raids, other duties, actions and emotes) grouped by type and sorted by level, with the chain of
  quests that leads to it.
- **Unlock tracking:** pin an unlock and its next quest stays under the search box, with a marker
  on the map that opens the quest when clicked.
- **Job icons** for class and job unlocks and quests, and the blue unlock-quest marker for other
  unlocks.

If you want the original, install Gratis from the official plugin list instead. Only enable one of
the two at a time, since both replace the game's map.

## Install

1. In game, open `/xlsettings`, go to **Experimental** and add this under **Custom Plugin Repositories**:
   ```
   https://raw.githubusercontent.com/thomas-ratz/XIVMods/main/repo.json
   ```
2. Tick it, save, then find Waywind in `/xlplugins`. The same repository also has Appraiser and
   HuntLog.

Settings are not shared with Gratis. To bring yours over, copy
`%APPDATA%\XIVLauncher\pluginConfigs\Gratis` to `...\pluginConfigs\Waywind` while the game is closed.

## Commands

| Command | What it does |
| --- | --- |
| `/waywind` | Open settings |
| `/waywind map` | Open or close the map |
| `/waywind journal` | Open or close the Quest Log |
| `/waywind whatsnew` | Show what changed in the latest update |
| `/waywind link` | Print a clickable map link to the spot under your cursor (or to you) and copy it |
| `/waywind lens cycle` | Switch to the next lens |
| `/waywind perf` | Time Waywind's own drawing while the map is open |
| `/waywind report` | Save a report to attach to a bug report (no character names) |

## Feedback and bugs

Open an [issue](https://github.com/thomas-ratz/Waywind/issues), or use the speech-bubble button in
the bottom-left of the map, which opens one for you. Attach the file from `/waywind report` if
something looks broken. Please don't report Waywind bugs to Gratis.

## Credits

- [Gratis](https://github.com/t3sco/Gratis) by t3sco. Waywind is Gratis with a new name and the
  additions above; nearly all of the map, its look and its features are t3sco's work.
- [Mappy](https://github.com/harbingerftw/Mappy), by MidoriKami (original author) and harbingerftw,
  which Gratis is based on, and KamiLib and MappyLib by MidoriKami and contributors.
- [Geist](https://github.com/vercel/geist-font) by Vercel (SIL Open Font License),
  [Lucide](https://lucide.dev) icons (ISC) and [Phosphor](https://phosphoricons.com) icons (MIT).
- Dalamud (goatcorp), FFXIVClientStructs and Lumina, which it is built against.

[NOTICE.md](NOTICE.md) has the full list, with licences and what is derived from what.

FINAL FANTASY XIV is a registered trademark of Square Enix. Waywind is a fan project and is not
affiliated with or endorsed by Square Enix (or by t3sco).

Licensed under AGPL-3.0, like Gratis and Mappy. See [LICENSE](LICENSE) and [NOTICE.md](NOTICE.md).
