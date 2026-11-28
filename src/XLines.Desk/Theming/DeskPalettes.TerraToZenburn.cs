namespace XLines.Desk.Theming;

// DeskPalettes continued, in the order of the blocks in themes.css: Terra through Zenburn.
public static partial class DeskPalettes
{
    // ---- Terra --------------------------------------------------------------------
    // Muted earth: umber and charcoal-olive by night, limestone and sand by day, terracotta keys with a sand label.

    public static DeskPalette TerraDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#141411",
        Surface1 = "#1B1A16",
        Surface2 = "#24231D",
        Surface3 = "#2E2C25",
        TextPrimary = "rgba(230, 222, 204, .90)",
        TextSecondary = "rgba(230, 222, 204, .63)",
        TextTertiary = "rgba(230, 222, 204, .30)",
        Accent = "#955439",
        AccentHover = "#9A583C",
        OnAccent = "#F5EFE3",
        StatePositive = "#8E9E5E",
        StateNegative = "#A84A55",
        StateWarning = "#C4A050",
        StatePositiveInk = "#A0B06E",
        StateWarningInk = "#CFAE63",
        StateNegativeInk = "#D98A92",
        AccentInk = "#D8977A",
        Separator = "rgba(230, 222, 204, .10)",
        ChartNeutral = "#857D6C",
        ChartNeutralDim = "#4F4B40",
        Overlay = "rgba(20, 20, 17, .66)"
    };

    public static DeskPalette TerraLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#E4DED1",
        Surface1 = "#F3F0E8",
        Surface2 = "#E7E2D6",
        Surface3 = "#DAD3C4",
        TextPrimary = "rgba(46, 44, 36, .92)",
        TextSecondary = "rgba(46, 44, 36, .75)",
        TextTertiary = "rgba(46, 44, 36, .34)",
        Accent = "#9C5236",
        AccentHover = "#8E4A31",
        OnAccent = "#FBF8F1",
        StatePositive = "#66763A",
        StateNegative = "#A13D48",
        StateWarning = "#9A6D18",
        StatePositiveInk = "#535F2E",
        StateWarningInk = "#7A5610",
        StateNegativeInk = "#8E3540",
        AccentInk = "#80432C",
        Separator = "rgba(46, 44, 36, .12)",
        ChartNeutral = "#8A8272",
        ChartNeutralDim = "#BFB7A6",
        Overlay = "rgba(46, 44, 36, .28)"
    };

    // ---- Everforest ---------------------------------------------------------------
    // sainnhe's Everforest at medium contrast both ways. The accent is the palette's blue: #7FBBB3 by
    // night, taking bg0 as ink, and the light variant's #3A94C5 deepened by day until white reads.

    public static DeskPalette EverforestDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#232A2E",
        Surface1 = "#2D353B",
        Surface2 = "#343F44",
        Surface3 = "#39444A",
        TextPrimary = "rgba(211, 198, 170, 1)",
        TextSecondary = "rgba(211, 198, 170, .82)",
        TextTertiary = "rgba(211, 198, 170, .32)",
        Accent = "#7FBBB3",
        AccentHover = "#8CC2BB",
        OnAccent = "#2D353B",
        StatePositive = "#A7C080",
        StateNegative = "#E67F81",
        StateWarning = "#DBBC7F",
        StatePositiveInk = "#A7C080",
        StateWarningInk = "#DBBC7F",
        StateNegativeInk = "#EC9C9D",
        AccentInk = "#A2CEC8",
        Separator = "rgba(211, 198, 170, .10)",
        ChartNeutral = "#859289",
        ChartNeutralDim = "#56635F",
        Overlay = "rgba(35, 42, 46, .66)"
    };

    public static DeskPalette EverforestLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#EFEBD4",
        Surface1 = "#FDF6E3",
        Surface2 = "#E6E2CC",
        Surface3 = "#E0DCC7",
        TextPrimary = "rgba(74, 85, 92, 1)",
        TextSecondary = "rgba(74, 85, 92, .91)",
        TextTertiary = "rgba(74, 85, 92, .40)",
        Accent = "#327E99",
        AccentHover = "#2E758E",
        OnAccent = "#FFFFFF",
        StatePositive = "#8DA101",
        StateNegative = "#CD4644",
        StateWarning = "#DFA000",
        StatePositiveInk = "#5D6A01",
        StateWarningInk = "#815D00",
        StateNegativeInk = "#AF3C3A",
        AccentInk = "#29677D",
        Separator = "rgba(74, 85, 92, .12)",
        ChartNeutral = "#829181",
        ChartNeutralDim = "#BDC3AF",
        Overlay = "rgba(74, 85, 92, .30)"
    };

    // ---- Kanagawa -----------------------------------------------------------------
    // rebelot's Kanagawa: Wave by night, Lotus by day. The accent is crystalBlue by night, taking sumiInk3 as ink,
    // and lotusBlue4 by day, deep enough for white.

    public static DeskPalette KanagawaDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#16161D",
        Surface1 = "#1F1F28",
        Surface2 = "#2A2A37",
        Surface3 = "#363646",
        TextPrimary = "rgba(220, 215, 186, .92)",
        TextSecondary = "rgba(220, 215, 186, .67)",
        TextTertiary = "rgba(220, 215, 186, .30)",
        Accent = "#7E9CD8",
        AccentHover = "#8BA6DC",
        OnAccent = "#1F1F28",
        StatePositive = "#98BB6C",
        StateNegative = "#E46876",
        StateWarning = "#FF9E3B",
        StatePositiveInk = "#98BB6C",
        StateWarningInk = "#FF9E3B",
        StateNegativeInk = "#E77683",
        AccentInk = "#8FA9DD",
        Separator = "rgba(220, 215, 186, .10)",
        ChartNeutral = "#727169",
        ChartNeutralDim = "#54546D",
        Overlay = "rgba(22, 22, 29, .66)"
    };

    public static DeskPalette KanagawaLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#E5DDB0",
        Surface1 = "#F2ECBC",
        Surface2 = "#E7DBA0",
        Surface3 = "#E4D794",
        TextPrimary = "rgba(84, 84, 100, 1)",
        TextSecondary = "rgba(84, 84, 100, .98)",
        TextTertiary = "rgba(84, 84, 100, .40)",
        Accent = "#4D699B",
        AccentHover = "#486290",
        OnAccent = "#FFFFFF",
        StatePositive = "#6F894E",
        StateNegative = "#C84053",
        StateWarning = "#E98A00",
        StatePositiveInk = "#52653A",
        StateWarningInk = "#895100",
        StateNegativeInk = "#A83646",
        AccentInk = "#405781",
        Separator = "rgba(84, 84, 100, .12)",
        ChartNeutral = "#8A8980",
        ChartNeutralDim = "#A09CAC",
        Overlay = "rgba(84, 84, 100, .30)"
    };

    // ---- One ----------------------------------------------------------------------
    // Atom's One: One Dark by night, One Light by day. The accent is the syntax blue in both: #61AFEF by night,
    // taking the bg as ink, and One Light's #4078F2 deepened a step by day so white reads.

    public static DeskPalette OneDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#21252B",
        Surface1 = "#282C34",
        Surface2 = "#2C313C",
        Surface3 = "#3E4451",
        TextPrimary = "rgba(203, 208, 216, .92)",
        TextSecondary = "rgba(203, 208, 216, .79)",
        TextTertiary = "rgba(203, 208, 216, .32)",
        Accent = "#61AFEF",
        AccentHover = "#71B7F1",
        OnAccent = "#282C34",
        StatePositive = "#98C379",
        StateNegative = "#E1717A",
        StateWarning = "#E5C07B",
        StatePositiveInk = "#98C379",
        StateWarningInk = "#E5C07B",
        StateNegativeInk = "#E78C93",
        AccentInk = "#82C0F2",
        Separator = "rgba(203, 208, 216, .10)",
        ChartNeutral = "#828997",
        ChartNeutralDim = "#5C6370",
        Overlay = "rgba(33, 37, 43, .66)"
    };

    public static DeskPalette OneLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#EAEAEB",
        Surface1 = "#FAFAFA",
        Surface2 = "#E5E5E6",
        Surface3 = "#DBDBDC",
        TextPrimary = "rgba(56, 58, 66, .94)",
        TextSecondary = "rgba(56, 58, 66, .77)",
        TextTertiary = "rgba(56, 58, 66, .34)",
        Accent = "#3870E2",
        AccentHover = "#3468D2",
        OnAccent = "#FFFFFF",
        StatePositive = "#50A14F",
        StateNegative = "#CA1243",
        StateWarning = "#C18401",
        StatePositiveInk = "#397238",
        StateWarningInk = "#885D01",
        StateNegativeInk = "#C71242",
        AccentInk = "#2E5BB8",
        Separator = "rgba(56, 58, 66, .12)",
        ChartNeutral = "#A0A1A7",
        ChartNeutralDim = "#C8C8CA",
        Overlay = "rgba(56, 58, 66, .30)"
    };

    // ---- Monokai ------------------------------------------------------------------
    // Wimer Hazenberg's Monokai, as TextMate and Sublime Text ship it; it publishes no light variant, so the light desk
    // turns it over — fg is the paper, bg the ink — with each hue deepened until it reads. The accent is the cyan in both.

    public static DeskPalette MonokaiDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#1E1F1C",
        Surface1 = "#272822",
        Surface2 = "#3E3D32",
        Surface3 = "#49483E",
        TextPrimary = "rgba(248, 248, 242, .92)",
        TextSecondary = "rgba(248, 248, 242, .63)",
        TextTertiary = "rgba(248, 248, 242, .30)",
        Accent = "#66D9EF",
        AccentHover = "#75DDF1",
        OnAccent = "#272822",
        StatePositive = "#A6E22E",
        StateNegative = "#FA4C8B",
        StateWarning = "#FD971F",
        StatePositiveInk = "#A6E22E",
        StateWarningInk = "#FD971F",
        StateNegativeInk = "#FB80AD",
        AccentInk = "#66D9EF",
        Separator = "rgba(248, 248, 242, .10)",
        ChartNeutral = "#75715E",
        ChartNeutralDim = "#49483E",
        Overlay = "rgba(30, 31, 28, .66)"
    };

    public static DeskPalette MonokaiLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#ECECE6",
        Surface1 = "#F8F8F2",
        Surface2 = "#E3E3DD",
        Surface3 = "#D7D7D1",
        TextPrimary = "rgba(39, 40, 34, .92)",
        TextSecondary = "rgba(39, 40, 34, .70)",
        TextTertiary = "rgba(39, 40, 34, .34)",
        Accent = "#327B86",
        AccentHover = "#2E727D",
        OnAccent = "#F8F8F2",
        StatePositive = "#729B20",
        StateNegative = "#D72163",
        StateWarning = "#CE7B19",
        StatePositiveInk = "#506D17",
        StateWarningInk = "#905611",
        StateNegativeInk = "#C01E59",
        AccentInk = "#2A6871",
        Separator = "rgba(39, 40, 34, .12)",
        ChartNeutral = "#75715E",
        ChartNeutralDim = "#B9B8AE",
        Overlay = "rgba(39, 40, 34, .30)"
    };

    // ---- Ayu ----------------------------------------------------------------------
    // ayu-theme's Ayu: Dark by night (chosen over Mirage, whose blue slate sits beside One Dark's), Light by day.
    // The accent is common.accent, the gold, in both, and it takes a dark label in both, as Ayu's own buttons do.

    public static DeskPalette AyuDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#0D1017",
        Surface1 = "#10141C",
        Surface2 = "#141821",
        Surface3 = "#1B1F29",
        TextPrimary = "rgba(252, 248, 236, .82)",
        TextSecondary = "rgba(196, 214, 254, .57)",
        TextTertiary = "rgba(196, 214, 254, .26)",
        Accent = "#E6B450",
        AccentHover = "#E8BC62",
        OnAccent = "#0D1017",
        StatePositive = "#70BF56",
        StateNegative = "#D95757",
        StateWarning = "#FF8F40",
        StatePositiveInk = "#70BF56",
        StateWarningInk = "#FF8F40",
        StateNegativeInk = "#DD6767",
        AccentInk = "#E6B450",
        Separator = "rgba(196, 214, 254, .10)",
        ChartNeutral = "#5A6673",
        ChartNeutralDim = "#343B47",
        Overlay = "rgba(13, 16, 23, .66)"
    };

    public static DeskPalette AyuLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#EBEEF0",
        Surface1 = "#FCFCFC",
        Surface2 = "#E5E8EB",
        Surface3 = "#D6DBE0",
        TextPrimary = "rgba(2, 10, 18, .84)",
        TextSecondary = "rgba(2, 26, 60, .64)",
        TextTertiary = "rgba(2, 26, 60, .30)",
        Accent = "#F29718",
        AccentHover = "#E18C16",
        OnAccent = "#020A12",
        StatePositive = "#6CBF43",
        StateNegative = "#E65050",
        StateWarning = "#C2A30A",
        StatePositiveInk = "#417328",
        StateWarningInk = "#6F5F00",
        StateNegativeInk = "#B33E3E",
        AccentInk = "#8F590E",
        Separator = "rgba(2, 26, 60, .12)",
        ChartNeutral = "#8A9199",
        ChartNeutralDim = "#C3C9D0",
        Overlay = "rgba(2, 10, 18, .30)"
    };

    // ---- Primer ------------------------------------------------------------------
    // GitHub's Primer: the dark default by night, the light default by day. The accent is Primer's blue,
    // accent.emphasis as the fill and accent.fg as the ink; the light scrim is Primer's own overlay backdrop.

    public static DeskPalette PrimerDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#010409",
        Surface1 = "#0D1117",
        Surface2 = "#151B23",
        Surface3 = "#262C36",
        TextPrimary = "rgba(240, 246, 252, .92)",
        TextSecondary = "rgba(240, 246, 252, .58)",
        TextTertiary = "rgba(240, 246, 252, .30)",
        Accent = "#1E6BE3",
        AccentHover = "#1F6FEB",
        OnAccent = "#FFFFFF",
        StatePositive = "#3FB950",
        StateNegative = "#DA3633",
        StateWarning = "#D29922",
        StatePositiveInk = "#3FB950",
        StateWarningInk = "#D29922",
        StateNegativeInk = "#F85149",
        AccentInk = "#4493F8",
        Separator = "rgba(240, 246, 252, .15)",
        ChartNeutral = "#9198A1",
        ChartNeutralDim = "#3D444D",
        Overlay = "rgba(1, 4, 9, .66)"
    };

    public static DeskPalette PrimerLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#F6F8FA",
        Surface1 = "#FFFFFF",
        Surface2 = "#EFF2F5",
        Surface3 = "#E6EAEF",
        TextPrimary = "rgba(31, 35, 40, .92)",
        TextSecondary = "rgba(31, 35, 40, .74)",
        TextTertiary = "rgba(31, 35, 40, .34)",
        Accent = "#0969DA",
        AccentHover = "#0860CA",
        OnAccent = "#FFFFFF",
        StatePositive = "#1F883D",
        StateNegative = "#CF222E",
        StateWarning = "#9A6700",
        StatePositiveInk = "#197A35",
        StateWarningInk = "#906000",
        StateNegativeInk = "#C9232D",
        AccentInk = "#0550AE",
        Separator = "rgba(31, 35, 40, .14)",
        ChartNeutral = "#818B98",
        ChartNeutralDim = "#C8D1DA",
        Overlay = "rgba(31, 35, 40, .30)"
    };

    // ---- Night Owl ---------------------------------------------------------------
    // Sarah Drasner's Night Owl by night, Light Owl by day. The accent is the palette's blue in both: #82AAFF,
    // pale enough that a filled control takes the night ground as ink, and Light Owl's #4876D6, deepened to carry white.

    public static DeskPalette NightOwlDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#01111D",
        Surface1 = "#011627",
        Surface2 = "#0B253A",
        Surface3 = "#1D3B53",
        TextPrimary = "rgba(214, 222, 235, .92)",
        TextSecondary = "rgba(214, 222, 235, .68)",
        TextTertiary = "rgba(214, 222, 235, .32)",
        Accent = "#82AAFF",
        AccentHover = "#8FB3FF",
        OnAccent = "#011627",
        StatePositive = "#22DA6E",
        StateNegative = "#EF5350",
        StateWarning = "#FFEB95",
        StatePositiveInk = "#22DA6E",
        StateWarningInk = "#FFEB95",
        StateNegativeInk = "#EF5855",
        AccentInk = "#82AAFF",
        Separator = "rgba(214, 222, 235, .10)",
        ChartNeutral = "#637777",
        ChartNeutralDim = "#4B6479",
        Overlay = "rgba(1, 17, 29, .66)"
    };

    public static DeskPalette NightOwlLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#F0F0F0",
        Surface1 = "#FBFBFB",
        Surface2 = "#E8E8E8",
        Surface3 = "#E0E0E0",
        TextPrimary = "rgba(64, 63, 83, .92)",
        TextSecondary = "rgba(64, 63, 83, .82)",
        TextTertiary = "rgba(64, 63, 83, .36)",
        Accent = "#4571CD",
        AccentHover = "#4069BF",
        OnAccent = "#FFFFFF",
        StatePositive = "#08916A",
        StateNegative = "#D63B39",
        StateWarning = "#DAAA01",
        StatePositiveInk = "#067556",
        StateWarningInk = "#806301",
        StateNegativeInk = "#B0302F",
        AccentInk = "#3A5FAC",
        Separator = "rgba(64, 63, 83, .12)",
        ChartNeutral = "#989FB1",
        ChartNeutralDim = "#CDD1D9",
        Overlay = "rgba(64, 63, 83, .30)"
    };

    // ---- Palenight ---------------------------------------------------------------
    // Material Theme's Palenight by night, Material Lighter by day. Purple is the accent in both: Palenight's
    // #C792EA takes the ground as ink; Lighter's #7C4DFF carries white.

    public static DeskPalette PalenightDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#202331",
        Surface1 = "#292D3E",
        Surface2 = "#303348",
        Surface3 = "#3A3F58",
        TextPrimary = "rgba(238, 255, 255, .86)",
        TextSecondary = "#A6ACCD",
        TextTertiary = "#676E95",
        Accent = "#C792EA",
        AccentHover = "#CE9FED",
        OnAccent = "#292D3E",
        StatePositive = "#C3E88D",
        StateNegative = "#F07178",
        StateWarning = "#FFCB6B",
        StatePositiveInk = "#C3E88D",
        StateWarningInk = "#FFCB6B",
        StateNegativeInk = "#F38C92",
        AccentInk = "#D3A9EE",
        Separator = "rgba(166, 172, 205, .12)",
        ChartNeutral = "#676E95",
        ChartNeutralDim = "#515772",
        Overlay = "rgba(32, 35, 49, .66)"
    };

    public static DeskPalette PalenightLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#EEEEEE",
        Surface1 = "#FAFAFA",
        Surface2 = "#E7E7E8",
        Surface3 = "#D2D4D5",
        TextPrimary = "rgba(39, 39, 39, .92)",
        TextSecondary = "#495D66",
        TextTertiary = "#94A7B0",
        Accent = "#7C4DFF",
        AccentHover = "#7348ED",
        OnAccent = "#FFFFFF",
        StatePositive = "#91B859",
        StateNegative = "#D83632",
        StateWarning = "#F6A434",
        StatePositiveInk = "#566D35",
        StateWarningInk = "#8A5C1D",
        StateNegativeInk = "#B02C29",
        AccentInk = "#6841D6",
        Separator = "rgba(39, 39, 39, .11)",
        ChartNeutral = "#94A7B0",
        ChartNeutralDim = "#CCD7DA",
        Overlay = "rgba(39, 39, 39, .30)"
    };

    // ---- Zenburn -----------------------------------------------------------------
    // Jani Nurminen's Zenburn, as zenburn-emacs publishes it, lifted only where a rule needs it, and a warm
    // light counterpart built from the same hues. The accent is Zenburn blue: #8CD0D3 by night, blue-4 by day.

    public static DeskPalette ZenburnDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#383838",
        Surface1 = "#3F3F3F",
        Surface2 = "#494949",
        Surface3 = "#4F4F4F",
        TextPrimary = "rgba(220, 220, 204, 1)",
        TextSecondary = "rgba(220, 220, 204, .84)",
        TextTertiary = "rgba(220, 220, 204, .40)",
        Accent = "#8CD0D3",
        AccentHover = "#ACE0E3",
        OnAccent = "#2B2B2B",
        StatePositive = "#7F9F7F",
        StateNegative = "#CC9393",
        StateWarning = "#DFAF8F",
        StatePositiveInk = "#9FC59F",
        StateWarningInk = "#E8BD9F",
        StateNegativeInk = "#ECB3B3",
        AccentInk = "#BDE0F3",
        Separator = "rgba(220, 220, 204, .10)",
        ChartNeutral = "#989890",
        ChartNeutralDim = "#656555",
        Overlay = "rgba(43, 43, 43, .66)"
    };

    public static DeskPalette ZenburnLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#F0F0E0",
        Surface1 = "#FFFFEF",
        Surface2 = "#E8E8D8",
        Surface3 = "#DCDCCC",
        TextPrimary = "rgba(63, 63, 63, .94)",
        TextSecondary = "rgba(63, 63, 63, .82)",
        TextTertiary = "rgba(63, 63, 63, .38)",
        Accent = "#4C7073",
        AccentHover = "#46676A",
        OnAccent = "#FFFFEF",
        StatePositive = "#5F7F5F",
        StateNegative = "#9C6363",
        StateWarning = "#DFAF8F",
        StatePositiveInk = "#3F5F3F",
        StateWarningInk = "#7B604F",
        StateNegativeInk = "#8C5353",
        AccentInk = "#366060",
        Separator = "rgba(63, 63, 63, .12)",
        ChartNeutral = "#989890",
        ChartNeutralDim = "#C4C4B4",
        Overlay = "rgba(63, 63, 63, .30)"
    };
}
