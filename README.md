<div align="center">

# GTA6 SaveEditor

**A Windows save editor for Grand Theft Auto VI (PS5) story saves.**

Open a whole save folder at once, edit money, ammo, guns and character stats from one page, or change any value in the full save tree.

![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6)
![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.x-512BD4)
![Language](https://img.shields.io/badge/C%23-WinForms-239120)
![License](https://img.shields.io/badge/license-GPL--3.0-blue)

</div>

> [!WARNING]
> **Back up your saves first.** Edited saves haven't been tested on a PS5 yet, and features marked *experimental*
> are based on research, not on the game's own documentation. The editor keeps a `.bak` of every file it saves, but
> keep your own copy too, and turn off PS Plus cloud auto-sync for GTA VI while you test.

## Contents

- [Features](#features)
- [Getting started](#getting-started)
- [Supported files](#supported-files)
- [Quick edit](#quick-edit)
- [Other tools](#other-tools)
- [Build from source](#build-from-source)
- [Technical notes](#technical-notes)
- [Other GTA 6 save editors](#other-gta-6-save-editors)
- [Credits](#credits)
- [License](#license)

## Features

| | |
|---|---|
| 📂 **Whole folders** | Every save in a folder and its subfolders opens at once; each file keeps its own edits |
| 💵 **Money** | BuckMe checking, Family Savings and each character's cash, with the game's own copies kept in step |
| 🔫 **Ammo and guns** | Rounds per type and character; add guns Lucia or Jason are missing *(experimental)* |
| 🧠 **Characters** | Relationship, criminal profile, skills and special meter *(experimental)* |
| 🕒 **World** | In-game clock, player position, heading and health |
| 🌳 **Full tree** | Edit any value in any block, including bitsets |
| 📊 **Stats** | About 23,800 decoded stat entries per story save, filterable by name, id or character |
| 🔍 **Search and Compare** | Search all open files; list every value that differs between two saves |
| 💾 **Safe saving** | Byte-for-byte rebuild of unedited data, a `.bak` on first save, and atomic writes |

## Getting started

**Requirements:** Windows 10 or 11 (.NET Framework 4.x is built in), and a save that has already been **decrypted**
on the PS5 with your save tool.

1. Download [`GTA6SaveEditor.exe`](GTA6SaveEditor.exe) (or clone the repository and [build it](#build-from-source)).
2. **Back up** your save folder.
3. Open the folder: **File › Open folder** (Ctrl+Shift+O), drop it on the window, or drag it onto the exe.
   **File › Open file** adds a single file.
4. Pick a story save (`SARC0000`, `SARC0001` or `memory.dat`) under **Files** and use the **Quick edit** tab, or
   browse the blocks and edit values in the tree (select a value, type below the tree, press Enter).
5. Save with **File › Save this file** (Ctrl+S) or **Save all edited files** (Ctrl+Shift+S).
6. Put the files back on the PS5 with the same tool you used to decrypt them.

```text
git clone https://github.com/marcleon07/GTA6-SaveEditor.git
```

## Supported files

| File | What it is | Editable |
|---|---|---|
| `SARC0000`, `SARC0001` | Story save slots (JSAV) | ✅ Yes |
| `memory.dat` (sce_sdmemory) | The same kind of save data, also JSAV | ✅ Yes |
| `Player`, `SettingsProfileSettings` | ASAV files | ⚠️ Yes, but the value at 0x160 (probably a checksum, algorithm unknown) is kept, so the game may reject an edited copy |
| `chives.dat` | The export tool's encrypted copy | ❌ No; open the decrypted file next to it |
| `sdimg_SAVEDATA…`, `sdimg_sce_sdmemory` | The PS5's encrypted save images (6–20 MB, PFS) | ❌ No; decrypt them on the PS5 first. The editor recognises them and says so |

## Quick edit

The **Quick edit** tab gathers the fields that are understood well enough to edit by name.

<details open>
<summary><b>💵 Money</b></summary>

- BuckMe checking and Family Savings (one account each, shared by Lucia and Jason) and each character's cash (up to
  20,000; only when they carry some).
- Apply also updates the copies the game keeps: stats 262 / 274 / 275 / 265 and the newest checking and savings
  ledger entries, so BuckMe and the stats agree.
- Checking past its own boxes (15,000 + 85,000 + 123,844) goes into extra 85,000 stacks, the way the game stores it;
  savings adds missing boxes up to 2,000,000.
- Money an older editor left in savings boxes under checking (shown, but not spendable) is moved on Apply.
- **Fill in the maximums** fills every field with the most it can hold.

</details>

<details open>
<summary><b>🎯 Ammo</b></summary>

Rounds per ammo type and character, with **Fill to full load** (the most the game sells). Up to 9,999 can be written,
but amounts above a full load are untested.

</details>

<details open>
<summary><b>🔫 Guns</b> <i>(experimental)</i></summary>

- Lists, for Lucia and for Jason, every gun found in the open story saves that they don't have; tick the ones to add.
  Open the whole save folder, or several saves, for more choice.
- Each gun is copied from a save that has it: the weapon row with its kit and parts, set up the way the game writes
  a gun it gives a character (carried, favourite, owned by that character), and added to the owned-weapons history.
- Grenades and sticky bombs come with 5 and 4 of them.
- Not tested on a PS5 yet, and the gun isn't marked as discovered in the compendium.

</details>

<details open>
<summary><b>❤️ Lucia and Jason</b></summary>

- **Relationship**: shows the range the story allows at this point (it's capped lower early in the story) and warns
  when the story has locked it. Game saves have 52–100.
- **Criminal profile** *(experimental)*: the temperament score the Jason & Lucia menu shows as Professional,
  Hardened, Violent, Psycho or Irredeemable. Game saves have −100 to +3 and a new game starts Lucia at −25; the
  editor takes −100 to 100 and asks before going above +3. Which score gives which profile isn't known yet.

</details>

<details open>
<summary><b>🧠 Skills and special meter</b> <i>(experimental)</i></summary>

- **Skills** sets the eight skill slots (9, 10, 13, 14, 15, 19, 20 and 35) to one value from 1 to 99. Game saves
  have at most 60; 99 is what GarlicSaves writes and reports working.
- **Special meter** is slot 24, from 0 to 100 (full at 100).
- The game's own names for the slots aren't known. Slots 0–3 and their copies at 30–33 look like four more stats but
  are left alone.

</details>

<details open>
<summary><b>🕒 Clock and player</b></summary>

The in-game clock (hour, minute, second, day, month, year) and the active player's position, heading and health.
Moving the position teleports the player when the save loads.

</details>

> [!NOTE]
> Edits that add rows (money stacks, guns) can't be undone one by one; **Edit › Revert all edits** reloads the file
> instead.

## Other tools

| Where | What it does |
|---|---|
| **Block tree** (middle) | Every block of the file. Select a value, edit it below the tree and press Enter. Bitset fields (`$bits`) are edited as the list of bits that are on, e.g. `0, 3, 10-12` |
| **Search** | Finds a number, `0xHASH` or name in every open file (untick *search every open file* for just this one) |
| **Compare** | Lists every value that differs from another open save, or one loaded from disk. Save before and after a change in the game (for example spending money) to find its field |
| **Stats** | The game's stat tables as `category.name.qualifier = value`, with the stat id and whose stat it is. Filter by name (`buckme`, `pocket`, `health`), id (`#262`) or character (`lucia`); double-click to edit |
| **Names** | Add your own names for hashes |
| **Info** | File format, block counts and whether the file rebuilds byte-for-byte |

Each file is written to `<file>.tmp` first and then swapped in, so a failed save never leaves a half-written file.
The first save of each file also keeps `<file>.bak` (`.bak` files are skipped when a folder is opened). Closing with
unsaved edits asks whether to save them.

## Build from source

Run `build.cmd`. It uses the Visual Studio 2022 C# compiler if it's installed, and otherwise the one that ships with
Windows. No NuGet packages or SDK are needed.

```text
src/
├── Core.cs          JSAV / ASAV reading and writing, the raw-preserving JSON model, stat tables
├── Inventory.cs     inventories, money and ammo
├── Guns.cs          gun copying
├── MainForm.cs      the window and every tab
└── FolderPicker.cs  the Explorer-style folder picker
```

## Technical notes

<details>
<summary><b>JSAV container</b></summary>

`"JSAV"`, version 3, code block count (38), script block count (44), then 20 bytes per block (hash, 1, 0, absolute
offset, size), zero padding to 16 bytes, then compact JSON (`{"CodeSaveBlocks":[…],"ScriptSaveBlocks":[…]}`, blocks
separated by `\r\n`), then `\0`, padded to 4 bytes (16 bytes for memory.dat; one story slot had 16 more zero bytes
after that, which the editor keeps).

Keys are `"$0x%08x"` joaat hashes, floats are written as `%f`, and objects can repeat a key. There is no checksum
inside a decrypted save. The editor keeps every value's exact text, so an unedited save rebuilds byte-for-byte.

Reserved keys inside blocks: `$data` (value or array), `$content` (array type: `int_array`, `float_array`,
`int64_array`, `char_array`, `short_array`), `$bits` (bitset size; the words in `$data` hold bit i in word i/32,
lowest bit first), `$type`, `$key`/`$value` (map entries), `$x`/`$y`/`$z`/`$w` (vectors).

</details>

<details>
<summary><b>Stat tables (block <code>0x0635cbd9</code>)</b></summary>

The block has three hash pools: `$0x50983a95` (categories, 386), `$0x592f1d24` (names, 3763) and `$0xe93457ea`
(qualifiers, 239). It also has one table per value type, each with four parallel arrays: `$0x92f37a48` (category
index), `$0x4d20ff5b` (name index), `$0x46be9d78` (qualifier index) and `$0x450ce2f0` (values).

Cracked name pool entries include `cash`, `wallet`, `pocket`, `atm`, `card`, `buckme`, `money`, `health`, `armour`,
`kills`, `deaths` and `headshots`. The qualifier `0x5b5eeffe` always equals the other two qualifiers added together
(shown as `both?`). The category index is the stat's id (262 checking, 274 cash plus checking, 275 savings, 265 cash)
and the qualifier index is the character: 1 Lucia, 2 Jason, 0 both.

The money stats (`*.pocket.*`, `*.buckme.*`) go both up and down between saves, so they are current balances, not
running totals. They are only copies: the amounts the game uses are inventory items.

</details>

<details>
<summary><b>Inventories: money, ammo and guns (block <code>0xd3f59a5e</code>, ledgers <code>0x6296c122</code>)</b></summary>

Each character has an inventory (0 = Lucia, 1 = Jason) with six parallel arrays: Guid, parent index (into
ParentGuids), item, slot, quantity and equipped flag. Every row is also listed in Items as `(row << 4) | list` (at most
4,095; the editor keeps 300 free).

- **Money** is the item `currency_cash`, its quantity the amount, inside a money box under `bank_checking` or
  `bank_savings`; cash is a money row in slot `slotid_currency_cash_20000`. The ledgers' newest entry must show the
  account's balance.
- **Ammo** rows are items `ammo_<type>` in slot `slotid_ammo`.
- **Guns** live in the weapons list (list 3, 14 columns: Guid, parent, item `weaponspec_…`, slot
  `slotid_owned_weapons_0`, quantity, equipped, damage mode, attach point, …, location, source = the owning inventory
  id `0xc0000002` / `0xc0000003`, favourite, …) under the character's `weapon_container`. Under the weapon, in the
  main list, hang its kit (`weaponkit_…_001`) and the kit's parts. Every row that has children gets a ParentGuids
  entry.

The editor checks these rules before and after adding rows: unique Guids, Items listing every row once, no unused
ParentGuids, and a sorted owned-weapons history. This layout was worked out and tested on a PS5 by Save Garage and
CoreyLyu76; the editor's code is its own.

</details>

<details>
<summary><b>Characters (block <code>0x22a87829</code>)</b></summary>

`attributeSet $0xdad204f6` holds one entry per character, found by its name `$0xacec22be` (joaat `lucia` /
`jason`), with the criminal profile `$0x177caa16` (a float, written with six decimals) and `attributes $0x749dbb9e`
(an `int_array` of 37: skills in slots 9, 10, 13, 14, 15, 19, 20, 35, the special meter in slot 24). The
relationship `$0xab1347a3` sits next to its lower and upper caps (`$0xe32a3fbf`, `$0x41319109`), its level
(`$0x650b110b`) and the locked / disabled flags (`$0x5a51aa09`, `$0xa166f47a`). Layout as described by Save Garage.

</details>

<details>
<summary><b>Encrypted PS5 save images</b></summary>

Files named `sdimg_…` without a folder around them are the console's own save images: offset 0 holds version 2,
offset 8 the PFS magic `0x01332A0B`, 0x1C the mode `0x0D` (signed + encrypted), 0x20 a 64 KiB block size and 0x38 the
block count (file size / 64 KiB). The content is encrypted with a key that never leaves the PS5, so it can't be read
on a PC. Export or decrypt the save on the console with your save tool, then open that folder.

</details>

<details>
<summary><b>Outside references</b></summary>

Rockstar has not published the format. A community pull request for the "Leonida" project (ItsNotRexed/Leonida#345)
described the same JSAV layout and reserved keys, and the 0x160 ASAV checksum as unsolved. It is no longer online, so
nothing from it could be checked beyond the search summary. Its claims match what the editor reads.

</details>

## Other GTA 6 save editors

As of November 2026:

| Editor | What it does | Notes |
|---|---|---|
| [Save Garage](https://github.com/NotHGM/save-garage) (NotHGM, builds on CoreyLyu76's [gta6-save-editor](https://github.com/CoreyLyu76/gta6-save-editor)) | Money, ammo, guns, 90 named stats, trophy counters, 100% checklist, collectibles, world (time, fog of war, skills, criminal profile), named save keys, 13 languages | Python/web, GPL-3 |
| GarlicSaves GTA VI editor (garlicsaves.com) | Bank balance and cash | Web, account needed; decrypts and encrypts PS5 saves on their consoles |
| [Twiggy4K gta-vi-save-tools](https://github.com/Twiggy4K/gta-vi-save-tools) | Research notes and tools (stash, structure) | |

What this editor adds: every file of a folder at once, any value in the full tree, Compare, Search across files, the
decoded stat tables, bitsets and the ASAV files. Guns are copied from your own saves instead of from a recipe table.
Not added (yet): the compendium / 100% checklist and the large name tables.

## Credits

- **[Save Garage](https://github.com/NotHGM/save-garage)** by NotHGM and **[gta6-save-editor](https://github.com/CoreyLyu76/gta6-save-editor)**
  by CoreyLyu76, for the research behind the money, ammo, gun, character and skill layouts.
- **GarlicSaves**, for the skill and special meter names and for decrypting PS5 saves.
- **[Twiggy4K](https://github.com/Twiggy4K/gta-vi-save-tools)**, for format research.

This project isn't affiliated with or endorsed by Rockstar Games or Take-Two Interactive. Grand Theft Auto is a
trademark of Take-Two Interactive.

## License

[GNU General Public License v3.0](LICENSE).
