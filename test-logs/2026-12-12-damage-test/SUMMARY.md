# Damage test, 2026-12-12 (full Extermination Company Modpack, Experimentation)

Each monster spawned 2 m from a player who can't be hurt; every hit on that player for 25 s recorded (batch-1 to batch-5.txt; the
first small run is ec-damage-test.txt).

- **Matches the database (31):** Butler, Clay Surgeon, Corpse Crawler, Flowerman, Maneater, MouthDog, Nutcracker, Puffer, Red Locust
  Bees, BigEyes, BigMouth, CountryRoadCreature, EnforcerGhost, VileVendingMachine, Siren Head, Locker, Mobile Turret, SCP-323-1,
  SCP-427-1, scp1507, scp1507Alpha, Blood Witch, Roller, SCP 939, both Soul Devourers, Mantis Shrimp, The Fiend, Cabinet,
  Arachnohead, Honey stinger, Tour Bus; and from the first run Hoarding bug, Crawler (Thumper), Blob (Hygrodere).
- **Differs, explained:** Bunker Spider 35 (Arachnophilia's Spider Damage setting); Urchin 8-9 (its damage grows with its size).
- **Spoiled, to run again:** batch 1 from Earth Leviathan to Lasso (Earth Leviathan, Feiopar, ForestGiant, GiantKiwi, Girl, Jester,
  Lasso) all show the same 20 damage at the same moments: a monster left alive from earlier was hitting the player. HarpGhost's single
  100 is suspect too. The test now removes every other monster before each one.
- **Rerun (batch-1-rerun.txt, every other monster removed first):** none of Earth Leviathan, Feiopar, ForestGiant, GiantKiwi, Girl,
  Jester, Lasso and HarpGhost attacked in 25 s, so batch 1's 20s were the leftover's; they need their own triggers to measure.
  Masked: 100 per grab, every 6 s, as the database says.
- **Masked:** hurt for 100 (its grab, as the database says); the table's "harmless" was the test reading the tier list, where the
  Masked isn't rated. The test now falls back to the database.
- **No attack in 25 s (30):** mostly monsters that wait, stalk or need a trigger (Spring, Centipede, Baboon hawk, Coil Crab, Shy guy,
  Observer, T-rex, PjonkGoose, ...). Not a fault; they need their own triggers to measure.
- **Harmless, as the database says:** RadMech (in this test), Tulip Snake.
