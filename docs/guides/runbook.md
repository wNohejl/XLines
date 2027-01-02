# XLines runbook

What each alert means, how urgent it is, and what to do about it.

Every incident closed here needs a root cause and a corrective action — the app enforces it.
If the corrective action is a code change, reference the commit in the RCA so the loop from
incident to engineering change is visible later.

---

## `freshness` — Critical

**Means:** no successful ingestion run for this source in over 26 hours (SLO configurable via
`Reliability:FreshnessSlo`). The message gives the age: "no successful ingestion for 1d 6h (SLO
26h)".

Odds sources are exempt while line polling is `Manual`: a feed that runs only when someone
presses **Pull lines** is idle between presses, not stale (`Reliability:OddsOnDemand`, set from
`Ingestion:LinePolling:Mode` rather than by hand). The choice made under **Ops → Scanning**
outranks the configured mode, here and in the scheduler.

**Urgency:** real. Every downstream number — current lines, CLV resolution, settlement — is
working from stale data, and CLV in particular is *unrecoverable* if the close is missed: once
a game starts, the closing price that was never captured cannot be backfilled.

**Triage**
1. **Runs** window, filter to the source. Is it failing, or not running at all?
2. Failing → read the error on the most recent run.
   - `HttpRequestException` / 5xx → provider outage. Check the provider's status page. Usually
     resolves itself; the circuit breaker will re-close automatically.
   - `401` / `403` → the API key expired or was revoked. Replace it in configuration.
   - `429` → rate limited. Check whether the budget guard should have caught this; if the
     provider's real limit is lower than the configured ceiling, correct the `Source` row.
3. Not running at all → is the scheduler alive? Look for "Ingestion scheduler started" in the
   logs. If the host restarted and the schedule has drifted, close the gap by hand from the
   Board's **Pull data** menu (**Today's games** and **Results owed**, or with ESPN off
   **Fixtures**, which is free, and **Pull scores**, which spends credits; **Pull lines** for an
   odds source, which also spends credits). Odds are pulled only on request unless
   **Ops → Scanning** is Automatic (`Ingestion:LinePolling:Mode` `Scheduled`), so a quiet odds
   source on request is expected, not a fault. "another host leads" in the log means a second host
   holds the schedule and this one is standing by.
4. If the provider is down for an extended period, the platform degrades rather than breaks —
   other sources continue, and this alert auto-resolves on the next success.

---

## `success_rate` — Warn

**Means:** fewer than 95% of this source's runs succeeded over the trailing 7 days, across at
least 3 runs. `Partial` runs count as failures (see
[ADR 0003](../adr/0003-two-kinds-of-zero.md)).

**Urgency:** investigate the same day. Data is still arriving, but something is intermittently
wrong and it usually degrades further.

**Triage**
1. Look for a pattern in the failures in the Runs window — every run, or one sport?
   One time of day? A single sport failing usually means a sport-key mapping is wrong after a
   provider change.
2. A mix of `Partial` runs means the provider is returning empty payloads intermittently — go
   to the `volume_anomaly` steps below.
3. Timeouts under load → consider raising the per-attempt timeout, but check first whether the
   provider is simply slow at a particular hour.

---

## `volume_anomaly` — Warn

**Means:** the last 24 hours' row count is below 50% of the trailing 7-day median. A source that
ran on half of those days or fewer is not judged.

**Urgency:** this is the alert that matters most. It is the only signal for a provider that
changed its schema and is now returning `HTTP 200` with data we no longer parse. Everything
looks green except this.

**Triage**
1. Call the provider endpoint by hand and compare the JSON against the adapter's expectations.
2. Compare against the recorded fixtures in `tests/XLines.Tests/Fixtures/`. If the shape has
   changed, **record the new payload as a fixture first**, then fix the parser — that way the
   regression is pinned before the fix.
3. Check whether it is genuinely a light slate. Mid-week in the off-season is a real cause, and
   the honest response is to note it in the incident and resolve it as a false positive rather
   than to weaken the threshold.
4. If it is real schema drift, the corrective action usually belongs in the adapter's
   normalisation layer, not in the calling code.

---

## `budget_pressure` — Info, then Warn

**Means:** a provider is at or above 80% of its configured free-tier ceiling
(`Reliability:BudgetWarnThreshold`). The alert escalates in place rather than opening a second one:

| Utilisation | Severity | What it means |
|---|---|---|
| ≥ 80% | `Info` | Tight, but nothing has stopped. The lever is scheduling. |
| ≥ 100% | `Warn` | Spent. `CreditBudgetGuard` is refusing runs and data has stopped arriving. |

Unmetered providers never raise this. A source with no declared ceiling has *undefined*
utilisation, not comfortable utilisation, and reporting it as 0% would be a claim we cannot make.

**Urgency:** at `Info`, none immediately — but ignoring it means either dropped runs or a bill. At
`Warn` it has already become a freshness problem waiting to be noticed, because refused runs write
no rows.

**Triage**
1. The alert message names the dimension under pressure and the numbers behind it — hourly
   requests, daily requests, or monthly credits. Start there rather than guessing.
2. Credits, on The Odds API → each call costs `markets × regions`. Reduce the market list or
   the polling frequency rather than adding regions.
3. Consider whether the intraday movement window (`Ingestion:MovementWindow`, default 36h) is
   wider than it needs to be. Narrowing it is the cheapest lever.

---

## `unfinished_games` — Warn

**Means:** games in an enabled sport started more than 12 hours ago
(`Reliability:StuckGameAfter`) and are neither final nor postponed, within the last 45 days
(`Reliability:DataQualityLookback`). The message names each sport, the count, and the earliest.

**Urgency:** same day. Settlement grades only final games, so any bet on one waits; and the
results sweep, which runs from four hours after a start, has already had eight hours to heal it
and has not.

**Triage**
1. Was a host down? **Runs**, filter to `espn:results`. A gap in the runs is an outage; the
   sweep heals it on its own once the host is back, as long as the games are inside
   `Ingestion:GamePasses:ResultsLookback`.
2. Runs present but the games still open → the sweep is asking ESPN for a day that does not
   list them. Every date is the league's (US Eastern, `LeagueClock`); check the game's start
   against the scoreboard for that date by hand. The sweep looks three days either side for an NFL
   game the league moved, and calls off a UFC bout that its finished card no longer lists.
3. A game ESPN itself shows as suspended or delayed is waiting on the league, not on us. Note it
   and let it resolve when the game is resumed or called.
4. Outside the lookback → run the backfill from **History**; the sweep will not reach it.
5. ESPN off → there is no sweep. Finals come from **Pull data → Pull scores** (2 credits a league,
   or nightly when **Ops → Scanning** is Automatic), and The Odds API keeps only the last three
   days: an older game cannot get its final there.

---

## `finals_without_stats` — Warn

**Means:** final games in an enabled sport with no player stat lines — a box score that never
arrived.

**Urgency:** same day. Player and team windows under-count, and nothing downstream says so.

**Triage**
1. Usually the same outage as `unfinished_games`: the score was caught by a slate pass but the
   summary never fetched. The results sweep fetches box scores; a manual **Results owed** pull from
   the Board's pull menu closes it.
2. Persists after a pull → the summary for that game is empty or failed to parse. Fetch it by
   hand; if the shape changed, record it as a fixture first (see `volume_anomaly`).
3. ESPN off → no source supplies box scores, so the rule is not evaluated and an alert raised
   while ESPN was on resolves at the next pass.

---

## `finals_without_close` — Info

**Means:** final games with no closing line from any source — no book market close and no ESPN
reference close.

**Urgency:** low. ESPN occasionally publishes no close for a game, and where no source has one
there is no line; nothing fabricates one. It matters when it is many games at once, which means
the ESPN summary stopped carrying `pickcenter`, or the odds promotion at first pitch stopped.

**Triage**
1. One or two games → leave it; it resolves when the game ages out of the lookback.
2. A whole day or more → compare with `finals_without_stats`. Both at once is a missed summary
   fetch; this alone means the close blocks are missing from the summaries themselves.

---

## Running a drill

You do not have to wait for a real outage to practise this.

1. **Ops → On-call drill**. Where a registered source accepts an injected fault, pick one and a
   failure mode:
   - **Upstream 503** — hard failure, exercises retry and the breaker.
   - **Request timeout** — slow failure.
   - **Empty payload** — the silent one; returns `HTTP 200` and no rows.

   No adapter accepts one today, and the section says so: "No registered source accepts an
   injected fault."
2. **Run the drill**. It runs an ingest and the alert rules.
   **With no fault injected it is a real, metered pull** of the league with the most games still
   to start, so it spends credits like Pull lines does.
3. Watch for an alert, promote it to an incident, work the timeline, then write the RCA and
   resolve it.
4. Set the source back to **Healthy** and confirm the alert auto-resolves on the next
   evaluation.
