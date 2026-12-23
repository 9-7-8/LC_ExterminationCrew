# Health for monsters that ship unkillable (0.4.37)

The owner's ask (2026-12-23): "monsters which normally have the unkillable flag should by default have a lot of health, because a LOT
of mods have given their mobs with the unkillable flag 1 health (cause ordinarily it wouldn't matter), so we need to balance around
that (it'll also mean a lot of mobs will need to have their tier rebalanced)". The pack's rule for prices: money buys gear, scrap buys
progression. Drops and bodies are scrap, so they follow how hard a monster is to kill.

## How a monster's health is chosen

A monster *ships unkillable* when its own `EnemyType.canDie` is false (noted before Extermination Crew marks it killable), when
monsters.json says `"canDie": false` (its code ignores hits), or when the monster table (API or ecstats.json) says `"canDie": false`.
Traps keep the game's rules and are left out. For such a monster the default of its `Monster health/<name>` line is, first found:

1. its hand-written health (API or ecstats.json), as before;
2. its own health, when its own mod gives it at least `Monster health/UnkillableKeepOwnHealthFrom` (12) and less than 99. 99, 100,
   1000 and 10000 are stand-ins for "never dies", not real numbers;
3. `ecHealth` in monsters.json (the table below);
4. a guess from its attack: 8 if it can't hurt anyone, 25 if a hit does 50 or more or kills outright, else 15; times 1.5 when the game
   rates its power 3 or more.

`Monster health/UnkillableHealthScale` (1) multiplies 3 and 4 for every line still at its default. `Monster health/UnkillableMonstersHealth`
(on) switches all of this off, which gives back each monster's own health. A line the pack changed always wins. A line still at the
0.4.36 default (its own health) moves to the new one at the first lobby; the log says "was an older version's default".

The scale, in shovel hits (a shovel does 1). The game's own killable monsters for comparison: Hoarding bug 3, Thumper 4, Bracken 5,
Nutcracker 5, Butler 8, Eyeless dog 12, Giant Sapsucker 28, Forest Keeper 38.

| Kind of monster | Health |
|---|---|
| Harmless (can't hurt a player) | 8 |
| Small, or light hits | 10-15 |
| Person-sized, heavy hits | 20 |
| Person-sized, kills in one hit | 25-30 |
| Large | 35-40 |
| Giant (Leviathans, Old Bird, Siren Head, NutSlayer) | 50-60 |

## Tiers, drops and bodies

- **Danger tier (D to S)** is worked out at each lobby from health, damage and attack speed (`Danger.cs`), so it follows the new health
  by itself. Every side's monsters are split into equal shares, so when these monsters climb, some killable ones slide down a letter.
  The letters below are an estimate on the monster list of the 2026-12-12 pack test; the real ones are in
  `BepInEx/ExterminationCrew-monster-tiers.txt` after a lobby.
- **Drop tier (0 to 4)** is the `Drops - Tier N/Monsters` lists. Each monster's new danger score is compared with the game's own
  killable monsters in each drop tier (tier 1 up to about 5.1, Hoarding bug and Baboon hawk; tier 2 up to about 7.5, Thumper to Eyeless
  dog; tier 3 up to about 9, Forest Keeper). A monster never moves down. Tier 4 stays empty: no monster here is deadlier than the game's
  tier 3 ones. Monsters with no line before were placed by power level; they now have one. A tier list still exactly at the 0.4.36
  default takes the new one at start.
- **Body value** is `bodyValue` in monsters.json, which beats Extermination Crew's own `BodyValues` defaults (but not a line the pack
  added or changed). It follows the danger score along the game's own body prices (score 5 → about 90, 6.2 → 130, 7.1 → 185,
  8.24 → 250, Forest Keeper's), ±13 %. A body only gets a new value when that is at least 5 % above its old one. Harmless monsters keep
  the harmless price (4-10, drops 2-6). Weights are unchanged.

## Every monster changed

From monsters.json (66 monsters that ship unkillable, traps left out). "In the pack" = its mod is in the pack's package folder of
2026-12-23. Health 0.4.36 is what Extermination Crew used before (its own, at least 1, at most 500). Body values are before
the multipliers.

| Monster | Mod (assembly) | In the pack | Health 0.4.36 → 0.4.37 | Danger score | Danger tier (estimate) | Drop tier | Body value |
|---|---|---|---|---|---|---|---|
| Blob | the game | yes | 3 → 15 | 5.3 → 6.91 | in B→A, out B→A | 1 → 2 | 75-120 → 150-195 |
| Clay Surgeon | the game | yes | 3 → 20 | 5.71 → 7.6 | in B→A, out A | 2 → 3 | 150-200 → 185-240 |
| Corpse Crawler | the game | yes | 3 → 12 | 4.11 → 5.48 | in D→C | 1 → 2 | 75-100 (unlisted) → 90-120 |
| Dark Spring | the game | yes | 3 → 25 | 5.53 → 7.64 | – | 2 → 3 | 75-100 (unlisted) → 190-245 |
| Docile Locust Bees | the game | yes | 3 → 8 | – | F | harmless drop (2-6) | harmless 4-10 |
| Earth Leviathan | the game | yes | 3 → 60 | 5.71 → 8.7 | out A→S | 3 | 75-100 (unlisted) → 235-305 |
| Emma | the game | yes | 99 → 25 (own was a stand-in) | 9.2 → 7.82 | – | 3 | 125-150 (unlisted) → 195-255 |
| Girl | the game | yes | 3 → 25 | 5.71 → 7.82 | in A→S | 3 | 200-250 |
| Hailey | the game | yes | 99 → 25 (own was a stand-in) | 9.2 → 7.82 | – | 3 | 125-150 (unlisted) → 195-255 |
| Ice Leviathan | the game | yes | 3 → 60 | 5.71 → 8.7 | – | 2 → 3 | 125-150 (unlisted) → 235-305 |
| Jester | the game | yes | 3 → 30 | 5.71 → 8.01 | in A→S | 3 | 215-245 |
| Puffer | the game | yes | 3 → 15 | 4.11 → 5.71 | in D→C, out D→B | 1 → 2 | 85-105 → 100-130 |
| RadMech | the game | yes | 3 → 50 | 4.33 → 7.13 | out C→A | 3 | 250-300 |
| Red Locust Bees | the game | yes | 3 → 10 | 4.19 → 5.39 | in D→C, out C | 1 → 2 | 75-100 (unlisted) → 90-115 |
| Spring | the game | yes | 3 → 25 | 5.53 → 7.64 | in B→S, out A→S | 2 → 3 | 145-195 → 190-245 |
| AnomalousDuck | AnomalousDucks | no | 1 → 8 | – | F | harmless drop (2-6) | harmless 4-10 |
| BigEyes | BigEyes | yes | 3 → 25 | 5.71 → 7.82 | in B→S | 2 → 3 | 75-100 (unlisted) → 195-255 |
| NutSlayer | BrutalCompanyMinus | no | 6 → 50 | 6.4 → 8.52 | – | 3 | 175-200 (unlisted) → 225-295 |
| Spring | BrutalCompanyMinus | no | 3 → 25 | 5.53 → 7.64 | – | 2 → 3 | 145-195 → 190-245 |
| Prototax | com.github.biodiversitylc.Biodiversity | yes | 1 → 15 | 3.04 → 5.71 | out D→B | 1 → 2 | 75-100 (unlisted) → 100-130 |
| CountryRoadCreature | CountryRoadCreature | yes | 3 → 35 | 5.71 → 8.16 | in A→S | 2 → 3 | 75-100 (unlisted) → 215-275 |
| Football | FootballEntity | no | 3 → 25 | 5.71 → 7.82 | – | 2 (by power level) → 3 | 125-150 (unlisted) → 195-255 |
| blueGnome | Gnomes | yes | 4 → 8 | – | F | harmless drop (2-6) | harmless 4-10 |
| redGnome | Gnomes | yes | 4 → 8 | – | F | harmless drop (2-6) | harmless 4-10 |
| Herobrine | HerobrineMod | no | 3 → 30 | 5.71 → 8.01 | – | 2 (by power level) → 3 | 125-150 (unlisted) → 205-265 |
| ImmortalSnail | ImmortalSnail | no | 1 → 40 | 4.62 → 8.29 | – | 1 (by power level) → 3 | 75-100 (unlisted) → 220-285 |
| Siren Head | LethalSirenHead | yes | 1 → 60 | 4.62 → 8.7 | out B→S | 1 (by power level) → 3 | 75-100 (unlisted) → 235-305 |
| Locker | Locker | yes | 3 → 25 | 5.71 → 7.82 | in A→S | 2 → 3 | 75-100 (unlisted) → 195-255 |
| Cleaning Drone | MoonsweptTeam.Moonswept | yes | 3 → 8 | – | F | harmless drop (2-6) | harmless 4-10 |
| Mobile Turret | MoonsweptTeam.Moonswept | yes | 3 → 20 | 4.11 → 6.0 | in D→B | 2 | 75-100 (unlisted) → 105-140 |
| Boxy Boo | Nuclear_Fox.LethalPlaytime | no | 3 → 20 | 4.07 → 5.95 | – | 3 (by power level) → 3 | 175-200 (unlisted) |
| Huggy Wuggy | Nuclear_Fox.LethalPlaytime | no | 3 → 25 | 4.02 → 6.12 | – | 2 (by power level) → 2 | 125-150 (unlisted) |
| Miss Delight | Nuclear_Fox.LethalPlaytime | no | 3 → 20 | 5.71 → 7.6 | – | 1 (by power level) → 3 | 75-100 (unlisted) → 185-240 |
| scp173 | ProjectSCP.SCP173 | no | 1 → 30 | 4.62 → 8.01 | – | 2 → 3 | 175-200 (unlisted) → 205-265 |
| SCP-2006 | ProjectSCP.SCP2006 | yes | 1 → 8 | – | F | harmless drop (2-6) | harmless 4-10 |
| SCP-3166 | ProjectSCP.SCP3166 | yes | 1 → 25 | 3.04 → 6.22 | in D→B | 1 → 2 | 75-100 (unlisted) → 115-150 |
| SCP682 | ProjectSCP.SCP682 | yes | 18 → 18 (own kept) | 5.71 → 5.71 | in A→C | 2 | 75-100 (unlisted) → 100-130 |
| SCP-999 | ProjectSCP.SCP999 | yes | 1 → 8 | – | F | harmless drop (2-6) | harmless 4-10 |
| Roller | Roller | yes | 1 → 20 | 4.21 → 7.2 | in D→A | 1 → 2 | 75-100 (unlisted) → 165-215 |
| RollingGiant | RollingGiant | yes | 3 → 30 | 5.37 → 7.67 | – | 2 → 3 | 75-100 (unlisted) → 190-245 |
| Ghost Knight | ScarletMansion | no | 1 → 25 | 3.93 → 7.13 | – | 1 (by power level) → 2 | 75-100 (unlisted) → 165-210 |
| Knight | ScarletMansion | no | 1 → 25 | 2.87 → 6.03 | – | 1 (by power level) → 2 | 75-100 (unlisted) → 110-140 |
| Shy guy | Scopophobia | yes | 100 → 40 (own was a stand-in) | 9.21 → 8.29 | in S | 3 | 75-100 (unlisted) → 220-285 |
| SCP 053 | SCP053 | no | 3 → 20 | 5.71 → 7.6 | – | 2 → 3 | 75-100 (unlisted) → 185-240 |
| SCP 106 | SCP106 | no | 3 → 30 | 4.33 → 6.62 | – | 2 | 175-200 (unlisted) |
| Skull | SkullEnemy | no | 1 → 12 | 4.62 → 7.09 | in B→A | 2 | 75-100 (unlisted) → 160-210 |
| SlendermanEnemy | SlendermanMod | no | 1 → 30 | 4.62 → 8.01 | – | 1 (by power level) → 3 | 75-100 (unlisted) → 205-265 |
| Bruce | Surfaced | yes | 1 → 30 | 4.62 → 8.01 | out B→S | 2 → 3 | 75-100 (unlisted) → 205-265 |
| Horse | Surfaced | yes | 1 → 8 | 2.4 → 4.39 | F | harmless drop (2-6) | harmless 4-10 |
| Mantis Shrimp | Surfaced | yes | 1 → 15 | 4.62 → 7.31 | in B→A | 2 | 75-100 (unlisted) → 170-225 |
| Scary | Surfaced | yes | 1 → 8 | – | F | harmless drop (2-6) | harmless 4-10 |
| Doctor's Corpse | TheDoctor | no | 1 → 15 | 3.54 → 6.22 | – | 1 (by power level) → 2 | 75-100 (unlisted) → 115-150 |
| The Fiend | TheFiend | yes | 500 → 40 (own was a stand-in) | 10.13 → 7.6 | in S→A | 3 | 75-100 (unlisted) → 185-240 |
| Chair | TheRollingChair | yes | 3 → 20 | 5.71 → 7.6 | in B→A | 2 → 3 | 75-100 (unlisted) → 185-240 |
| Thing | TheThing | yes | 3 → 30 | 5.71 → 8.01 | in A→S | 2 → 3 | 75-100 (unlisted) → 205-265 |
| VoodooEnemy | VoodooEnemy | yes | 50 → 50 (own kept) | 6.91 → 6.91 | in S→A | 2 | 75-100 (unlisted) → 150-195 |
| Baby Lurker | Welcome_To_Ooblterra | no | 1 → 10 | 1.83 → 3.98 | – | 1 (by power level) → 1 | 75-100 (unlisted) |
| Enforcer | Welcome_To_Ooblterra | no | 1 → 40 | 4.62 → 8.29 | – | 3 (by power level) → 3 | 175-200 (unlisted) → 220-285 |
| Eye Security | Welcome_To_Ooblterra | no | 1 → 30 | 4.62 → 8.01 | – | 1 (by power level) → 3 | 75-100 (unlisted) → 205-265 |
| Lurker | Welcome_To_Ooblterra | no | 1 → 8 | – | F | harmless drop (2-6) | harmless 4-10 |
| Oobl Ghost | Welcome_To_Ooblterra | no | 12 → 12 (own kept) | – | F | harmless drop (2-6) | harmless 4-10 |
| DroopMan | WesleysInteriorTools | yes | 3 → 25 | 5.71 → 7.82 | – | 2 → 3 | 75-100 (unlisted) → 195-255 |
| Gilded jester | WesleysInteriorTools | yes | 3 → 35 | 5.71 → 8.16 | – | 2 → 3 | 175-200 (unlisted) → 215-275 |
| Smile | WesleysInteriorTools | yes | 3 → 25 | 5.53 → 7.64 | in B→S | 2 → 3 | 75-100 (unlisted) → 190-245 |
| ScrapBunny | Zeldahu.LethalAnomalies | yes | 2 → 12 | 2.35 → 4.06 | – | 1 (by power level) → 1 | 75-100 (unlisted) |
| Tourist | Zeldahu.LethalAnomalies | yes | 500 → 40 (own was a stand-in) | 10.82 → 8.29 | out S | 2 → 3 | 75-100 (unlisted) → 220-285 |

Killable monsters whose estimated danger letter moved as a side effect (equal shares per side): Baboon hawk (in C→D, out B→C), Hoarding bug
(C→D), Bunker Spider (B→C), Thumper (B→C), Butler (B→C), Bracken, Nutcracker, Maneater and Masked (A→B), Eyeless dog (S→A), SCP-939,
Harp ghost, Arachnohead, Men-stalker and Honey stinger (C→D), Observer, Coil Crab and Giant Sapsucker (A→B), Soul Devourer and SCP-323-1
(B→C), the bagpipe and enforcer ghosts, Aloe and Ogopogo (S→B), Pjonk goose, SCP-427-1 and T-rex (S→A).

## Not in monsters.json

Monster mods in the pack that aren't in the database (for example Don't Blink's SCP-173, Rats, Site 112, Secret Labs, Huntdown and
Creepy Girl; not checked yet whether they ship unkillable) get the guess (rule 4) if they do. Their lines show in the tier table as "guessed from its attack"; add them to
monsters.json (`ecHealth`, `bodyValue`) and the drop tier lists once checked.
