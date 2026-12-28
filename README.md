# Slay the Spire 2 PvP

This is a fan-made mod that lets you duel a friend in Slay the Spire 2. It runs on Windows and connects through Steam, so there's no server to set up.

It's an early test release. I wanted to get it out there for people to try, so expect some bugs.

## The two modes

**Quick duel** is the fast one. You each pick a character, draft up to seven cards onto your starter deck, and fight.

**Blitz PvP** is a full match. You both play your own Blitz run on the same seed, but instead of a boss at the end of each act, you fight each other with whatever deck, relics and potions you've put together. The first to win two duels takes the match. A duel can end in a draw, so it's possible to finish act 3 tied. This mode is newer and more experimental than Quick duel.

If nobody's around, you can host a duel and play both sides yourself to get a feel for it.

## How duels work

You and your opponent take your turns at the same time. Block and other defenses work right away, but attacks don't land immediately. Your opponent sees what's coming and gets a turn to prepare for it. Once you've both ended your turn, everything that was announced plays out at once.

If you want the exact timing, it's all in the [combat rules](docs/COMBAT.md).

## Installing

You'll need Slay the Spire 2 on Steam, on version **v0.115.0**. The mod only works with that exact version. If your game is older, try switching to the public beta in Steam (right-click the game, then Properties > Betas). If it's newer, you'll have to wait for me to update the mod.

1. Download the `StsPvp` zip from the [Releases page](../../releases) and extract the whole thing.
2. Run **Install Slay the Spire 2 PvP.exe** and click **Install**.
3. With Steam running, start the game from the new **Slay the Spire 2 PvP** shortcut. The first time, it'll ask you to allow mods. Say yes, and it'll restart by itself.

Your friend needs to do the same, with the same version of the mod, and you need to be friends on Steam. Then go to **Multiplayer > PvP**. One of you hosts a duel or a Blitz match, and the other clicks **Join**.

### "Windows protected your PC"

You'll probably see this when you run the installer. It shows up because the installer isn't signed with a code signing certificate, so Windows doesn't recognize it. To continue, click **More info**, then **Run anyway**. Your antivirus might also spend a minute scanning it the first time.

If you'd rather not take my word for it, all the code is here and you can [build it yourself](docs/DEVELOPMENT.md). Each release also comes with a SHA-256 checksum, so you can make sure your download matches.

### Will it mess with my saves?

It shouldn't. The mod lives in its own `StsPvp` folder inside the game's folder, uses a separate save profile, and keeps that profile off Steam Cloud. If you launch the game from Steam like you normally do, you get the regular game without the mod.

To remove it, run the installer again and click **Uninstall**.

## Things to know

- Almost every relic and potion works in duels. The few that don't, like the ones that give extra turns, show up greyed out, and Blitz won't offer them to you.
- In Blitz, you start each duel with the HP you have left from that act, so taking damage on the way there matters. If you die in the act, you fight its duel at 1 HP. HP is doubled for the act 2 duel and tripled for act 3, so the bigger decks don't end it in one hit.
- Some cards are left out because they don't make sense in a 1v1, like co-op cards and extra turns.
- If someone disconnects, the match is over. You can't reconnect.
- The cards aren't rebalanced for PvP, so some matchups are going to be unfair.

## Found a bug?

Please [open an issue](../../issues) and tell me which mode you were playing and what happened. If you can, attach `game.log` and `launcher.log` from the `StsPvp\runtime` folder inside the game's folder. Logs from both players are even better. Give them a quick look first, since they can include your Windows username and Steam ID.

## About the project

I built this with a lot of help from AI coding tools. If you want to dig into the code or build it yourself, start with the [development guide](docs/DEVELOPMENT.md).

The code is under the [MIT license](LICENSE). This is an unofficial project and isn't affiliated with or endorsed by Mega Crit. Slay the Spire 2 and its assets belong to them, and none of the game's files are included here.
