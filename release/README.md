# Extermination Crew

**Stop sneaking past monsters. Hunt them.**

Lethal Company rewards you for avoiding monsters. Extermination Crew turns that around: every monster can die, every kill drops scrap and pays silver, there is less scrap lying around the facility, and a crew that clears a moon of its monsters gets a big reward delivered to the Company.

![An Eyeless Dog's body, ready to grab](https://raw.githubusercontent.com/9-7-8/LC_ExterminationCrew/main/docs/body-eyeless-dog.png)

## Why hunt
- **Every monster can die.** A shovel, a knife or a shotgun can bring down even a Jester or a Forest Giant. Each monster has health you can set, modded monsters too. A Coil-head takes 25 shovel hits, a Jester 30, an Earth Leviathan 60. No other mod needed.
- **Every kill pays.** Each monster drops a piece of vanilla scrap where it dies, worth more the deadlier it was. A kill by a player, or by a trap you made safe with Company R&D, also earns silver bars delivered at the Company.
- **Less free loot.** Only half the usual scrap lies on the floor (you choose), so kills make up the rest.
- **A moon you can clear.** Inside monsters are all out of the vents by 4 PM and outside ones stop at 10 PM (you choose both, per moon if you like). On an eclipsed moon the whole day's monsters are out when you land. Kill every monster that came out of the vents and the moon is cleared.
- **The clear reward.** The more monsters you cleared and the deadlier they were, the bigger it is. It comes as silver bars by dropship the next time you land at the Company, and it is saved with your game.
- **No more instant deaths.** Monsters that kill in one hit deal 100 damage instead, so armour and health upgrades count. A Forest Giant or a Masked grabs you, hurts you and lets go. Survive a Bracken or the Ghost Girl and you get a moment to get away.
- **Hits you can feel.** A hit marker on your crosshair, red on the killing blow, the damage you did, the health left, and a line saying who killed what.
- **Your own fists.** An empty hand and a left click punches: a left jab and a right cross. Punches break spider webs and hit a Snare Flea anywhere, even one on your own face.
- **Hunter's gear.** A Witchstone makes monsters glow through walls for a while. A bottle of Pheromones draws monsters that aren't chasing anyone. Both have ship versions used from the terminal.

![The terminal page](https://raw.githubusercontent.com/9-7-8/LC_ExterminationCrew/main/docs/terminal-monsters.png)

## Also in the box
- **Know how many are left.** Type `monsters` on the terminal for kills today and monsters left, and `hunt` for which ones. The end-of-day screen shows "Monsters killed: 4 of 6".
- **Moons by danger.** The terminal's moons page lists moons under a heading for each danger letter, easiest first.
- **Fair counting.** Monsters that can't hurt you never count. Mobs that can't move, like the Vile Vending Machine or Cadaver Growths, are traps, not monsters.
- **More kinds of monster each day.** A type is less likely each time it is picked, has a daily cap and never spawns twice in a row.
- **Fewer monsters stuck in the back.** Monsters that stand in one spot for too long are walked toward the main entrance.
- **Monsters hunt the Masked,** and the Masked set off landmines, turrets and spike traps as players do.
- **Bodies to sell, if you want them.** Turn on `Bodies/KillsLeaveBodies` and every monster leaves its own body, shrunk so you can carry it. Masked leave their mask.

![The end-of-day screen](https://raw.githubusercontent.com/9-7-8/LC_ExterminationCrew/main/docs/end-of-day.png)

## What it needs, and what it works with
- **Lethal Company v81, BepInExPack and Silver Bars** (installed with this mod). **Everyone in the lobby needs the mod.** The host's settings count.
- **Company R&D:** the gear and four punch upgrades become research projects. Without it the gear is bought in the store.
- **It replaces** EverythingCanDie Alternative and Hitmarker, and turns them off if you have them. Lethal Hands is not needed. If it is still installed, its punch is used and ours stays off.
- **Modded monsters** work without set-up. Mod makers get a public API and a monster table to give their monsters their own danger, health, drops and body values. See [the developer notes on GitHub](https://github.com/9-7-8/LC_ExterminationCrew/blob/main/DEVELOPERS.md).

## Settings
Every setting is in `BepInEx/config/nine78.exterminationcrew.cfg` and in LethalConfig. Each part can be turned off or tuned: floor scrap, spawn hours, monster health, drops, rewards, fists and gear.

## Testing
Tested with automated in-game self-tests, alone and with two copies of the game over LAN on one PC. Not yet played with a second player. Every test run is listed [on GitHub](https://github.com/9-7-8/LC_ExterminationCrew/blob/main/DEVELOPERS.md#testing).

## Licence and credits
Code: GPL-3.0. Body prices, weights and hands default to Sell Bodies' settings (malco's SellBodies, updated by Entity378 as SellBodiesFixed, MIT); none of its code or art is used. The drop tiers come from a table made for GetLootForKills's config; no code from it or any other mod. Source and bug reports: [github.com/9-7-8/LC_ExterminationCrew](https://github.com/9-7-8/LC_ExterminationCrew).
