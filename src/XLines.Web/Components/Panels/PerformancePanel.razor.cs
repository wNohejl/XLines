using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MudBlazor;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.Changes;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Components.Desk;
using XLines.Web.Services;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The Performance window's state, its load and the bankroll's one write. The markup is
/// <c>PerformancePanel.razor</c>; how it writes money, rates, markets and a span of dates is
/// <c>PerformancePanel.Text.cs</c>.
/// </summary>
public partial class PerformancePanel : PanelBase
{
    [Inject] private XLines.Web.Services.DeskScopes ScopeFactory { get; set; } = default!;

    /// <summary>The window's clock: the settled-within cut and whether a span leaves this year.</summary>
    [Inject] private TimeProvider Clock { get; set; } = default!;

    protected override IReadOnlySet<string> Watches { get; } = new HashSet<string> { DataTopics.Journal };

    protected override Task RefreshAsync() => LoadAsync();

    private static readonly IReadOnlyList<DeskSwitchOption<int>> Periods =
    [
        new(30, "30d", "Settled in the last 30 days"),
        new(90, "90d", "Settled in the last 90 days"),
        new(365, "1y", "Settled in the last year"),
        new(0, "All", "Every settled bet")
    ];

    private bool _anySettled;
    private PerformanceSummary _summary;
    private decimal _startingBankroll;

    /// <summary>Profit over every settled bet, whatever the filters: what the bankroll moved by.</summary>
    private decimal _netOverall;

    /// <summary>The filters leave some settled bet out.</summary>
    private bool _narrowed;

    /// <summary>
    /// The curve is a bankroll only over every bet. Some of the bets, added to the starting figure,
    /// are a balance the operator never held, so a narrowed curve is their profit from zero.
    /// </summary>
    private bool CurveIsBankroll => _startingBankroll > 0 && !_narrowed;

    private decimal? _bankrollInput;

    /// <summary>Why the last Set did not store, said under the bankroll row.</summary>
    private string? _bankrollError; private double[] _bankroll = [];
    private List<ChartSeries<double>> _bankrollSeries = [];
    private string[] _labels = [];
    private string? _takeaway;

    // Held flat rather than as the dictionaries the analytics return: a grid binds to rows, and
    // rebuilding that list inside the render would hand MudDataGrid a new collection every time,
    // throwing away the sort the operator had just clicked.
    private List<BreakdownRow> _byMarket = [];
    private List<BreakdownRow> _byBook = [];
    private List<BreakdownRow> _bySport = [];
    private List<BasisRow> _byBasis = [];

    private string _beatRate = "—";
    private string _clvNote = "no closes yet";
    private double _avgClv;
    private double? _valueAtClose;
    private string? _valueNote;

    private int _days;
    private string? _sport;
    private int? _season;
    private string? _book;
    private string? _market;
    /// <summary>
    /// Each league with a settled bet, for the sport picker beside "All". With bets in only one
    /// league it still offers it beside All; with none, the picker draws nothing.
    /// </summary>
    private IReadOnlyList<SportChoice> _sports = [];
    private List<int> _seasons = [];
    private List<string> _books = [];
    private List<string> _markets = [];

    /// <summary>The season picker's "All": no season chosen.</summary>
    private const int AllSeasons = 0;

    /// <summary>
    /// "All", then each season with a settled bet by its year, newest first. By the year alone:
    /// the bets span leagues, and a league's label ("2025–26") would name one of them.
    /// </summary>
    private IReadOnlyList<DeskSwitchOption<int>> SeasonChoices =>
        [new(AllSeasons, "All", "Every season"),
         .. _seasons.Select(y => new DeskSwitchOption<int>(y, y.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{y} season"))];

    protected override Task OnInitializedAsync() => LoadAsync();

    private async Task FilterAsync(Action change)
    {
        change();
        await LoadAsync();
    }

    protected override string LoadSubject => "Performance";

    // CLV is the honest signal, so it — not profit — sets this window's state.
    private Task LoadAsync() => WithActivityAsync(ReadAsync,
        () => _summary.SettledCount == 0 ? PulseState.Idle
            : _avgClv > 0 ? PulseState.Healthy
            : PulseState.Warn,
        () => _summary.SettledCount == 0 ? null : _summary.Roi.ToString("P1") + " ROI");

    /// <summary>
    /// The load in flight, cancelled by the next. The base class's generation check kept a
    /// superseded load from saying how the window stood, but not from handing over its figures, so
    /// a slower read under the last filter could land last and paint it under the new one.
    /// </summary>
    private readonly LatestRead _reads = new();

    protected override void OnDispose() => _reads.Cancel();

    /// <summary>
    /// Both reads first, then everything from them at once, and only by the latest load. They go
    /// through one scoped JournalService, one context, so they stay one after another. The token
    /// is taken inside the work so Try again, which repeats it, starts a read of its own.
    /// </summary>
    private async Task ReadAsync()
    {
        var ct = _reads.Next();

        await LatestRead.HandOverAsync(ct, async () =>
        {
            await using var scope = ScopeFactory.CreateAsyncScope();
            var journal = scope.ServiceProvider.GetRequiredService<JournalService>();

            // The pickers come from everything settled, so a filter never hides its own way back.
            var everything = await journal.PerformanceAsync(new PerformanceFilter(), ct);
            return (Everything: everything, Stored: await journal.StartingBankrollAsync(ct));
        },
        read => HandOver(read.Everything, read.Stored));
    }

    /// <summary>What the latest load read, onto the pickers, the figures and the curve at once.</summary>
    private void HandOver(PerformanceSet everything, decimal stored)
    {
        var settled = everything.Ledger.Where(e => e.IsGraded).ToList();
        var now = Clock.GetUtcNow();

        _anySettled = settled.Count > 0;
        // Each enabled league with a settled bet (Sports.Enabled, as every sport picker honours).
        _sports = SportChoice.Of(settled.Select(e => e.Game?.Sport).OfType<Sport>()
            .Where(s => s.Enabled).DistinctBy(s => s.Key).OrderBy(s => s.Key, StringComparer.Ordinal));
        _seasons = settled.Select(e => e.Game?.SeasonYear).OfType<int>().Where(y => y > 0).Distinct().OrderDescending().ToList();
        _books = settled.Select(e => e.Book).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        _markets = settled.Select(e => e.Market).Distinct().Order().ToList();

        // The figures are the same read, narrowed by the journal's own filter in memory. A second
        // trip to the database brought back a subset of what the first already held.
        var set = JournalService.Narrow(everything, new PerformanceFilter(
            _sport, _season, _book, _market, _days == 0 ? null : now.AddDays(-_days)));

        // A refresh must not take a figure out from under someone typing one: the box follows
        // the stored value only while it still shows the stored value.
        if (_bankrollInput is null || _bankrollInput == _startingBankroll)
            _bankrollInput = stored;
        _startingBankroll = stored;

        _summary = PerformanceAnalytics.Summarise(set.Ledger);
        _netOverall = PerformanceAnalytics.Summarise(everything.Ledger).NetProfit;
        _narrowed = set.Ledger.Count(e => e.IsGraded) != settled.Count;

        // Grouped by the name the table shows, not the stored key: "draftkings" and "DraftKings"
        // are one book to the reader (the Book picker already folds them), and a row's label is
        // what a person reads — "Spread", not "spread"; "Parlay", not "parlay". Books go by the
        // desk's one map of names (BookNames), so a book reads the same here as in every window
        // that names one.
        _byMarket = Rows(PerformanceAnalytics.SummariseBy(set.Ledger, e => MarketLabel(e.Market)));
        // Main sportsbooks first in their fixed order, the rest alphabetically, until a heading sorts it
        // (ADR 0033, addendum 2026-11-27).
        _byBook = MainFirst(Rows(PerformanceAnalytics.SummariseBy(set.Ledger, e => BookNames.Display(e.Book))));
        _bySport = Rows(PerformanceAnalytics.SummariseBy(set.Ledger, e => e.Game?.Sport?.Key.ToUpperInvariant() ?? "Mixed / none"));

        var curve = PerformanceAnalytics.BankrollCurve(set.Ledger, CurveIsBankroll ? _startingBankroll : 0m);
        _bankroll = curve.Select(p => (double)p.Cumulative).ToArray();

        // Built once here rather than in the markup: DeskChart rebuilds the plot when the
        // series reference changes, and an expression in the template hands it a new list
        // on every render of the panel.
        _bankrollSeries = [new ChartSeries<double> { Name = CurveIsBankroll ? "Bankroll" : "Profit", Data = _bankroll }];

        // About six dates along the axis, and never the same date twice: a day with several
        // settlements put "Nov 9" under three ticks in a row (HIG audit, 17 November).
        var stride = Math.Max(1, curve.Count / 6);
        string? lastDay = null;
        _labels = curve
            .Select((p, i) =>
            {
                if (i % stride != 0)
                    return string.Empty;

                var day = DisplayTime.Day(p.At);
                if (day == lastDay)
                    return string.Empty;

                lastDay = day;
                return day;
            })
            .ToArray();

        // The span is said in the sentence under the plot as well as on its axis, so the reader
        // has the dates whatever the axis manages to draw at this width.
        _takeaway = curve.Count < 2
            ? null
            : $"{(CurveIsBankroll ? "The bankroll after each bet" : "Cumulative profit after each bet")}, "
              + $"in the order they settled, {Span(curve[0].At, curve[^1].At, now)}.";

        ReadClv(set.Selections);
    }

    /// <summary>
    /// Beat-the-close over every selection with a close — straight bets and parlay legs alike —
    /// and the average price edge only where the close was at the same number, because a price at
    /// -2.5 against one at -1.5 is not a price difference.
    /// </summary>
    private void ReadClv(IReadOnlyList<JournalEntry> selections)
    {
        _beatRate = "—";
        _clvNote = "no closes yet";
        _avgClv = 0;

        var readings = selections
            .Select(e => (Entry: e, Clv: PerformanceAnalytics.ComputeClv(e)))
            .Where(x => x.Clv is not null)
            .Select(x => (x.Entry, Clv: x.Clv!.Value))
            .ToList();

        if (readings.Count > 0)
        {
            _beatRate = ((double)readings.Count(r => r.Clv.BeatClose) / readings.Count).ToString("P0");

            var same = readings.Where(r => r.Clv.SameNumber).ToList();
            _avgClv = same.Count > 0 ? same.Average(r => r.Clv.CentsPercent) : 0;
            _clvNote = same.Count > 0
                ? $"avg {_avgClv:+0.00;−0.00}% at the same number"
                : $"{readings.Count:N0} read in points";
        }

        var value = PerformanceAnalytics.ValueAtClose(selections);
        _valueAtClose = value?.Rate;
        _valueNote = value is { } v
            ? $"{OddsText.Signed(v.Expected)} expected over {v.Bets:N0} of {readings.Count:N0} bets"
            : null;

        // Split by what the fair close was read from, so a headline carried by consensus closes
        // can be told from one Pinnacle stands behind. Every selection is listed, the ones with
        // no fair close included: how many there are is itself the reading.
        _byFairBasis = selections
            .GroupBy(PerformanceAnalytics.FairBasis)
            .Select(g => new FairBasisRow(g.Key, g.Count(), PerformanceAnalytics.ValueAtClose(g)))
            .OrderBy(r => r.Basis switch { "Pinnacle" => 0, "Consensus" => 1, _ => 2 })
            .ToList();

        _byBasis = selections
            .GroupBy(PerformanceAnalytics.ClvBasis)
            .Select(g =>
            {
                var clvs = g.Select(e => PerformanceAnalytics.ComputeClv(e)).OfType<ClvResult>().ToList();
                var beat = clvs.Count == 0 ? (double?)null : (double)clvs.Count(c => c.BeatClose) / clvs.Count;
                var average = g.Key switch
                {
                    "No close" => "—",
                    "Line moved" when clvs.Count > 0 => $"{clvs.Average(c => (double)(c.PointsGained ?? 0)):+0.0;−0.0} pts",
                    _ when clvs.Count > 0 => $"{clvs.Average(c => c.CentsPercent):+0.00;−0.00}%",
                    _ => "—"
                };

                return new BasisRow(g.Key, g.Count(), beat, average);
            })
            .OrderByDescending(r => r.Count)
            .ToList();
    }

    private async Task SaveBankrollAsync()
    {
        try
        {
            await using var scope = ScopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<JournalService>()
                .SetStartingBankrollAsync(Math.Max(0, _bankrollInput ?? 0));
            _bankrollError = null;
        }
        catch (Exception ex)
        {
            // The figure stays in the field and Set stays live, so the operator presses it again.
            Log.LogError(ex, "The starting bankroll was not saved");
            _bankrollError = "The bankroll was not saved. Try again.";
            return;
        }

        // The read reports its own failure as the window's PanelLoadFailure, so it sits outside the catch.
        await LoadAsync();
    }

    /// <summary>
    /// The record under the win rate, in words: "12 won, 8 lost", with the pushes only when
    /// there were any. It was "12 W · 8 L · 0 P", three abbreviations joined by middle dots.
    /// </summary>
    private string WonLost
        => $"{_summary.Wins:N0} won, {_summary.Losses:N0} lost"
           + (_summary.Pushes > 0 ? $", {_summary.Pushes:N0} pushed" : "");

    private static DeskState Sign(decimal value)
        => value > 0 ? DeskState.Positive : value < 0 ? DeskState.Negative : DeskState.Neutral;

    /// <summary>The By book rows as every list of books leads: main sportsbooks first, the rest by name.</summary>
    private static List<BreakdownRow> MainFirst(List<BreakdownRow> rows)
        => BookNames.MainFirst(rows.Select(r => r.Label)).Select(l => rows.First(r => r.Label == l)).ToList();

    private static List<BreakdownRow> Rows(IReadOnlyDictionary<string, PerformanceSummary> data)
        => data.Select(kv => new BreakdownRow(kv.Key, kv.Value)).ToList();


    /// <summary>One breakdown line, by its display name. Flattened because a grid sorts rows.</summary>
    private sealed record BreakdownRow(string Label, PerformanceSummary Summary);

    private sealed record BasisRow(string Basis, int Count, double? BeatRate, string Average);

    private sealed record FairBasisRow(string Basis, int Count, ValueReading? Value);

    private List<FairBasisRow> _byFairBasis = [];
}
