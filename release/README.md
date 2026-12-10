# Extermination Crew

**Stop sneaking past monsters. Hunt them.**

Lethal Company rewards you for avoiding monsters. Extermination Crew turns that around: every monster you kill drops scrap,
there's less scrap lying around the facility, and a crew that clears a moon of every monster gets a big reward delivered
to the Company.

- **Every kill pays.** Each monster drops a piece of vanilla scrap where it dies. The more dangerous the monster, the more
  it's worth: a Hoarding bug drops a few credits' worth, a Forest Keeper a small fortune.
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

For mod makers: a public API (`ExterminationCrew.Api`) with the counts, drop tiers, rewards and events.

## Testing
Tested with automated in-game self-tests (one player). Not yet played by two people.

<!-- TESTS -->
