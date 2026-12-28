Canoe <-> snes9x: save converter 1.2.2
======================================

This program converts saves of the SNES Classic Mini (Canoe, .clvs export from
hakchi) to files for the normal snes9x and back. No installation: just start
CanoeSnes9x.exe. It needs .NET Framework 4.5 or newer, which is part of
Windows 10 and 11.

Windows may warn at the first start because the file is not signed
("More info" > "Run anyway").

Rest the mouse on a button, field or option to see what it does.

The originals are never changed, existing files are never overwritten.


CONSOLE -> SNES9X
-----------------
1. In hakchi: Tools > Save-State Manager > Export selected. Drop the .clvs file on
   the window.
2. Drop the ROM of the game as well (recommended). The new files then get the
   name of the ROM, as snes9x expects it.
3. "Convert". Next to the .clvs file you get a folder with
     Name.srm             battery save
     Name.001 to .004     suspend points 1 to 4
4. Copy the files to the "Saves" folder of snes9x and load slot 1 to 4.

snes9x must use the same ROM as the console (same region and revision). For an
older snes9x, choose its version in the field "snes9x version".

The built-in games of the Mini are Virtual Console versions without real sound
samples in the ROM. The program puts the samples back if you give it the original
ROM or the .sfrom file. Use the original ROM in snes9x then.


SNES9X -> CONSOLE
-----------------
1. Drop savestates (.000 to .009) and/or the .srm file on the window.
2. Drop the ROM (.sfc, .smc) or the .sfrom file. Without a ROM only the .srm file
   can be converted.
3. Check the game code. It must be the same as in hakchi (CLV-U-.....). The
   program calculates it from the ROM. If the ROM was patched in hakchi, or if it
   is one of the built-in games (CLV-P-.....), enter the code that the Save-State Manager shows.
4. "Convert" and import the new .clvs file: Tools > Save-State Manager > Import.

A .clvs file holds four savestates at most. With "Insert into .clvs" they go into
the free slots of a copy of an existing export. Without it, the new file contains
the converted states only. Export the old save in hakchi before you import, so
that nothing gets lost.


WHAT DOES NOT WORK
------------------
- Savestates of games with DSP-2, DSP-3, DSP-4, ST010, ST011, ST018, SPC7110,
  OBC1 or S-RTC: Canoe does not support these chips. The program refuses them
  towards Canoe; "Also write unsafe states" overrides that. Towards snes9x the
  chip starts empty and the program warns. Battery saves work for these games too.
- Savestates of snes9x 1.52 and older.
- Street Fighter Alpha 2 and Star Ocean (S-DD1): with the normal ROM, Canoe shows
  garbled graphics, with or without conversion.
- Tales of Phantasia (Japan) needs sluffy's Canoe patch on the console. Towards
  Canoe, select the patched ROM; the snes9x saves may come from the unpatched ROM.
  Towards snes9x, select the unpatched ROM and use it in snes9x: snes9x freezes
  when it loads any savestate of the patched ROM, even its own.
- Games with 239 picture lines are shifted a little to the right after loading.
  Canoe does the same with its own suspend points.
- A converted state has no rewind history on the console.


WHAT HAS BEEN TESTED
--------------------
- snes9x -> original, unmodified Canoe: 515 ROMs, in an emulation of the console on
  a PC, each running on for a good 8 seconds.
- Savestates of snes9x 1.57, 1.60, 1.62.3 and 1.63 towards Canoe.
- Console -> snes9x: 243 states with snes9x 1.57, 1.60 and 1.63. The format for
  1.53 was only spot-checked, and not with 1.53 itself.
- The window ran under Wine and Mono.
- By a first user: saves of a couple of games, without problems. Not tested
  systematically: real Windows, the import in hakchi and the real console.


COMMAND LINE
------------
CanoeSnes9x.exe convert <files/folders> [--rom ROM] [--out folder]
    [--format 11|9|8|7] [--code CLV-U-XXXXX] [--into existing.clvs]
    [--name name] [--preset HEX] [--rewind] [--force]
