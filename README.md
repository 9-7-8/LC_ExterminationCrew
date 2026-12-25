# Extermination Crew

A Lethal Company v81 mod that pays you to kill monsters instead of sneaking past them. Every monster can die, every kill drops scrap, and a crew that clears a moon of its monsters gets a reward in silver bars at the Company.

![An Eyeless Dog's body, ready to grab](docs/body-eyeless-dog.png)

## What you get
- **Every monster can die.** Each one has health you can set, modded monsters too. Monsters that were never meant to die get real health: a Coil-head takes 25 shovel hits, a Jester 30, an Earth Leviathan 60.
- **Every kill drops scrap.** One piece of vanilla scrap where the monster died. The more dangerous the monster, the more it is worth.
- **Kills pay silver.** A kill by a player, or by a trap you made safe with Company R&D, earns silver bars delivered at the Company.
- **Less scrap on the floor.** Only half the usual scrap lies around the facility, so kills make up the rest.
- **A moon you can clear.** Inside monsters are all out of the vents by 4 PM and outside ones stop at 10 PM. On an eclipsed moon the whole day's monsters are out when you land. Kill every monster that came out of the vents and the moon is cleared.
- **The clear reward.** Paid for the monsters you cleared: the more and the deadlier, the bigger. It comes as silver bars by dropship the next time you land at the Company, and it is saved with your game.
- **No instant deaths.** Monsters that kill in one hit deal 100 damage, so armour and health upgrades count. Monsters that grab you hurt you and let go.
- **Your own fists.** An empty hand and a left click punches monsters and players. Punches break spider webs and knock off a Snare Flea.
- **Hit markers.** A marker on your crosshair, the damage you did, the health left, and a line saying who killed what.
- **Hunter's gear.** A Witchstone shows monsters through walls for a while. A bottle of Pheromones draws idle monsters to it. Each has a ship version used from the terminal.
- **Terminal pages.** `monsters` shows kills today and how many are left. `hunt` lists which monsters still have to die. The moons page lists moons by danger letter, easiest first. The end-of-day screen shows "Monsters killed: 4 of 6".
- **Fair counting.** Monsters that can't hurt you never count, and mobs that can't move (the Vile Vending Machine, Cadaver Growths) are traps, not monsters.
- **More variety.** A monster type is less likely each time it is picked that day, has a daily cap and never spawns twice in a row.
- **Smarter monsters.** Monsters stuck in the back of the facility are walked toward the entrance. Monsters with no player to chase go after the Masked, and the Masked set off traps as players do.
- **Bodies to sell, if you want them.** Turn on `Bodies/KillsLeaveBodies` and each monster leaves its own body, shrunk so you can carry it and sell it.

## What it needs
- **Lethal Company v81**, BepInExPack and [Silver Bars](https://github.com/9-7-8/LC_SilverBars), which delivers the rewards.
- **Everyone in the lobby needs it.** The host runs the hunt and the host's settings count.

## Works with
- **Company R&D:** the gear and the punch upgrades become research projects, and its safe traps earn kill pay. Without it the gear is bought in the store.
- **LethalConfig** (settings in game), **Store Sections**, **LobbyCompatibility**, **LethalLevelLoader** and **DawnLib** (moons page, saves), **Ship Inventory**, **Crew Expendable** (its dead crews carry weapons more often) and **Fair AI**.
- **It replaces** EverythingCanDie Alternative and Hitmarker, and turns them off if they are installed. Lethal Hands is not needed. If it is installed, its punch is used and ours stays off.
- **Modded monsters** work without set-up. Mod makers can give their monsters their own numbers (see the developer notes).

## Settings
In `BepInEx/config/nine78.exterminationcrew.cfg`, or in game with LethalConfig. The ones that matter most:

| Setting | Default | What it does |
|---|---|---|
| `Scrap/FloorScrap` | `0.5` | Share of the game's floor scrap that still spawns |
| `Scrap/KillsDropScrap` | on | Kills drop scrap |
| `Bodies/KillsLeaveBodies` | off | Kills leave a body to sell |
| `Kill payout/SilverForKills` | on | Kills pay silver bars |
| `Reward/ClearRewardPerDangerPoint` | `20` | Size of the clear reward |
| `Spawning/LastSpawnHour`, `InsideLastSpawnHour` | `22`, `16` | When outside and inside monsters stop coming |
| `Monster damage/NoInstantKills` | on | One-hit kills deal 100 damage instead |
| `Punching/EmptyHandPunch` | on | Fists |
| `Counting/NeverCount`, `AlwaysCount` | | Which monsters count for the clear |
| `Monster health/<name>` | | Health of each monster |

Every part has its own settings. The full list is in [DEVELOPERS.md](DEVELOPERS.md#what-it-does).

## Install
Unzip a [release](https://github.com/9-7-8/LC_ExterminationCrew/releases) into your profile's `BepInEx/plugins`, together with Silver Bars.

## Known limits
- The Witchstone and Pheromones models are simple placeholder shapes.
- Carrying and selling a monster's body by hand has not been tried.

## Testing
Tested with automated in-game self-tests, alone and with two copies of the game over LAN on one PC. Not yet played with a second player. Every test run is in [DEVELOPERS.md](DEVELOPERS.md#testing).

## Licence and credits
Code: GPL-3.0, see [LICENSE](LICENSE). Body prices, weights and hands default to Sell Bodies' settings (malco's SellBodies, updated by Entity378 as SellBodiesFixed, MIT); none of its code or art is used. The drop tiers come from a table made for GetLootForKills's config; no code from it or any other mod. The Witchstone and Pheromones models are simple shapes made in code by this mod (placeholders); their icons and sounds are borrowed at run time from the game's own Magnifying glass and Perfume bottle, nothing is shipped.

**Developers and modpack makers:** how it works, every patched game method, the public API and the monster table are in [DEVELOPERS.md](DEVELOPERS.md).
