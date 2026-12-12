# Filling the monster database (`monsters.json`)

How to add monsters from other mods to Extermination Crew's monster database. Written 2026-12-12 for the job of adding the top 100
monster mods plus every monster mod on Modpack Builder (the queue's item 25).

## Where it lives
- The database: [`src/ExterminationCrew/monsters.json`](../src/ExterminationCrew/monsters.json). It ships beside the DLL.
- The schema: `MonsterDatabase.Entry` in [`src/ExterminationCrew/MonsterDatabase.cs`](../src/ExterminationCrew/MonsterDatabase.cs).
- How the game uses it: "Monster database" in the [README](../README.md).
- The file has the form `{ "ecVersion": "0.4.2", "monsters": [ Entry, ... ] }`.
- It is sorted: the game's own monsters first, then the mods by assembly name, then each monster by name.
- Each monster is looked up by **name + mod** (lower case, trimmed). A changed `name` or `mod` means the entry is never found.

## One entry

| Field | What | Where to find it |
|---|---|---|
| `name` | `EnemyType.enemyName`, exactly | The mod's `EnemyType` asset (AssetRipper/UABE on its asset bundle), or the dump below |
| `mod` | The assembly name of the monster's AI class (`the game` for vanilla) | The DLL's assembly name. It is **not** the Thunderstore package name (`com.github.biodiversitylc.Biodiversity`, `Surfaced`) |
| `modVersion` | The BepInEx plugin version (`[BepInPlugin(guid, name, version)]`); vanilla is `game <gameVersionNum>` | The plugin class |
| `aiClass` | The `EnemyAI` subclass on the prefab | The decompiled code; the dump |
| `canHurt` | Can it lower a player's health or kill one at all? | Calls to `DamagePlayer`, `KillPlayer` or `DamagePlayerFromOtherClientServerRpc` in its code, including in coroutines and helper classes |
| `killsOutright` | Does a normal attack kill from full health? | `KillPlayer(...)` on contact, or `DamagePlayer(100+)` |
| `health` | Its starting health | `enemyHP` set in `Start` or `Awake`, or else the prefab's value |
| `canDie` | Does its own code let it die from hits? | `HitEnemy` override: does it lower `enemyHP` and call `KillEnemyOnOwnerClient`? Set false if it ignores hits or revives (Extermination Crew makes it killable anyway; this records the code) |
| `damage` | Damage per hit to a player at full health; 100 if `killsOutright`; 0 if `canHurt` is false | The `damageNumber` passed to `DamagePlayer` |
| `cooldown` | Seconds between hits | Its own timer around the hit (`timeSinceHit`, `attackCooldown`, a `WaitForSeconds`), or `OnCollideWithPlayer`'s timer |
| `speed` | The prefab's NavMeshAgent speed (m/s) | The dump |
| `chaseSpeed` | The agent speed its code sets while chasing; 0 = the prefab's | `agent.speed = ...` in the chase state |
| `powerLevel`, `maxCount` | `EnemyType.PowerLevel` and `MaxCount` (info only) | The dump |
| `source` | `decompiled <mod> <version>, checked <date> (<high/medium/low> confidence)` | |
| `notes` | One or two plain sentences: how it attacks, and anything odd (grabs, outright kills, only some moons) | |

When a number is a range, pick the usual case and put the range in `notes`. Examples: random damage, or damage that depends on
distance. If the code can't settle a number, write `low` confidence rather than guess quietly.

## The dump
Every launch with Extermination Crew writes `BepInEx/ExterminationCrew-monsters.json` in the same shape, for every monster loaded.

- It fills `name`, `mod`, `modVersion`, `aiClass`, `speed`, `powerLevel` and `maxCount` from the game.
- It also fills its best reading of the rest from the code (`Harm.cs`).
- Start each new entry from that file, then check the attack fields by hand in the decompiled code.
- The hand check matters: the reading misses damage done in coroutines and helper classes.

## The mod list
- **Modpack Builder:** [`data/mods.json`](https://github.com/9-7-8/LC_ModpackBuilder/blob/main/data/mods.json) in LC_ModpackBuilder. Take the mods in the sections `new-monsters`, `scp`, `mascot-horror`, `unreal`, `oneshot-deltarune`, `minecraft` and `masked` (each mod's `section`).
- **Top 100:** Thunderstore's Lethal Company community, category Monsters, sorted by downloads. Keep only mods updated for v81 (the game's current version); the `v81_cutoff` date in Modpack Builder's `mods.json` says which.
- Skip these:
  - mods that only reskin or replace a vanilla monster (no new `EnemyType`);
  - modpacks;
  - mods whose monsters are already in the database at the same version.

## Already in it (88, version 0.4.2)
- The game's own 30.
- From mods (assembly, count):
  - BigEyes 1, BigMouth 1, CountryRoadCreature 1, Gnomes 1, JPOGTrex 1, LethalCompanyHarpGhost 3,
    LethalCompanyVileVendingMachine 1, LethalSirenHead 1, Locker 1, MoonsweptTeam.Moonswept 2, Peepers 1, PjonkGoose 1.
  - ProjectSCP.HeavyItemSCPs 2, ProjectSCP.SCP1507 2, ProjectSCP.SCP2006 1, ProjectSCP.SCP3166 1, ProjectSCP.SCP682 1, ProjectSCP.SCP999 1.
  - Reiko888.BloodWitch 1, Reiko888.Observers 1, Roller 1, SCP939 1, Scopophobia 1, SkullEnemy 1, SoulDev 2, Surfaced 7, TheFiend 1,
    TheRollingChair 1, TheThing 1, VectorV.TheCabinet 1, VoodooEnemy 1, WesleysInteriorTools 3, Zeldahu.LethalAnomalies 3,
    com.github.biodiversitylc.Biodiversity 8, menstalker_yaboiduckisnickerbar 1.

## Added 2026-12-12 (75, queue item 25; not yet launched in game)
Read from the decompiled code of the newest Thunderstore version of each mod (the Monsters top 100 updated for v81, plus Modpack
Builder's monster sections: 139 packages, 60 with monsters). Names, PowerLevel, MaxCount and prefab speed/health come from the mods'
asset bundles. 37 entries are high confidence, 35 medium, 3 low (Duck, Football, Lurker).

- From mods (assembly, count): AnomalousDucks 1, BlindPups 1, BrutalCompanyMinus 3, DontTouchMe 1, FootballEntity 1, Gnomes 1
  (blueGnome), HerobrineMod 1, ImmortalSnail 1, MoaiEnemy 9, Nuclear_Fox.LethalPlaytime 4, Nuclear_Fox.SmilingCritters 8,
  ProjectSCP.SCP173 1, ProjectSCP.SCP3199 1, ProjectSCP.SCP4666 1, ProjectSCP.SCP966 1, ReindogFan1372.ReindogDLL 1, RollingGiant 1,
  ScarletMansion 3, SCP053 1, SCP106 1, SlendermanMod 1, SoulDev 1 (Soul_Devourer, the daytime one), TheDoctor 2,
  Welcome_To_Ooblterra 8, WesleysInteriorTools 4, Zeldahu.LethalAnomalies 1 (ScrapBunny).
- 16 under `the game`: other mods' monsters that use the game's own AI class (Wesley's Enemy Variants' 15, Ooblterra's Ghost
  Player). EC keys them by their own name, so each is its own entry; numbers are the vanilla monster's with the prefab's changes.
- Kill-on-touch with no timer has `cooldown` 0, as the vanilla outright killers do (check 2 below allows it for `killsOutright`).
- New entries also carry `powerLevel` and `maxCount`.

### Left to do
- Launch with these mods (check 3 below) and look at "Numbers from"; run the damage test on the medium/low ones, first Duck
  (the game's debug `TestEnemy`, recorded harmless without the game's code), Football, Lurker, the Moai, Boxy Boo, Huggy Wuggy,
  Miss Delight and scp173 (cooldown in frames).
- Not covered: SCP-4666's Evil Flesh Doll (a second AI with no EnemyType row in the scan); Lethargique Creatures (builds its
  creatures at runtime on LethalPlaytime/SmilingCritters prefabs); Snowlance's Rats (not an `EnemyAI`, so EC doesn't see them).
- Mods not in this pass: monster mods outside the top 100 and Modpack Builder, and the top-100 mods last updated before v81
  (e.g. x753's Mimics).

## Measured differences
The damage test (Debug builds, `--ec-damagetest --ec-dmg=Name,Name`) spawns each monster next to a player who can't be hurt. It
records every hit. Its first run is in [`test-logs/2026-12-12-damage-test`](../test-logs/2026-12-12-damage-test).

- The Bunker Spider hit for 35, not the code's 90: Arachnophilia's "Spider Damage" setting (default 35) changes it.
- The database records each monster's **own** code, not other mods' changes.

## Checking the result
1. The file still parses, and `name + mod` is unique.
2. `killsOutright` implies `damage` 100. `canHurt` false implies `damage` 0. `cooldown` is above 0 for anything that hurts,
   except an outright kill on touch with no timer (0, as in the vanilla entries).
3. Launch with the new monsters installed. In `BepInEx/ExterminationCrew-monster-tiers.txt` each new monster's "Numbers from"
   column should show your `source` text (a blank means it was read from the code instead: check `name`, `mod` and `modVersion`).
4. Optionally run the damage test on a few new monsters and compare.
5. Bump `ecVersion` only with a release.
