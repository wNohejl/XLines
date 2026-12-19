# The NFL gamecast against ESPN's and NFL.com's — research

**Date:** 26 November 2026 (NFL week 12, Thanksgiving; three games today).
**Follows:** `2026-10-24-live-gamecast-research.md` (the feed, the play store and the window, all
shipped) and `docs/work/plans/2026-11-01-live-gamecast.md`.
**Method:** ESPN's Gamecast page and `summary` document for CIN @ WSH (event `401873078`, a
final); NFL.com's Game Center for the same game (`/games/bengals-at-commanders-2026-reg-11`),
its tabs and the requests behind them; a read of the Gamecast window's code and of what the
play store holds (80,000 NFL plays, 9,600 drives).

**Question asked:** the Gamecast window does not read like a gamecast. What do ESPN's and
NFL.com's show that ours does not, and what of it can be drawn from what we already hold?

---

## 1. What each page is made of

### ESPN Gamecast (`espn.com/nfl/game/_/gameId/{id}`)

| Block | Live | Final | Source in `summary` |
|---|---|---|---|
| Header: crests, records, score, linescore | yes | yes | `header` |
| Field: the drive in progress drawn on a field — one arc per play, pass arcs high and run arcs flat, the ball, the line to gain, end zones in the clubs' colours | yes | no (replaced by video) | `drives.current` |
| Play-by-play: **Scoring Plays / All Plays**, drives as accordions with "15 plays, 71 yards, 7:57" and the score they left | yes | yes | `drives.previous[]`, `scoringPlays[]` |
| Game leaders: passing, rushing and receiving yards, sacks, tackles, per side | yes | yes | `leaders[]` (the box score's maxima) |
| Probabilities: **Win / Cover** | yes | yes | `winprobability[]`, core `probabilities` |
| Team stats: total yards, turnovers, first downs, penalties, 3rd and 4th down, red zone, possession | yes | yes | `boxscore.teams[].statistics` |
| Game odds, game information (venue, attendance, officials) | yes | yes | `pickcenter`, `gameInfo` |

A play in `summary` carries `start`/`end` (down, distance, `yardLine`, `yardsToEndzone`),
`statYardage`, `type`, `yardsAfterCatch` on a reception, and nothing that places a player on the
field: ESPN's field is drawn from the same yard lines we store. There are no coordinates to want.

### NFL.com Game Center (`nfl.com/games/{away}-at-{home}-{year}-reg-{week}`)

Tabs **Recap / Stats / Highlights & Replays**. Recap is **Scoring Drives / All Drives**: a card
per drive under a heading per quarter — the result as its title ("Field Goal", "Punt", "Downs"),
then PLAYS · YDS · TTL TIME and the score. Open, each play has a *headline* over its text:
"6 Yard Pass", "-6 Yard Sack", "Pass Incomplete", "Punt", then "3rd & 16 at CIN 18" and the
clock. The headline is what makes a drive scannable; ESPN's rows and ours lead with the raw
play-by-play sentence.

**As a data source: no.** Every number on the page comes from `api.nfl.com`
(`/experience/v2/gamedetails/{id}`, `/football/v2/…`), which answers `401 Unauthorized` without
a bearer token the site mints for its own client. Taking that token is working around an access
control, on a feed the league licenses; it is not a port this project builds. NFL.com is a
second *reading* of the same game — how a league lays its own play-by-play out — and that is
how it is used here. ESPN stays the one stats source (ADR 0011).

## 2. What the Gamecast window does today

Title with clock and situation; then cards: **Field** (only while the game is live), **Score by
quarter**, **Team comparison**; then tabs: **Plays** (drives as disclosures, with a `FieldSpan`
strip each), **Scoring**, **Win probability** (with cover and over), **Box score**.

The gaps, in the order a reader meets them:

1. **A finished game has no field.** The field card is `@if (isLive)`. A game is live three
   hours a week and final the rest of it; almost every time the window is opened it is on one of
   the 440 finals in the store, and the one drawing that makes it a gamecast is not there.
2. **The field draws a drive as stacked bars.** Lanes of rectangles read as a chart of the
   drive, not as the ball moving down a field. ESPN's arcs — a pass thrown high, a run kept
   low, each landing where the next begins — read as football at a glance.
3. **Pressing a drive does not move the field.** The log and the field do not know each other.
4. **No drive chart.** Neither the whole game on one field nor any way to see which drive went
   where without opening twenty disclosures.
5. **A play row leads with the sentence.** "(Shotgun) J.Daniels pass short right to A.Williams
   to WAS 41 for 16 yards (J.Battle)." has no headline to scan by.
6. **No game leaders.** The box score holds them; nothing says who they are without opening it.

Not gaps: the win and cover probabilities, the team comparison, the scoring summary and the box
score are there and match ESPN's. Odds are the desk's own business (the Board, Line movement).
Venue and officials are the Game window's.

## 3. What is built

All from the play store and the box score as they are: no new request, no schema change, no
ingestion change.

1. **The field is drawn for any drive, live or final** (`FieldGraphic`): each play an arc from
   its start to its end — a pass high, a run low, a loss arcing back, a penalty dashed, the
   scoring or turnover play marked — in the colour of the side with the ball, with the drive's
   start marked and its result named. While live it is the drive in progress, as now, with the
   ball, the scrimmage line and the line to gain.
2. **A drive chart** (`DriveChart`): every drive of the game as one bar on a shared field frame,
   a row each, coloured by side, its result at the end; pressing one selects it.
3. **Selection joins them**: the drive opened in the log, or pressed on the chart, is the drive
   on the field. Live, the field follows the current drive until one is chosen, and a key
   returns to it. Final, it opens on the last scoring drive.
4. **A play has a headline** (`PlayHeadline`): "16-yard pass", "6-yard sack", "Incomplete
   pass", "Punt", "Touchdown, 31-yard pass", from the play's type and yardage; the sentence
   stays beneath it.
5. **Game leaders** (`GameLeaders`): passing, rushing and receiving, a row per category with
   each side's leader, from the box score already read.

## 4. Verification

- A final (CIN @ WSH, game 2049): the field shows a drive, the chart shows twenty, pressing a
  drive moves the field, the leaders read Burrow 300 / Daniels 289.
- Live, today (CHI @ DET 13:00 ET): the field follows the current drive and the ball moves.
- `dotnet build XLines.slnx` clean; `dotnet test XLines.slnx` green.

## 5. The play map (7 December 2026)

Seen on the desk a week later, the field had four faults: every play sat on one line near the
bottom, so two-thirds of the field carried only its numbers; an incompletion was a dot, so a
"5 plays, 64 yds" drive showed three arcs; the field was one track of three, about 450px in a
maximised window; and an arc could not be pointed at or pressed. Phase A redraws it as a map,
from what the window already holds — no new request, no schema change, no ingestion change.

1. **The field is seen from above** (`FieldGraphic`, `GamecastTelemetry.DriveArcs`): its height
   is the field's width, sideline to sideline (48 units to its 120, against a real 53⅓), with a
   line at each five, a tick at every yard in two rows of hashes and in from each sideline, and
   the numbers a row in from each. Each play runs from its snap to where it ended, down the field
   and across it toward the lane ESPN's sentence names. In the final checked every pass and every
   run named one: "pass short left", "pass deep middle", "left end", "right guard", "up the
   middle", "scrambles left end", "kneels" (`PlayLanes`). Left and right are the offence's, so on
   the screen they turn with the way it is going: the away side attacks rightward and its left is
   the top sideline, the home side attacks leftward and its left is the bottom one.
2. **The plays connect as the officials spot the ball**: a drive's first snap in the middle, each
   later one where the play before it ended, brought in to the nearer hash. An incompletion and a
   penalty leave the ball where it was.
3. **The shapes say the play**: a pass is a curve bowed outward; a carry angular, across to its
   gap within a yard and a half and then down the field; a loss goes back to a bar; a penalty is a
   dashed straight line along its row; a kick a faint dotted curve to the middle, where the posts
   are. **An incompletion is now drawn**, as far as it was thrown — 8 yards short, 22 deep, 12
   when the sentence does not say — dashed and faint, ending in a small cross. Home solid, away
   hollow, score and turnover in their states, the latest heavier and drawn in, as before.
4. **First downs are marked** (`GamecastTelemetry.FirstDownOn`): a short upright at the spot of
   each play that left the offence at first down with the ball still its own, a penalty's
   included; a third- or fourth-down conversion stronger, its down numbered over it. A play on
   first down counts only if it gained the distance it needed, so a flag that makes it "1st and
   15" is not one; a defensive foul that hands a new set on first down for fewer yards is left
   unmarked, a rare case kept simple.
5. **The field takes two tracks** of the card flow once two fit (`.wsection--pair`) and the whole
   row below that, capped at 1040px — about 420px tall, under half a maximised window.
6. **The plays and the log are one**: a play under the pointer, on the field or in the log, is lit
   on both (`PlayPointer`, one per window, so pointing redraws the two parts and not the window;
   with every play shown there is a log a drive, and each log, like the field, redraws only when
   the play pointed at, or the one it had lit, is its own; a log with no pointer carries no hover
   handlers, so the mouse crossing it is no round trip),
   and the line under the field says it — "3rd & 4 at PHI 34 · 16-yard pass". Pressing a path
   chooses the play: its drive opens in the log, its row is marked and brought into view. For the
   keyboard the field is one Tab stop, a slider over the drive's plays: the arrows move a play
   (Right and Up on, Left and Down back, as a slider's do), Home and End to the ends, Enter presses it (`fieldmap.js` holds those keys from the page).
7. **A finished drive can be stepped**: Previous and Next under the field, "Play n of m", showing
   the drive up to that play, drawn as the latest; the arrows are the same stepper. It opens on
   the whole drive and goes back to it when the drive changes. A step that reaches an end
   disables the button pressed, so focus moves to the field, which answers the same arrows,
   rather than falling to the page. A live drive has no stepper: the field follows the play.

Not in this phase: the drive chart's restyle (Phase B), and any read of where a pass was caught
as against where the play ended — the store holds the end spot only, so a pass is drawn from the
snap to its end, run after the catch included. (Superseded for a reception whose yards after the
catch ESPN states: §7.1 draws it to the catch and on.)

## 6. The plays that moved the game (7 December 2026)

This is a betting desk, and the plays a bettor wants are the ones that moved the game. ESPN
already sends the home side's win probability on every play, and the window already holds it for
the probability tab; Phase B spends it on the field, the log and the drive chart, and fixes the
chart's side column. No new request, no schema change, no ingestion change.

1. **A play's swing** (`GamecastTelemetry.WinSwings`): the change in the home side's chance from
   the latest earlier play that holds one, in points. A play with none is skipped; the first play
   that holds one has no swing. The window measures it once a load or an append, over the whole
   game, so a drive's first play measures from the drive before. In words the side whose chance
   rose is named — "WSH +14" — never a bare sign whose reference the reader must guess.
2. **Two thresholds.** Five points is told in words: the line under the field ends with it ("3rd &
   4 at PHI 34 · 16-yard pass · WSH +14 win"), as does the play's row in the log, which already
   told swings of five. Ten points is big: the field names it at the play's end, and the log
   sets it a weight heavier. The drive's single biggest swing is named on the field too when it is
   five or more, so a drive whose biggest play moved the game seven points still shows which play
   it was. Ten is about a touchdown in a tied third quarter; five a third down that mattered.
3. **On the field** the labels are laid out for the drive shown all at once
   (`GamecastTelemetry.SwingLabels`), because plays end on top of one another: on CIN @ WSH's
   last drive a completion to the 50 and the spike after it, then a completion to the CIN 8, the
   spike after it and the field goal's result, printed "WSH +23" over "CIN +13" and "WSH +52",
   "WSH +11" and "Field Goal" in one heap. The flagged plays are taken biggest swing first, at
   most three a drive (`MaxSwingLabels`); each sits under its end, else over it, else twice as far
   out, wherever its box — its characters at the sheet's 2.2-unit size, a halo round them
   (`TextBox`) — clears every label already kept, the result word and a conversion's down, and is
   left off where none does, or where its play ended on a bigger one's spot. A snap for nothing (a
   spike, a kneel, a run stopped where it started) carries no label and cannot be the drive's
   biggest: it is drawn on the end of the play before, and its swing is mostly the clock's. A
   narrow card, whose words are set nearly twice as large, keeps only the biggest. Only the turf
   thins out: the line under the field and the log still tell every notable swing. The labels are
   in the text inks, with a halo of the field's fill, never a colour of their own.
4. **The drive chart's side column** was 44px, and the crest's own margin took a third of it:
   every row read "W…", "D…". It is now sized in the caption's em, a 14px crest and four capitals,
   with the crest's margin given to the column's gap.
5. **On a wide card** (600px of group or more) the chart's rows end with the drive's figures —
   plays, yards, time — and its net swing for the side that had the ball: the chance after its last
   play less the chance before its first, "+12", "−8", blank when unknown. The key's line names
   the columns; the row's sentence ends with the swing ("WSH win probability up 12 points"). On a
   narrow card the row is the three columns it was.
6. **First downs in the bars**: each first down the drive earned (Phase A's `FirstDownOn`) is a
   quiet tick at its spot, drawn over the bar and standing 4px above and below it in the bar's
   tone: through a solid (home) bar a notch in the field's fill, through a hollow (away) one the
   tone itself. Drawn under the bar in the tertiary ink, as it first was, the home rows' 8px bars
   hid all but a pixel of it on the running desk.

The drive chart takes no plays: the window hands it each drive's swing and first-down spots, so it
stays a chart of drives. The field card keeps its two tracks and the chart sits beside it in a
flow of three, under it in a flow of two; at a third of a maximised window the chart is narrow and
shows no figures, which is the card the figures were least needed on.

## 7. What the summary and the scoreboard already said (7 December 2026)

Three things ESPN was already sending in documents the desk already asks for, and the desk threw
away. Phase C keeps them: one migration (`YardsAfterCatchClubColoursLastPlayAthletes`), no new
request. All three are ESPN's, so on The Odds API's source, or for a visitor (ADR 0024), there is
nothing to keep and nothing is drawn: no colour, no catch, no players — never a zero.

1. **Where a pass was caught.** A reception in `summary` carries `yardsAfterCatch` beside
   `statYardage` (the capture's screen: 3 yards, 6 after the catch). It is stored on the play
   (`GamePlay.YardsAfterCatch`), compared and updated like every other column, and the field draws
   a completed pass that has it in two parts (`GamecastTelemetry.CatchYardLine`): the throw, the
   pass's curve from the snap to the catch on its lane; a small dot; and the run after the catch,
   a carry's straight line along the lane to where the play ended, drawing in once the throw has
   landed. The yards in the air are the gain less the yards after the catch and are never taken
   below nought, so a screen is caught at the snap and thrown across, short, to its lane. A pass
   without it — every play stored before today, a fumble after the catch — is drawn whole, as §5
   left it. The line under the field says the split: "16-yard pass (9 air, 7 after catch)".
2. **The clubs' colours, in their end zones only.** The scoreboard's competitor `team` carries
   `color` and `alternateColor` (WSH `5a1414`, `ffb612`) on the object the resolver already upserts
   teams from. They are stored on `Team` when they are six hex digits — anything else is none, and
   none never clears a colour held — and spent in one place: each end zone, on the field and behind
   the drive chart, takes 20% of its club's colour into its own token. The paths, the bars and the
   states stay tokens; `FieldGraphic.razor.css`'s header says why the end zones and why 20%: the
   name set over the zone moves to the primary ink with a halo of the field's fill, and at 20% it
   holds 3.2:1 or better against the tint for every club's primary colour in every desk theme
   (30% let black in Kanagawa light fall to 2.5:1).
3. **Who was on the last play.** The live scoreboard's `situation.lastPlay.athletesInvolved[]`
   names them: id, names, jersey, position, team — and a headshot URL, which is not kept: the
   project neither stores nor hotlinks ESPN's images. They are kept on the game as a small jsonb
   (`Game.LastPlayAthletes`), written change-only with the rest of the situation, and cleared when
   the game is no longer in play or the play names nobody. Under the live field, a row a player:
   the side's crest, jersey, name, position, and from the box score the window already holds the
   one or two figures that fit the position (a passer's completions and yards, a rusher's carries
   and yards, a receiver's catches and yards, a defender's tackles). A name is a button to the
   Player window when ESPN's athlete is a player the desk holds, plain text when it is not.

**What fills the catch on games already held.** Nothing yet, and the range pull does not. The
gamecast feed writes it from now on for every game it follows, by the comparison that updates any
changed column. But a final's plays are written once: the gamecast backport
(`espn:gamecast:backport`) takes only finals holding *no* plays, and the range pull
(`--job espn:range --sport nfl --from … --to … --refresh true`, CLAUDE.md "Data") re-reads each
final's summary for its box score and close and writes neither its plays nor its drives. So
`--refresh true` spends its requests on box scores and closes and leaves `YardsAfterCatch` null on
every play already held. Filling the season's finals needs the backport to take games whose plays it holds —
a refresh of its own, reading the one summary a game it already reads, and the writer updating the
column in place — which is the next step, not this one. Until then the field draws those passes
whole, as it did.
