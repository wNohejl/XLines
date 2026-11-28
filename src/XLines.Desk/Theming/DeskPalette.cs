namespace XLines.Desk.Theming;

/// <summary>
/// The colours of one token block that have to exist in C# as well as in CSS.
///
/// <para>
/// Not every token — only the ones MudBlazor derives from (it turns each palette entry into
/// <c>-rgb</c>, <c>-hover</c>, <c>-darken</c> and <c>-lighten</c>, which CSS cannot) and the
/// ones a chart needs resolved, because MudChart writes colours into SVG attributes where a
/// <c>var()</c> does not resolve. Everything else — washes, materials, shadows — lives only in
/// the stylesheet. Each property names the custom property it mirrors, and DeskThemeTests holds
/// every palette to its block value for value.
/// </para>
/// </summary>
public sealed record DeskPalette
{
    /// <summary>Which of MudBlazor's two palette slots this belongs in, and what <c>color-scheme</c> the block declares.</summary>
    public required bool IsDark { get; init; }

    /// <summary><c>--surface-0</c>: the ground everything sits on.</summary>
    public required string Surface0 { get; init; }

    /// <summary><c>--surface-1</c>: panel and window body.</summary>
    public required string Surface1 { get; init; }

    /// <summary><c>--surface-2</c>: title bars, raised rows, resting controls.</summary>
    public required string Surface2 { get; init; }

    /// <summary><c>--surface-3</c>: hover fills, pressed states.</summary>
    public required string Surface3 { get; init; }

    /// <summary><c>--text-primary</c>.</summary>
    public required string TextPrimary { get; init; }

    /// <summary><c>--text-secondary</c>. Clears AA over <see cref="Surface1"/> in every block.</summary>
    public required string TextSecondary { get; init; }

    /// <summary><c>--text-tertiary</c>. Below AA over <see cref="Surface1"/> in every block, on purpose.</summary>
    public required string TextTertiary { get; init; }

    /// <summary><c>--accent</c>: interactivity, focus, selection — nothing else.</summary>
    public required string Accent { get; init; }

    /// <summary><c>--accent-hover</c>: lighter on a dark ground, deeper on a light one.</summary>
    public required string AccentHover { get; init; }

    /// <summary><c>--on-accent</c>: the ink on a filled accent control.</summary>
    public required string OnAccent { get; init; }

    /// <summary><c>--state-positive</c>.</summary>
    public required string StatePositive { get; init; }

    /// <summary><c>--state-negative</c>.</summary>
    public required string StateNegative { get; init; }

    /// <summary><c>--state-warning</c>.</summary>
    public required string StateWarning { get; init; }

    /// <summary>
    /// <c>--state-positive-ink</c>: the positive state as text reads it, and what a chart draws a
    /// positive series in wherever <see cref="StatePositive"/> sits under 3:1 on <see cref="Surface1"/>.
    /// </summary>
    public required string StatePositiveInk { get; init; }

    /// <summary><c>--state-warning-ink</c>, as <see cref="StatePositiveInk"/> is to its fill.</summary>
    public required string StateWarningInk { get; init; }

    /// <summary><c>--state-negative-ink</c>, as <see cref="StatePositiveInk"/> is to its fill.</summary>
    public required string StateNegativeInk { get; init; }

    /// <summary><c>--accent-ink</c>, as <see cref="StatePositiveInk"/> is to its fill.</summary>
    public required string AccentInk { get; init; }

    /// <summary><c>--separator</c>.</summary>
    public required string Separator { get; init; }

    /// <summary><c>--chart-neutral</c>: opaque, so a series stays one colour over gridlines.</summary>
    public required string ChartNeutral { get; init; }

    /// <summary><c>--chart-neutral-dim</c>: the quieter neutral, which moves toward the plot background.</summary>
    public required string ChartNeutralDim { get; init; }

    /// <summary>
    /// The modal scrim. It has no CSS token: MudBlazor paints <c>.mud-overlay-scrim</c> straight
    /// from its palette, so this is the only place it can be set. Dark grounds dim with more of
    /// their own near-black; light ones with neutral ink, because a scrim subtracts attention and
    /// on any ground that means going darker.
    /// </summary>
    public required string Overlay { get; init; }

    /// <summary>
    /// This palette wearing a chosen accent: the fill, its hover and the ink replaced, everything
    /// else kept. Only those cross into C#, for the reason the type gives — MudBlazor derives from
    /// the fill and hover and a chart draws with the fill or the ink; the press and washes live in
    /// the stylesheet.
    /// <c>--on-accent</c> stays as it is: macOS puts white on every accent it offers, and a filled
    /// key's label is large and bold enough to be found on the paler ones (teal, graphite) where
    /// body text would not be. The ink follows the chosen hue — the accent's own where it carries
    /// one, else its fill, which then already clears 3:1 — never the family's, which would draw a
    /// chart's accent series in a hue the desk is not wearing.
    /// </summary>
    public DeskPalette WithAccent(AccentPalette accent)
        => this with { Accent = accent.Accent, AccentHover = accent.Hover, AccentInk = accent.Ink ?? accent.Accent };
}

/// <summary>
/// Every palette the desk ships, one per token block. The blocks themselves are in
/// <c>wwwroot/css/desk.css</c> (Standard) and <c>wwwroot/css/themes.css</c> (the rest), and the
/// values here are copied from them, formatted identically, so a reader can diff the two by eye.
/// </summary>
public static partial class DeskPalettes
{
    public static DeskPalette AppleDark { get; } = new()
    {
        IsDark = true,
        Surface0 = DeskTheme.Surface0,
        Surface1 = DeskTheme.Surface1,
        Surface2 = DeskTheme.Surface2,
        Surface3 = DeskTheme.Surface3,
        TextPrimary = DeskTheme.TextPrimary,
        TextSecondary = DeskTheme.TextSecondary,
        TextTertiary = DeskTheme.TextTertiary,
        Accent = DeskTheme.Accent,
        AccentHover = DeskTheme.AccentHover,
        OnAccent = DeskTheme.OnAccent,
        StatePositive = DeskTheme.StatePositive,
        StateNegative = DeskTheme.StateNegative,
        StateWarning = DeskTheme.StateWarning,
        StatePositiveInk = DeskTheme.StatePositiveInk,
        StateWarningInk = DeskTheme.StateWarningInk,
        StateNegativeInk = DeskTheme.StateNegativeInk,
        AccentInk = DeskTheme.AccentInk,
        Separator = DeskTheme.Separator,
        ChartNeutral = DeskTheme.ChartNeutral,
        ChartNeutralDim = DeskTheme.ChartNeutralDim,
        Overlay = DeskTheme.Overlay
    };

    public static DeskPalette AppleLight { get; } = new()
    {
        IsDark = false,
        Surface0 = DeskTheme.LightSurface0,
        Surface1 = DeskTheme.LightSurface1,
        Surface2 = DeskTheme.LightSurface2,
        Surface3 = DeskTheme.LightSurface3,
        TextPrimary = DeskTheme.LightTextPrimary,
        TextSecondary = DeskTheme.LightTextSecondary,
        TextTertiary = DeskTheme.LightTextTertiary,
        Accent = DeskTheme.LightAccent,
        AccentHover = DeskTheme.LightAccentHover,
        OnAccent = DeskTheme.LightOnAccent,
        StatePositive = DeskTheme.LightStatePositive,
        StateNegative = DeskTheme.LightStateNegative,
        StateWarning = DeskTheme.LightStateWarning,
        StatePositiveInk = DeskTheme.LightStatePositiveInk,
        StateWarningInk = DeskTheme.LightStateWarningInk,
        StateNegativeInk = DeskTheme.LightStateNegativeInk,
        AccentInk = DeskTheme.LightAccentInk,
        Separator = DeskTheme.LightSeparator,
        ChartNeutral = DeskTheme.LightChartNeutral,
        ChartNeutralDim = DeskTheme.LightChartNeutralDim,
        Overlay = DeskTheme.LightOverlay
    };

    // ---- Nord -----------------------------------------------------------------
    // Polar Night by night, Snow Storm by day. The dark accent is Frost (nord8), pale enough that
    // a filled control takes dark ink; the light accent steps down to nord10 so white ink reads.

    public static DeskPalette NordDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#2B303B",
        Surface1 = "#2E3440",
        Surface2 = "#3B4252",
        Surface3 = "#434C5E",
        TextPrimary = "rgba(236, 239, 244, .92)",
        TextSecondary = "rgba(236, 239, 244, .69)",
        TextTertiary = "rgba(236, 239, 244, .30)",
        Accent = "#88C0D0",
        AccentHover = "#A3D0DC",
        OnAccent = "#2E3440",
        StatePositive = "#A3BE8C",
        StateNegative = "#CF888F",
        StateWarning = "#EBCB8B",
        StatePositiveInk = "#A4BF8E",
        StateWarningInk = "#EBCB8B",
        StateNegativeInk = "#E1A6AA",
        AccentInk = "#9DCAD8",
        Separator = "rgba(236, 239, 244, .10)",
        ChartNeutral = "#7B88A1",
        ChartNeutralDim = "#4C566A",
        Overlay = "rgba(43, 48, 59, .66)"
    };

    public static DeskPalette NordLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#E5E9F0",
        Surface1 = "#F4F6F9",
        Surface2 = "#D8DEE9",
        Surface3 = "#C8D0DD",
        TextPrimary = "rgba(46, 52, 64, .92)",
        TextSecondary = "rgba(46, 52, 64, .76)",
        TextTertiary = "rgba(46, 52, 64, .34)",
        Accent = "#57779F",
        AccentHover = "#527096",
        OnAccent = "#FFFFFF",
        StatePositive = "#7A9A5E",
        StateNegative = "#B45C64",
        StateWarning = "#D08770",
        StatePositiveInk = "#4E683B",
        StateWarningInk = "#8D513E",
        StateNegativeInk = "#974851",
        AccentInk = "#45618A",
        Separator = "rgba(46, 52, 64, .12)",
        ChartNeutral = "#7B88A1",
        ChartNeutralDim = "#A5AFC0",
        Overlay = "rgba(46, 52, 64, .30)"
    };

    // ---- Solarized ------------------------------------------------------------
    // The accents are Schoonover's and do not move between modes — that is the palette's own
    // premise. Only the ground and the ink swap, base03/base02 for base3/base2.

    public static DeskPalette SolarizedDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#00212B",
        Surface1 = "#002B36",
        Surface2 = "#073642",
        Surface3 = "#0D4250",
        TextPrimary = "rgba(238, 232, 213, .90)",
        TextSecondary = "rgba(238, 232, 213, .63)",
        TextTertiary = "rgba(238, 232, 213, .30)",
        Accent = "#2075B1",
        AccentHover = "#217AB9",
        OnAccent = "#FFFFFF",
        StatePositive = "#859900",
        StateNegative = "#DC322F",
        StateWarning = "#B58900",
        StatePositiveInk = "#98A927",
        StateWarningInk = "#BF9A25",
        StateNegativeInk = "#F3726F",
        AccentInk = "#63ACDD",
        Separator = "rgba(238, 232, 213, .10)",
        ChartNeutral = "#839496",
        ChartNeutralDim = "#586E75",
        Overlay = "rgba(0, 33, 43, .66)"
    };

    public static DeskPalette SolarizedLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#EEE8D5",
        Surface1 = "#FDF6E3",
        Surface2 = "#E6DFC8",
        Surface3 = "#D9D1B8",
        TextPrimary = "rgba(7, 54, 66, .92)",
        TextSecondary = "rgba(7, 54, 66, .74)",
        TextTertiary = "rgba(7, 54, 66, .32)",
        Accent = "#217AB9",
        AccentHover = "#1F73AD",
        OnAccent = "#FFFFFF",
        StatePositive = "#859900",
        StateNegative = "#DC322F",
        StateWarning = "#B58900",
        StatePositiveInk = "#5A6800",
        StateWarningInk = "#7C5D00",
        StateNegativeInk = "#B8201D",
        AccentInk = "#186292",
        Separator = "rgba(7, 54, 66, .12)",
        ChartNeutral = "#93A1A1",
        ChartNeutralDim = "#BFC6BE",
        Overlay = "rgba(0, 43, 54, .28)"
    };

    // ---- Rosé Pine ------------------------------------------------------------
    // Main by night, Dawn by day. The palette has no green, so "positive" is Foam — the colour
    // Rosé Pine itself gives to success — and the accent is Iris in both.

    public static DeskPalette RosePineDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#191724",
        Surface1 = "#1F1D2E",
        Surface2 = "#26233A",
        Surface3 = "#33304A",
        TextPrimary = "rgba(224, 222, 244, .92)",
        TextSecondary = "rgba(224, 222, 244, .62)",
        TextTertiary = "rgba(224, 222, 244, .32)",
        Accent = "#C4A7E7",
        AccentHover = "#D3BCEE",
        OnAccent = "#191724",
        StatePositive = "#9CCFD8",
        StateNegative = "#EB6F92",
        StateWarning = "#F6C177",
        StatePositiveInk = "#9CCFD8",
        StateWarningInk = "#F6C177",
        StateNegativeInk = "#EB7194",
        AccentInk = "#C4A7E7",
        Separator = "rgba(224, 222, 244, .10)",
        ChartNeutral = "#908CAA",
        ChartNeutralDim = "#6E6A86",
        Overlay = "rgba(25, 23, 36, .66)"
    };

    public static DeskPalette RosePineLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#F2E9E1",
        Surface1 = "#FFFAF3",
        Surface2 = "#EBE2D9",
        Surface3 = "#DFDAD9",
        TextPrimary = "rgba(87, 82, 121, 1)",
        TextSecondary = "rgba(87, 82, 121, .93)",
        TextTertiary = "rgba(87, 82, 121, .40)",
        Accent = "#806D96",
        AccentHover = "#79668E",
        OnAccent = "#FFFFFF",
        StatePositive = "#56949F",
        StateNegative = "#AC5F75",
        StateWarning = "#EA9D34",
        StatePositiveInk = "#286983",
        StateWarningInk = "#8C5812",
        StateNegativeInk = "#984C62",
        AccentInk = "#6A5786",
        Separator = "rgba(87, 82, 121, .14)",
        ChartNeutral = "#9893A5",
        ChartNeutralDim = "#CECACD",
        Overlay = "rgba(87, 82, 121, .28)"
    };

    // ---- Catppuccin -----------------------------------------------------------
    // Mocha by night, Latte by day. Mauve, the palette's signature, is the accent in both: pale
    // on Mocha, where a filled control takes base as ink, and deep enough on Latte for white.

    public static DeskPalette CatppuccinDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#181825",
        Surface1 = "#1E1E2E",
        Surface2 = "#313244",
        Surface3 = "#3B3C4F",
        TextPrimary = "rgba(205, 214, 244, .92)",
        TextSecondary = "rgba(205, 214, 244, .70)",
        TextTertiary = "rgba(205, 214, 244, .30)",
        Accent = "#CBA6F7",
        AccentHover = "#D3B3F8",
        OnAccent = "#1E1E2E",
        StatePositive = "#A6E3A1",
        StateNegative = "#F38BA8",
        StateWarning = "#F9E2AF",
        StatePositiveInk = "#A6E3A1",
        StateWarningInk = "#F9E2AF",
        StateNegativeInk = "#F38BA8",
        AccentInk = "#CBA6F7",
        Separator = "rgba(205, 214, 244, .10)",
        ChartNeutral = "#7F849C",
        ChartNeutralDim = "#585B70",
        Overlay = "rgba(24, 24, 37, .66)"
    };

    public static DeskPalette CatppuccinLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#E6E9EF",
        Surface1 = "#EFF1F5",
        Surface2 = "#DCE0E8",
        Surface3 = "#CCD0DA",
        TextPrimary = "rgba(76, 79, 105, 1)",
        TextSecondary = "rgba(76, 79, 105, .93)",
        TextTertiary = "rgba(76, 79, 105, .40)",
        Accent = "#8839EF",
        AccentHover = "#8136E3",
        OnAccent = "#FFFFFF",
        StatePositive = "#40A02B",
        StateNegative = "#D20F39",
        StateWarning = "#DF8E1D",
        StatePositiveInk = "#2D701E",
        StateWarningInk = "#885712",
        StateNegativeInk = "#B90D32",
        AccentInk = "#7337C6",
        Separator = "rgba(76, 79, 105, .12)",
        ChartNeutral = "#8C8FA1",
        ChartNeutralDim = "#BCC0CC",
        Overlay = "rgba(76, 79, 105, .30)"
    };
}
