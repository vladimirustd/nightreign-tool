# Nightreign Tool

A tool beside the game for **modded Elden Ring Nightreign** (game 1.3.3): control your character, the run and the game while you play. It
works with the mods that are played online through **Server Redirector** or **Seamless Co-op**, with other mods, and with the plain game
started without Easy Anti-Cheat. `Nightreign Tool.exe` is one file; it needs the .NET 10 desktop runtime.

## It finds your mod by itself
- Start your mod as you always do, before or after the tool. The tool sees which mod the running game has: from Mod Engine 3's own record of
  the start, and from the DLLs in the game. Settings shows what it found and how it knows.
- The first time it reads the mod's files and the game's (they are only read, never changed), which takes less than a minute. From them it makes its lists:
  items, relics, effects, heroes, creatures and their moves, bosses, maps. So what your mod adds is there, what it takes away is not, and names, pictures and numbers are the mod's.
- A function that your mod has nothing for is left out: on every page, in the search and on the keys. Settings names it and the reason.
- After an update of the mod the lists are made anew by themselves. Another mod gets lists of its own, and stars, sets and creature keys are kept for each mod.
- Does it find the wrong folder, or none? Settings, `Choose…`: the folder with the mod's `regulation.bin`.

Read and checked without the game: four large mods, one small mod with a new hero, and the plain game. **Not tried yet: a run with Seamless Co-op.** More than three players in a run are counted, but the game
has room for the shared creatures of its first players only; for the others the tool says so and brings nobody.

## Start
1. Start your mod, and `Nightreign Tool.exe`, in any order. "Attached" at the top right means it works.
2. Search any function or page with `Ctrl+K`; with nothing typed it shows what you used last. The star at the beginning of a line keeps the function on the Quick page.
3. A right click on any function sets its hotkey, moves it on the Quick page or brings you to its page. `Ctrl+Z` takes back your last change,
   `Ctrl+1` to `Ctrl+9` open the first pages, `Ctrl+PgUp` and `Ctrl+PgDn` go through all, `Esc` empties a search.

It stays off when Easy Anti-Cheat runs: that is the official game. **Never use it there.** It changes the memory of the running game, which is against the
game's terms of service, and what it unlocks or makes stays in the mod's save: keep a copy of a save you care about.

## With other players
- Play with people who know that you use it. What changes the run changes it for them too.
- Functions that only touch you always work. For what your teammates see the tool asks once per run; what was left on from playing alone goes off when others join.
- The mark behind a function's name says what teammates see: two people = they see it, one of them only an outline = a part of it, a screen = only in your game, one person = made for playing alone.
- Nobody else needs the tool: what is shared uses only the game's own messages (weapons, garb, relics, dropped items, up to 6 creatures of yours, whose side an enemy is on).

## Pages
| Page | What it does |
|---|---|
| Quick | your favorites, what is on now, what you used last, undo, turn everything off, profiles |
| Map | the map of the run or any other: places, bosses, both nights, ring, players and enemies near you; double click goes there; replace one enemy |
| Fun | tricks, challenges and hunts |
| Overlay | 17 panels over the game: boss bar, target, fight meter, build-up, team, compass, map, clock and more, each with a size and a place of its own |
| Player | health, focus, survival, damage, speed, no clip, positions, level, hero and garb, runes, flasks, what you get at the start |
| Items | the mod's weapons, talismans, consumables and garbs with pictures; affinity, level, ash of war, spells, effects; sets; what a run never gives |
| Relics | presets, vessels and single relics, changed at once; new relics with the effects you choose |
| Effects | powers, weapon and relic effects, curses, every special effect; what is on you now |
| Be a creature | turn into any creature and play it, with its own moves on your keys |
| Creatures | bring any creature, boss, Nightlord or Nightfarer, against you or on your side; companion, waves, invasions |
| Bosses | the Boss Replacer, double bosses, a weapon from every boss you bring |
| Enemies | what all enemies do or cannot do, whose side they are on, sizes |
| Target | the one you lock on to: health, poise, build-up, defenses, moves |
| Rules | runes, prices, ring damage, flasks, costs, enemy strength, revives: multiplied while on |
| Camera | first person, over the shoulder, from above, distance, field of view, a free camera |
| Utility | game speed, frame limit, menus from anywhere, shifting earth, weather, unlocks |
| Advanced | the game's tables, special effects and event flags by number, lists of characters and events |
| Settings | hotkeys, the mod, Crash Guard, the tool's data |

## Good to know
- A creature marked `new` is one that the plain game does not have. Behind a name with `?` stands a guess: the mod gives that creature no name, and its model has the number of one from another Souls game.
- Some creatures of mods have mistakes in their animations or bones that can end the game. The tool finds them in the files: Crash Guard (Settings, on) leaves the bad step out, and with
  others in the run these creatures are not brought.
- Alone you can have 40 creatures at once, fewer when the game's memory for them gets full. With others 6 at once, and everybody sees and fights the same ones.
- With others in the run a creature against you may keep the look of a spirit: the effect that takes it off is one that only some mods bring, the plain game has none.
- When you close the tool or use `Turn Everything Off`, what it changed in the game goes back. Relics, garbs, key items and unlocks stay in the save; before its first such change the tool
  copies the save into `data\save copies\` (the last 10 are kept).
- The tool made for another version of the game cannot work: after an update of the game wait for a new one.

## Files and privacy
The tool keeps its settings in `data\` beside it, and what it knows of each mod in `data\mods\`. It sends nothing anywhere. No files of the game or of a mod are part of the program.

## Build it
1. Install the .NET 10 SDK (x64, Windows): https://dotnet.microsoft.com/download/dotnet/10.0
2. Open PowerShell in this folder (the one with `publish.ps1`) and run:
   `powershell -ExecutionPolicy Bypass -File .\publish.ps1`
3. `Nightreign Tool.exe` is now in the folder above this one. The first build downloads three packages from nuget.org (Iced, ZstdSharp.Port, BCnEncoder.Net).

## Credits
- [NightfarerTool](https://github.com/1recyclebin1/NightfarerTool) by Recycle, on which this is built (MIT license, `LICENSE`; its own readme with its credits: `README-NightfarerTool.md`),
  and [TarnishedTool](https://github.com/borgCode/TarnishedTool), on which that is built (MIT license).
- Table layouts, row names and model names: [Smithbox](https://github.com/vawser/Smithbox) and [Paramdex](https://github.com/soulsmods/Paramdex). Names of maps: [DarkScript3](https://github.com/AinTunez/DarkScript3).
- [Iced](https://github.com/icedland/iced), [ZstdSharp](https://github.com/oleg-st/ZstdSharp), [BCnEncoder.NET](https://github.com/Nominom/BCnEncoder.NET).
- [Mod Engine 3](https://github.com/garyttierney/me3), whose records say which mod runs.

Not made or endorsed by FromSoftware, Bandai Namco or the authors of any mod.
