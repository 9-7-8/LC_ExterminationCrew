# Extermination Crew (Lethal Company v81)

You are a crew sent to a moon to kill the horrible monsters haunting it. Every monster you kill drops scrap, less scrap lies
on the floor, monsters stop spawning at a set hour so every moon has a finite number of them, and a crew that kills them all
earns a reward, delivered by dropship the next time you land at the Company.

Made for packs with more damage, more health and better weapons (for example EverythingCanDie Alternative, which makes
every monster killable and gives them health bars), but it works in an otherwise vanilla game too.

Everyone in the lobby needs it (LobbyCompatibility knows). The host runs the hunt; the host's settings count.

## What it does

| Part | Default | Settings |
|---|---|---|
| **Kills drop scrap.** One piece of vanilla scrap where the monster died, from its tier's list, worth the tier's range. Counts in the moon's scrap total. | on; tiers 0-4 ≈ 5 / 20 / 50 / 95 / 175 credits | `Scrap/KillsDropScrap`, `Drops - Tier N/Monsters, Items, MinValue, MaxValue`, `Drops/NoDrop`, `Drops/UnknownMonsterTier` |
| **Less floor scrap.** The game's scrap amount on each moon, times this. | 0.5 | `Scrap/FloorScrap` |
| **Last spawn hour.** No new monsters after it; the day's spawn curves are read earlier by the hours cut off, so spawns also start sooner. | 10 PM | `Spawning/LastSpawnHour`, `Spawning/LastSpawnHourPerMoon` |
| **Spawn amount.** Scales each moon's spawn curves and monster caps. | 1 (the game's own) | `Spawning/SpawnAmount` |
| **Clearing a moon.** Once spawning is over and every monster that counts is dead: a tip for everyone, and a reward of this share of the day's floor scrap, delivered as vanilla treasure by the store dropship at the next Company landing. Saved with the game. | 100 % | `Reward/ClearRewardPercent`, `Reward/RewardItems` |
| **What counts.** Not on the never-count list, able to hurt a player (read from the monster's code), and killable (`canDie`, read live). | circuit bees and mask hornets never count | `Counting/NeverCount`, `Counting/AlwaysCount` |
| **`monsters` on the terminal.** Killed today, left, whether more can come, the clear, and any reward waiting. Listed on the OTHER page. | | |
| **End-of-day screen.** "Monsters killed: 4 of 6", and MOON CLEARED. | on | `General/ShowOnEndOfDayScreen` |

Monster names in the settings are the game's (or their mod's) own names, or what the scan says; spaces and capitals don't
matter, so modded monsters can be listed too. Every setting shows in LethalConfig (soft dependency), most of them live.

## How it works

### Which monsters can hurt players
Nothing in the game marks a monster as harmless, so `Harm.cs` reads each kind's code once (HarmonyX
`PatchProcessor.ReadMethodBody`): the monster's class, the classes it inherits from up to `EnemyAI`, their nested classes
(coroutines and lambdas), and for a modded monster the methods it calls in its own assembly, two calls deep. A call to any
`PlayerControllerB` method whose name contains `Damage` or starts with `KillPlayer`, or to `SpawnExplosion` /
`CreateExplosion`, means it can hurt. The verdict for each kind is written to the log. `AlwaysCount` overrides it.

### Noticing kills (host only)
- `EnemyAI.Start` (postfix) and the game's `RoundManager.SpawnedEnemies` list: every monster on the moon is tracked.
- `EnemyAI.HitEnemy` (postfix): when it was last hit.
- `EnemyAI.KillEnemy` (prefix): the game runs it on the host for every kill, also kills that remove the body. A removal
  (`destroy`) counts as a kill only if something hit the monster in the last 20 seconds; otherwise the monster just left
  (a Kidnapper Fox with no weeds removes itself this way).
- Every frame: a monster whose `isEnemyDead` turned true some other way is a kill; one destroyed without dying is gone.

### Drops and values
The item is spawned like the game spawns scrap (`spawnedScrapContainer`, `fallTime = 0`, `NetworkObject.Spawn`). The game's
own value message (`RoundManager.SyncScrapValuesClientRpc`) resets the moon's totals, so the host sends a named message
with the item's id and value; clients apply it as soon as the item exists (up to 10 s later).

### Spawning
- `RoundManager.PlotOutEnemiesForNextHour`, `SpawnEnemiesOutside`, `SpawnDaytimeEnemiesOutside` (prefix + postfix): while
  the game plans an hour, the moon's spawn curve is swapped for a copy read `24 − LastSpawnHour` hours ahead and times
  `SpawnAmount`, then put back (the moon's own curves never stay changed, so other mods' changes still count). From the
  last spawn hour on, inside planning is skipped; outside, daytime and weed spawns (`SpawnWeedEnemies`) after it.
- `RoundManager.RefreshEnemiesList` (postfix): the power caps times `SpawnAmount`.
- `RoundManager.SpawnScrapInLevel` (prefix + postfix): `scrapAmountMultiplier` times `FloorScrap` while the game places
  scrap, then put back; the floor scrap's worth is remembered for the reward.

### Clearing and the reward
- Cleared when: past the last spawn hour (the game's hour count), no vent still holds a monster, nothing that counts is
  alive, at least one was killed, and the ship is still landed. Crew-wide: who killed what doesn't matter.
- `ItemDropship.Update` (postfix): at the Company, with a reward waiting and no store order, the same timer the game uses
  for its own orders. `LandShipOnServer`, `OpenShipDoorsOnServer`, `ShipLeave` (postfixes): the reward goes aboard,
  comes out as a few pieces of the reward items (about 150 each, at most 12), or waits for the next dropship.
- `GameNetworkManager.SaveGame` (postfix, in orbit): the waiting reward is saved in the save file (`ExterminationCrew_Reward`).
  `StartOfRound.ResetShip` (postfix): fired, it's gone.

### Everyone's screen
- `StartOfRound.Start` / `OnDestroy`: named messages (counts to everyone, a client asks once after joining).
- `Terminal.ParsePlayerSentence` (postfix): `monsters`. `Terminal.TextPostProcess` (postfix): the OTHER page line.
- `HUDManager.FillEndGameStats` (postfix): a copy of the screen's own scrap-total text, one line lower.
- `RoundManager.LoadNewLevel` (prefix) and `StartOfRound.ShipHasLeft` (postfix): a new day; the day's summary in the log.

## Public API
`ExterminationCrew.Api` (soft-depend on `nine78.exterminationcrew`): `KilledToday`, `MonstersLeft`, `SpawningOver`,
`MoonCleared`, `RewardWaiting`, `LastSpawnHour(moon)`, `Counts(monster)`, `Tier(monster)`; host: `SetTier(name, tier)`,
`AlwaysCount(name)`, `Killable(name)`, `AddReward(credits)`; events `MonsterKilled`, `ScrapDropped`, `MoonClearedEvent`,
`RewardDelivered`. Best effort stability: documented, may change before 1.0.

## Testing
See the table below. Every run: Modpack Builder's smoke test with the Core essentials and Blame Finder.

<!-- TESTS -->

## Credits
Code: GPL-3.0. The drop tiers come from a table made for GetLootForKills's config; no code from it or any other mod.
