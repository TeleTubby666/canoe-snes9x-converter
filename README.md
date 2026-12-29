# Canoe ⇄ snes9x save converter

A Windows program that converts saves of the SNES Classic Mini (Canoe, exported from hakchi as `.clvs`) to files for the normal
[snes9x](https://github.com/snes9xgit/snes9x) and back. It handles savestates (suspend points) and battery saves.

![The window after a conversion](docs/window.png)

- Suspend points of the console become snes9x savestates, and savestates become suspend points.
- Battery saves (`.srm`) work in both directions, too.
- Reads savestates of snes9x 1.53 and newer, and writes them for 1.53 and newer.
- The originals are never changed, and existing files are never overwritten.
- No ROMs and no emulator are included.

> **Status:** tested with several hundred games on a PC. A first user has converted saves of a couple of games without problems.
> Please export your saves in hakchi before you import anything. See [What has been tested](#what-has-been-tested).

## Installation

1. Download the zip from the [Releases](../../releases) page and unpack it.
2. Start `CanoeSnes9x.exe`. There is nothing to install.

The program needs .NET Framework 4.5 or newer, which is part of Windows 10 and 11. Windows may warn at the first start because the file is
not signed: choose *More info*, then *Run anyway*.

## Console to snes9x

1. In hakchi, open **Tools > Save-State Manager**, select the game and choose **Export selected**. You get a `.clvs` file.
2. Drop the `.clvs` file on the window of the converter.
3. Drop the ROM of the game on the window as well. This is optional, but recommended: the new files then get the name of the ROM, as snes9x
   expects it, and the program can check that save and game belong together.
4. Click **Convert**. A new folder next to the `.clvs` file contains:

   | File | Content |
   |---|---|
   | `Name.srm` | battery save |
   | `Name.001` to `Name.004` | suspend points 1 to 4 |

5. Copy these files to the `Saves` folder of snes9x, start the game and load slot 1 to 4.

snes9x must use the same ROM as the console, with the same region and revision. If your snes9x is older than 1.57, choose its version in the
field *snes9x version* first.

**Built-in games of the Mini:** these are Virtual Console versions without real sound samples in the ROM. Give the converter the original ROM
or the `.sfrom` file, so that it can put the samples back. Use the original ROM in snes9x.

## snes9x to console

1. **Back up first:** export the existing save of the game in hakchi (**Tools > Save-State Manager > Export selected**).
2. Drop your savestates (`.000` to `.009`), the `.srm` file or both on the window.
3. Drop the ROM (`.sfc`, `.smc`) or the `.sfrom` file on the window. Without it, only the `.srm` file can be converted.
4. Check the **Game code**. It must be the code that hakchi shows for the game in the Save-State Manager. The converter calculates it from the
   ROM. Enter it by hand if you patched the ROM in hakchi or if it is a built-in game (`CLV-P-…`).
5. Click **Convert**. You get a new `.clvs` file.
6. In hakchi, choose **Tools > Save-State Manager > Import** and select the new file.

A `.clvs` file holds four savestates at most. To keep the suspend points you already have, choose your exported file in **Insert into .clvs**:
the new ones go into the free slots of a copy of it.

## Options

Rest the mouse on any button, field or option to see what it does.

| Option | Direction | Meaning |
|---|---|---|
| Game ROM | both | Required for savestates to Canoe, recommended otherwise |
| Output folder | both | Empty = next to the input file |
| snes9x version | to snes9x | The oldest snes9x that should load the savestates |
| Game code | to Canoe | The code of the game in hakchi, `CLV-U-XXXXX` |
| Insert into .clvs | to Canoe | An export of the same game whose free slots are filled |
| Preset ID | to Canoe | Only for games with one of the presets 109C, 109D, 109F, 10A0, 123C, 123D, 1243 or 1245, if Canoe ignores the battery save |
| Also convert the console's rewind points | to snes9x | Rewind point N of suspend point P becomes `Name.0PN` |
| Also write unsafe states | both | Writes states that the program would refuse otherwise |

## If something does not work

| Problem | What to do |
|---|---|
| snes9x does not list the savestates | The files must have exactly the name of the ROM and lie in the `Saves` folder of snes9x |
| snes9x refuses the savestate | Choose your version in *snes9x version* and convert again |
| Wrong or missing sounds in snes9x | Convert again with the original ROM or the `.sfrom` file |
| The save does not appear on the console | Compare the game code with the one in hakchi's Save-State Manager |
| "The savestate does not match the selected ROM" | Use the ROM that the save was made with, same region and revision |

If it still fails, please open an issue with the name and region of the game, your snes9x version and the text from the lower part of the window.

## Limits

- **Special chips:** Canoe does not support DSP-2, DSP-3, DSP-4, ST010, ST011, ST018, SPC7110, OBC1 and S-RTC. Savestates of these games are
  refused towards Canoe. Towards snes9x, the chip starts empty and the program warns. Battery saves work.
- **Street Fighter Alpha 2 and Star Ocean (S-DD1):** with the normal ROM, Canoe shows garbled graphics, with or without conversion.
- **Tales of Phantasia (Japan)** needs sluffy's Canoe patch on the console. Towards Canoe, select the patched ROM here; the snes9x saves may come from the
  unpatched ROM. Towards snes9x, select the unpatched ROM and use it in snes9x: snes9x freezes when it loads any savestate of the patched ROM, even its
  own.
- **Games with 239 picture lines** are shifted a little to the right after loading. Canoe does the same with its own suspend points.
- A converted state has no rewind history on the console.
- Savestates of snes9x 1.52 and older are not supported.

## What has been tested

- snes9x to the original, unmodified Canoe: 515 ROMs in an emulation of the console on a PC, each running on for a good 8 seconds.
- Savestates written by snes9x 1.57, 1.60, 1.62.3 and 1.63.
- Console to snes9x: 243 states with snes9x 1.57, 1.60 and 1.63. The format for 1.53 was only spot-checked, and not with 1.53 itself.
- The window under Wine and Mono.
- By a first user: saves of a couple of games. Not tested systematically: real Windows, the import in hakchi and a real console.

## Command line

    CanoeSnes9x.exe convert <files/folders> [--rom ROM] [--out folder] [--format 11|9|8|7]
        [--code CLV-U-XXXXX] [--into existing.clvs] [--name name] [--preset HEX] [--rewind] [--force]

`--format` is the snapshot version: 11 for snes9x 1.57 and newer (default), 9 for 1.55 and 1.56, 8 for 1.54.1, 7 for 1.53.

    CanoeSnes9x.exe convert "Game.clvs" --rom "Game.sfc" --out converted
    CanoeSnes9x.exe convert "Game.000" "Game.srm" --rom "Game.sfc"

Besides `.clvs`, `.srm` and savestates, the program reads unpacked `CLV-…` folders, `.7z`, `.zip` and `.tar` archives and RetroArch `.state` files of
the snes9x core.

## Building

`./build.sh` makes `bin/CanoeSnes9x.exe`. It needs `mono-mcs` and `mono-devel` (Debian/Ubuntu). There are no other dependencies.

| Source | Content |
|---|---|
| `CanoeState.cs`, `CanoeBase.cs`, `PageMap.cs`, `CanoePpu.cs` | Canoe's suspend state: file format, a fresh state from the ROM header, memory maps, picture registers |
| `Snapshot.cs` | snes9x snapshots, versions 7 to 12 |
| `CanoeToS9x.cs`, `S9xToCanoe.cs` | the two directions |
| `Sound.cs`, `Brr.cs`, `VcSamples.cs` | sound state and the samples of Virtual Console ROMs |
| `Chips.cs`, `Dsp1.cs` | SA-1, Super FX, CX4, DSP-1, S-DD1 |
| `Saves.cs`, `Archive.cs`, `Lzma.cs`, `Job.cs` | files, archives and one whole conversion |
| `MainForm.cs`, `Cli.cs`, `T.cs` | window, command line, texts |

## Credits

Thanks to the snes9x team, whose source documents the snapshot format, and to Team Shinkansen for hakchi. This is an unofficial fan project, not
connected with or endorsed by Nintendo, snes9x or hakchi. All trademarks belong to their owners.

## License

[MIT](LICENSE)
