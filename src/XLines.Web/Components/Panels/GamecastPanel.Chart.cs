using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Data.Changes;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Components.Desk;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Windowing;

namespace XLines.Web.Components.Panels;

/// <summary>The win probability: the series drawn, their references, the headline and the close named under it.</summary>
public partial class GamecastPanel
{
    // ---- Win probability -----------------------------------------------------------------

    private bool _showCover;
    private bool _showOver;

    // Rebuilt only when the plays or the toggles change, and only while the tab is drawn: DeskChart
    // redraws on a new reference, and a series built over every play for a tab nobody has open is
    // an append's worth of work thrown away (review §2.2).
    private List<ChartSeries<double>> _series = [];
    private string[] _labels = [];

    /// <summary>What the series were last built from: the plays list, the home side's name and the two switches.</summary>
    private (List<GamecastPlay> Plays, string? Home, bool Cover, bool Over)? _seriesOf;

    private void ShowSeries(bool? cover = null, bool? over = null)
    {
        _showCover = cover ?? _showCover;
        _showOver = over ?? _showOver;
        EnsureChart();
    }

    /// <summary>Whether the chart would draw a series: a reading of a line it shows, kept as the plays are merged.</summary>
    private bool HasSeries => _anyWin || (_showCover && _anyCover) || (_showOver && _anyOver);

    /// <summary>The chart's series for the plays held, built once per change of them, from the tab's render.</summary>
    private void EnsureChart()
    {
        var home = _header?.Home.Abbrev;
        if (_seriesOf is { } was && ReferenceEquals(was.Plays, _plays) && was.Home == home
            && was.Cover == _showCover && was.Over == _showOver)
            return;

        _seriesOf = (_plays, home, _showCover, _showOver);
        RebuildChart();
    }

    /// <summary>
    /// The probability line over play sequence, in percent, with its references.
    ///
    /// <para>
    /// A play the provider gave no probability for carries the last real reading forward; a
    /// series with no reading at all is not drawn. Nothing is drawn before a series' first
    /// reading: DeskChart draws no gaps and every series shares the x axis from its first point,
    /// so the chart starts at the first play where every series shown has read. With the cover
    /// and over off, that is the first win reading.
    /// </para>
    ///
    /// <para>
    /// Two flat references, because DeskChart has no reference-line API and is app-neutral: the
    /// home side's pre-game win probability (the first reading the provider gave, at kickoff),
    /// drawn beside the win line; and, while the cover or the over is shown, the even line at 50%
    /// they are read against. The close itself stays named in the caption.
    /// </para>
    /// </summary>
    private void RebuildChart()
    {
        var points = _plays
            .Where(p => p.HomeWinPct is not null || p.SpreadCoverPctHome is not null || p.TotalOverPct is not null)
            .ToList();

        var home = _header?.Home.Abbrev ?? "Home";

        var win = $"{home} win";
        var lines = new List<(string Name, Func<GamecastPlay, double?> Read)> { (win, p => p.HomeWinPct) };
        if (_showCover)
            lines.Add(($"{home} cover", p => p.SpreadCoverPctHome));
        if (_showOver)
            lines.Add(("Over", p => p.TotalOverPct));

        lines.RemoveAll(l => points.All(p => l.Read(p) is null));

        var start = lines.Count == 0 ? 0 : lines.Max(l => points.FindIndex(p => l.Read(p) is not null));
        var shown = points.Skip(start).ToList();

        var series = new List<ChartSeries<double>>();

        foreach (var (name, read) in lines)
        {
            // Carried from the start of the game, so a series whose first reading came before the
            // chart's first point starts from that reading, not from nothing.
            double? carried = null;
            var values = points
                .Select(p => carried = read(p) ?? carried)
                .Skip(start)
                .Select(v => Math.Round(v!.Value * 100, 1))
                .ToArray();

            series.Add(new ChartSeries<double> { Name = name, Data = values });

            if (name == win && PreGameWin() is { } pregame)
                series.Add(Flat($"{home} pre-game", pregame));
        }

        if (lines.Any(l => l.Name != win))
            series.Add(Flat(EvenSeries, 0.5));

        _series = series;
        _labels = shown
            .Select((p, i) => i == 0 || p.Period != shown[i - 1].Period ? (p.Period is { } n ? Periods.Mark(_header?.SportKey, n) : null) ?? string.Empty : string.Empty)
            .ToArray();

        ChartSeries<double> Flat(string name, double value)
            => new() { Name = name, Data = Enumerable.Repeat(Math.Round(value * 100, 1), shown.Count).ToArray() };
    }

    /// <summary>
    /// The home side's chance before a play had moved it: the provider's first reading. The header
    /// carries no pre-game probability of ESPN's own, so this is the honest stand-in; with no
    /// reading there is no line.
    /// </summary>
    private double? PreGameWin() => _plays.FirstOrDefault(p => p.HomeWinPct is not null)?.HomeWinPct;

    /// <summary>"WSH 64% to win", from the last reading.</summary>
    private string? ChartHeadline()
    {
        // As of the play stood on: the reading it left, or the last before it that has one.
        var asOf = AsOf;
        var last = _plays.LastOrDefault(p => p.HomeWinPct is not null && (asOf is null || p.Sequence <= asOf.Sequence))?.HomeWinPct;
        if (last is not { } win || _header is null)
            return null;

        var said = win >= 0.5
            ? $"{_header.Home.Abbrev} {win * 100:0}% to win"
            : $"{_header.Away.Abbrev} {(1 - win) * 100:0}% to win";
        return asOf is null ? said : $"{said}, a{asOf.Words[1..]}";
    }

    /// <summary>
    /// The pre-game market, named under the chart: "Closed PHI -3, total 44.5". The chart draws
    /// the pre-game win probability and the even line as its references (see RebuildChart); the
    /// close is a spread and a total, not a probability, so it is said rather than drawn. The
    /// spread is named for the favourite, as a book prints it. "Priced" before the start, when the number is still the scan.
    /// </summary>
    public static string? CloseCaption(GamecastHeader header)
    {
        if (header.Close is not { } close)
            return null;

        var parts = new List<string>(2);

        if (close.HomeSpread is { } spread)
        {
            parts.Add(spread switch
            {
                < 0 => $"{header.Home.Abbrev} {spread.ToString("0.#", CultureInfo.InvariantCulture)}",
                > 0 => $"{header.Away.Abbrev} -{spread.ToString("0.#", CultureInfo.InvariantCulture)}",
                _ => "pick'em"
            });
        }

        if (close.Total is { } total)
            parts.Add($"total {total.ToString("0.#", CultureInfo.InvariantCulture)}");

        return parts.Count == 0 ? null : $"{(close.IsClosing ? "Closed" : "Priced")} {string.Join(", ", parts)}";
    }
}
