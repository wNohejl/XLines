# The architecture after the Gamecast — review and what to do next

**Date:** 9 December 2026 (commit `cdd7790`, the day the NBA Gamecast landed).
**Follows:** `2026-11-27-architecture-review.md` (five rounds: panel data services, job classes,
one injected clock, files under 600 lines), `2026-11-26-nfl-gamecast-espn-nflcom-research.md` and
`2026-12-08-nba-gamecast-research.md`. Nothing those fixed is repeated here.
**Method:** three read-only reviews of the code (how data flows and is shared; performance, with
read-only measurements on the live database; display and UI/UX against the house rules in
`.claude/skills/apple-hig-web`), the main claims of each checked against the commit, and a live
look at the Gamecast window on a finished NFL game (Cowboys at Seahawks, 7 December) built from
the commit. No code was changed.

**Question asked:** now that the Gamecast is in, how can the desk share data better, perform
better, and display and behave better?

**The short answer:** the structure holds. The database is not the bottleneck: 147 MB, all of it
in the buffer cache, and the slowest query found takes 31 ms. The cost is in how much reloads and
redraws each time a live game changes, and in the Gamecast standing apart from the betting flow
it sits beside.

**What was not measured:** no render was timed in a browser, so render costs are counted from
code. The database holds no NBA plays yet, so NBA figures are estimates from ESPN's play counts.
The working tree held another session's uncommitted Gamecast edits during the review; line
numbers are as of the commit and may have moved.

---

## 1. How data moves today

- **A write becomes a notice.** Every tracked `SaveChanges` passes `ChangeNotifier`
  (`src/XLines.Data/Changes/ChangeNotifier.cs:109-221`), which sends one
  `pg_notify('xlines_changes', …)` per save. Topics are addressed: `games:4123`, `odds:4123`,
  `plays:4123`, falling back to the bare topic past 50 ids.
- **A notice reaches the windows.** One `LISTEN` connection per web host
  (`src/XLines.Web/Services/DataChangeListener.cs:49-67`) feeds the singleton `DeskSignals`. Each
  panel filters by `Watches`/`WatchesIds` and waits one second for the writes to settle
  (`src/XLines.Desk/Windowing/DeskPanelBase.cs:196-262`); the Gamecast waits 150 ms.
- **The Gamecast feed.** One `GamecastFeed` per scheduler host polls ESPN per game, never per
  viewer: a 15 s beat, 5 s for up to two watched games, 30 s and 60 s unwatched
  (`src/XLines.Web/appsettings.json:103-115`). Its state is in memory in that process. A
  fingerprint skips writes that change nothing.
- **The Gamecast window.** It opens on a snapshot shared per game and tier
  (`src/XLines.Web/Services/GamecastData.cs:209-353`), then reads only the rows changed since its
  watermark (`src/XLines.Data/Gamecast/GamecastService.cs:347-366`): two queries per
  `plays:{id}` notice, 0.36 ms on the index built for it.
- **Two windows on one game** share one ESPN poll and one snapshot, and read their own deltas.
  With no viewers the feed still polls every game in play, at the unwatched pace.

## 2. Tier one — the largest gains

### 2.1 Watch interest never reaches the Worker

`GamecastLanes` is "in memory and in this process only"
(`src/XLines.Ingestion/Services/GamecastLanes.cs:36`). The hosted layout runs the web host with
`Ingestion__HostScheduler: "false"` (`deploy/compose.yml:90`) and the feed in the Worker
(`src/XLines.Worker/Program.cs:92`). There, a window's `Watch` and `Renew`
(`GamecastData.cs:117-121`) land in a dictionary nobody reads: an open game is polled every 30 s
(60 s at a break), not every 5 s, and has no priority with the pacer. On a thirteen-game slate a
slow-lane game is read about every 135 s.

**Do:** carry the leases across processes: a `GamecastInterest(GameId, Until)` table the feed
reads in the in-play query it already runs each poll. Medium; low risk. On the desktop, where the
web container schedules for itself, nothing changes.

### 2.2 Every Gamecast update redraws the whole window

`DeskPanelBase` calls `RefreshAsync` then `StateHasChanged()` on the panel
(`DeskPanelBase.cs:282-288`). No component under `Components/Panels` or `Components/Snippets`
overrides `ShouldRender`, and `FieldGraphic`, `CourtGraphic`, `GameFlow`, `DriveChart` and
`PlayLog` all take lists or dictionaries, which Blazor always treats as changed. So each update —
every 5 s for a watched game — redraws all five. `GamecastPanel.razor` builds a new reversed list
on every render (`:521`, `:598`, `:628`, `:739`), and each append rebuilds every index and chart
over all plays (`GamecastPanel.razor.cs:387-400`). A full NBA game's court is about 500 SVG
elements (estimate).

**Do:** stamp plays and drives with a version; `ShouldRender` on the five children compares the
stamp; cache the reversed lists per version; append to indexes instead of rebuilding. This is the
remedy Microsoft documents for non-primitive parameters. Medium; low to medium risk.

### 2.3 The Board reloads in full on any live score

The Board watches bare `games`, `odds` and `alerts`
(`src/XLines.Web/Components/Panels/BoardPanel.razor.cs:36`). A load is 7 to 11 queries
(`BoardService.cs:52-106`), one of them a scan of all 132,496 stat lines for the passing column
(`BoardService.cs:166`; 13 ms today, linear in the table). A live poll that moves anything also
writes a run row, which raises bare `runs`, so Ops, Runs and History reload too. That is roughly
four Board reloads a minute per open Board while games are on.

**Do:** on `games:{id}` re-read that one row with `BoardService.GetRowAsync`, which exists and
which the Game and Team windows already use; cache passing lines and sport names per slate.
Medium; medium risk (the grid must keep row identity).

### 2.4 The Gamecast is a dead end for betting

The title's only key opens the Game window (`GamecastPanel.razor:209`). There is no line, no open
bets and no wager key; the closing line appears only as the probability chart's caption. A bet
from a live game takes Gamecast → Game → Place wager.

**Do:** the closing spread and total, and "N open bets", in the title's detail line; a `WagerKey`
beside Game, as `GamePanel.razor:158` has. Medium.

### 2.5 The Gamecast is hard to find

The Board offers it only for a live game (`BoardPanel.Rows.cs:154`); the Game window offers it for
live and final (`GamePanel.razor:145`); the palette opens only Game for a game result
(`src/XLines.Web/Services/AppDeskSearch.cs:32-35`); Team, Journal and Wager game links never
offer it.

**Do:** one `Offered()` rule everywhere a game is named, and a palette result
"Gamecast · matchup" for live and final NFL and NBA games. Small.

## 3. Tier two — next

| # | Finding | Evidence | Do | Size |
|---|---|---|---|---|
| 3.1 | The Gamecast header costs five queries per `games:{id}` notice; the Game window does the job in one. | `GamecastService.cs:58-73` → `BoardService.cs:307-340` | Read the close once on load or on `odds:{id}`; the state row alone on `games:{id}`. | S |
| 3.2 | The NBA play log is effectively never virtualised: the threshold is 150 rows per log and a quarter is 110–130, so "Every play" draws 450–500 rows. Each row's hover is a circuit round trip. | `Snippets/PlayLog.razor:46-55`, `:144-160` | Threshold near 40, virtualise the every-play list, debounce hover in JS. | S |
| 3.3 | `GamecastWriter` loads and tracks every stored play on each changed poll. | `GamecastWriter.cs:128-130`, `:163-165` | Load from the last stored sequence, or id and hash only. | S–M |
| 3.4 | One scheduler is enforced only by configuration; a second host would poll and spend twice. | `docker-compose.yml:141-143` (a comment), `Program.cs:130-133` | `pg_try_advisory_lock` leadership for the scheduler and the feed. | S |
| 3.5 | The latest play is stated up to four times at the top while live, from two sources that can differ by seconds; the hero card changes height from play to play. | `GamecastPanel.razor:197`, `:234`, `:471`; `GamecastPanel.razor.css:378` | Drop "Last:" when the hero is drawn; reserve two lines and one headline size. | S |
| 3.6 | "Live" and "Final" are coloured three ways (warning, negative red, positive green); green and red are for values. | `GamecastPanel.razor.css:473`, `GamecastPanel.razor:165`, `BoardWager.razor:124` | Final neutral; one Live tag. | S |
| 3.7 | Three full scans of `PlayerGameStats` in ingestion paths: 31 ms each, 0.6 ms bounded to three days. | `EspnResultsJob.cs:157-163`, `DataQuality.cs:92`, `StatsIngestionService.Persist.cs:353` | Bound by `StartsAt`. | S |
| 3.8 | `KpiMetricsPublisher` runs every 30 s with Observability off, about nine queries a source. | `ObservabilityServiceCollectionExtensions.cs:39` | Register it only when Observability is on. | S |

## 4. Tier three — one way to do each job

### 4.1 The same job, several implementations

- **Sport picker:** a pop-up on Board (`BoardPanel.razor:37`), segmented on Journal, Performance
  and Players, labelled "League" on Teams. Option lists are redefined per panel.
- **Season picker:** the select-or-switch pair is copied into Team, Player and Teams; Performance
  has a select only and Game a switch only.
- **Section card:** `FormGroup` in 14 files, a hand-spelled `wgroup__bar` at 17 sites, and
  `PanelSection` rules still in six components.
- **Disclosure:** `DeskDisclosure` elsewhere; the Gamecast hand-rolls it three times.
- **Tables:** `DeskGrid` in 18 files, a raw `table.grid` in 8 (`TeamOverviewCards`, `TeamsPanel`,
  `BookMatrix`, `MarketMovement`, `HeadToHeadSnippet`, `MatchupTapeView`, `PlayerRecentSnippet`).
- **Row press:** expands on Board, opens a window on Players, selects on Incidents.
- **Money:** four formatters (`OddsMath.Money`, `OddsText.Dollars`, `PerformancePanel.Text.cs:44`
  without the invariant culture, `Desk/Checks.cs:163`); the minus sign is ASCII in CLV and U+2212
  in Performance.
- **Dates:** three formats bypass `DisplayTime` (`FighterView.razor:103`,
  `TaleOfTheTape.razor:284`, `HistoryPanel.razor.cs:197`).

**Do:** a `SportPicker` and a `SeasonPicker` primitive with one option source; every section
through `FormGroup`; every table through `DeskGrid`; money through `OddsText`; dates through
`DisplayTime`; a convention test for each, as the Mud-name test does for icons.

### 4.2 No shared read model outside the Gamecast

`GamecastSnapshots` is the only cache. Sport names are read three ways (`BoardData.cs:115`,
`JournalData.cs:84`, `PlayersData.cs:48`); a game with its teams is included in eight places.

**Do:** `HybridCache` (single-flight, tags) invalidated from `DeskSignals`, keyed by tier as
`GamecastSnapshots` is. Medium. The risk is real: a wrong key shows one tier another's data
(ADR 0024), so start with reference data that has no tier — sports, seasons, teams.

### 4.3 Entities reach the UI

`BoardRow.Game` (`src/XLines.Core/Analytics/BoardRow.cs:7`), `GameWindowDetail`'s bout and journal
entry, `OpsRead`'s alert and source. The Gamecast goes `Game` → `GamecastHeader` → `Game` again
and then mutates it (`GamecastPanel.razor.cs:441-468`, `GamecastPanel.Live.cs:77-78`).

**Do:** `PlayState` and `Scoreboard` take an `IGameState` both shapes implement. Small to medium.

### 4.4 Files over 600 lines again

`FieldGraphic.razor` (1,001 at the commit), `CourtGraphic.razor` 865, `GamecastPanel.razor` 809,
`GamecastTelemetry.cs` 725, `EspnStatsAdapter.Gamecast.cs` 689, `GamecastFeed.cs` 677, and the
field's and court's stylesheets. Field, Court and GameFlow each carry their own slider, keyboard
and pointer code.

**Do:** one shared scrubber base for the three graphics; the panel's sections as child components,
as round five did for the others.

### 4.5 MudBlazor still to leave (ADR 0034)

Six direct `MudIcon` uses (Runs, Ops, Incidents, History); new `.mud-chart` selectors in the
Gamecast (`GamecastPanel.razor.css:309-320`), whose probability line could be Razor SVG as
`GameFlow` is; 80 `.mud-` selectors in `xlines.css` and `xlines-windows.css`. MudBlazor is 611 KB
of the 1.31 MB of CSS (uncompressed).

### 4.6 Accessibility and small things

- "Play N of M" is a second polite live region that speaks on every autoplay step
  (`FieldGraphic.razor:401`).
- The drive chart's type is 10px (`DriveChart.razor.css:51`); the house rule is nothing under 11.
- The court's pulse runs indefinitely for anyone without reduced motion; stop it after five
  seconds (WCAG 2.2.2).
- The court SVG keeps `tabindex="0"` when no shots match, a Tab stop that does nothing.
- `DeskSkeleton` is `aria-hidden` with no `aria-busy`, so loading is silent to a screen reader.
- "Plays appear once the game kicks off." is also shown for NBA (`GamecastPanel.Feed.cs:138`).
- `.gc__when`, `.gc__headline` and `.gc__text` are defined in both `GamecastPanel.razor.css` and
  `PlayLog.razor.css`; `--rail-size` is defined and never used.
- No `CircuitHandler`: a dropped tab keeps renewing its Gamecast lease until the circuit is
  evicted. A lost notice is never made up while the listener stays up, and bulk deletes bypass
  notices (`OddsRetentionService.cs:145-151`).
- Five `GamecastService` readers appear to have no caller in `src` (`:208-272`, `:417`); tests
  were not checked.

## 5. From the live look

- The window draws cleanly on a finished NFL game, with no console or server errors.
- The play list sits about three screens down in a half-width column, under the field, the drive
  chart, the score by quarter, the comparison and the leaders. Live trackers keep score, clock,
  situation and the line in view and put plays first; here, a sticky title and the Plays tab
  higher would do it.
- Opened from the Game window, the Gamecast joins the same column as a tab and hides the window
  it came from. Opening it beside, as Line watch pairs Board and Line movement (ADR 0029), keeps
  both in view.

## 6. Growth

`GamePlays` is 55 MB with 14 MB of indexes for 86,903 plays (478 NFL games, about 181 a game). At
about 470 plays a game, an NBA season of 1,230 games projects to roughly 360 MB (estimate).
`IX_GamePlays_TeamId` and `IX_GamePlays_SourceId` have 0 and 6 scans; across the database 27
indexes have none, 1.5 MB in all — not worth a migration of their own.

## 7. Keep

- Addressed topics with the bare fallback; one listener whose reconnect publishes everything.
- Settle coalescing and generation guards in `DeskPanelBase`.
- The watermark delta read with its 30 s overlap, and the tier-keyed, single-flight snapshot.
- One ESPN poll per game whatever the number of viewers; compare-before-write and the
  fingerprint; quiet polls that write no run.
- Clocks that tick in JS with no interop; drag and resize that call .NET on pointer-up only.
- A factory context per read.
- Tokens throughout the Gamecast's sheets; made and missed by shape as well as colour; reduced-
  motion blocks in every Gamecast sheet; container queries per card.

## 8. Looked at and not recommended

- **Stream rendering and output caching:** they belong to static SSR and HTTP responses; the desk
  is interactive server throughout (ADR 0004).
- **A SignalR hub or Channels fan-out:** `DeskSignals` with `InvokeAsync` is already the notifier
  pattern Microsoft documents.
- **`AddPooledDbContextFactory`:** it skips `OnConfiguring`, where `XLinesDbContext.cs:47-48` adds
  the audit interceptor, for a documented gain of about 350 µs a context.
- **Compiled and split queries:** nothing measured supports them at this size.
- **Unifying cross-window state** (`DeskSignals`, `WindowManager` events and `Aim`, `WagerSlip`,
  `GamecastLanes`, `BackfillCoordinator`): each has its own scope for a reason. Only `LineWatch`'s
  process-wide statics (`LineWatch.cs:76`, `:133`) are ad hoc.

## 9. Order of work

1. §2.5 and §2.4 — find the Gamecast and bet from it. Small and medium, visible at once.
2. §2.2 with §3.2 — the Gamecast redraws only what changed. Do it with §4.4, since both reshape
   the same components.
3. §2.3 with §3.1 — the Board and the Gamecast header patch a row instead of reloading.
4. §2.1 with §3.4 — leases in the database and a scheduler lock, before the hosted layout is used
   for a live slate.
5. §3.3, §3.5–§3.8 — small, independent.
6. §4.1 — the pickers and formatters, one job at a time, each with its convention test.
7. §4.2, §4.3, §4.5 — as the windows they touch are next opened.

**To check when each lands:** the convention tests and `dotnet test XLines.slnx`; for §2.2 a
render count on a replayed NBA game (plays appended every 5 s) before and after; for §2.3 the
query count per `games:{id}` notice on an open Board; for §2.1 the poll interval of a watched game
with the web scheduler off and the Worker running.
