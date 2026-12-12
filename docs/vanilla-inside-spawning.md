# How the game spawns monsters inside (Lethal Company v81)

Claude's reading of the game's own code (`RoundManager` in Assembly-CSharp, decompiled 2026-12-12), written so Extermination
Crew's spawn changes can be planned against it. Only the host runs any of this; guests just see the monsters appear.

## The clock

- A day runs 6 AM to midnight: 18 in-game hours of about 60 real seconds each (`TimeOfDay.lengthOfHours`, `numberOfHours`).
  "Time of day" below is `currentHour / 18`: 0 at 6 AM, 1 at midnight.
- Inside spawning starts once the day is **85 seconds old** (`RoundManager.Update` -> `BeginEnemySpawning`), and only if the
  interior has vents and the moon's `maxEnemyPowerCount` is above 0.
- Monsters are planned in **batches every 2 in-game hours** (`hourTimeBetweenEnemySpawnBatches = 2`): hour 0, 2, 4...
  A new batch is planned only once the clock has passed the batch's hour **and** every monster of the last batch has come out
  (`AdvanceHourAndSpawnNewBatchOfEnemies`).

## One batch (`PlotOutEnemiesForNextHour`)

1. **How many.** The moon's curve `enemySpawnChanceThroughoutDay` is read at the time of day, minus 1. That's the middle.
   The number is picked at random between
   - low: middle + |days until deadline - 3| / 1.6 - `spawnProbabilityRange`
   - high: middle + `spawnProbabilityRange`

   then rounded and kept between `minEnemiesToSpawn` (normally 0) and 20. So **deadline day and the day before spawn more**
   (+1.9 and +1.25 on the low end; 3 days left adds nothing). An invasion adds 2. It can never be more than the free vents.
   - `minEnemiesToSpawn` becomes 1 for the rest of the day when the deadline is 2 days or less away and the crew is doing well
     (found over 80% of the quota after 30% of the day, or over 65% of the moon's scrap, or 5+ days survived in a row).
2. **When.** Each monster gets a random second between 10 s after the batch's hour starts and the end of the 2-hour batch,
   and a random free vent. Vents with a monster in them play their sound to everyone until it comes out.
3. **If the moon's power is already full, nothing is planned**, and once nothing can fit at all, inside spawning stops for
   the day (`cannotSpawnMoreInsideEnemies`).

## Which monster (`AssignRandomEnemyToVent`)

For every monster in the moon's inside list (`SelectableLevel.Enemies`), its weight is:

- **0** if it can't fit: its `PowerLevel` is more than the power left (`currentMaxInsidePower` minus the power already
  spawned), or it's at its own `MaxCount`, or spawning is off for it, or it's new today and its `DiversityPowerLevel` is more than
  the diversity left.
  - The power left is counted **without** monsters that died (`currentEnemyPowerNoDeaths`), unless nothing would fit that way,
    then dead monsters free their power again. **So killing monsters normally does not make room for new ones**, which matters for
    an extermination mod.
- Otherwise **the moon's rarity for it x the monster's own `probabilityCurve` at the time of day**, and, for monsters that use
  it, x `numberSpawnedFalloff` (fewer the more of them have spawned today).
- x1.5 (at most +50) in its favourite interior (`increasedChanceInterior`).
- Events: an invasion makes one monster 100 and everyone else x0.075; a moon's "special enemy" can be forced or given a set share.

One is drawn by weight from the map seed's own random numbers (`EnemySpawnRandom`, seed + 40), so the same seed plans the same
monsters if nothing else changes. Its power and diversity are added, and its count goes up.

## The caps

- **Power:** `currentMaxInsidePower` = the moon's `maxEnemyPowerCount` (an invasion raises it to 20 or 30; challenge moons
  add 0 to 7). Each monster costs its `PowerLevel` (a hoarding bug 1, a bracken 3...).
- **Diversity:** the moon's `maxInsideDiversityPowerCount`; each new kind of monster costs its `DiversityPowerLevel` once.
- **Per monster:** `EnemyType.MaxCount`.

## Coming out (`SpawnInsideEnemiesFromVentsIfReady`)

When the clock passes a planned time, every vent whose time is up opens and its monster spawns on the vent's floor spot.

## What Extermination Crew already changes

- **Earlier and stops at 10 PM** (`Spawning.cs`): while a batch is planned, the moon's spawn curves are swapped for copies moved
  earlier, so the whole day's curve plays out by the last spawn hour; after it nothing new is planned.
- **Amount** (`SpawnAmount`): the curves are scaled, and the power cap rises with it.
- **Early monsters** (`EarlyMonsters.cs`): after the hour-0 batch is planned, maybe one monster of tier `EarlyTier` (D) or
  below is booked into a free vent for the first hour, by the moon's own weights, on `EarlyMonstersChance` (50%). It counts
  against power, diversity and its limit like any spawn.

## Levers for the next changes

- **Who can spawn where (moon tiers, QUEUE 13):** set a monster's weight to 0 on moons below its tier: either edit each moon's
  `Enemies` list at launch, or zero it in `AssignRandomEnemyToVent` (a postfix can't, the draw happens inside; a prefix on the
  list or a transpiler on the weight is needed).
- **Kills making room:** count power with deaths (`currentEnemyPower`) instead of `currentEnemyPowerNoDeaths`, so a cleared
  facility refills.
- **How many per batch:** the moon's `enemySpawnChanceThroughoutDay` curve, `spawnProbabilityRange`, and `minEnemiesToSpawn`.
- **When:** `hourTimeBetweenEnemySpawnBatches` (2), the 85-second start, and the time-of-day each curve is read at.
