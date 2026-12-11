# Extermination Crew

**Stop sneaking past monsters. Hunt them.**

Lethal Company rewards you for avoiding monsters. Extermination Crew turns that around: every monster you kill drops scrap,
there's less scrap lying around the facility, and a crew that clears a moon of every monster gets a big reward delivered
to the Company.

- **Every kill pays.** Each monster drops a piece of vanilla scrap where it dies. The more dangerous the monster, the more
  it's worth: a Hoarding bug drops a few credits' worth, a Forest Keeper a small fortune.
- **Bring the bodies home.** Every monster you kill leaves its body, its own model as it fell, shrunk so you can carry it.
  Haul it back to the ship and sell it at the Company. Modded monsters too; Masked drop their mask.
- **Less free loot.** Only half the usual scrap lies on the floor (you choose), so kills make up the rest.
- **A moon you can actually clear.** Monsters stop spawning at 10 PM (you choose, per moon if you like), and the day's
  spawns start a little earlier to match. Kill everything that's left and the moon is **cleared**.
- **The clear reward.** About the moon's scrap value again, as treasure, brought down by the dropship the next time you land
  at the Company. It's saved with your game.
- **Know how many are left.** Type `monsters` on the terminal: kills today, monsters left, whether more can still come. The
  end-of-day screen shows "Monsters killed: 4 of 6".
- **Fair counting.** Monsters that can't hurt you (Manticoils, roaming locusts) never count, and neither do monsters that
  can't be killed. Add any monster, modded ones too, to the never-count or always-count lists.
- **Vanilla scrap only.** No scrap mod needed.
- **Made for monster-hunting packs** with stronger weapons and more health (it pairs well with EverythingCanDie
  Alternative, which makes every monster killable), but it works in an otherwise vanilla game too, if you're brave.

Every setting is in the config file and in LethalConfig. Everyone in the lobby needs the mod; the host's settings count.

![An Eyeless Dog's body, ready to grab](https://raw.githubusercontent.com/9-7-8/LC_ExterminationCrew/main/docs/body-eyeless-dog.png)
![The terminal page](https://raw.githubusercontent.com/9-7-8/LC_ExterminationCrew/main/docs/terminal-monsters.png)
![The end-of-day screen](https://raw.githubusercontent.com/9-7-8/LC_ExterminationCrew/main/docs/end-of-day.png)

For mod makers: a public API (`ExterminationCrew.Api`) with the counts, drop tiers, rewards and events.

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

</details>

