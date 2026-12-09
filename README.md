![PoV Pockets Jewel Fix](https://cdn.hexium.gg/upload/3559/images/ecd0460800cc347e18e1fdc2.png)

# PoV Pockets Jewel Fix

> **Unofficial sub mod** by Valheim_Senfdeckel. It is not part of Path of Valheiman and is not made, supported or endorsed by treextr or by the authors of the other mods it works with.

> **For Path of Valheiman 7.0.2 to 7.4.0.** PoV 7 is not on Hexium yet, so this package lists no PoV dependency: install Path of Valheiman 7 yourself.
>
> **Not needed with PoV 7.5.0 or newer.** PoV 7.5.0 fixed the cause itself: `Jewels.Give` now creates the jewel with its data before it goes into the inventory. This is read from PoV's code (IL of 7.5.0 and 7.5.1) and matches PoV's 7.5 patch notes; it is not checked in the game. Under 7.5.0 the plugin finds the old order no longer and stays off (offline test). Our own modpack no longer contains it since 2026-12-09 (our Version 3.0.0, PoV 7.5.1). For older PoV 7 releases it stays as it is.

Small client fix for **Path of Valheiman 7** together with **PoV Pockets 1.1.0**: a jewel that PoV returns to your bag keeps its rolls and data when PoV Pockets auto-stores it in a pocket.

## The problem

When PoV gives a jewel back to the player through its `Jewels.Give` (for example when you drop a jewel from the passive tree cursor while the inventory is closed, or when loose jewels are returned after spawning), it first creates a fresh item by name and writes the stored data of the jewel onto it afterwards. With PoV Pockets' `Auto-store pickups` on (section `5 - Contents`, on by default), PoV Pockets puts a copy of that fresh item into the pocket before PoV has written the data.

The jewel in the pocket is then a newly created one. Measured on one unique jewel: the roll was different, and the item level and the "born" marker were missing. Nothing is dropped and no error is logged.

Read from the code of both mods, not affected: taking a jewel out of a socket while the inventory is open.

## What it does

- Only while `Jewels.Give` is running, a Harmony prefix on `Inventory.AddItem(ItemData)` that runs before PoV Pockets writes the data of the jewel onto the fresh item, using PoV's own `Gem.ApplyTo`. PoV Pockets then copies the right jewel.
- It writes only if all of this is true: the item is going into the inventory of the player who gets the jewel, it is not in that inventory yet, its prefab is the jewel kind of this call, and nothing has been written in this call yet.
- The jewel ends up where it ends up without the plugin. The plugin never moves, drops or creates an item. PoV and PoV Pockets are not changed; PoV writes the same data once more afterwards, as before.
- Jewels without stored data are left alone; PoV creates those fresh, as before.
- It hooks `Jewels.Give` itself, so it also covers other mods that call it (for example PoV Cluster Jewels).
- One info line per returned jewel in the BepInEx log, starting with `Jewels.Give <jewel>:` (the log lines are in German).
- If the early write fails, a warning is logged once and PoV writes the data afterwards as before.

## Installation

Install with a mod manager (for example Gale), or put the DLL into `BepInEx/plugins/Valheim_Senfdeckel-PoV_Pockets_Jewel_Fix/`.

**Client only.** Not needed on the server. There is no version check between players: someone without the plugin can still join and simply still has the problem.

## Configuration

`BepInEx/config/senfdeckel.povpocketsjewelfix.cfg`:

| Section | Setting | Default | Meaning |
|---|---|---|---|
| General | Enabled | true | Jewels keep their rolls and data when PoV returns them to the bag and PoV Pockets auto-stores them. Off: the unpatched behaviour |

The setting is checked each time a jewel is returned.

## Compatibility and status

- Made for Path of Valheiman 7.2.1 and 7.3.0 and PoV Pockets 1.1.0. The plugin references neither mod: PoV is reached by reflection, PoV Pockets only through Harmony's list of patches.
- The plugin stays off and writes a log line if
  - PoV or PoV Pockets is not loaded;
  - `Jewels.Give(Player, Gem)`, `Gem.ApplyTo(ItemData)`, `Gem.Kind`, `Gem.Data`, `Kind.Id` or Valheim's `Inventory.AddItem(ItemData)` is missing or has another signature;
  - `Jewels.Give` no longer calls `Inventory.AddItem(name, ...)` first and `Gem.ApplyTo` after it;
  - the body of `Jewels.Give` or `Gem.ApplyTo` is not the one the fix was checked with. The plugin compares a fingerprint of the instructions (opcodes and the names of the methods, fields, types and strings they use);
  - PoV Pockets has no prefix on `Inventory.AddItem(ItemData)`, or its prefix would run before the fix.
- The stored fingerprints match PoV 7.0.2, 7.2.1, 7.3.0 and 7.4.0 (the offline tests ran against these) and, in a read-only check of the DLLs, 7.0.3 and 7.1.2; under 7.3.0 the plugin also reports itself active in the game. After a PoV update that changes one of the two methods it stays off until this plugin is updated.
- From PoV 7.5.0 on, `Jewels.Give` no longer calls `Inventory.AddItem(name, ...)`, so the plugin stays off with one warning line per start and hooks nothing (offline test against 7.5.0). It is not needed there (see the top).
- If PoV or PoV Pockets fixes the order itself, this plugin is no longer needed. PoV did so in 7.5.0. PoV Pockets 1.1.2 also handles it its own way (read from its code, not checked in the game); with 1.1.2 this plugin still works and writes the same data once more, which is harmless.

Status:

- The problem was measured in an automated in-game test on a local world, on one unique jewel, without the fix.
- **Checked in the game with an automated run, not by hand.** A scripted test client in a local world takes a unique jewel out of its socket with PoV Pockets' auto-store switched on; with the fix the jewel arrives with its rolls and data unchanged. That run passed on 2026-12-07 under PoV 7.2.1 and again under PoV 7.3.0, where the log also shows the plugin as active. It covers one jewel on one path (PoV's take-out). The plugin was part of our players' setup from 2026-12-07 to 2026-12-09 (PoV 7.2.1 and 7.3.0); since our Version 3.0.0 with PoV 7.5.1 it is no longer in it. No player has reported on a returned jewel.
- Offline test program: 26 tests with 133 checks, 0 failed, against PoV 7.0.2, 7.2.1, 7.3.0 and 7.4.0. It runs PoV's real `Jewels.Give` and `Gem.ApplyTo`, Valheim's `Inventory.AddItem(ItemData)` and PoV Pockets' copy routine. Valheim's `AddItem(name, ...)` and PoV Pockets' storing are stand-ins there; PoV Pockets' real prefix is hooked in to check target, priority and order, but is not executed.
- Read-only check of the hooked places in PoV, Valheim and PoV Pockets 1.1.0: 68 places, none missing.
- Not checked in the game: the clicks through the tree window (the run calls PoV's take-out directly), jewels other than that one unique jewel, and a character on a server.

## Credits

- [Path of Valheiman](https://valheim.hexium.gg/mods/treextr/PathOfValheiman) by treextr and [PoV Pockets](https://valheim.hexium.gg/mods/Valorshine/PoVPockets) by Valorshine. This is an **unofficial fix**, not affiliated with or endorsed by either author. It ships none of their code and hooks into them at runtime.
- Icon rendered with the author's own tools.

## Download

Releases are on Hexium: https://valheim.hexium.gg/mods/Valheim_Senfdeckel/PoV_Pockets_Jewel_Fix

## Building

C# 5, compiled with `csc` from .NET Framework 4 by the `Build-*.ps1` script in this repository. The script expects a
local Valheim dedicated server with BepInEx (and Path of Valheiman where needed) in a `server` folder next to the
`Tools` folder this project came from; adjust the paths to build elsewhere. Offline tests, where present, are in `test/`.

## License

All rights reserved. The source is published for reading and reference; no permission is granted to copy, modify or
redistribute it. See `LICENSE`.
