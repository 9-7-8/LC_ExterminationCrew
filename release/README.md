# Extermination Crew

**Stop sneaking past monsters. Hunt them.**

Lethal Company rewards you for avoiding monsters. Extermination Crew turns that around: every monster you kill drops scrap,
there's less scrap lying around the facility, and a crew that clears a moon of every monster gets a big reward delivered
to the Company.

- **Every kill pays.** Each monster drops a piece of vanilla scrap where it dies. The more dangerous the monster, the more
  it's worth: a Hoarding bug drops a few credits' worth, a Forest Keeper a small fortune. A drop weighs a share of the monster's own
  weight: an Urchin's is light, a Thumper's heavier.
- **Bring the bodies home.** Every monster you kill leaves its body, its own model as it fell, shrunk so you can carry it.
  Haul it back to the ship and sell it at the Company (bodies weigh half what they used to; you choose). Modded monsters too; Masked drop their mask.
- **Less free loot.** Only half the usual scrap lies on the floor (you choose), so kills make up the rest.
- **A moon you can actually clear.** Every inside monster is out of the vents by 4 PM, outside ones stop at 10 PM (you
  choose both, per moon if you like), and the day's spawns start earlier to match. On an **eclipsed** moon the whole day's
  monsters are already out when you land. Kill everything that's left and the moon is **cleared**.
- **The clear reward.** Paid for the monsters you had to clear: the more and the deadlier, the more it's worth. It comes as
  silver bars by dropship the next time you land at the Company (Silver Bars, installed with this mod), a few drops if it's big, with a
  message when it's all here. Minus moons (A-, D-) spawn half the dangerous monsters: easier to clear, smaller reward. It's saved with your game.
- **Your own fists.** An empty hand and a left click punches monsters (and players): a left jab and a right cross from a boxing guard, our own animation. Lethal Hands is no longer needed; if it's
  still installed, its punch is used instead, never both. Punches break spider webs and hit a Snare Flea anywhere, even one on your own face.
- **Hunter's gear.** Use a **Witchstone** and every monster on your side of the walls glows through walls for a while (it
  recharges at the ship's charger). Release a bottle of **Pheromones** and monsters that aren't chasing anyone come to it for the rest
  of the day. Both are gear: researched with Company R&D and then sold in its store, or bought in the store, or turned off, one
  setting each. Their ship versions work for the whole crew from the terminal: researched, bought, on from the start, or off. Type `hunt` to see exactly which monsters are left to kill for the full clear, inside and outside.
- **Fewer monsters stuck in the back.** Now and then the host looks for inside monsters that could walk but have stood in one
  spot for a while, and walks them toward the main entrance for a few seconds. Monsters that are still on purpose (a snare flea on
  the ceiling, a watched coil-head, a winding jester, ambushers) are left alone, and a player always comes first. Settings in `Stuck monsters`.
- **Monsters hunt the Masked.** A monster with no player to chase that sees a Masked goes for it and hurts it. A player in sight always comes first. Settings in `Masked prey`.
- **The Masked are players for traps.** They set off landmines, turrets and spike traps, and Company R&D's safe traps spare them as they spare you. A Masked that a monster goes after vomits on it: no damage, but that monster keeps away from it for the rest of the day. Settings in `Masked like players`.
- **Full clear = the vent spawns.** Only the monsters that came out of the vents have to die; a flock or a brood growing on its own doesn't hold up the clear.
- **Paid for kills.** Every kill by a player (or by a trap you made safe with Company R&D) earns silver bars, worth what the body would sell for, delivered at the Company. Monsters drop scrap; bodies are off by default. Settings in `Kill payout`.
- **More kinds of monster each day.** Each monster type is less likely each time it's picked, has a daily cap, and never spawns twice in a row. Settings in `Spawn variety`.
- **Know how many are left.** Type `monsters` on the terminal: kills today, monsters left, whether more can still come. The
  end-of-day screen shows "Monsters killed: 4 of 6".
- **Fair counting.** Monsters that can't hurt you (Manticoils, roaming locusts) never count, and neither do monsters that
  can't be killed. Add any monster, modded ones too, to the never-count or always-count lists. Mobs that can't move at all,
  like the Vile Vending Machine or Cadaver Growths, are traps, not monsters: you never have to kill them to clear a moon.
- **Vanilla scrap drops.** Kills drop vanilla scrap; only the clear reward uses Silver Bars' bars.
- **Every monster can die.** Each one gets health you can set (modded monsters too), so a shovel, a knife or a shotgun can
  bring down even a Jester or a Forest Giant. No other mod needed (it turns EverythingCanDie Alternative off if you have it).
  Monsters that were never meant to die (often given 1 health, since it didn't matter) get real health instead: a Coil-head takes 25
  shovel hits, a Jester 30, a Leviathan 60. They pay out to match, with richer drops and bodies.
- **No more instant deaths.** Monsters that kill in one hit deal 100 damage instead, so armour and health upgrades count. A Forest
  Giant or a Masked grabs you, hurts you and lets go; the full kill plays only when the damage would really kill you. Survive
  a Kidnapper Fox, a Bracken or the Ghost Girl and they let go, with a moment's grace to get away. The host decides for everyone.
- **Hits you can feel.** A hit marker on your crosshair, red on the killing blow, a little tick, the damage you did and the health
  it has left, and a line saying who killed what. (Replaces the Hitmarker mod, which it turns off if you have it.)
- **Every kill drops.** Whatever killed it (you, a trap, a mine, even another monster), a dead monster leaves scrap and its body to sell.

Every setting is in the config file and in LethalConfig. Everyone in the lobby needs the mod; the host's settings count.

![An Eyeless Dog's body, ready to grab](https://raw.githubusercontent.com/9-7-8/LC_ExterminationCrew/main/docs/body-eyeless-dog.png)
![The terminal page](https://raw.githubusercontent.com/9-7-8/LC_ExterminationCrew/main/docs/terminal-monsters.png)
![The end-of-day screen](https://raw.githubusercontent.com/9-7-8/LC_ExterminationCrew/main/docs/end-of-day.png)

- **Moons by danger.** The terminal's moons page lists the moons under a heading for each danger letter, easiest first. Modded
  moons keep the difficulty their makers gave them; moons without one get a letter from their scrap. LethalLevelLoader's sort and
  filter commands still work.
- **Even tiers, if you want them.** Turn on `Spawning/AutoBalanceDamage` and monsters that would crowd one danger tier because
  they kill in one hit get a softer hit instead (two to four hits to kill), just enough to spread the monsters evenly across the tiers.
  Only damage changes; every change is listed in the tier table.

For mod makers: a public API (`ExterminationCrew.Api`) with the counts, drop tiers, rewards and events, and a monster table
(`ExterminationCrew.MonsterTable`, or just ship an `ecstats.json` with your monsters) to give your monsters their own danger,
health, drops and body values. See the GitHub page.

## Testing
Tested with automated in-game self-tests, alone and with two copies of the game over LAN. Not yet played by two people.

<details><summary>Every test run</summary>

| Date | Run | Setup | Result |
|---|---|---|---|
| 2026-12-09 | Moon self-test (Experimentation) | One player; Core essentials, Blame Finder, EverythingCanDie Alternative 1.1.83 with the Friends Pack's monster settings | 63/63 checks; 0 errors from this mod |
| 2026-12-09 | Company self-test (Gordion) | Same | 6/6: the reward comes down on the dropship |
| 2026-12-09 | Two players, LAN (Experimentation) | Same, two copies of the game | 12/12: the joiner sees the host's count, the drop with its value and scan, the terminal page and the end-of-day line |
| 2026-12-10 | 0.2.0 moon self-test with bodies | Same | 78/78 |
| 2026-12-10 | 0.2.0 two players, LAN | Same, two copies | host 3/3, joiner 8/8: the same body with the host's value |
| 2026-12-12 | 0.4.7 punching | One player; Core essentials, Blame Finder, Company R&D 0.18.1, Lethal Hands | 11/11: empty-hand clicks punch, damage, speed, stun and knockback research all work |

</details>

