# Extermination Crew (Lethal Company v81)

You are a crew sent to a moon to kill the horrible monsters haunting it. Every monster you kill drops scrap, less scrap lies
on the floor, monsters stop spawning at a set hour so every moon has a finite number of them, and a crew that kills them all
earns a reward, delivered by dropship the next time you land at the Company.

Made for packs with more damage, more health and better weapons (for example EverythingCanDie Alternative, which makes
every monster killable and gives them health bars), but it works in an otherwise vanilla game too.

Everyone in the lobby needs it (LobbyCompatibility knows). The host runs the hunt; the host's settings count.

Hard dependency since 0.4.23: [Silver Bars](https://github.com/9-7-8/LC_SilverBars) 0.1.0 (`nine78.silverbars`), which delivers the full-clear reward.

## What it does

| Part | Default | Settings |
|---|---|---|
| **Kills drop scrap.** One piece of vanilla scrap where the monster died, from its tier's list, worth the tier's range. Counts in the moon's scrap total. | on; tiers 0-4 ≈ 22 / 40 / 68 / 112 / 190 credits (since 0.4.10) | `Scrap/KillsDropScrap`, `Drops - Tier N/Monsters, Items, MinValue, MaxValue`, `Drops/NoDrop`, `Drops/UnknownMonsterTier` |
| **Kills leave bodies.** The monster's own model as it lay dead, shrunk to at most 1.3 m, to carry back and sell. Sell Bodies' prices, weights and hands as defaults; unlisted (modded) monsters by power level. Masked leave their mask. On top of the scrap drop. Harmless monsters (tier F and `Bodies/HarmlessMonsters`) are worth 4-10, their drops 2-6, every kill (since 0.4.11; no daily limit since 0.4.12). Surfaced's Horse is in `HarmlessMonsters` and Urchin bodies weigh 1 lb (since 0.4.27). A list setting whose value is still exactly an older version's default (`Bodies/HarmlessMonsters`, `Bodies/BodyWeights`) takes the new default at start (log: "Settings: ... was an older version's default"); a list the pack changed is left alone. Saved with the ship, and since 0.4.10 by DawnLib's save and in Ship Inventory (both soft). | on | `Bodies/*` (16 settings: on/off, NoBody, values, weights, two hands, multipliers, delay, size; `BodyWeightMultiplier` 0.5 since 0.4.38) |
| **Less floor scrap.** The game's scrap amount on each moon, times this. | 0.5 | `Scrap/FloorScrap` |
| **Last spawn hour.** No new outside monsters after it; the day's outside spawn curves are read earlier by the hours cut off, so spawns also start sooner. | 10 PM | `Spawning/LastSpawnHour`, `Spawning/LastSpawnHourPerMoon` |
| **Inside monsters by 4 PM** (0.4.25). Every inside monster of the day is out of the vents by this hour, in fewer, bigger waves that keep the game's expected count for the day; inside danger tiers unlock towards it. | 4 PM | `Spawning/InsideLastSpawnHour`, `Spawning/InsideLastSpawnHourPerMoon` |
| **Eclipse: the whole day at landing** (0.4.26). On an eclipsed moon every monster the day would bring (inside, outside, daytime) is out when you land, a few a frame while the ship lands, by the day's own rules; nothing more spawns that day, so the moon can be cleared at once. | on, 3 a frame | `Spawning/EclipseAllAtLanding`, `Spawning/EclipseSpawnsPerFrame` |
| **Spawn amount.** Scales each moon's spawn curves and monster caps. | 1 (the game's own) | `Spawning/SpawnAmount` |
| **Early monsters.** On each day, with a chance, inside monsters of the lowest danger tier (D) come out of the vents in the first in-game hour, each picked separately by the moon's own weights, so there is something to hunt as soon as you land. Named monsters can be added, each on its own chance. They count against the moon's power and their own limit. | tier D, 3, 100%; no named ones | `Spawning/EarlyTier`, `Spawning/EarlyMonsters`, `Spawning/EarlyMonstersEach`, `Spawning/EarlyMonstersChance` |
| **More weapons on Crew Expendable's bodies.** With Crew Expendable 0.3.0 or later, its dead crews carry weapons this many times as often, through its public API, so a facility usually has one to find. | x3 | `Other mods/CrewExpendableWeapons` |
| **Punching (our own fists since 0.4.40; Lethal Hands is no longer needed).** An empty hand and a left click punches: a left jab and a right cross in turn, from a boxing guard (our own animation since 0.4.41, made in code, on your first-person arms and on your body for everyone; `Punching/Animation`: Own, VanillaThrow for the game's throwing motion, or None), and whatever is in front of you (a monster, a player, or a wall) is hit when the fist is at full reach (30% of the punch time), the way a shovel finds what it hits, with the game's own hit sounds. Since 0.4.45 a punch breaks bunker spider webs as a shovel does, hits a Snare Flea on the ceiling, on a friend's head or on your own face (punching it off), and a monster in reach comes before a player. A punch costs a little stamina. If Lethal Hands is still installed, its punch is used instead (no need to square up first; J still does) and ours stays off, so there is never a double punch. A punch does half a shovel's damage (10 to a player) every 0.39 s, half a shovel's swing, so un-upgraded fists match an un-upgraded shovel's damage a second (since 0.4.46; before, a quarter); fractions carry over (1 damage every 2 punches) and every punch that lands shows a hit marker, and punches count for monster health, hit markers and kill credit like any weapon. With Company R&D, four research projects (Offense, no cap): Knuckle Dusters (+ the base damage a level), Quick Hands (time between punches x0.8 a level), Stunning Blows (0.5 s stun a level) and Heavy Hitter (1 m knockback a level). Without Company R&D, fists stay at their base. | on; 0.5 of a shovel; 0.5 of its swing; Own | `Punching/EmptyHandPunch`, `Punching/Animation`, `Punching/PunchDamage`, `Punching/PunchTime`, `Punching/StunSecondsPerLevel`, `Punching/KnockbackMetresPerLevel` |
| **Hunter's gear (0.4.39; how each is had, 0.4.40).** The Witchstone and Monster Pheromones (gear, not scrap), Ship Witchstone and Ship Pheromones (used at the terminal), and the HUNT page. Each of the four has its own `Acquire` setting: **Store** = bought for credits (`BUY WITCHSTONE`, `BUY PHEROMONES`, `BUY SHIP WITCHSTONE`, `BUY SHIP PHEROMONES`; a bought Witchstone or bottle appears on the ship's floor, and with Company R&D it's marked bought, so it can't be researched); **CompanyRnD** = a Company R&D research project (paid in scrap). For the two gear items that means what it means for Company Armor's armor: once researched, they're sold in Company R&D's store, delivered by dropship; for the ship versions, the ship has them once researched. Without Company R&D, CompanyRnD falls back to Store (one warning in the log); **AutoOn** (ship versions only) = every ship has it from the start; **Disabled** = never (for a ship version its terminal command is gone). The host's settings count, and a change in LethalConfig takes effect at once (the price of a Company R&D project is read at start). Store lines are in the EXTERMINATION section with Store Sections. | gear items CompanyRnD ($120 / $60); ship versions CompanyRnD ($400 / $350 in the store) | `Witchstone/Acquire`, `Witchstone/Price`, `Pheromones/Acquire`, `Pheromones/Price`, `Ship upgrades/ShipWitchstoneAcquire`, `Ship upgrades/ShipPheromonesAcquire`, `Terminal/HuntListUnlock` |
| **Clearing a moon.** Once spawning is over and every monster that counts is dead: a tip for everyone, and a reward for the monsters cleared (since 0.4.17: danger points D 1, C 2, B 3, A 4, S 5 for each monster that counted, times the per-point value), delivered as silver bars ([Silver Bars](https://github.com/9-7-8/LC_SilverBars), a required mod since 0.4.23) by the store dropship at the next Company landing. Saved with the game. | 20 a point | `Reward/ClearRewardPerDangerPoint`; bars per drop: Silver Bars' `Delivery/PiecesPerDrop` |
| **Health for monsters that ship unkillable** (0.4.37). A monster its game or mod never lets die (`canDie` false; its own health is often 1, as it never mattered) gets Extermination Crew's health for it by default: `ecHealth` in monsters.json (8 harmless, 10-20 small, 25-30 a deadly person-sized one, 35-60 the big ones), or a guess from its attack. Own health of 12 to 98 is kept (the mod meant it). Their drop tiers and body values follow the new health. Every monster and the full table: [docs/unkillable-health.md](docs/unkillable-health.md). | on, x1, keep from 12 | `Monster health/UnkillableMonstersHealth`, `Monster health/UnkillableHealthScale`, `Monster health/UnkillableKeepOwnHealthFrom`, `Monster health/<name>` |
| **Full clear = the vent spawns (0.4.44).** Only monsters that came out of a vent (`RoundManager.SpawnEnemyFromVent`) have to die for the clear; offspring, copies and splits (an SCP-1507 flock, breeding Vermin, Virox drones), monsters other monsters spawn, and outside or daytime spawns don't count, aren't on HUNT and don't hold up the clear. | on | `Counting/VentSpawnsOnly` |
| **Kill pay in silver (0.4.44).** A kill by a player, or by a trap Company R&D made safe, earns silver bars worth what its body would sell for (`Bodies/BodyValues` and the body multipliers) x `SilverMultiplier`; the day's total is owed through Silver Bars (reason `extermination`) when the ship leaves and comes by dropship at the next Company landing. Kills by other monsters, unsafe traps and despawns pay nothing. Bodies are off by default since 0.4.44 (scrap drops stay on). | on, x1 | `Kill payout/SilverForKills`, `Kill payout/SilverMultiplier`, `Bodies/KillsLeaveBodies` (off), `Scrap/KillsDropScrap` (on) |
| **Spawn variety (0.4.44).** Each spawn pick (inside vents, outside, daytime, counted apart; modded monsters too) weighs a type already picked today `DecayPerPick`^(times picked); a type picked `MaxPerTypePerDay` times is out for the day; with `NoRepeat` a group never picks the same type twice in a row. With nothing left the cap lifts, then a repeat is allowed only if it's the only type that can spawn. Copies and offspring a monster makes itself never count. `Spawn variety/MaxAlive` caps a type alive at once (vent-booked ones included). | on, 5, x0.5, no repeats, `Observer:2` | `Spawn variety/SpreadPicks`, `Spawn variety/MaxPerTypePerDay`, `Spawn variety/DecayPerPick`, `Spawn variety/NoRepeat`, `Spawn variety/MaxAlive` |
| **Rebalanced health (0.4.44).** `balanceHealth` in monsters.json is EC's default health for a killable monster that's too tough in the pack (a hand-written monster-table health still wins; a setting at the old default moves). Observer: 5 (its 2.5.0 chasers ship with 8). With Huntdown, a mission target's health is multiplied by Huntdown itself (x2 to x17), on top of these numbers. | Observer 5 | `Monster health/<name>` |
| **The Masked are players for traps, and fight back (0.4.44).** They set off landmines, turrets fire at them, spike traps slam for them, banana peels trip them (with Fair AI installed its own turrets and mines do this). Company R&D 0.20.5's safe traps spare them as they spare players. A Masked that a monster chases or attacks vomits on it (seen and heard by all; no damage, never a kill), and that monster flees that Masked for the rest of the day. | on; 20 s, 5 m, 10 m, 8 s | `Masked like players/MaskedSetOffTraps`, `/SafeTrapsSpareMasked`, `/MaskedVomit`, `/VomitCooldownSeconds`, `/VomitRangeMetres`, `/FleeMetres`, `/FleeSeconds` |
| **What counts.** Not on the never-count list, able to hurt a player (read from the monster's code), and killable (`canDie`, read live). | circuit bees and mask hornets never count | `Counting/NeverCount`, `Counting/AlwaysCount` |
| **Traps are not monsters (0.4.20).** A mob that can't move at all (it only turns, shoots or reaches from where it was placed) is a trap: it never counts, has no danger tier, spawns outside the tiered pass (like tier F) and leaves no drop or body. Found from `"trap": true` in monsters.json or the monster table, or its AI class (`Traps.cs`). Since 0.4.22 also Cadaver Growths and assimilated growths (they spread, cleared with weed killer: the owner's call). | Vile Vending Machine, Spark Tower, Tour Bus, Cadaver Growths, Don't Touch Me, the Doctor's brain | `Counting/Traps`, `Counting/NotTraps` |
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

Harmless drops (0.4.28): a monster priced as harmless (tier F or `Bodies/HarmlessMonsters`, with no drop tier set on purpose by the
pack, the API or ecstats.json) drops one of tier 0's items, whatever tier list it is on. Surfaced's Scary is in tier 0's default list
(it was alone in tier 4 and dropped gold bars worth 2-6); tier 4's default list is empty. A `Drops - Tier 0` or `Tier 4` `Monsters`
value still exactly at the 0.4.27 default takes the new one at start.

Body-share weight (0.4.31, `DropWeight.cs`, `Drops/DropWeightFollowsMonster` on, `Drops/DropWeightShare` 0.25; replaces 0.4.28's
worth-scaled rule and its key `Drops/DropWeightFollowsWorth`, no longer read): a kill drop weighs
`max(1, body pounds × DropWeightShare)` lb, where body pounds is that monster's body weight (`Bodies.Carry`: the pack's
`Bodies/BodyWeights` line, the monster table, EC's default list, else `UnlistedBodyWeights` by power level), whatever the item
normally weighs. Urchin 1 → 1 lb, Hoarding bug 50 → 12.5 lb, Thumper 85 → 21 lb, Eyeless dog 130 → 32.5 lb. Only that piece: the Item
is never changed. A transpiler on `PlayerControllerB.BeginGrabObject`, `GrabObject` (its coroutine), `GrabObjectClientRpc`,
`DespawnHeldObjectOnClient`, `SetObjectAsNoLongerHeld`, `PlaceGrabbableObject` and `DestroyItemInSlot` (the game's 7
carried-weight sums) replaces `ldfld GrabbableObject::itemProperties; ldfld Item::weight` with `call DropWeight.Of(GrabbableObject)`,
so adding and taking away always use the same number (log at start: "Worth-scaled weight: 7 carried-weight sums in 7 methods ...").
The host sends each piece's weight (named message `ExterminationCrew.DropWeight`), and all of them to a player who joins (on their
counts request). Pieces in the ship are saved under `ExterminationCrew_DropWeights` (item, worth, position) and matched again after
`StartOfRound.LoadShipGrabbableItems`. Not covered: other mods that sum carried weight themselves from `itemProperties.weight`, and
storage mods that respawn an item (Company R&D's storage, Ship Inventory): a piece taken back out of those weighs as usual.

### Bodies
Replaces the Sell Bodies v81 Fork (her ask, 5hx), with no art of its own: no asset bundle at all.
- One network item made in code (`MonsterBody`, a `PhysicsProp`): the prefab is added in `GameNetworkManager.Start`
  (postfix) with a fixed `GlobalObjectIdHash`, its `Item` added to `StartOfRound.allItemsList` in `StartOfRound.Awake`
  (postfix). No LethalLib.
- Host, on a kill (`Hunt.Died`): after `BodyDelay` (4 s, the death plays out) the body spawns where the monster lies; its
  value is Sell Bodies' formula (a roll in the range × `ValueMultiplier` × (1 + (moon power − 10)/100) × game scrap
  multiplier × 2.5); it counts in the moon's total. The host sends the body's kind (a hash of the monster's `enemyName`)
  and the monster's id by named message; then the corpse is moved away and synced, as Sell Bodies does (not if it still
  holds an item, such as a Nutcracker's gun; a Hygrodere is despawned).
- Everyone builds the look: each visible `SkinnedMeshRenderer` of the corpse is baked (`BakeMesh`) in its dead pose,
  `MeshRenderer`s are copied, with the monster's own materials; LOD 1+ parts, the map's radar dot (layer `MapRadar`) and
  layers the player camera doesn't draw are left out. Scaled so the longest side is at most `BodyMaxSize`, standing on
  the floor; collider and scan node fitted. The corpse's renderers are hidden.
- A monster removed as it dies (`EnemyAI.KillEnemy` prefix with `destroy`, e.g. Everything Can Die): its look is baked at
  that moment on every computer and kept 60 s, or until its body takes it (`Snapshots.Claim`).
- The baked meshes belong to the body (0.4.47): `MonsterBody.OnDestroy` destroys them (sold, despawned, lobby closed), as does a
  rebuild of its model. Before, nothing destroyed them, and a look kept from a removed monster was destroyed 60 s later while its
  body still showed it. The monster's own shared meshes and materials are never destroyed.
- A body loaded with the ship, or seen by someone who joined later (they ask the host), takes the monster's resting model
  (from its prefab).
- Each kind of body has its own `Item` copy (name "<scan name> body", weight × `BodyWeightMultiplier` (0.4.38, 0.5, the host's value), hands).
  The weight is set before a body can be picked up; if it changes while someone holds one (the kind arrives late on a guest, a weight
  setting changes in LethalConfig, the host's multiplier arrives) the holder's `carryWeight` gets the same difference (`Weights.Changed`),
  so the drop takes off what was added. The save's swap back is a finalizer (0.4.38), so it runs even if the save throws. The game saves only items in its
  list, so `GameNetworkManager.SaveItemsInShip` (prefix/postfix) swaps every body to the listed `Item` and back; the kind
  is the item's save data.
- Masked (`MaskedPlayerEnemy.KillEnemy` postfix, everyone): the mask comes off its face (and off a taken player's body);
  the host spawns the vanilla Comedy or Tragedy it wore.
- Not taken over from the fork: its Gameboy Easter egg and confetti (Entity378's art; her pick was our own bodies).
- One a frame (0.4.29): each body's coroutine waits its `BodyDelay`, then at most one body is made per frame, in kill order
  (30 Virox Drones dying together gave one 183 ms frame on 2026-12-17). A lone kill keeps its timing. Log after a burst: "Bodies: N came
  out one a frame over F frames". Debug self-test `--ec-bodyburst`: 12 Hoarding bugs killed in one frame, 12 bodies, never two in a frame.
  Scrap drops do the same since 0.4.45 (`Drops.For`): the first drop of a frame comes at once, the rest one a frame in kill order;
  log "Drops: N came out one a frame over F frames".

### Spawning
- `RoundManager.PlotOutEnemiesForNextHour`, `SpawnEnemiesOutside`, `SpawnDaytimeEnemiesOutside` (prefix + postfix): while
  the game plans an hour, the moon's spawn curve is swapped for a copy read `24 − LastSpawnHour` hours ahead and times
  `SpawnAmount`, then put back (the moon's own curves never stay changed, so other mods' changes still count). After the
  last spawn hour, outside, daytime and weed spawns (`SpawnWeedEnemies`) are skipped.
- Inside (0.4.25, `Spawning.Squeezed`): every inside wave is out by `InsideLastSpawnHour` (default 16 = 4 PM, per moon
  `InsideLastSpawnHourPerMoon`): a wave planned at batch hour h comes out by h + 2, so planning stops once h + 2 passes the hour
  (5 waves at 0, 2, 4, 6, 8 for 4 PM instead of the game's 9 up to hour 16). Moving the curve earlier would lose the first waves'
  monsters, so instead the game's 9 waves are shared out over ours (game wave v goes to our wave v·K/N) and, while a wave is planned,
  the inside curve is swapped for one whose value at our wave's hour gives an expected wave size (the game's own roll in
  `PlotOutEnemiesForNextHour`, averaged: `round(lerp(c − 1 + |days to deadline − 3|/1.6 − range, c − 1 + range))` kept between
  `minEnemiesToSpawn` and 20) equal to the sum of the game's waves it carries. The day's expected inside count stays the game's (in an
  offline check of three curve shapes, within 1%; moving the curve instead lost up to 40% at 4 PM); the moon's power cap, each
  monster's `MaxCount` and the free vents cap it as they cap the game's. Log: "Inside spawns by 4 PM: 5 waves carry the game's 9;
  expected inside monsters today X (the game's own timing: Y)" at the first wave, and "Inside spawns: last wave planned ... N inside
  monsters booked today" at the last. Not changed: the per-monster time-of-day curves (`probabilityCurve`), read at the real batch hour.
- `RoundManager.PlotOutEnemiesForNextHour` (postfix, last; `EarlyMonsters.cs`): after the game plans the first batch of the day
  (`currentHour` 0): on `EarlyMonstersChance`, `EarlyMonstersEach` separate picks (one monster each, since 0.4.9) of `EarlyTier` or below (the danger table's tiers) from the moon's inside
  list, drawn by the moon's rarity; and each named `EarlyMonsters` monster on its own chance. Each one that still fits (spawning on,
  under `MaxCount`, power left, a free vent) is booked into a free vent the way `AssignRandomEnemyToVent` does it (power, diversity, `numberSpawned`,
  `SyncVentSpawnTimeClientRpc`, `enemySpawnTimes`), timed within the first in-game hour. The game's own early ones count.
  Its own random numbers (map seed + 9781). Tested 2026-12-11 (test-logs/2026-12-11-early-monsters): with 2 wanted on
  Experimentation, 2 hoarding bugs came out at 20 s and 52 s; self-test 78 passed, 0 failed. The tier pick (2026-12-12, her ask: no
  guaranteed hoarding bug, only the chance of a D-tier monster): on Experimentation a D-tier Snare Flea was booked for 50 s.
  How the game's own inside spawning works: `docs/vanilla-inside-spawning.md`.
- `RoundManager.RefreshEnemiesList` (postfix): the power caps times `SpawnAmount`.
- Eclipse (0.4.26, `Eclipse.cs`; host): `RoundManager.RefreshEnemiesList` (postfix, low; it runs in `FinishGeneratingNewLevelClientRpc`
  as the ship starts landing, right after the day's spawn counters are reset) starts a coroutine on an eclipsed moon with
  `Spawning/EclipseAllAtLanding` on. Next frame it runs the whole day's spawn steps with the game's own methods, setting
  `RoundManager.currentHour` to each batch hour in turn: `SpawnDaytimeEnemiesOutside` and `SpawnEnemiesOutside` at 2, 4 ... and
  `PlotOutEnemiesForNextHour` at 0, 2 ..., whose booked vents are opened at once with `SpawnEnemyFromVent`, `EclipseSpawnsPerFrame`
  (3) a frame (an outside step's monsters come in one call; the frames after it are waited out by their count). Every Harmony
  patch on those methods still applies (ours: tiers, last spawn hours, inside waves, minus moons, tier F's pass, early monsters; and
  other mods'), as do the game's power caps, `MaxCount` and diversity. Vents within 15 m of the main entrance (inside) are held
  occupied while each wave is planned, so nothing is booked there; during the pass a `PositionWithDenialPointsChecked` postfix moves
  an outside spot within 25 m of the ship or 15 m of a door into the building to the first clear spot near another of the moon's
  nodes (own random numbers, map seed + 7151). Then `currentHour` goes back to 0 and `Eclipse.DoneToday` makes every natural spawn
  step (`Spawning.Before`) and the early monsters do nothing for the rest of the day, weed spawns included (they need hour 3 and the
  day's mold, so they can't come at landing). `Spawning.Over` is true as soon as the vents are empty, so the moon can be cleared.
  Log: "Eclipse: X's whole day of monsters comes now ..." and "Eclipse: all of today's monsters are out: N inside, M outside and
  daytime, in F frames (T ms) ...; doors not open yet. No more spawns today." Debug self-test `--ec-eclipse-test` (lines "ECE ..."):
  makes every landed moon eclipsed on the host and checks the pass, monsters out, none at the ship, no natural spawns 150 s later.
- `RoundManager.SpawnScrapInLevel` (prefix + postfix): `scrapAmountMultiplier` times `FloorScrap` while the game places
  scrap, then put back; the floor scrap's worth is remembered for the reward.

### Monster danger scores and spawns by tier
- `StartOfRound.Start` (postfix, last; `Danger.cs`): every monster on any moon's inside, outside or daytime list is scored from
  its own code and written to `BepInEx/ExterminationCrew-monster-tiers.txt`, with the tier it would get and, per moon, the
  monsters above the moon's tier. Damage per hit: each call to a `PlayerControllerB.DamagePlayer…` method has its damage number
  followed back (a rough evaluation stack) to a constant or to a field read from the monster's prefab; `KillPlayer…` and
  explosions count as 100. Time between hits: the smallest cooldown-like float (field named like cooldown, timer, timeSince,
  attack, delay) compared or set in the methods that hit, else in the class, else 1 s. Health and "can die" come from
  EverythingCanDie Alternative's settings when it's installed (soft: its `[Mobs] NAME.Health` / `NAME.Unimmortal`), else the
  prefab's `enemyHP` and `canDie`. Score (since 0.4.1) = ln(1 + 100 / seconds to kill a player from 100 health × hits to kill it), the first hit after 1 s, then one per cooldown (0.4.0 used damage per second, which put one-hit killers with slow attacks, the Jester and the Ghost Girl, in tier D); unkillable = 3× the toughest killable;
  harmless = 0; unreadable damage = PowerLevel × the median score per PowerLevel. Tiers: as many as the moons' risk letters in
  use (D, C, B, A, S; S+ and S++ are S; since 0.4.8 a moon with no letter gets the lowest letter the other moons use, D in the pack, written on the moon so the terminal and the ship show it; since 0.4.9, with `Spawning/MoonLetters` = Spread, the game's moons keep their letters and modded moons are ranked by average scrap value for the day x (1 + half the interior size), their author's letter breaking ties, and given D, C, B, A, S in equal shares, with LethalLevelLoader's `LevelManager.AssignCalculatedRiskLevels` skipped (it scores moons by their monster lists, which would be circular); `Spawning/MoonLetterOverrides` pins moons by name), each tier an equal share of the dangerous monsters, in
  score order. Monsters that can't hurt anyone are tier F, left out of all of this.
  Since 0.4.14 the default rule is `Spawning/MoonLetterRule` = Authored (a new key; the old `MoonLetters` line does nothing): the
  game's moons and every modded moon with a real letter of its own keep it (a real letter: D, C, B or A with any + or -, S, SS or SSS
  with any +, or E/F, which count as D; not empty, "Unknown" or a word), mapped to tiers the same way as the game's (S+ is S; the pluses
  still make the top tier open earlier). A moon without one gets the letter whose lettered moons' median log(1 + scrap for the day) is
  nearest its own (ties go to the lower letter). When a moon's own letter and its scrap disagree, its own letter wins; the log line
  says so (`38 Crest A (its own letter; scrap 2950 says S)`). LethalLevelLoader's reassignment stays skipped (Authored and Spread).
  Every moon's letter and its source is logged: `Moon letters (MoonLetterRule Authored): 41 Experimentation B (the game's own); ...`.
  Spread and Keep are kept as they were. `MoonLetterOverrides` still pins moons after any rule.
  The floor (0.4.16): no fighting moon is below D. Any letter below D (E, F or any later single letter but S), whichever rule or
  override gave it, becomes `D-`: shown on the terminal, spawning as D, listed under D TIER; the log says `was F → D-`. The owner's
  reason: below D a moon wouldn't spawn enough monsters to have enough scrap to be worth playing, and the moon risks being empty.
  The Company and other moons with no fighting are left with their own letters (they have no tiers).
  Minus moons (0.4.17; the owner: "a minus just has half as many d+ tier monsters? So it's easier to full clear, but you get less scrap
  at the end"): on a moon whose letter ends in "-" (A-, and the D- floor moons), EC's own spawn pass, the one that picks monsters of tier
  D and up, runs at half: its spawn curve × 0.5 and, for that pass only, the moon's inside or outside power cap halved (put back before
  the tier F pass, so harmless monsters spawn as before). Logged once a day per side: `Minus moon: D+ monsters halved (… cap X → Y …)`.
  The plus keeps its meaning (the top tier opens earlier in the day).
  A monster that kills in one hit (`KillPlayer…`, an explosion, or 100 damage), or is named in `Spawning/OneHitMonsters` (0.4.8,
  default `BigMouth`: small bites, but fast enough to kill from full health), is raised to tier B if it scored lower.
- Auto-balanced damage (0.4.36; `Spawning/AutoBalanceDamage`, off by default; `AutoBalance.cs`): each side's tiers are an even split by score,
  so only hand-written tiers and the one-hit rule above make them uneven (the B bulge). With the setting on, `Danger.RateAll` first tiers
  both sides without notes, then a greedy pass may cap the per-hit damage of monsters the one-hit rule lifts because of their damage (kill
  outright or hit for 100; not those named in `OneHitMonsters` and not hand-tiered ones) at 50, 34 or 25 (2, 3 or 4 hits). Each round keeps
  the one change that most lowers the sum of squared differences between each tier's count and the mean, inside and outside added
  together (one monster's damage is the same on both sides), until no change helps; between equally good ones the smaller cut wins. A
  capped monster is no longer one-hit, its score uses the cap, and it takes the tier its score gives. Raising damage is never tried: in a
  ranked split a higher score only swaps places, and a new one-hit killer only adds to B. Health, speed and cooldowns are untouched.
  Each change is logged (`Bruce: damage 100 -> 50 (auto-balance, tier B -> C)`), with a summary line (`Auto-balance
  (Spawning/AutoBalanceDamage): 4 monsters changed, unevenness 21.6 -> 1.6; inside D11 C9 B14 A11 S11 -> ...`), and the tier table shows
  the counts before and after, the damage as `50 (auto-balanced, was 100)` and the note in its How column.
  In game the caps are the host's: it sends them (named message `ExterminationCrew.Balance`: count, then name and cap) to everyone at
  lobby start and to each guest when it asks for the counts; a guest applies only the host's, mapped by name to the monster's AI class (a
  class two monsters share is only capped when both have the same cap). On the hit player's machine `PlayerControllerB.DamagePlayer`
  (prefix, high; not fall damage) finds the monster on the call stack as No instant kills does and lowers the damage to the cap. Monsters
  that kill outright have no damage number: they're only candidates while the host's `NoInstantKills` is on, and then the converted kill
  and the Forest Giant and Masked grab deal the lower of `InstantKillDamage` and the cap (`NoInstantKills.DamageFor`). With
  `NoInstantKills` off they're left out and keep the one-hit rule. Checked offline on the 2026-12-12 full-pack tier table (a Python
  copy of the pass): inside D11 C9 B14 A11 S11 -> D11 C11 B12 A11 S11, outside D7 C5 B9 A7 S6 -> D7 C7 B7 A7 S6, four monsters
  capped at 50. Not yet run in game.
- Spawns by tier (`Spawning/DangerTiers`, on by default; `Spawning.cs`): in each spawn step our pass also sets to 0, for the call, the
  weights of monsters above the tier allowed now (put back after). The moon's own risk letter is the top (S+ and S++ are S). From 6 AM
  the day unlocks the tiers in even steps, tier D first, so the top tier opens about 20:00 on an S moon (16:00 on S+, 13:00 on S++,
  `LastSpawnHour` × 1, 0.75, 0.5); an eclipsed moon has all its tiers from landing. The clock is `TimeOfDay.normalizedTimeOfDay`.
  Inside (0.4.25) goes by the wave being planned (`currentHour`) instead, with the top tier opening at the last wave before
  `InsideLastSpawnHour` (hour 8, 2 PM, for 4 PM; × 0.75 and 0.5 for S+ and S++).
  Tier F and monsters with no rating are not touched. Each change of the allowed tier is logged ("Danger tiers, inside: up to tier C …").
- No instant kills (0.4.2; `NoInstantKills.cs`): `PlayerControllerB.KillPlayer` (prefix, first) on the dying player's machine looks at the
  call stack (`Harmony.GetMethodFromStackframe`): if monster code made the call (any `EnemyAI` subclass or its nested coroutine/lambda
  types, or a component in a monster mod's assembly that isn't an item) and not `DamagePlayer`, it calls `DamagePlayer(100, same cause,
  same death animation)` instead, so damage reduction applies; if that kills, the inner `KillPlayer` keeps the monster's own body and
  offset choices. Same monster type at most once a second per player. A survivor still held 3 s later is let go
  (`CancelSpecialAnimationWithPlayer`); a Masked's copy of a survivor is despawned by the host (named message `ExterminationCrew.Survived`).
  Tested 2026-12-12 ([test-logs/2026-12-12-no-instant-kills](test-logs/2026-12-12-no-instant-kills), full pack, `--ec-nokilltest`, a
  stand-in armor halving damage): Jester and Bracken took 50 and the player lived and was let go; without armor a Jester still killed.
- Host's rules, grace and letting go (0.4.30, queue item 44): `Monster damage/NoInstantKills`, `InstantKillDamage`, `GrabCooldown`
  and the new `KillGraceSeconds` (3) are the host's: it sends them (named message `ExterminationCrew.KillRules`) to each guest when
  it asks for the counts after joining, and to everyone when one changes; a guest uses its own only until they arrive. A survivor of a
  converted kill or a grab gets the grace: on their machine `KillPlayer` and `DamagePlayer` (prefix, first) called from monster code do
  nothing for that long (log "... did nothing (grace)"; falls and other non-monster damage still land). The monster that tried (the one
  holding the player, else the nearest live one of the type whose code called, within 15 m) is let go of 0.3 s later on every machine
  through the host (`LetGo`/`LetGoAll` now carry the player): Kidnapper Fox `CancelReelingPlayerIn` + `CancelKillAnimation` (its own
  code for being hit) and the player's reel state cleared; Bracken `FinishKillAnimation(false)`; any monster holding that player
  `CancelSpecialAnimationWithPlayer` (one holding someone else, or no one, is left alone). The Ghost Girl is owned by the player she
  haunts, so on that machine she runs her own `StopChasing` the next frame. Debug `--ec-nokilltest` adds the fox (through its own
  `OnCollideWithPlayer`: let go, a second bite at once does nothing) and the Ghost Girl (stops chasing). Modded monsters get the same
  generic path (damage, grace, let go if they hold the player); a modded grab that keeps the player by its own fields rather than
  `inSpecialAnimationWithPlayer` is not released (none known in the pack yet; untested).
- Grabs (0.4.3): `ForestGiantAI.OnCollideWithPlayer` / `MaskedPlayerEnemy.OnCollideWithPlayer` (prefix: no grab during the cooldown,
  remembers the toucher) and `GrabPlayerServerRpc` / `KillPlayerAnimationServerRpc` (prefix, on the grabbed player's machine only): the
  damage is dealt at once with the death held. Lethal: the player stays at 0 health and the game's full animation kills them (the
  monster's own `KillPlayer` goes through); rescued (stunned giant) = 5 health. Not lethal: 0.8 s later the host tells every machine
  (named messages `ExterminationCrew.LetGo` / `LetGoAll`) to let go (`StopKillAnimation` for the giant, `CancelSpecialAnimationWithPlayer`),
  and the monster can't grab that player for `GrabCooldown` s. Tested 2026-12-12 ([test-logs/2026-12-12-grabs](test-logs/2026-12-12-grabs),
  full pack with the Harmonizer's outside hold off): with stand-in armor giant and Masked took 50, let go, no regrab; without armor the
  giant held the player mid-animation and killed them (Crushing). 0.4.4: the let-go player is set down on the ground below
  (`TeleportPlayer` to a raycast hit), after a run where the drop from the giant's hand cost 15 health as fall damage; rerun 5/5.
- Damage test (Debug only, `--ec-damagetest`, `--ec-dmg=Name,Name`): spawns each monster 2 m from a player who can't be hurt and
  records every `DamagePlayer`/`KillPlayer` on that player for 25 s (a prefix that runs before all others), then compares with the
  database; writes `BepInEx/ec-damage-test.txt`. First run 2026-12-12, full pack ([table](test-logs/2026-12-12-damage-test/ec-damage-test.txt)):
  Hoarding bug, Thumper and Hygrodere match; the Urchin hit for 8-9 (database 10); the Bunker Spider hit for 35 (database 90, the
  game's own code: Arachnophilia's "Spider Damage" setting, default 35); Centipede and Baboon hawk didn't attack in 25 s.
- Hit markers (0.4.6, queue 24c; `HitMarkers.cs`): our own code, drawn to the stylebook (terminal font, orange, 2-3 px square
  lines). `EnemyAI.HitEnemyOnLocalClient` (prefix, low priority) on the hitter's machine shows the crosshair mark and plays a tick
  made in code (`AudioClip.Create`, no sound file). The host's `Killable.Take` sends the hitter the health left (named message
  `ExterminationCrew.HitBack`) for the damage line; `Hunt.Died` sends everyone the kill (`ExterminationCrew.KillLine`: name and
  killer) for the kill line and the killer's red mark. When Hitmarker (`com.github.zehsteam.Hitmarker`) is installed and any hit
  marker setting is on, its Harmony patches are removed at the main menu (`MenuManager.Start`, prefix), with a warning, as with
  Everything Can Die Alternative. Tested 2026-12-12 ([test-logs/2026-12-12-hit-markers](test-logs/2026-12-12-hit-markers), `--ec-killpaytest`,
  full pack with Hitmarker installed): Hitmarker turned off, mark and damage line shown, kill lines for a player, trap and monster kill,
  all three dropping; an Urchin kill counted, its body full size (1.3 m) and grey.
- Who killed it (0.4.5, Q77): the hitter's machine classifies each hit (`Hunt.HitBy`: the `playerWhoHit`, else an `EnemyAI`
  subclass on the call stack other than the victim = another monster, else a trap or explosion) and sends it with the hit; the host
  keeps the last one per monster. Since 0.4.6 every death drops scrap and a body (her rule: kills never pay by themselves; all they do is drop
  scrap and bodies to sell); `Drops/MonsterKilledByMonsterDrops` (on) can stop drops from monster-on-monster kills; despawns drop nothing. Tested 2026-12-12 ([test-logs/2026-12-12-kill-pay](test-logs/2026-12-12-kill-pay), `--ec-killpaytest`, a stand-in
  `FakeAttacker : EnemyAI` for a monster's hit): player and trap kills paid, the monster kill didn't. Since 0.4.5 a monster's own
  `enemyHP` starts at its health setting (postfix on `EnemyAI.Start`, last; put back a frame and a second later if another mod raised it)
  instead of 10000, so mods that read it (Hitmarker) work.
- Every monster killable (0.4.2; `Killable.cs`): at the lobby every monster type on the moons gets `canDie = true`; each monster's
  health is a setting (`Monster health/<name>`, default its own health from the database; since 0.4.37, for a monster that ships
  unkillable, `Killable.DefaultHealth`: hand-written health, else its own if 12 to 98, else monsters.json's `ecHealth`, else a guess from its
  attack, times `UnkillableHealthScale` while the line is at its default; which kinds shipped unkillable is noted before `canDie` is set, so the
  tier table and the `ExterminationCrew-monsters.json` dump now show their own `canDie` false). `EnemyAI.HitEnemyOnLocalClient` (prefix) on the
  hitter's machine sends the hit to the host (named message `ExterminationCrew.Hit`); the host takes `force` off its count and at 0 calls
  `KillEnemyClientRpc(false)`; if the monster is still up 2 s later it's despawned. `EnemyAI.Start` (postfix) sets
  the game's own `enemyHP` to the setting (0.4.2 to 0.4.4 held it at 10000). With Everything Can Die Alternative
  installed, its Harmony ID is un-patched at the main menu and before each lobby (`Harmony.UnpatchID`). Clearing a moon skips tier F.
  Tested 2026-12-12 ([test-logs/2026-12-12-kill-test](test-logs/2026-12-12-kill-test), full pack): without ECDA, 12 of 12 monsters
  died (SCP682's own death doesn't take, so it was despawned); with ECDA installed, EC turned it off (15 methods) and killed 4 of 4.
- Monster database (0.4.2; `MonsterDatabase.cs`, `monsters.json` beside the DLL): 88 monsters, each decompiled and
  checked by hand (2026-12-12) for: can hurt, kills outright, damage per hit, seconds between hits, chase speed, and its own health /
  can-die where its code overrides the prefab; plus the prefab's NavMeshAgent speed, PowerLevel and MaxCount. Keyed by the monster's
  name and the assembly it comes from, with the plugin's version (`game <gameVersionNum>` for vanilla). Same version: the database's
  numbers. Other version: read from the code; the database's numbers only where that fails (damage not found, or "can't hurt" for a
  monster the database says can). Not in it: read from the code. Since 0.4.47 a monster the database has at the same version isn't
  read from its code at all (`MonsterDatabase.Checked`; the reading was thrown away), and what is read is kept per monster kind for the
  session (`Danger.CodeOf`), so a second lobby reads nothing; the log line `Monster numbers: N monsters rated in X ms; code read for M`
  shows it. Every launch writes `BepInEx/ExterminationCrew-monsters.json` in the
  same shape, which is how new entries are made. EverythingCanDie Alternative's health still wins. Run:
  [test-logs/2026-12-12-monster-database](test-logs/2026-12-12-monster-database) (all 88 from the database).
- Inside and outside apart (0.4.2): inside = the moons' `Enemies` lists, outside = `OutsideEnemies` and
  `DaytimeEnemies`; each side gets its own toughest-killable, per-power median and tier split, and a monster on both is rated on each
  (`Rating.On/Score/Tier[2]`). Early monsters use the inside tier. Table: [test-logs/2026-12-12-tiers-by-side](test-logs/2026-12-12-tiers-by-side).
- Tier F spawns by the game's own rules (`Spawning.cs`, 0.4.1): each spawn step (`PlotOutEnemiesForNextHour`, `SpawnEnemiesOutside`,
  `SpawnDaytimeEnemiesOutside`, `SpawnWeedEnemies`) runs our changed pass with tier F's weights at 0, then the same method again on the
  moon's own curve with every other weight at 0; each pick of that pass (`AssignRandomEnemyToVent`, `SpawnRandomOutsideEnemy`,
  `SpawnRandomDaytimeEnemy`, `SpawnRandomWeedEnemy`, prefix) goes ahead with F's share of the moon's weights at that hour, else passes
  empty. Weights are put back after each call; vents holding tier F don't hold up the clear. Tested 2026-12-12
  ([test-logs/2026-12-12-tier-f](test-logs/2026-12-12-tier-f)): on Experimentation the daytime pass let 2 of 2 harmless picks through. First table: [test-logs/2026-12-12-monster-tiers](test-logs/2026-12-12-monster-tiers)
  (vanilla moons, the Friends Pack's monster mods and its ECDA settings; 79 monsters).

### Clearing and the reward
- Cleared when: past the last spawn hour (the game's hour count), no vent still holds a monster, nothing that counts is
  alive, at least one was killed, and the ship is still landed. Crew-wide: who killed what doesn't matter.
- The payout (0.4.17; the owner: "The full clear payout should also be directly related to how many and how dangerous monsters you had to
  clear"): every monster that counted and was killed adds its tier + 1 points (D 1, C 2, B 3, A 4, S 5; its tier on the side it was on,
  the other side's if none; 1 with no tier), and the reward is the sum × `Reward/ClearRewardPerDangerPoint` (20; a new key, the old
  `ClearRewardPercent`, a share of the floor scrap, does nothing now). Examples at 20: a B moon cleared of 6 D, 5 C, 3 B = 25 points =
  500 (0.4.16 paid the day's floor scrap at 100 %, which in the pack's logged runs was 90-1260 a day, mostly 250-750); the same moon as B- spawns half
  the D+ monsters, about 12 points = 240; an S moon with 10 D, 10 C, 8 B, 6 A, 4 S = 98 points = 1960. Logged as
  `Full clear: N monsters, danger sum S → payout P`. Kills still never pay by themselves; only the full clear adds this.
- `ItemDropship.Update` (postfix): at the Company, with a reward waiting and no store order, the same timer the game uses
  for its own orders. `LandShipOnServer`, `OpenShipDoorsOnServer`, `ShipLeave` (postfixes): the reward goes aboard,
  comes out as scrap, or waits for the next dropship. Since 0.4.18 (the owner: "A delivery ship comes filled with random scrap that adds
  up to whatever your full clear payout ends up being ... It should follow the chance table for scrap, just adding new scrap until it hits
  the full clear payout"): each full clear is owed with the cleared moon's scrap table (`spawnableScrap` rarities, recorded at the clear,
  saved by moon name under `ExterminationCrew_RewardMoons`); several clears before a Company visit come on one dropship. For each, pieces
  are picked by the table's weights, each valued in its own range × the game's scrap multiplier, until the total is reached; the last
  piece is trimmed so the sum is exact. No cap on the count: pieces are spread around the dropship's item spots. Credits with no moon
  (`Api.AddReward`, an older save) use `Reward/RewardItems`. Logged per clear: `Full-clear delivery: P credits in N pieces (moon X's table)`.
  Since 0.4.19 (the owner: "a pop up notification saying "Thank you for clearing (list of cleared moons)!" so they know why they're getting
  random scrap"): when the delivery comes out, the host shows the game's own tip (`HUDManager.DisplayTip`, header "Full-clear reward") with
  "Thank you for clearing Experimentation, Rend ×2 and Dine!" and sends the same text to every guest (named message `ExterminationCrew.Thanks`).
  Credits with no moon add no names; with none at all there's no tip.
  Since 0.4.22 (a 68-piece delivery froze the D24 pack for 2.3 s; the owner: "We can also do multiple scrap deliveries, if necessary. We'll
  just need a message when they're done"): the plan (pieces and values) is made first, then at most `Reward/PiecesPerDrop` (20) pieces
  come out per dropship run, 5 a frame within 8 ms (`Reward.Deliver`, run by `Ticker`); the rest goes back to `Pending`/`Owing` with its
  moon's table, so the timer lands the dropship again (or the next Company visit does; `Pending` is saved). The thank-you comes with the
  first drop; after the last, everyone gets the tip "Delivered: N pieces worth $P[, in D drops]." (5 s after a one-drop thank-you).
  Values are final: 2 frames, 0.5 s and 2 s after each drop, any piece not worth what it was given is set again (`Values.Set`, synced)
  and logged `Full-clear delivery: <item> was set to v but is worth X now; set to v again`.
- **Since 0.4.23 all of the above is Silver Bars'** (the owner: "EC preventing other mods from changing scrap values is a problem. Let's
  instead have EC create a new scrap item, silver bars", then "let's [put] silver bars into their own small mod and make them a dependency
  of EC", and "a public method to get bars delivered to the company, so other mods don't have to handle that either"). The reward is
  silver bars only, split largest first (3000 = 3 × $1,000), and EC never changes another mod's item values (0.4.22's re-check of the
  pieces' values is gone). `Reward.Add` calls `SilverBars.Api.DeliverAtCompany(payout, "full clear", "Full-clear reward", "Thank you for
  clearing X!")`; the moons in the thank-you are those cleared since the reward last all came (saved as `ExterminationCrew_ClearedMoons`).
  Silver Bars keeps the queue in the save, sends the dropship, splits big rewards into drops of `Delivery/PiecesPerDrop` (20), shows the
  thank-you on the first drop and "Delivered: N bars worth $P, in D drops." after the last. An older save's `ExterminationCrew_Reward` (and
  `_RewardMoons`) is moved into Silver Bars' queue once, at load, and the old keys deleted. `Reward/RewardItems` is unused. The moon
  scrap tables recorded at a clear (0.4.18) are no longer needed. `Api.RewardDelivered` is `SilverBars.Api.Delivered`. The delivery test is
  Silver Bars' `--sb-delivery-test` now; EC's own tests check that a clear owes the right amount under "full clear" and that it is in Silver
  Bars' save, and the Company test owes $400 and gets 4 × $100 bars.

### Everyone's screen
- The moons page by tier (0.4.14, `Terminal/MoonListByTier`, on; `MoonList.cs`): the moons are listed under a heading per danger letter
  (`D TIER =====`; S+ and A- go under S and A, no headings of their own). Since 0.4.15 the heading is the letter the moon shows; since
  0.4.16 nothing is below D, so the headings are D, C, B, A, S, SS, SSS, easiest first, only the non-empty ones. A moon with no monsters
  goes under its own letter, or under D if it has none or one below D. The Company is always on its own at the top (0.4.17, the owner):
  the page's own Company line ("Buying at …"), a blank line, then the first heading; it's never in a tier group (skipped if a moon list
  holds it). Easiest first, by scrap for the day inside a group, with a blank line between groups. The Company stays first, in the page's own
  header. Each moon keeps its line's price/weather/difficulty preview. With LethalLevelLoader: a postfix on
  `TerminalManager.GetMoonCatalogDisplayListings` replaces its listing only while its `Settings.levelPreviewSortType` and
  `levelPreviewFilterType` are both `None` (its default), reading `currentMoonsCataloguePage.ExtendedLevels` (hidden routes left out, as
  LethalLevelLoader does) and its own `GetExtendedLevelPreviewInfo` for each line; its footer stays (`SORT: NONE (BY TIER)`). Its
  `sort`, `filter` and `preview` commands work as before: a sort or filter shows its own list, `sort none` comes back to the tiers.
  Without it: a prefix on `Terminal.TextPostProcess` rewrites the `[planetTime]` lines of the vanilla page in tier order with the weather
  the game would write. No keyword or route node is touched. Each player's own setting.
  Last (0.4.21): a postfix on `Terminal.LoadNewNode` (priority last) looks at the screen after every mod has drawn it. If the current
  node is the "moons" word's page, LethalLevelLoader's sort and filter are `None` and there are no headings, its `* Name ...` lines are
  matched to moons by name and put under the headings (the Company line first, the header up to its rule line and the footer kept;
  lines between the moons that aren't moons, such as another mod's group names, go; unmatched `* ` lines follow the tiers). DawnLib
  0.9.27 needs this: its MonoMod hook on `Terminal.TextPostProcess` (`MoonRegistrationHandler.DynamicMoonCatalogue`) replaces the whole
  moons page with its own, so neither LethalLevelLoader's catalogue (with our tiers) nor its sort footer reaches the screen.
  Since 0.4.23 (`MoonList.Match`): DawnLib prints short names ("* Outpost", "* Asteroid (Foggy)", "* SecretLabs (Stormy)"), so a line that
  isn't a moon's full name is matched by letters only (`MoonList.Key`: digits, number suffixes, spaces, dashes and case ignored), on the
  longest start of the line before a "(" or "[": "Outpost 31", "Asteroid-13" and "Secret Labs" (and LethalLevelLoader's
  NumberlessPlanetName) match. 0.4.21's moons test was 21/22 because these three fell into the block after S TIER; the test now matches the
  same way.
- Moons test (Debug only, `--ec-moons-test`, `SelfTest/MoonsTest.cs`, lines `ECM ...`): as host in orbit, checks the moon-letter and
  monster-source lines were logged, types `moons` (headings in order, none empty, none below D, each moon once under its shown letter, moons that
  were below D showing D- (with LethalLevelLoader's `preview difficulty`, put back after), the Company in the header), `sort price` / `sort none` (LethalLevelLoader's list, then the headings back), `route <moon>` for 3 moons then `deny`
  (each confirm page is that moon's), and, if `BepInEx/plugins/ec-test/ecstats.json` exists, exactly one "ecstats.json skipped" warning for it.
- `StartOfRound.Start` / `OnDestroy`: named messages (counts to everyone, a client asks once after joining).
- `Terminal.ParsePlayerSentence` (postfix): `monsters`. `Terminal.TextPostProcess` (postfix): the OTHER page line.
- `HUDManager.FillEndGameStats` (postfix): a copy of the screen's own scrap-total text, one line lower.
- `RoundManager.LoadNewLevel` (prefix) and `StartOfRound.ShipHasLeft` (postfix): a new day; the day's summary in the log.

### Stuck monsters (0.4.42, `Unstick.cs`)
- Host only, inside only, the host's own monsters. Every `CheckSeconds` (15) each one that is free to walk (agent on, on the mesh, `speed` > 0.1,
  not `isStopped`, no special animation, not stunned, no `targetPlayer`, not `movingTowardsTargetPlayer`, not a trap, not in `SkipMonsters`, not
  still by design) keeps an anchor; more than `MinMetres` (2) away moves it, a check where it isn't free drops it. `WindowSeconds` (45) at its
  anchor = stuck.
- Still by design, read in the game's code (by class, so reskins count): snare flea not in state 0 or on the ceiling; spider always (its webs);
  jester, nutcracker, coil-head, hoarding bug, spore lizard, bracken (also carrying a body) and masked (also crouching) when not in state 0; the
  ghost girl always; the maneater while a baby. Modded ambushers and sleepers are in the `SkipMonsters` default.
- Goal: the main entrance's standing point inside with a full path; else the end of a partial path that's real progress; else the nearest of
  8 inside AI nodes closer to main with a full path; else one `Warp` to the nearest mesh point (2 m) and try again. For `NudgeSeconds` (20) a
  postfix on the monster's most-derived `DoAIInterval` (patched once per kind, as the Pheromones do) stops its search and sets the goal; a
  target or any other reason it isn't free ends the nudge at the next check. A nudge that moves it less than `MinMetres`, or no way found, is a
  failure; 3 failures = left alone for 5 minutes. Off while pheromones are out.
- A monster with a component whose class name ends in `Unstick` is skipped: Modpack Harmonizer 0.1.54's SCP-682 fix (`Scp682Unstick`) keeps that
  one unstuck itself.
- Logs: one debug line per nudge or give-up; one info line per day (`StartOfRound` back in orbit) with the count.

### Holds (0.4.43, `Hold.cs`)
- Used by the stuck nudge and the Masked hunt. While held (host's monster, until a time): a postfix on its most-derived `DoAIInterval`
  (patched once per kind) stops its search and calls `SetDestinationToPosition(goal)` again, and a prefix on
  `EnemyAI.SetDestinationToPosition` (priority first) answers `true` without changing anything to every other call for it. A
  `targetPlayer` or `movingTowardsTargetPlayer` ends the hold at once. Needed for SCP-939 (state 1 sends `SetDestinationClientRpc` to its
  noise spot every AI tick; the host's copy calls `SetDestinationToPosition`).

### Masked prey (0.4.43, `MaskedPrey.cs`)
- Not through the player helpers: `TargetClosestPlayer`, `CheckLineOfSightForPlayer`, `GetClosestPlayer`, `PlayerIsTargetable` and the
  rest deal in `PlayerControllerB`; a Masked is an `EnemyAI`, so a monster's own player code can't be given one without making it a player
  for everything else. The Masked stays a monster everywhere (quota, deaths, players alive, our own player logic untouched).
- Host, every 0.5 s, its own monsters. A hunter: agent on and on the mesh, no special animation, not stunned, not a trap, not harmless
  (`Bodies.Harmless`: tier F or `Bodies/HarmlessMonsters`), not a Masked, not `Unstick.StillByDesign`, not `BaboonBirdAI`, `RadMechAI`,
  `GiantKiwiAI` (they fight other monsters through the game's `IVisibleThreat` code; the Masked is one), `SCP682AI` (its own
  `AttackEnemyState`), `SandWormAI`, `DressGirlAI`. With no `targetPlayer`, not `movingTowardsTargetPlayer`, and no player from
  `CheckLineOfSightForPlayer(120, PlayerFirstMetres, 2)`: the nearest live Masked on its side within `SightMetres` that
  `CheckLineOfSightForPosition(masked + 1.2 m, 120, range, 3)` sees becomes its prey.
- Kept until the prey dies, changes side, is over 30 m away or unseen for 5 s; never switched while held. Any player condition above ends
  it at once. The chase is a 1.2 s `Hold` on the prey's nav mesh spot, renewed each check. Within reach (1.2 m + both agent radii, 2 m in
  height), every `HitSeconds`: `HitEnemyOnLocalClient(HitDamage, dir, null, true)` on the Masked (synced; its own `HitEnemy` flinches,
  maybe runs, `KillEnemyOnOwnerClient` at 0). No attack animation of the hunter is played (each monster's is its own code).
- Pheromones and the stuck nudge leave a hunting monster alone.
- 0.4.44: never a Masked that vomited on this monster (`MaskedVomit.Fled`).

### Masked like players (0.4.44, `MaskedTraps.cs`, `MaskedVomit.cs`)
- Every `MaskedPlayerEnemy` (Mirage's and other mods' Masked are that type or made from it); nothing of the Masked's own AI is patched
  (Mirage, Mask Fixes and Masked Invis Fix patch it), so they keep working. Checked in the pack: Mirage, MirageCore, Mask Fixes, Masked Invis
  Fix, Soft Mask Killer, SCP-035 Mask (a cosmetic), Natural Selection, Fair AI, EnemyLoot. None gives the Masked a ranged attack.
- Traps (host decides; the turret gun turns on every computer): landmines pressed and left, turrets with no player fire at a Masked in their
  swing (1 hit / 0.5 s), laser spike traps slam for a Masked and interval ones no longer wait while one is near, Bozoros peels trip them.
  Mines and turrets are left to Fair AI when it's installed. A kind Company R&D made safe (`CompanyRnD.Api.IsOn` + `IsResearched`) is
  skipped; Company R&D 0.20.5 reads `Api.SafeTrapsSpareMasked` to spare them at safe traps.
- Vomit (host, every 0.25 s): a monster hunting the Masked (Masked prey) or within 4 m walking to within 2.5 m of it, within
  `VomitRangeMetres` in line of sight. Effect: a custom message to everyone, 26 code-made blobs and a code-made retch. The monster is held
  on a spot away from the Masked (`Hold`, `FleeSeconds`), again whenever within `FleeMetres`; Masked prey never targets that Masked again.
- Trap kills for the kill pay: `Hunt.TrapRunning` is set inside `Turret.Update`, `Landmine.Detonate` and `SpikeRoofTrap.OnTriggerStay`
  (`BySafeTrap` when that kind is safe); a hit from `CompanyRnD.SafeTraps` code is a safe trap's.

### Gear (0.4.39): Witchstone, Pheromones, their ship versions, HUNT
- Items (`Gear/GearItems.cs`): two `PhysicsProp` gear items (scrap until 0.4.40; `isScrap` false since) built in code like the bodies (fixed `GlobalObjectIdHash` 0x45431B0E and
  0x45431B0F, prefabs added in `GameNetworkManager.Start`, Items in `allItemsList` in `StartOfRound.Awake`, icons and sounds borrowed from
  the Magnifying glass and the Perfume bottle). Looks: placeholder meshes made in code (a six-sided crystal, an eight-sided bottle) on a
  copy of a vanilla HDRP/Lit material, tinted. Since 0.4.40 they never spawn on moons. How they're had
  (`Acquire`): with Company R&D and CompanyRnD, `Api.AddItemGear` in Awake (`ec_witchstone`, `ec_pheromones`, sold as the item by name
  at `Price`, section `gear`), so Company R&D's store sells and delivers them once researched; Store, a terminal purchase: the host takes
  the credits, spawns the item parented to the ship (`elevatorTransform`, falling to the floor), calls Company R&D's `Api.MarkBought` if
  it's there, and tells every guest to parent it too (`ExterminationCrew.GearPlace`, and again to a joiner; our prefabs don't sync parents).
  Each project is hidden with `HideProject` while its setting isn't CompanyRnD.
- Witchstone: `requiresBattery` + `itemIsTrigger`, `batteryUsage` = 1 / Charges, so each use takes a charge and the ship's charger fills it.
  Use (owner only, `syncUseFunction` off) → `Sight.Show(Seconds)`. `Gear/Sight.cs`: twice a second, every live, non-trap monster with
  `isOutside` opposite to the watcher's `isInsideFactory` (the spectated player when dead) gets a copy of each visible renderer (16 at most,
  600 in all) sharing its mesh and bones, with one HDRP/Unlit transparent white material whose depth test is Always (drawn through walls).
  Copies are named "EC glow" and left out of body snapshots.
- Pheromones: `syncUseFunction` on, so the host's `ItemActivate` runs on any use; the host marks the bottle spent (saved with the ship)
  and lists it. `Gear/Lure.cs`: while any are out (or Ship Pheromones), each monster kind's most-derived `DoAIInterval` gets a postfix
  (patched once, the first time pheromones are out) that only queues the monster if it's ours (the game that owns a monster runs its AI),
  alive, on a nav mesh, not stunned or in a special animation, with no `targetPlayer` and not `movingTowardsTargetPlayer`. `Lure.Tick`
  gives at most `OrdersPerFrame` queued monsters an order each frame: nearest pheromone spot on its side (nav-mesh positions refreshed once a
  second), skipped if it's within 2.5 m or `CheckLineOfSightForPlayer(60, 30, 2)` finds a player; else its search stops and
  `SetDestinationToPosition`. Its own state keeps its speed. Ship Pheromones' spots: the ship's door node (outside) and the main entrance's
  inside teleport point.
- Ship upgrades and HUNT (`Gear/Gear.cs`): each ship version's mode (`ShipWitchstoneAcquire`, `ShipPheromonesAcquire`, 0.4.40):
  AutoOn = always unlocked; Disabled = never, and its WITCHSTONE/PHEROMONES words fall through to the game; CompanyRnD with Company R&D, (`ec_ship_witchstone`, `ec_ship_pheromones`,
  `ec_hunt_list`, section `gear`), read with `IsResearched`; `ec_hunt_list` is hidden (`HideProject`) unless `HuntListUnlock` is CompanyRnD.
  Without it, store lines added to `[buyableItemsList]` (`TextPostProcess` prefix; Store Sections puts them under EXTERMINATION, order 615),
  bought through the terminal (`ParsePlayerSentence` prefix, `HarmonyPriority.High`): the host takes the credits, saves the purchase
  (`ExterminationCrew_ShipWitchstone` and so on) and loses it on `StartOfRound.ResetShip`. Uses are asked of the host
  (`ExterminationCrew.GearAsk`), which checks unlock, landed and uses left and sends the effect to everyone (`ExterminationCrew.GearFx`).
  The host's state (purchases, uses today, released bottles, Ship Pheromones' time left, and the ids of the monsters still to clear) goes
  out as `ExterminationCrew.Gear` when it changes (at most every 0.25 s) and to a joiner.
- HUNT lists `Hunt.Counts` monsters alive (the reward's own test), grouped by scan name, under INSIDE and OUTSIDE.

## Patched game methods

Every game method Extermination Crew patches, and the files that patch it (the sections above say what each patch does; each
patch in the code has a line saying why that method).

| Method | Patched in |
|---|---|
| `EnemyAI.HitEnemy` | `Hunt.cs` |
| `EnemyAI.HitEnemyOnLocalClient` | `HitMarkers.cs`, `Killable.cs`, `Punching.cs` |
| `EnemyAI.KillEnemy` | `Bodies.cs`, `Hunt.cs` |
| `EnemyAI.OnDestroy` | `Hunt.cs` |
| `EnemyAI.SetDestinationToPosition` | `Hold.cs` |
| `EnemyAI.Start` | `Hunt.cs`, `Killable.cs`, `NoInstantKills.cs` |
| `ForestGiantAI.GrabPlayerServerRpc` | `NoInstantKills.cs` |
| `ForestGiantAI.OnCollideWithPlayer` | `NoInstantKills.cs` |
| `GameNetworkManager.SaveGame` | `Reward.cs` |
| `GameNetworkManager.SaveItemsInShip` | `Bodies.cs`, `DropWeight.cs` |
| `GameNetworkManager.Start` | `Bodies.cs` |
| `HUDManager.FillEndGameStats` | `EndOfDay.cs` |
| `Landmine.Detonate` | `MaskedTraps.cs` |
| `MaskedPlayerEnemy.KillEnemy` | `Bodies.cs` |
| `MaskedPlayerEnemy.KillPlayerAnimationServerRpc` | `NoInstantKills.cs` |
| `MaskedPlayerEnemy.OnCollideWithPlayer` | `NoInstantKills.cs` |
| `MenuManager.Start` | `HitMarkers.cs`, `Killable.cs`, `Redundant.cs` |
| `PlayerControllerB.DamagePlayer` | `AutoBalance.cs`, `NoInstantKills.cs` |
| `PlayerControllerB.GrabObject` | `DropWeight.cs` |
| `PlayerControllerB.KillPlayer` | `NoInstantKills.cs` |
| `PlayerControllerB.LateUpdate` | `PunchAnimation.cs` |
| `RoundManager.AssignRandomEnemyToVent` | `Spawning.cs`, `Variety.cs` |
| `RoundManager.GetRandomWeightedIndex` | `Variety.cs` |
| `RoundManager.LoadNewLevel` | `Eclipse.cs`, `Gear/Gear.cs`, `Hunt.cs`, `Variety.cs` |
| `RoundManager.PlotOutEnemiesForNextHour` | `EarlyMonsters.cs`, `Spawning.cs` |
| `RoundManager.PositionWithDenialPointsChecked` | `Eclipse.cs` |
| `RoundManager.RefreshEnemiesList` | `Eclipse.cs`, `Spawning.cs` |
| `RoundManager.SpawnDaytimeEnemiesOutside` | `Spawning.cs` |
| `RoundManager.SpawnEnemiesOutside` | `Spawning.cs` |
| `RoundManager.SpawnEnemyFromVent` | `Hunt.cs` |
| `RoundManager.SpawnRandomDaytimeEnemy` | `Spawning.cs`, `Variety.cs` |
| `RoundManager.SpawnRandomOutsideEnemy` | `Spawning.cs`, `Variety.cs` |
| `RoundManager.SpawnRandomWeedEnemy` | `Spawning.cs` |
| `RoundManager.SpawnScrapInLevel` | `Spawning.cs` |
| `RoundManager.SpawnWeedEnemies` | `Spawning.cs` |
| `RoundManager.SyncScrapValuesClientRpc` | `Spawning.cs` |
| `SpikeRoofTrap.OnTriggerStay` | `MaskedTraps.cs` |
| `StartOfRound.Awake` | `Bodies.cs` |
| `StartOfRound.LoadShipGrabbableItems` | `DropWeight.cs` |
| `StartOfRound.OnDestroy` | `AutoBalance.cs`, `Gear/Gear.cs`, `HitMarkers.cs`, `Hunt.cs`, `Killable.cs`, `NoInstantKills.cs`, `Punching.cs` |
| `StartOfRound.ResetShip` | `Gear/Gear.cs` |
| `StartOfRound.ShipHasLeft` | `Gear/Gear.cs`, `Hunt.cs` |
| `StartOfRound.Start` | `AutoBalance.cs`, `Danger.cs`, `Gear/Gear.cs`, `HitMarkers.cs`, `Hunt.cs`, `Killable.cs`, `NoInstantKills.cs`, `Punching.cs` |
| `Terminal.LoadNewNode` | `MoonList.cs` |
| `Terminal.ParsePlayerSentence` | `Gear/Gear.cs`, `TerminalCommand.cs` |
| `Terminal.TextPostProcess` | `Gear/Gear.cs`, `MoonList.cs`, `TerminalCommand.cs` |
| `Turret.Update` | `MaskedTraps.cs` |
| `PlayerControllerB.BeginGrabObject`, `.GrabObjectClientRpc`, `.DespawnHeldObjectOnClient`, `.SetObjectAsNoLongerHeld`, `.PlaceGrabbableObject`, `.DestroyItemInSlot` (transpilers, with `GrabObject`'s coroutine) | `DropWeight.cs` |
| `DoAIInterval` of each monster class, the first time a monster of that class is held or lured | `Hold.cs`, `Gear/Lure.cs` |

Other mods' methods, each only when that mod is installed: LethalLevelLoader's `LevelManager.AssignCalculatedRiskLevels`
(`Danger.cs`) and `TerminalManager.GetMoonCatalogDisplayListings` (`MoonList.cs`); Ship Inventory's `GetItem` (`Storage.cs`);
and the carried-weight sums of Lategame Upgrades (`PlayerControllerBExtensions.GetCurrentWeightFromInventory`,
`BackMuscles.UpdatePlayerWeight`), SnowyLib (`PlayerControllerBExtensions.GrabGrabbableObject`), Brutal Company Minus
(`RealityShift.GrabShiftedObject`) and Company R&D (`Runner.ClearSlot`) (`Weights.cs`).

## Other mods

- **Crew Expendable** (0.3.0 or later; soft dependency, found by reflection): `CrewExpendable.Api.SetCategoryWeight("Extermination Crew", "weapons", CrewExpendableWeapons)` at load and whenever the setting or `Enabled` changes; 1 clears it.
- **Punch animation** (0.4.41, `PunchAnimation`): a Harmony postfix on `PlayerControllerB.LateUpdate` (after the animator) turns the
  body's and the first-person arms' bones (`spine.002`, `spine.003`, `shoulder.L/R`, `arm.L/R_upper`, `arm.L/R_lower`, `hand.L/R`,
  found by name in `thisPlayerModel.bones` and `thisPlayerModelArms.bones`) by aiming each arm segment along a direction in the
  player's (or camera's) space, blended in 0.08 s and out 0.15 s. A bone the animator didn't write since the last frame is put back
  first. The swing message `ExterminationCrew.Swing` carries the side as clip -1 (left) / -2 (right); 0.4.40 reads both as a swing.
- **Lethal Hands** (no longer needed since 0.4.40: Extermination Crew has its own fists, `Punching.OwnClick`: the "ActivateItem" input with
  an empty hand, the vanilla player animator's "Throw" trigger as the swing (shown on every screen through `ExterminationCrew.Swing`),
  then a shovel-like `SphereCastAll` from the eyes (0.8 m, 1.5 m, the shovel's layers, walls checked with a linecast): a monster gets the
  punch damage through `HitEnemyOnLocalClient`, a player `DamagePlayerFromOtherClientServerRpc`; the vanilla Shovel's hit sounds, borrowed
  at run time. It calls no item, drop or discard code. If Lethal Hands (23.0.2; soft dependency, by reflection) is installed, our fists
  stay off and the old path runs: empty-hand left click starts its own `LeftPunch`/`RightPunch`; a prefix on `EnemyAI.HitEnemyOnLocalClient` (first, before Lethal Hands) turns its punch marker (force -22) into whole damage and sends a normal hit; its punch times and damage fields are set every 0.25 s. Stun and knockback go puncher -> host -> everyone as a named message (`ExterminationCrew.Punch`); knockback moves the monster on its owner's game.
- **Company R&D** (soft dependency, by reflection): `Api.AddLevels` (no cap) and `Api.SetSection(..., "offense")` for `ec_punch_damage`, `ec_punch_speed`, `ec_punch_stun`, `ec_punch_knockback`; `Api.GetLevel` is read crew-wide.
- **Lategame Upgrades alone**: no punch upgrade, by the owner's choice (dropped 2026-12-12); fists stay at their base.

### Carried weight (0.4.38)
The game keeps what a player carries as a running sum (`carryWeight`, clamped 1 to 10): it adds `itemProperties.weight - 1` on pick-up
and takes it off on drop. A monster's drop can weigh other than its `Item` (Drops/DropWeightFollowsMonster), so since 0.4.28 the game's
seven sums read `DropWeight.Of(piece)`. Anything that adds one number and takes off another leaves the sum wrong: too low, and a loaded
player moves like an empty-handed one. So:
- A weight that changes while held changes the holder's sum too (`Weights.Changed`: every player with it in a slot, or mid-grab).
- Host settings (`HostRules`, named message `ExterminationCrew.HostRules`, by "Section/Key", sent on join and on every change) include
  `Bodies/BodyWeightMultiplier`.
- Other mods' copies of the sums get the same swap (`Weights.PatchOthers`, at `GameNetworkManager.Start`, only if installed): Lategame
  Upgrades `PlayerControllerBExtensions.GetCurrentWeightFromInventory` and `BackMuscles.UpdatePlayerWeight`, SnowyLib
  `PlayerControllerBExtensions.GrabGrabbableObject`, Brutal Company Minus `RealityShift.GrabShiftedObject`, Company R&D `Runner.ClearSlot`.
  Mods can call `Api.WeightOf(item)` themselves.

## Public API
`ExterminationCrew.Api` (soft-depend on `nine78.exterminationcrew`): gear (0.4.39): `MonstersToClear()`, `MonstersGlowing`,
`ShowMonsters(seconds)`, `PheromonesOut`, `Pheromones()`, `ShipWitchstoneUnlocked`, `ShipPheromonesUnlocked`, `HuntListUnlocked`, host
`ShipWitchstone(seconds)` / `ShipPheromones(seconds)`, events `WitchstoneUsed`, `PheromonesReleased`; `WeightOf(item)` (0.4.38), `KilledToday`, `MonstersLeft`, `SpawningOver`,
`MoonCleared`, `RewardWaiting`, `LastSpawnHour(moon)`, `Counts(monster)`, `Tier(monster)`, `IsTrap(enemyType)` / `IsTrap(mob)`
(0.4.20: can't move at all, so a trap, not a monster; other mods use it to treat it as one); host: `SetTier(name, tier)`,
`AlwaysCount(name)`, `Killable(name)`, `AddReward(credits)`; events `MonsterKilled`, `ScrapDropped`, `BodyLeft`, `MoonClearedEvent`,
`RewardDelivered`. Best effort stability: documented, may change before 1.0.

### The monster table: your monster's own numbers (0.4.14)
A monster mod can give Extermination Crew its monsters' numbers by hand, instead of EC reading them from the code: health, damage,
time between hits, whether it can hurt or die, a danger score or tier, the kill-drop tier, and the body's value, weight and hands.
Two ways, both keyed by the game's `enemyName` (spaces and capitals don't matter; the scan name works too):

**1. Ship an `ecstats.json`** anywhere in your package (`BepInEx/plugins/<YourMod>/ecstats.json`). EC finds every
`BepInEx/plugins/**/ecstats.json` at launch and again at each lobby start (so late-loading mods are seen). No code, no dependency.
A full example ([docs/ecstats.example.json](docs/ecstats.example.json)):

```json
{
  "schema": 1,
  "mod": "YourName-YourMonsterMod",
  "notes": "Put this file anywhere in your package as ecstats.json. Extermination Crew finds every BepInEx/plugins/**/ecstats.json at launch.",
  "monsters": [
    {
      "enemyName": "Gloomstalker",
      "health": 8,
      "canHurt": true,
      "canDie": true,
      "killsOutright": false,
      "damage": 40,
      "cooldown": 1.5,
      "speed": 4.5,
      "chaseSpeed": 8,
      "score": 5.2,
      "tier": "B",
      "dropTier": 2,
      "bodyValue": "120-160",
      "bodyWeight": 70,
      "twoHanded": true,
      "notes": "Hides in vents; lunges from 6 m."
    },
    {
      "enemyName": "Mossling",
      "canHurt": false,
      "bodyValue": "5-12",
      "bodyWeight": 8
    }
  ]
}
```

- `"schema": 1` is required (at the top). A file holds one monster (the entry's fields at the top level, beside `schema`) or a list
  under `monsters`. Top-level `mod` and `notes` are for people.
- Every field but `enemyName` is optional; one left out falls through to the next source. `name` works for `enemyName`, and the
  information-only fields of `BepInEx/ExterminationCrew-monsters.json` (`mod`, `modVersion`, `aiClass`, `source`, `powerLevel`,
  `maxCount`) are allowed, so an entry copied from that file (which EC writes at each launch) works as it is.

| Field | Type | Meaning |
|---|---|---|
| `enemyName` | text | the monster's `EnemyType.enemyName` (required) |
| `health` | whole number ≥ 1 | hits with a shovel to kill it (it becomes the default of `Monster health/<name>`) |
| `canHurt` | true/false | false = tier F: harmless, never counts towards clearing a moon, cheap body and drop |
| `canDie` | true/false | its own "can die" (EC makes every monster killable anyway while `Monster health/EveryMonsterKillable` is on); false with no `health` = it gets EC's health for unkillable monsters (0.4.37), true = it keeps its own |
| `killsOutright` | true/false | a hit kills (counts as 100 damage; with `NoInstantKills`, its damage setting) |
| `damage` | 1-100 | damage per hit to a player |
| `cooldown` | seconds, 0.05-60 | time between its hits |
| `speed`, `chaseSpeed` | m/s | information (in the tier table) |
| `score` | 0-100 | danger score in place of the worked-out one; it ranks the monster among the others (vanilla runs about 1 for a Hoarding bug to 8 for a Jester; see `BepInEx/ExterminationCrew-monster-tiers.txt`) |
| `tier` | "D", "C", "B", "A", "S" | pins the danger tier (S+ and S++ are S); taken down to the highest tier the pack's moons use. EC's rule that one-hit killers are tier B or higher still applies |
| `dropTier` | 0-4 | the kill drop's tier (0 junk ... 4 treasure); also lifts a harmless monster's drop to that tier |
| `bodyValue` | "least-most" or a number | the body's worth before the multipliers, as `Bodies/BodyValues` |
| `bodyWeight` | pounds | the body's weight |
| `twoHanded` | true/false | the body takes both hands |
| `trap` | true/false | true = it can't move at all: a trap, not a monster (never counts, no tier, no drop or body); false = never a trap (0.4.20) |
| `notes` | text | shown in the tier table |

**2. Call the API** (soft dependency), before the first lobby:

```csharp
if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("nine78.exterminationcrew")) RegisterWithEc();

[MethodImpl(MethodImplOptions.NoInlining)]   // so EC's types are only touched when it's installed
static void RegisterWithEc() => ExterminationCrew.MonsterTable.Register("Gloomstalker", new ExterminationCrew.MonsterStats
{
    Health = 8, Damage = 40, Cooldown = 1.5f, Tier = "B", DropTier = 2, BodyMin = 120, BodyMax = 160, TwoHanded = true,
});
```

`MonsterTable`: `Register(enemyName, stats)` (returns false, with a log line, on a bad value), `Unregister(enemyName)`,
`TryGet(enemyName, out stats)` (API over ecstats.json, field by field), `SourceOf(enemyName)`, `Files` (the ecstats.json files read),
`Version` (goes up at every change) and the event `Changed(enemyName)` ("" when the files were read again). `MonsterStats` has the
fields above as nullable members (`Health`, `CanHurt`, `CanDie`, `KillsOutright`, `Damage`, `Cooldown`, `Speed`, `ChaseSpeed`,
`Score`, `Tier`, `DropTier`, `BodyMin`/`BodyMax`, `BodyWeight`, `TwoHanded`, `Notes`); null = not given.

**Which numbers win**, field by field, first found:
1. the pack's own settings: a name the pack added to a `Drops - Tier N/Monsters` list, a `Bodies/BodyValues` or `BodyWeights` line
   it added or changed, a name added to or taken out of `Bodies/TwoHandedBodies` or added to `Bodies/HarmlessMonsters`, a
   `Monster health/<name>` value it changed, `Spawning/OneHitMonsters`. (Names left from EC's own defaults are EC's, not the pack's.)
   A `Monster health/<name>` line still at the monster's old default (its own health, written before the hand-written one existed) is
   moved to the hand-written health, with a log line.
2. the API (`MonsterTable.Register`; `Api.SetTier` for the drop tier)
3. ecstats.json (when two files name the same monster, the first by path wins, with a warning)
4. EC's bundled `monsters.json` (its rule as before: all its numbers when the monster mod's version matches, else where the code reading failed)
5. what EC reads from the monster's code; for drops and bodies, EC's own default lists
6. the game's power level (the danger guess, the drop tier and the unlisted body values)

The log says where each monster's numbers came from: `Monster table: <name> from ecstats.json (<folder>/ecstats.json): health, damage, ...`
at launch, `Monster numbers by source: monsters.json 61; read from code 20; hand-written (API or ecstats.json) 2: ...` and one
`Monster table: <name>: ...` line per hand-written monster at each lobby, and the tier table's last column.

**A bad file** gets one warning naming the file and the field (`ecstats.json skipped: YourMod/ecstats.json: field "monsters[0].damage"
must be a whole number from 1 to 100`) and is skipped whole; EC carries on. Unknown fields are errors too, so a typo doesn't pass
quietly; a later schema will add fields under `"schema": 2`. Checked offline against the example and nine bad or odd files
(missing or wrong schema, wrong type, unknown field, broken JSON, a list at the top, `S+`, a monsters.json copy).

## Testing
See the table below. Every run: Modpack Builder's smoke test with the Core essentials and Blame Finder.

What the self-tests check: which vanilla monsters can hurt players (read from their code); the moved spawn curves; the
last spawn hour (no inside planning from 10 PM, no outside spawns after it); floor scrap; kills (normal, body removed at
once, removed without a hit = no kill); each drop's item, value and the moon's total; the never-count, always-count and
no-drop lists; clearing the moon and its reward; the tip; the terminal page and the OTHER page; the end-of-day line in the
game's font; the reward kept in the save; delivery by dropship at the Company; and over LAN, the counts, values and
inside/outside flag reaching the other player; bodies (0.2.0): a body per kill from the monster's own model, its
name, price, weight and hands, the size cap, a monster removed as it dies, a body loaded with the ship, the save swap,
Masked masks, the on/off switch, and over LAN the joiner building the same body with the host's value. Carrying and
selling a body by hand haven't been tried. Not yet played by two people.

![A Hoarding bug's body](docs/body-hoarding-bug.png)
![An Eyeless Dog's body, ready to grab](docs/body-eyeless-dog.png)

![The terminal page](docs/terminal-monsters.png)
![The end-of-day screen](docs/end-of-day.png)

<details><summary>Every test run</summary>

| Date | Run | Setup | Result |
|---|---|---|---|
| 2026-12-09 | Moon self-test (Experimentation) | One player; Core essentials, Blame Finder, EverythingCanDie Alternative 1.1.83 with the Friends Pack's monster settings | 63/63 checks; 0 errors from this mod |
| 2026-12-09 | Company self-test (Gordion) | Same | 6/6: the reward comes down on the dropship |
| 2026-12-09 | Two players, LAN (Experimentation) | Same, two copies of the game | 12/12: the joiner sees the host's count, the drop with its value and scan, the terminal page and the end-of-day line |
| 2026-12-10 | 0.2.0 moon self-test with bodies ([log](test-logs/2026-12-10-bodies-solo/)) | Same | 78/78; Blame Finder: only LethalLevelLoader's known error and one game UI error, none from this mod; 0 reparent errors |
| 2026-12-10 | 0.2.0 two players, LAN ([logs](test-logs/2026-12-10-bodies-lan/)) | Same, two copies | host 3/3, joiner 8/8 (the body in the monster's model, its name, hands and the host's value); 0 differences; 0 reparent errors |
| 2026-12-12 | 0.4.0: early tier pick + Crew Expendable weapons, inside Crew Expendable's self-test | One player; Core essentials, Suit Tailor, Modpack Harmonizer 0.1.27, Blame Finder, Crew Expendable 0.3.0 (Debug) | Crew Expendable 83/83 with its weapons at x3 in the gear table (shovel 33 -> 99 tickets); `EarlyTier` D booked a Snare Flea at 50 s on Experimentation. Extermination Crew's own self-test wasn't run (its test profile is gone) |
| 2026-12-12 | 0.4.7 punching ([log](test-logs/2026-12-12-punch/)) | One player; Core essentials, Blame Finder, Company R&D 0.18.1, Lethal Hands 23.0.2 | 11/11: real empty-hand left clicks punch; 4 punches take 1 health, 2 at Knuckle Dusters 1; Quick Hands x0.8; Stunning Blows stuns; Heavy Hitter pushes 1.00 m. The first runs found two bugs, fixed before release: double damage (Lethal Hands' own hit also ran) and a game crash on a stun or knockback punch (the host re-sent the effect to itself) |

</details>


## Credits
Code: GPL-3.0. Body prices, weights and hands default to Sell Bodies' settings (malco's SellBodies, updated by Entity378 as SellBodiesFixed, MIT); none of its code or art is used. The drop tiers come from a table made for GetLootForKills's config; no code from it or any other mod. The Witchstone and Pheromones models are simple shapes made in code by this mod (placeholders); their icons and sounds are borrowed at run time from the game's own Magnifying glass and Perfume bottle, nothing is shipped.
