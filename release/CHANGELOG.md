# Changelog

## 0.4.48
- Code clean-up; no change in behaviour.

## 0.4.47
- **Starting a lobby is faster.** The mod used to read every monster's code each time a lobby started, then throw most of it away because the monster was already in its database (2 to 7 seconds in a big pack, every lobby). Now a monster in the database at the same version of its mod isn't read at all, and the others are read once per game session. The tiers and numbers come out the same. The log says how long it took: `Monster numbers: N monsters rated in X ms; code read for M`.
- **Bodies no longer pile up in memory.** A body's posed model was never freed when the body was sold or the lobby closed (about 0.5 to 3 MB a body, estimated). Each body now frees its own model when it goes.
- **Fixed: a body could lose its model after a minute.** The body of a monster that is removed the moment it dies (Everything Can Die and similar) used a look that was cleaned up 60 seconds later. The body now keeps it for as long as it exists.
- A little less work every frame on the host while monsters are tracked.

## 0.4.46
- **Fists match a shovel at the start** (the owner, 2026-12-23: "punches should be equal to a shovel at the beginning of the game"). `Punching/PunchDamage` is now 0.5 (was 0.25): half a shovel hit every 0.39 s, half a shovel's 0.78 s swing, is exactly an un-upgraded shovel's damage a second (1.28 a second to a monster; 25.6 to a player, 10 a punch). The game counts damage in whole points, so a monster takes 1 every second punch; the half carries over. A settings file still on the old 0.25 moves to 0.5 once; a value you chose stays. Research (Knuckle Dusters, Quick Hands) works as before.
- **Every punch that lands shows it**: a punch that only adds half a point still gives the hit marker and tick (no damage line), and the monster still gets the game's hit (a Snare Flea shrieks and lets go or runs, as before).

## 0.4.45
- **Punches land at full reach** (the owner, 2026-12-23: "the punch hits after the animation ends"). The hit comes when the fist is fully out (30% of the punch time, the moment the jab or cross reaches full length), whatever the punch time; before, it was capped at 0.12 s, apart from the animation. Other players get the swing and the hit through the host with the same delay, so on their screens too the thud comes at full reach.
- **Punches break spider webs** ("it needs to be able to break spiderwebs"): a bunker spider's web in reach breaks the way a shovel breaks it, and the punch goes on to what's behind it.
- **Punches hit the Snare Flea** ("our punching replacement for lethal hands ... also needs to be able to damage the snare flea", "including when the snare flea is on your face"): on the floor, on the ceiling, on a friend's head (a monster in reach now comes before a player, so the punch hits the flea, not the friend) and on your own face (any punch hits it and it lets go, as when a friend hits it). A flea overlapping the punch's reach, which a sweep from the eyes can miss, is still hit. Works with Modpack Harmonizer's Snare Flea hitbox (0.1.51) and without it.
- **Three more monsters in the database** (monsters.json and the drop tiers): Beacon angler (Beacon Anglers 1.2.0; tier 3: an outside lure ambush that kills outright, 7 health), Shiba (Shiba Bat Inu 0.0.7; tier 2: a fast inside dog, 4 health, 10 a bite) and Chicken Jockey (Chicken Jockey 1.1.2; tier 1: 5 health, 5 damage and a knock-up). A tier list still at the 0.4.44 default takes the new one by itself. Checked and left out: Don't Blink, Site 112, Secret Labs and Creepy Girl add no monster of their own (they reuse the game's or add sounds). Huntdown adds none either, but its missions multiply a target's health (x2 to x17), so a mission target can be far tougher than its monsters.json numbers.
- **Scrap drops come out one a frame** (the Virox stress test: 30 drones dying in one frame gave one 183 ms frame). The first drop of a frame comes at once as before, the rest follow one a frame in kill order; bodies have done this since 0.4.29.
## 0.4.44
- **The full clear is the vent spawns** (the owner, 2026-12-23: "the self-replicating monsters make full-clearing nearly impossible ... the crew just needs to kill the monsters that spawn FROM THE VENTS"). Only monsters that came out of a vent must die. Offspring, copies and splits (an SCP-1507 flock, breeding Vermin, Virox drones), monsters other monsters make, and outside or daytime spawns no longer count, aren't on the HUNT list and don't hold up the clear; they still drop scrap. `Counting/VentSpawnsOnly` (on). The `monsters` page, the end-of-day count and the clear payout follow it; `Api.Counts` too, and new `Api.CameFromVent`.
- **Kills pay silver** (her words: "every kill by a player (or by a trap that has been researched to be safe by a player ...) gets paid out with silver by the company the next time the party arrives in gordion"). Worth what the body would sell for (the body value tables and multipliers) x `Kill payout/SilverMultiplier` (1); the day's total is owed through Silver Bars as "extermination" when the ship leaves, and the dropship brings it at the next Company landing. Kills by other monsters, by unsafe traps, and despawns pay nothing. `Kill payout/SilverForKills` (on).
- **Bodies are off by default** (`Bodies/KillsLeaveBodies` now defaults to false; set it to true for bodies back). Scrap drops stay on (`Scrap/KillsDropScrap`).
- **The Masked are players for traps** (her words: "masked should, for EC, be treated exactly like players. They get targeted by monsters, set off traps"). A Masked presses and sets off landmines, turrets with no player fire at a Masked in their swing, laser spike traps slam for it (and interval ones no longer wait while one is near), Bozoros's banana peels trip it. With Fair AI installed, its own turrets and mines already do this for monsters, so EC leaves those to it. Traps Company R&D made safe spare the Masked (with Company R&D 0.20.5), exactly as they spare players. `Masked like players/MaskedSetOffTraps`, `SafeTrapsSpareMasked` (both on); new `Api.SafeTrapsSpareMasked`.
- **The Masked fight back with vomit** ("Their vomit just makes other monsters flee them (permanently, for the rest of the round) but does no damage"). A Masked that a monster hunts, chases or attacks, within 5 m and in sight, vomits on it: a short dark burst and a wet retch everyone sees and hears (both made in code, no assets from anyone). No damage, never a kill. That monster runs from that Masked, again whenever it comes within 10 m, and never hunts it again that day; a player still comes first. Once every 20 s per Masked. `Masked like players/MaskedVomit`, `VomitCooldownSeconds`, `VomitRangeMetres`, `FleeMetres`, `FleeSeconds`; new `Api.FleesFrom`. Checked with the pack's Masked mods (Mirage, MirageCore, Mask Fixes, Masked Invis Fix, Soft Mask Killer, SCP-035 Mask, Natural Selection, Fair AI, EnemyLoot): the Masked's own AI isn't patched, everything works by type (MaskedPlayerEnemy and anything made from it).
- **More kinds of monster each day** (her words: "right now it seems to just be spawning scp 939 and scp 1507 and barely anything else", "make sure that the same monster cannot spawn twice in a row"). Each spawn pick (inside vents, outside, daytime, counted apart, modded monsters included) weighs a type already picked today x0.5 per pick; a type picked 5 times is out for the day; the same type is never picked twice in a row. If that leaves nothing, the cap lifts, and a repeat happens only when it's the only type that can spawn. A flock growing or a brood breeding isn't a pick. `Spawn variety/SpreadPicks` (on), `NoRepeat` (on), `MaxPerTypePerDay` (5, 0 = no cap), `DecayPerPick` (0.5); `MaxAlive` (`Observer:2`): most of a type alive at once, counting ones waiting in a vent.
- **Observers rebalanced** (her words: "theyre taking six shots each to kill and there's four of them. They definitely need rebalancing within EC"). Observer 2.5.0 raised its chasers' health from 3 to 8, and EC's health setting took the 8. The Observer (one monster type, `ObserversAI`, every chaser and its puppet master) now has 5 health under EC (3 gun hits at force 2, 5 shovel hits): a new `balanceHealth` in monsters.json, the default of `Monster health/Observer`. A setting still at the old default 8 moves to 5 by itself. At most 2 alive at once by default (`Spawn variety/MaxAlive`).
## 0.4.43
- **Monsters hunt the Masked** (the owner, 2026-12-23: "all monsters which target players should target masked"). A monster that hunts players and has no player to chase, and sees a Masked on its side of the walls (within 20 m), walks to it and hits it: 1 damage a second, through the game's own enemy hit, so the Masked flinches, runs and dies the usual way (4 hits). It keeps the same Masked until that one dies, is out of sight for 5 s or is 30 m away, so it doesn't flip between targets. A player always comes first: when the monster's own AI goes for a player, or a player is in its sight within 12 m, it drops the Masked at once. The Masked is still a monster for everything else (never a player for quota, deaths or players alive), and its kill counts toward the full clear as before. Harmless monsters, traps and monsters that stand still on purpose don't hunt; Baboon hawks, Old Birds, Giant Sapsuckers and SCP-682 already fight other monsters their own way and are left to it. Settings in `Masked prey`: `MonstersHuntMasked` (on), `SightMetres` (20), `PlayerFirstMetres` (12), `HitDamage` (1), `HitSeconds` (1). Only the host's count.
- **The stuck-monster nudge holds** (the owner: "scp 939 seems particularly given to getting stuck in corners"). Some monsters set their own destination every AI tick (SCP-939 resends its noise spot five times a second), which took a nudge straight back. While a nudge lasts, the monster's own destination calls are now held off. With Modpack Harmonizer 0.1.55, SCP-939 also stops standing in corners after a noise.

## 0.4.42
- **Stuck monsters walk toward the main entrance** (the owner, 2026-12-23). Every 15 s the host looks at its inside monsters. One that could walk (it has a move speed, nobody to chase, no special animation) but has stayed within 2 m of one spot for 45 s walks toward the main entrance for 20 s, through its own AI step; a player it finds comes first. Monsters still on purpose are left alone: the snare flea on the ceiling, a watched coil-head, the jester winding, the nutcracker guarding, the spider by its webs, the hoarding bug at its nest, the masked when idle, the bracken in its spot, the ghost girl, the maneater baby, and the ambushers in `SkipMonsters`. With no full path to main it takes a partial path or an AI node closer to main; after 3 tries that get nowhere, that monster is left alone for 5 minutes.
- New settings in `Stuck monsters`: `NudgeStuckMonsters` (on), `CheckSeconds` (15), `WindowSeconds` (45), `MinMetres` (2), `NudgeSeconds` (20), `SkipMonsters`. Only the host's count; LethalConfig changes take effect at once.
- SCP-682 is left to Modpack Harmonizer 0.1.54 when it's installed (its own stuck fix for that big model).

## 0.4.41
- **Our own punch animation.** Our fists now throw a real boxing combination instead of the game's throwing motion: from a guard (elbows down, fists up by the chin), a left jab and a right cross, in turn. The cross turns the chest and shoulder into the punch and the fist turns over at full reach. Made in code by Extermination Crew (nothing from another mod, no emote library). You see it on your own first-person arms, and everyone sees it on your body. Each punch takes the punch time, so Quick Hands speeds it up.
- New setting `Punching/Animation`: Own (default), VanillaThrow (the 0.4.40 throwing motion) or None. Each player's own setting decides how punches look on their screen.
- With Lethal Hands installed, nothing changes: its punch is used and ours stays off.

## 0.4.40
- **Our own fists: Lethal Hands is no longer needed.** Without Lethal Hands, an empty hand and a left click punches: the arm swings forward (the game's own throwing motion, seen by everyone), and a moment later whatever is in front of you is hit the way a shovel finds what it hits (a monster, a player, or a wall), with the game's own shovel hit sounds. Same damage, speed and settings as before (`Punching/*`), and the four Company R&D projects (Knuckle Dusters, Quick Hands, Stunning Blows, Heavy Hitter) work as before. A punch costs a little stamina. It never touches picking up, dropping or throwing items.
- With Lethal Hands still installed, Extermination Crew sees it and uses its punch as before; our own fists stay off, so there is never a double punch. The log says which fists are used.
- **The Witchstone and Pheromones are gear now, not scrap** (the owner, 2026-12-23): they no longer spawn on moons. `Witchstone/Acquire` and `Pheromones/Acquire`: Store (bought for credits, `BUY WITCHSTONE` / `BUY PHEROMONES`; it appears on the ship's floor), CompanyRnD (a Company R&D project; once researched it's sold in Company R&D's store, like Company Armor's armor), or Disabled. Default CompanyRnD, which is Store without Company R&D. New `Price` settings ($120, $60); the old `Rarity`, `MinValue` and `MaxValue` settings are gone. Bought copies are marked bought for Company R&D, so they can't be researched. Copies found as scrap before keep working.
- **Ship Witchstone and Ship Pheromones**: `Ship upgrades/ShipWitchstoneAcquire` and `ShipPheromonesAcquire`: Store, CompanyRnD (default; Store without Company R&D), AutoOn (every ship has it from the start) or Disabled (the terminal command is gone).
- The host's settings count for everyone and LethalConfig changes take effect at once. Store lines are in the EXTERMINATION section with Store Sections. Without Company R&D, anything set to CompanyRnD logs one warning and is sold in the store.

## 0.4.39
- **Witchstone** (new scrap): use it (left click) and every live monster on your side of the facility walls glows white through walls, wherever it is on the map: inside you see only the inside monsters, outside only the outside ones. Only you see it. 3 uses on a full charge (it charges at the ship's charger), 20 seconds each. Settings in `Witchstone`: `Rarity` (6), `MinValue`/`MaxValue` (40-80), `Charges` (3), `Seconds` (20), `WeightPounds` (5).
- **Pheromones** (new scrap, "Monster Pheromones"): release them (left click) and for the rest of the day every monster on their side of the walls that has no player to chase walks to them, from anywhere on the map, at its own wandering pace. A monster that sees a player, or is chasing one, deals with the player first, always. One bottle, one release. The orders go out a few monsters a frame (`Pheromones/OrdersPerFrame`, 4), each from that monster's own AI step, so big packs of monsters don't stall the game. Settings in `Pheromones`: `Rarity` (6), `MinValue`/`MaxValue` (30-70), `WeightPounds` (3), `OrdersPerFrame`.
- **Ship Witchstone** and **Ship Pheromones**, used at the ship's terminal (type WITCHSTONE or PHEROMONES while the ship is on a moon): everyone on the moon sees the monsters on their side glow for 30 s; or monsters that see nobody are drawn to the ship (outside) and the main entrance (inside) for 120 s. Once a day each. Money buys gear, scrap buys progression: with Company R&D they're research projects (fed by Witchstones and Pheromones, among others); without it they're sold in the store (BUY SHIP WITCHSTONE, $400; BUY SHIP PHEROMONES, $350) and the log says so once. Settings in `Ship upgrades` (seconds, uses a day, prices).
- **HUNT** on the terminal: the monsters still to kill for a full clear, inside and outside, by name with counts. Only the ones the full-clear reward counts, not every mob on the map. Free by default; `Terminal/HuntListUnlock` can put it behind Company R&D research or a store purchase (`HuntListPrice`, 150).
- Store purchases stay with the ship and go when the crew is fired. With Store Sections they're in their own EXTERMINATION section.
- Every new setting is in LethalConfig and takes effect without a restart (but the weights), and the host's values count for everyone.
- API: `MonstersToClear()`, `MonstersGlowing`, `ShowMonsters(seconds)`, `PheromonesOut`, `Pheromones()`, `ShipWitchstoneUnlocked`, `ShipPheromonesUnlocked`, `HuntListUnlocked`, host `ShipWitchstone(seconds)` and `ShipPheromones(seconds)`, events `WitchstoneUsed` and `PheromonesReleased`.
- The Witchstone (a violet crystal) and the Pheromones (a pink bottle) are simple shapes made in code: placeholders until real models.

## 0.4.38
- Monster bodies weigh half as much (new setting `Bodies/BodyWeightMultiplier`, 0.5): every body, from the lists, the monster table or by power level, the Urchin's too. The scrap a kill drops keeps its weight. The host's setting counts, and changing it (or the body weight lists) in LethalConfig mid-game reweighs bodies at once, including ones being carried.
- What you carry can no longer drift lighter than it is (a loaded player moving as fast as an empty-handed one). A body's or a drop's weight that changes while someone holds it (a guest who picked it up before its kind or weight arrived, a setting changed mid-round) now changes what they carry by the same amount. A body held during a save that failed partway no longer weighs 42 lb when dropped. Other mods' own copies of the game's weight sums now read a dropped piece's real weight: Lategame Upgrades (Back Muscles, the teleporter keeping your items), SnowyLib's grab, Brutal Company Minus' Reality Shift and Company R&D's research. Each is only patched if installed; the log lists them ("Weight: other mods' carried-weight sums...").
- A drop heavier than its item (since 0.4.31 a big monster's can be) keeps its weight through a save; it was capped at the item's weight.
- Fixed an error on guests (a NullReferenceException in `DestroyItemInSlotClientRpc`, from Extermination Crew's weight sums): an empty slot or an item without its Item now counts as weighing nothing instead of throwing.
- API: `Api.WeightOf(item)`, what an item weighs now, for mods that add or take away carried weight.

## 0.4.37
- Monsters that ship unkillable get real health. Many modded monsters (and some of the game's own) can't die in their own game, so their health was left at 1 or 3, and once Extermination Crew made them killable they fell to one or three hits. Now each gets Extermination Crew's health for it by default: about 8 for a harmless one, 10 to 20 for a small one, 25 to 30 for a deadly person-sized one (a Coil-head 25, a Jester 30), 35 to 60 for the big ones (Old Bird 50, Leviathans and Siren Head 60). A monster whose own mod gives it 12 to 98 health keeps it; 99 or more is taken as a stand-in for "never dies". New settings in `Monster health`: `UnkillableMonstersHealth` (on), `UnkillableHealthScale` (1, multiplies them all while a monster's line is at its default) and `UnkillableKeepOwnHealthFrom` (12). Each monster's own `Monster health/<name>` line still wins; a line still at the old default (its own health) moves to the new one by itself. Monsters not in monsters.json get a guess from their attack (8, 15 or 25, more for the game's power 3 or above).
- Their payouts follow: danger tiers (D to S) come from health, so these monsters rise by themselves and some killable ones slide down a letter. Drop tiers moved up for 35 monsters (for example Coil-head, Barber, BigEyes, Locker, SCP-173 and Tourist to tier 3; Hygrodere, Spore Lizard and Roller to tier 2), 5 more that were placed by power level now have a line in their tier, and 47 bodies are worth more (a Hygrodere 75-120 → 150-195, a Coil-head 145-195 → 190-245, Siren Head 75-100 → 235-305). Harmless monsters keep the harmless price. A drop tier list still exactly at the 0.4.36 default updates by itself. The full table, with the old and new numbers for every monster: docs/unkillable-health.md on GitHub.
- The tier table and the `ExterminationCrew-monsters.json` dump show a monster's own "can die" again (it showed true for every monster Extermination Crew had made killable).

## 0.4.36
- New setting `Spawning/AutoBalanceDamage` (off by default): evens out the danger tiers by lowering some monsters' damage, and only their damage. A monster that kills in one hit is always tier B or higher, which crowds tier B; with this on, such a monster whose score would put it lower can have its damage per hit cut to 50, 34 or 25 (two, three or four hits to kill), only where that makes the number of monsters in each tier more even, and it then takes the tier its score gives. Health, speed and attack timing never change. Monsters that kill outright (Bracken, Forest Giant grabs and the like) are only changed while `Monster damage/NoInstantKills` is on; their kill then does the lowered damage. Each change is logged ("Bruce: damage 100 -> 50 (auto-balance, tier B -> C)") and shown in BepInEx/ExterminationCrew-monster-tiers.txt with the tier counts before and after. The host's setting counts for everyone.

## 0.4.35
- Kill lines say how many monsters are left to clear the moon: "You killed Virox Drone (3 remaining)", with "more to come" while the moon can still spawn monsters. A joiner on 0.4.34 or older still gets the line without the count.
- Traps (mobs that can't move, like the Vile Vending Machine and the Spark Tower) are no longer made killable: they keep their own mod's rules. "Killing" the Vile Vending Machine left it half-working, with an error each time it took an item.
- Standing on a monster as it dies (a Mobile Turret) no longer takes you with its corpse. The corpse is moved far out of the map once its body drops, and a player on it went too and died.
- New `MoonLetterRule` choice, Even: modded moons' own danger letters are ignored, and they're given D, C, B, A and S so that each letter ends up with about the same number of moons, the game's own moons counted (they keep their letters). Easier moons (less scrap for the day, smaller interiors) get the lower letters. The log lists how many moons each letter has.

## 0.4.34
- Hosting loads faster in packs with many monsters: which monsters can hurt players is worked out once for each version of a monster mod and remembered, instead of every session. The first time you host after installing or updating still takes the longer time.

## 0.4.33
- No true one-shots: the Ghost Girl could still kill a player outright when another mod (Coroner, for one) patches her touch. She now does InstantKillDamage like every other monster, and so does any monster whose attack another mod patches.

## 0.4.32
- Loads faster in big packs. Looking up other mods' types no longer searches every type of every loaded mod each time.

## 0.4.31
- A monster's dropped scrap now weighs a share of the monster's own body weight instead of following its worth (new settings Drops/DropWeightFollowsMonster, on, and Drops/DropWeightShare, 0.25): an Urchin's drop weighs about 1 lb, a Hoarding bug's 12.5 lb, a Thumper's 21 lb. Drops/DropWeightFollowsWorth is no longer used.
## 0.4.30
- No true one-shots, finished: the host's settings now count for everyone (Monster damage/NoInstantKills, InstantKillDamage, GrabCooldown). A player who survives a would-be instant kill gets a short grace (new setting Monster damage/KillGraceSeconds, 3 s) when no monster can hurt them, and the monster lets go at once on every screen: the Kidnapper Fox stops reeling them in, the Bracken drops them, the Ghost Girl stops chasing. Falls, quicksand, drowning, traps and the Company's monster are unchanged. A player at full health (100) with no protection still dies to 100 damage.
## 0.4.29
- Many monsters killed at once (a landmine in a swarm) no longer freeze the game for a moment: their bodies come out one per frame after the usual delay, instead of all in the same frame. A single kill is unchanged.
## 0.4.28
- A monster's dropped scrap weighs in proportion to what it's worth (worth-scaled weight, new setting Drops/DropWeightFollowsWorth, on): a gold bar dropped worth $6 weighs about a tenth of a gold bar, never more than the item normally does, at least 1 lb. Only that piece; scrap on the floor keeps its weight. Everyone sees the same weight, and pieces in the ship keep it through a save.
- Harmless monsters' drops come from tier 0's items: Surfaced's Scary (it never hurts anyone) is moved from "Drops - Tier 4" to tier 0, so it no longer drops gold bars. Tier lists still exactly at the old default update by themselves.
## 0.4.27
- Surfaced's Horse is priced as harmless (body 4-10, drop 2-6; it was paying 88-119 a body): added to Bodies/HarmlessMonsters.
- Urchin bodies weigh 1 lb (Bodies/BodyWeights "Urchin = 1"; they were 35 lb, the default for unlisted monsters).
- Settings files from older versions pick these up by themselves: a list still exactly at an older version's default takes the new one (the log says so). A list you changed is left alone: add ", Horse" or ", Urchin = 1" yourself.
## 0.4.26
- Eclipsed moons: every monster the day would bring, inside, outside and daytime, is already out when you land. They come a few per frame while the ship lands (new settings Spawning/EclipseAllAtLanding, on, and Spawning/EclipseSpawnsPerFrame, 3), by the same rules the day would use: the moon's monster power, each monster's own limit, the spawn hours and danger tiers. Nothing spawns near the ship or the main entrance, and nothing more spawns that day, so an eclipsed moon can be cleared as soon as they're all dead.
## 0.4.25
- Inside monsters are all out by 4 PM (new setting Spawning/InsideLastSpawnHour, 16; per moon Spawning/InsideLastSpawnHourPerMoon). The day's inside monsters come in fewer, bigger waves, so the facility has as many monsters as before, only sooner; outside monsters still spawn until 10 PM (LastSpawnHour). Inside danger tiers unlock towards 4 PM, the top tier with the last wave. The log says how many inside monsters to expect and how many were booked.
## 0.4.24
- The monster database knows 75 more monsters (163 in all), from the most downloaded monster mods updated for v81 and Modpack Builder's monster sections: their damage, health and speed show on the terminal's monster pages and count toward danger. The numbers come from each mod's code and have not been measured in game yet.

## 0.4.23
- The full-clear reward now comes as silver bars from the new Silver Bars mod (required): $10,000, $1,000, $100, $10 and $1 bars, the largest that fit (3000 is three $1,000 bars). A bar always keeps its value, and Extermination Crew no longer touches any other item's value (0.4.22's re-check is gone). Big rewards still come in several drops with the thank-you first and a "Delivered" message at the end; the bars per drop are now Silver Bars' Delivery/PiecesPerDrop (EC's Reward/PiecesPerDrop is gone, Reward/RewardItems is unused). A reward an older version still owed is moved over once when the save loads.
- The moons page with DawnLib: Outpost 31, Asteroid-13 and Secret Labs (which DawnLib shows as "Outpost", "Asteroid", "SecretLabs") are now under their tier headings instead of in a block after S TIER.

## 0.4.22
- A big full-clear reward comes in several dropship runs, at most 20 pieces each (new setting Reward/PiecesPerDrop), and the pieces come out a few at a time, so the game no longer freezes for seconds when a large reward lands. The dropship comes back for the rest while you're at the Company; whatever hasn't come when the ship leaves comes on the next visit, nothing is lost. The thank-you comes with the first drop, and when the last one is out everyone sees "Delivered: N pieces worth $P".
- The reward's pieces keep exactly the values they were given (a pack's reward of 3000 lay on the ground worth 2905): any piece whose value changes after it lands gets its value back, and the log names it.
- Cadaver Growths (and their assimilated growths) are traps, not monsters: they spread from where they are and are cleared with weed killer. Counting/NotTraps turns that off.

## 0.4.21
- The moons page shows its tier headings with DawnLib installed. DawnLib writes its own moons page over LethalLevelLoader's (and so over Extermination Crew's tiers, and over LethalLevelLoader's sort footer); now, once every mod has drawn the page, the moons on it are put under the D, C, B, A, S headings, the Company on its own first. LethalLevelLoader's sort and filter still show their own lists.

## 0.4.20
- Mobs that can't move at all are traps, not monsters: the Vile Vending Machine, Lethal Anomalies' Spark Tower and Tour Bus (and Don't Touch Me and the Doctor's brain, if a pack has them). A trap never counts towards clearing a moon, so it adds nothing to the reward, has no danger tier, spawns outside the tiered spawn pass (it takes no monster's place, like harmless monsters) and leaves no drop or body if killed. New settings Counting/Traps (more mobs to treat as traps) and Counting/NotTraps (mobs that are never traps). Monster mods can mark theirs with `"trap": true` in ecstats.json, and other mods can ask `ExterminationCrew.Api.IsTrap`.

## 0.4.19
- When the full-clear delivery comes out at the Company, everyone sees the game's tip "Thank you for clearing Experimentation!" (all the moons cleared since the last delivery: "Experimentation and Rend", "Experimentation, Rend ×2 and Dine"), so the crew knows why the scrap came.

## 0.4.18
- The full-clear reward comes as a dropship full of random scrap at the Company, picked by the cleared moon's own scrap chances, each piece worth what it normally is, added until it reaches the payout exactly (the last piece is trimmed). It may be a lot of pieces. Several clears before a Company visit come together. The log says "Full-clear delivery: P credits in N pieces (moon X's table)". Rewards added by other mods still come as Reward/RewardItems.

## 0.4.17
- The full-clear reward pays for the monsters you had to clear: each one that counted is worth points by its tier (D 1, C 2, B 3, A 4, S 5), and the reward is the sum times 20 credits (new setting Reward/ClearRewardPerDangerPoint; the old ClearRewardPercent, a share of the floor scrap, does nothing now). A B moon cleared of about 14 monsters pays about 500, near what a day's floor scrap paid before; S moons pay more. Still delivered as scrap at the Company; kills still never pay by themselves.
- Minus moons (a letter ending in "-", including the D- floor moons) spawn half as many monsters of tier D and up: easier to clear, smaller reward. Harmless (tier F) monsters are unchanged. The log says "Minus moon: D+ monsters halved".
- The Company is always on its own at the top of the moons list, above the first tier heading.

## 0.4.16
- No moon is below D any more: a moon whose letter is below D (E, F or lower, its maker's or any other) is set to D- (shown on the terminal, spawns as D, listed under D TIER). Below D a moon wouldn't spawn enough monsters, and so not enough scrap, to be worth playing. The log's moon table says "was F → D-". The Company and moons with no monsters keep their own letters.
- The moons page's headings are D, C, B, A, S, SS, SSS (no E or F headings, which 0.4.15 had).

## 0.4.15
- The moons page's headings follow the letter each moon shows: a moon whose maker wrote E or F is listed under E TIER or F TIER (it still spawns like a D moon). Headings run F, E, D, C, B, A, S, SS, SSS, easiest first, and only those with moons show. A moon with no monsters goes under its own letter, or under F if it has none.

## 0.4.14
- Monster mods can give their monsters their own numbers: ship an `ecstats.json` (found anywhere under BepInEx/plugins) or call `ExterminationCrew.MonsterTable.Register`. Health, damage, time between hits, harmless or not, a danger score or tier, the drop tier, and the body's value, weight and hands. The pack's own settings still win; the log says where each monster's numbers came from. A bad file is skipped with one warning naming the file and field. Format and example on the GitHub page (docs/ecstats.example.json).
- Modded moons keep the difficulty letter their makers gave them (new setting Spawning/MoonLetterRule, default Authored). Only a moon with no letter of its own gets one from its scrap value (the letter of the moons nearest it). Spread (0.4.9-0.4.13) and Keep are still there. The old Spawning/MoonLetters line does nothing now; the log lists every moon's letter and where it came from.
- The terminal's moons page lists the moons by danger letter, easiest first, under a heading for each (F TIER, D TIER, ... S TIER; S+ and A- go under S and A). With LethalLevelLoader this is its default view: its sort and filter commands still show their own lists, and "sort none" comes back. New setting Terminal/MoonListByTier (on).

## 0.4.13
- Moon letters: a moon that leaves its scrap totals at 0 (38 Crest showed "scrap 0" and ranked D) is now judged by an estimate from its scrap count and scrap list (rarity-weighted average value, times the game's 0.4), so it lands where its scrap puts it.

## 0.4.12
- No daily limit on monsters: the cap per kind per day from 0.4.11 (Bodies/HarmlessFullPerDay, bodies and drops worth 1 after 3 kills) is gone. Every harmless monster's body is worth 4-10 and its drop 2-6, however many are killed. An old HarmlessFullPerDay line left in a settings file does nothing.

## 0.4.11
- Harmless monsters pay little: the body of a tier F monster (can't hurt a player), or of one named in the new Bodies/HarmlessMonsters (default Urchin, Cleaning Drone, Tulip Snake, Manticoil, Docile Locust Bees: everywhere or multiplying), is worth 4-10 (new Bodies/HarmlessBodyValues, no multipliers; was about 100 for an Urchin), and its drop 2-6 (new Drops/HarmlessDropValues).
- A cap per kind per day: only the first 3 kills of each harmless kind each day give those values (new Bodies/HarmlessFullPerDay); after that their bodies and drops are worth 1, so monsters that multiply can't pay out. The log says when a kind reaches its cap.

## 0.4.10
- Kill drops are worth more: tier 0 now 15-30 credits (was 3-8), tier 1 30-50, tier 2 50-85, tier 3 85-140, tier 4 140-240. Settings files made by an earlier version keep their old numbers; change "Drops - Tier N" MinValue and MaxValue to get these.
- Bodies can be stored and saved: Ship Inventory finds a stored body again, including one stored by another player or in an earlier session (before, it reported "no item could have been found" and the body was lost). DawnLib's save keeps bodies too (key exterminationcrew:monster_body; before, it skipped them with "doesn't have a DawnItemInfo"). A body keeps its value and its kind through both. Both are soft: nothing changes without those mods.
- No "Floor scrap" line at the Company.

## 0.4.9
- Moon letters are Extermination Crew's (new setting Spawning/MoonLetters, default Spread): the game's own moons keep their letters, and modded moons are ranked from easiest (least scrap value for the day, smallest interior) to hardest and given D, C, B, A and S in equal shares. LethalLevelLoader's own reworking of modded moons' letters, which counted their monsters and so moved whenever the pack's mods changed, is skipped. The table is in the log ("Moon letters"). Pin any moon with Spawning/MoonLetterOverrides (for example Crystallum=S+). Keep = the old behaviour.
- More to hunt from landing: each day, three separate picks of tier D monsters come out of the vents in the first hour (EarlyMonstersEach now 3, EarlyMonstersChance now 100), still within the moon's monster power and free vents.

## 0.4.8
- Spawns by danger tier (setting Spawning/DangerTiers, on): a moon only spawns monsters of its own risk tier and below, and the day unlocks the tiers in steps. At landing only tier D can come out; the moon's own tier opens near the last spawn hour (about 20:00 on S moons, 16:00 on S+, 13:00 on S++). An eclipsed moon has all its tiers from landing. Harmless monsters (tier F) spawn as usual.
- No one-shot monsters in tiers D and C: a monster that can kill in one hit is tier B or higher. So is any monster named in the new setting Spawning/OneHitMonsters (default BigMouth, whose quick bites kill from full health).
- Every moon has a danger level: a moon with no risk letter gets the lowest letter the other moons use (D in most packs), shown in the terminal and used for its tiers.

## 0.4.7
- Punching, with Lethal Hands installed: an empty hand and a left click always punches (left and right in turn), without squaring up first; J still squares up as before. A punch does a quarter of a shovel's damage (0.25 a hit, so 1 every 4 punches; 5 to a player) every 0.39 s, half a shovel's swing. Settings under "Punching".
- Punches now count for Extermination Crew's monster health, hit markers and kill credit like any weapon (before, Lethal Hands' punches went around them).
- With Company R&D: four research projects with no cap, under Offense: Knuckle Dusters (each level adds the base damage again), Quick Hands (time between punches x0.8 a level), Stunning Blows (a punch stuns for 0.5 s a level) and Heavy Hitter (a punch knocks the monster back 1 m a level). Without Company R&D, fists stay at their base. There's no Lategame Upgrades-only upgrade (dropped by the owner).
- Fixed before release (found in the game test): a punch dealt its damage twice (Lethal Hands' own hit ran as well), and a punch
  with Stunning Blows or Heavy Hitter crashed the game (the host kept sending the effect to itself).
- Kill lines, the kill tick and the kill marker showed twice for the host (since 0.4.6); now once.

## 0.4.6
- Hit markers: a mark on the crosshair when your hit lands (red and larger on a kill), a short tick, a damage line with the health left, and kill lines saying who killed what (everyone's, only yours, or off). All in "Hit markers" settings, each player's own.
- Every monster death drops scrap and a body again, whoever or whatever killed it; only a monster removed without a hit drops nothing. Kills never pay by themselves: you sell what they drop. The 0.4.5 setting is replaced by Drops/MonsterKilledByMonsterDrops (on), which a server can turn off.
- A player a Forest Giant or Masked would have killed, but who got away (the monster stunned mid-grab), keeps the health they had; only the fall from being dropped can hurt.
- Fixed: Urchins left a body too small to see (they shrink as they die). A body from a monster that shrank to under half its size now uses its full-size look. A monster that dies in its own code and removes itself within 5 s of a hit now counts as a kill. Dead Urchins are grey, so you can tell a body from a live one (setting Bodies/GreyBodies, any monster can be added).
- GetLootForKills does the same job as Extermination Crew's drops, so when it's installed it is turned off, with a warning in the log (turn off Scrap/KillsDropScrap to keep it instead).
- Hitmarker does the same job, so when it's installed Extermination Crew turns it off and says so in the log. Turn off everything under "Hit markers" to keep Hitmarker instead.

## 0.4.5
- Who killed it: a kill pays (scrap and a body) when a player or a trap or explosion made the last hit. A monster killed by another monster pays only with the new setting Drops/MonsterKillsDrop (off by default); a monster removed without a hit never pays, as before. The log names the killer.
- Fixed: kill messages from other mods (Hitmarker) never showed, because Extermination Crew held monsters' own health at 10000. A monster's own health now starts at its Extermination Crew setting, and a mod raising it right after spawn is put back.

## 0.4.4
- Fixed: a player a Forest Giant let go of fell from its hand and took fall damage (15 in a test). They're now set down on the ground.

## 0.4.3
- Forest Giant and Masked grabs: the grab deals the damage at once. Only a grab that would kill plays the full animation (the giant eating, the Masked's mask); otherwise the monster lets go and can't grab that player again for a few seconds (setting "Monster damage/GrabCooldown", 5 by default). A player rescued from a grab that would have killed them (the giant stunned) lives on with 5 health.

## 0.4.2
- No instant kills: a monster that would kill a player outright (Jester, Bracken, Forest Giant, Eyeless Dog, modded monsters too) does 100 damage instead (setting "Monster damage"), so armor and other damage reduction count. A player with no protection still dies the same way. A monster holding a survivor lets go; a Masked's copy of a survivor is taken away.
- Every monster can be killed, with no other mod needed. Each monster gets a health setting ("Monster health", its own health by default); hits count on the host and kill the monster on every machine. If Everything Can Die Alternative is installed, Extermination Crew turns it off so only one mod takes health.
- Clearing a moon no longer needs the harmless (tier F) monsters dead.
- A monster database ships with the mod (`monsters.json`): every monster in the Extermination Company Modpack, checked by hand from its code, with health, damage, time between hits, speed, chase speed and power level, and the mod version it was checked against. Danger tiers use it. A newer version of a monster's mod is read from its code, falling back to the database where that fails; monsters not in it are read from their code as before.
- Inside and outside monsters get their danger tiers worked out separately. A monster that can spawn on both sides is rated on each.

## 0.4.1
- Fixed: monsters that kill in one hit (the Jester, the Ghost Girl) came out in the lowest danger tier, so they could be picked as an early monster. Danger is now scored by how fast a monster kills a player.
- New tier F for monsters that can't hurt anyone. They're left out of the danger math and spawn by the game's own rules: the earlier spawns, the last spawn hour and the spawn amount don't change them.

## 0.4.0
- Early monsters: no more guaranteed hoarding bug. Now, on half of days (setting), one inside monster of the lowest danger tier (D) can come out in the first in-game hour, picked by the moon's own weights (`EarlyTier`). Named monsters can still be added (`EarlyMonsters`, empty by default).
- With Crew Expendable 0.3.0 or later, its dead crews carry weapons three times as often (`CrewExpendableWeapons`), so a facility usually has one to find.

## 0.3.0
- Early monsters: a hoarding bug (setting) can come out in the first in-game hour on moons that have one inside.
- Monster danger scores, worked out at launch from each monster's health, damage and attack rate, written to a table in the
  BepInEx folder (the first step towards moon tiers; spawns don't change yet).

## 0.2.0
- **Monster bodies** (takes over the Sell Bodies v81 Fork): every killed monster leaves its body, made from the monster's
  own model as it lay dead and shrunk to a size you can carry. Carry it to the ship and sell it. Modded monsters get their
  own body too. Masked leave their mask. Comes on top of the scrap a kill drops.
- Sell Bodies' prices, weights and one/two hands per monster as defaults; unlisted monsters by danger rating; value
  multipliers for the moon's danger and the game's scrap setting; a list of monsters that leave no body; all in LethalConfig.
- Bodies are saved with the ship and look the same for everyone in the lobby.

## 0.1.0
- First version: kills drop vanilla scrap by tier, half floor scrap, last monster spawn at 10 PM (spawns start earlier to
  match), spawn amount, clearing a moon with a reward delivered by dropship at the Company, `monsters` on the terminal, a
  line on the end-of-day screen, never-count / always-count lists, LethalConfig, LobbyCompatibility, public API.
