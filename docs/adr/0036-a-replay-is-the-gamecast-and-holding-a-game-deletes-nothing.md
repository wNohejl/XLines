# ADR 0036 — A replay is the Gamecast, and holding a game deletes nothing

**Status:** Accepted, 2026-12-23, and built first in the Vue desk, now a repository of its own
([XLines_Vue](https://github.com/wNohejl/XLines_Vue)). The Blazor desk has the Replays window and the Gamecast's replay controls since 2026-12-29.

**Builds on:** [ADR 0018](0018-an-operator-and-visitors.md) (the bets are the operator's), [ADR 0024](0024-data-tiered-by-licence.md) (which plays a visitor may see),
[ADR 0023](0023-one-database-two-desks.md) (two desks, one database) and [ADR 0025](0025-the-journal-merges-and-says-what-changed.md) (what travels between machines, and how).

## Context

The desk keeps every play of the games it follows, and the Gamecast can stand on any of them. What it
had no answer to was which games are worth going back to, among all those it holds.

## Decision

**Held is a reading, not a state.** `ReplayService` works out which games are held on each read, from
the saves, the journal and the clock:

- a game with a bet on it, straight or a parlay leg, is held for seven days from its **start**
  (`ReplayService.HeldForWager`), without anyone asking;
- a game the operator saves is held until they let it go. The save is one row in `SavedGames`, keyed
  by the game.

Nothing is stamped on a game and no job sweeps, so a bet logged late or deleted changes the answer by
itself. The week runs from the game's start, not from when the bet was logged or settled.

**Not being held deletes nothing.** It takes the game off the Replays list. Its plays stay where every
game's are, its Gamecast still opens, and letting a save go deletes the save's row alone. Holding is
therefore not a retention rule.

**The replay is the live Gamecast, aimed by its address.** There is no second player and no recorded
copy. In the Vue desk `play` names the play stood on, `list` what to run through (a drive or period, the scoring, the
turnovers, the operator's moments, the game), `speed` how fast, and `unspoiled` hides what has not
been reached. A replay is thus a link: Back, a saved workspace and a copied address all return to it.

In the Blazor desk a window has no address and is one per subject, so the first play is not a parameter
of the Gamecast: Replays leaves a cue (`GamecastCue`) that the Gamecast takes once, when it holds the
plays. A desk reopened later is therefore not taken back to the start: the game opens as it ended. The list,
the speed and whether it is watched unspoiled are the window's own state, and go when it closes.

**The bets stay the operator's.** For a visitor the journal is not read: the list is the saved games,
and none says it has a wager. Saving and letting go are the operator's writes. The count of plays is
of those the reader's tier may see, so no one is offered a replay of nothing.

## Consequences

- A play the provider corrects is corrected in the replay too, since it is the same row. A play kept
  against a bet (ADR 0025) is a copy, for the machine that has not pulled the game; a save is not.
- **A save belongs to one database.** It names the game by this database's id, so `journal.json` does
  not carry it, and `publish-data.ps1` leaves it out unless given `-IncludePersonal`. A restore of the
  data drops the saves with the schema, and restoring the journal does not bring them back. The games
  held by a bet come back with the journal, because that is worked out.
- Deleting a game's row deletes its save by cascade.
- Two desks saving one game at once make one row: the key refuses the second, which has what it asked
  for. Both desks' migrations carry the table under one id (`20261223181237_SavedGames`), so whichever
  starts first makes it and the other finds it applied.
- A held game with no plays, or in a sport the Gamecast does not draw, stays on the list and says why
  it cannot be replayed.
