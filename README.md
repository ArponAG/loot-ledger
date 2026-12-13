# Loot Ledger

A [GameHelper2](https://github.com/Gordin/GameHelper2) plugin for Path of Exile 2. It counts the loot that drops near you and what happened to it: picked up, left behind, or taken by someone else.

![The Loot Ledger panel in a map](docs/panel.png)

It only reads the game. It never clicks, presses keys or picks anything up for you.

## What you see

- **Zone, Session and Total.** How many items dropped, how many you picked up, left behind, or lost to other players. Session counts every zone since you started GameHelper. Total is saved and kept across restarts.
- **Watched.** Every currency, uncut gems, and groups like runes, essences and omens, each in its own row with its icon.
- **Leaving a map.** A short summary, and a warning when you left something behind.

The game only keeps items in memory when they're close to you, so Loot Ledger only counts drops near you. Gold isn't counted.

## Install

### Download

1. Download `LootLedger-x.y.z.zip` from the [latest release](https://github.com/ArponAG/loot-ledger/releases/latest).
2. Close GameHelper, then unzip it into GameHelper's `Plugins` folder, so you get `Plugins\LootLedger\LootLedger.dll`.
3. Start GameHelper, open the settings and turn on **LootLedger** in the plugin list.

Each release says which GameHelper2 version it was built for. If yours is a lot older or newer and the plugin doesn't load, build it from source below.

### Build from source

You need Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and Git.

1. Get GameHelper2 and put Loot Ledger in its `Plugins` folder:

   ```
   git clone https://github.com/Gordin/GameHelper2.git
   git clone https://github.com/ArponAG/loot-ledger.git GameHelper2/Plugins/LootLedger
   ```

2. Build GameHelper2, then the plugin:

   ```
   cd GameHelper2
   dotnet build GameOverlay.sln -c Release
   dotnet build Plugins/LootLedger/LootLedger.csproj -c Release
   ```

3. Start `GameHelper\bin\Release\net10.0-windows\win-x64\Launcher.exe`, open the settings and turn on **LootLedger** in the plugin list.

To update later, run `git pull` in `Plugins/LootLedger` and build the plugin again. Close GameHelper first, or the build can't replace the plugin file.

## Icons

The icons come from your own PoE2 install, so no game art ships with the plugin. Run this once (it needs Python):

```
pip install pyooz==0.0.8 Pillow==13.0.0
python Plugins/LootLedger/tools/export_icons.py "C:\path\to\Path of Exile 2"
```

The script needs a GameHelper2 source folder for its file reader, so this step works with the build from source. With the download, add `--gamehelper C:\path\to\GameHelper2-source --plugin C:\path\to\GameHelper\Plugins\LootLedger`.

Point it at the folder that has `Bundles2` in it. Loot Ledger also notes the art of new items it sees while you play, so running the script again later adds icons for those.

Without icons, the panel shows short names like Div, Ex and Chaos instead.

## Settings

![Loot Ledger settings](docs/settings.png)

Pick which items get their own row under **Watched items**, and what else counts under **Also count**. The panel can be dragged anywhere, and each section folds open and closed.

Your settings and totals live in `Plugins\LootLedger\config\` next to GameHelper.

## License

[MIT](LICENSE)
