# The NBA gamecast — research and what is built

**Date:** 8 December 2026 (NBA regular season, seven weeks in).
**Follows:** `2026-11-26-nfl-gamecast-espn-nflcom-research.md` (the football Gamecast: field,
drive chart, swings, leaders, comparison), whose window this extends to a second sport.
**Method:** a read of what the play store now holds for an NBA game after step 1 of this work
(the ingestion of ESPN's NBA `summary` plays with their places, values and athletes), of the
football window's code, and of where each of its parts depends on football. No new request to
ESPN is made by the window; everything below is drawn from rows already stored.

**Question asked:** the Gamecast covers NFL games only. What would an NBA game's Gamecast show,
how much of the football window carries over, and should the court and the flow chart be drawn
by a charting engine or by hand as the field is?

---

## 1. What ESPN's NBA summary carries, as the store keeps it

| Part | Stored as | Used for |
|---|---|---|
| Every play: type, sentence, period, clock, score after it, team | `GamecastPlay` as for football (no drive) | the log, the flow, the announcement |
| A shot's place: `coordinate.x` 0–50 across the court, `y` feet out from the hoop in the shooting side's own half | `CoordX`, `CoordY` | the shot chart |
| No place: ESPN writes a sentinel near `int.MinValue` (free throws, some heaves) | the same columns, out of range | refused by `CourtGeometry.Located` |
| `shootingPlay`, `scoreValue`, `pointsAttempted` | `IsShot`, `ScoreValue`, `PointsAttempted` | made or missed, two or three, free throws |
| `participants[]`: the shooter and the assister | `SourceAthleteId`, `AssistAthleteId` | not yet drawn (below) |
| The win probability, per play | `HomeWinPct`, as for football | swings, the probability tab |
| The box score, in bare keys: `PTS`, `REB`, `AST`, `STL`, `BLK`, `TO`, `OREB`, `DREB`, `MIN`; pairs `FG`, `3PT`, `FT` written `9-17` | `BoxScoreLine.Stats` | leaders, comparison |

What it does not carry that football has: drives, downs, yard lines, a line to gain. Basketball
has no possession record in ESPN's document; a possession would have to be inferred from plays,
and nothing here needs one.

## 2. Shared and sport-specific

The window was one football window with an `Nfl` constant at its gates. It is now one window with
a sport notion (`GamecastSports`): `Covers` says which leagues have a Gamecast (NFL, NBA),
`IsFootball` and `IsBasketball` choose the cards. Every gate that named the constant — offered,
the empty state, load, append, the plays notice, the box re-read, feed interest, the Game
window's key and the Board row's icon — asks `Covers`.

| Shared, unchanged | Football only | Basketball only |
|---|---|---|
| Header, linescore, the feed and its notices, the slow and quiet notes | The field (`FieldGraphic`), its status line | The shot chart (`CourtGraphic`) |
| The play log's rows, the pointer linking (`PlayPointer`), the slider key pattern (`fieldmap.js`) and the reveal (`reveal.js`) | The drive chart and the log by drive | The game flow (`GameFlow`) and the log by quarter |
| Win probability and its swings; swing-label placement (`PlaceSwingLabels`, now taking an area) | The Scoring section | — (no Scoring tab: nearly every possession scores) |
| Box score, leaders, comparison (the layout) | Football's categories and rows | Basketball's categories (`GameLeadersModel`) and rows (`CourtTelemetry.Compare`) |
| The live announcement region | Football's sentence | `CourtAnnouncement` |

Basketball's logic is in its own files: `CourtGeometry`, `CourtHeadline`, `CourtTelemetry`,
`GameFlowModel` (with `FlowChart`), `CourtGraphic`, `GameFlow` and `GamecastPanel.Court.cs`.

## 3. What is built

**The shot chart.** A full court drawn across the card, 94 by 50 feet, the away side shooting at
the left basket and the home side at the right; the ends do not swap between halves in the
drawing. ESPN's place is in the shooting side's own half; the home side's maps as
read onto the right basket and the away side's is turned a half turn onto the left, so a shot from
the shooter's right corner stays in that corner. Places past the lines are brought inside them and
a back-court heave is brought to half court. A made shot is a filled dot, a miss a ring, in the
side's ink; the club colour is only the 20% tint of each side's lane. Two Desk segmented controls
filter it: period (All, Q1–Q4, and OT once one is played) and outcome (all, made, missed). Under
the court: the shot pointed at, or the latest, in one line (when · who · what · how far · the
score · a notable swing), each side's FG, 3PT and FT over the period shown, and a one-line key. At
most three big swings are named on the court by the football placement rule. While the game is
on the latest shot is ringed with a pulse that stops under reduced motion. A mark and its row in
the log light together; the keyboard steps the shots shown as the field steps plays.

**The game flow.** A step chart of the scoring margin over game time, the home side above the
line and the away side below, an overtime five minutes wide. Its facts come from a tested model:
largest lead per side, lead changes, ties (a return to level after a lead, never the tip's 0–0),
and each side's longest run of unanswered points. A play without a clock is placed by its order
between the plays either side. It answers the pointer and the keyboard as the court does, and its
figures are said in words under it and in its name.

**The log.** Basketball rows lead with a headline (`CourtHeadline`: "3PT made · 26 ft", "Free
throw 1 of 2 missed", "Turnover · steal"), and a make carries the score after it. Plays group by
quarter, one open at a time, the latest open by default; pressing a shot on the court opens its
quarter and marks its row.

**Leaders and comparison.** Points (with the shooting line), rebounds, assists, steals, blocks;
a player's figures are "23 pts, 5 reb, 7 ast". The comparison rows are field goals, threes and free
throws (made/attempted and the percentage, the bar split by percentage), rebounds, assists and
turnovers; without a box the shooting and turnovers are counted from the plays.

**Layout.** The court takes the field's paired track (`wsection--pair`) and the flow sits where the
drive chart sits. Under 400px of card the marks grow and only the lead swing label is drawn.

## 4. An engine, or our own drawing

A charting engine (a JS library, or a .NET wrapper of one) was weighed for the court and the flow
and not taken, for five reasons:

1. **The court is not a chart.** Its markings — lanes, arcs, the three-point line's straight
   corners — are a drawing in feet, and a scatter series on top of an image would still need that
   drawing written by hand. The geometry is forty lines of C#.
2. **The link to the log is the point.** A mark lights its row and a row lights its mark through
   `PlayPointer`, redrawing only the marks concerned. An engine would hold its own state in the
   browser and need a bridge back for every hover; the field already proves the server-drawn way.
3. **One keyboard and one accessibility model.** The slider pattern, its value text and the
   reveal are shared with the field and the drive chart; an engine brings its own focus and ARIA,
   which would differ card to card in one window.
4. **Tokens, both themes, every family.** Server-rendered SVG spends the Desk's tokens directly;
   an engine paints from its own configuration, which would have to mirror every theme by hand and
   drift silently when one changes.
5. **Tested where it is written.** The geometry, the model and the markup are tested in bUnit and
   plain xUnit without a browser; an engine's drawing is only visible in one.

**Revisit when** a chart needs what hand-drawing does badly: zooming or panning over thousands of
marks, a season of shots in one view (tens of thousands), or animated transitions between states
that a CSS transition cannot express. A season-long shot chart per player is the likeliest of these.

## 5. Not done

- The shooter's name is read from the play's sentence ("Kit Arden makes…"), not from
  `SourceAthleteId`: the window's data interface does not read players by id. Opening the shooter
  or the assister from a mark waits on that read.
- No heat map or zone percentages; no per-player filter on the court.
- The court's totals follow the period filter, not the outcome filter (a "made" filter that
  changed the FG line to 100% would say nothing).

## 6. Verification

- `dotnet build XLines.slnx` and `dotnet test XLines.slnx` in the SDK container (Smart App Control
  is on on the machine this was written on).
- Not seen in a browser by the author of the code: the court's proportions in the paired track at
  the narrowest width, the swing labels' legibility, and the flow's band hit areas want a look on
  a live NBA game in both themes.
