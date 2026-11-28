namespace XLines.Desk.Theming;

// DeskPalettes continued, in the order of the blocks in themes.css: Gruvbox through Synthwave.
public static partial class DeskPalettes
{
    // ---- Gruvbox --------------------------------------------------------------
    // morhetz's retro palette at medium contrast: dark0 by night, light0 by day. The accent is blue
    // in both — bright blue taking dark ink, faded blue taking light0 — because green, red and
    // yellow are the states and aqua is too near green to tell from positive.

    public static DeskPalette GruvboxDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#1D2021",
        Surface1 = "#282828",
        Surface2 = "#3C3836",
        Surface3 = "#46403E",
        TextPrimary = "rgba(235, 219, 178, .92)",
        TextSecondary = "rgba(235, 219, 178, .70)",
        TextTertiary = "rgba(235, 219, 178, .30)",
        Accent = "#83A598",
        AccentHover = "#96B4A8",
        OnAccent = "#282828",
        StatePositive = "#B8BB26",
        StateNegative = "#FB533F",
        StateWarning = "#FABD2F",
        StatePositiveInk = "#B8BB26",
        StateWarningInk = "#FABD2F",
        StateNegativeInk = "#FC7E6F",
        AccentInk = "#9CB4A2",
        Separator = "rgba(235, 219, 178, .10)",
        ChartNeutral = "#928374",
        ChartNeutralDim = "#665C54",
        Overlay = "rgba(29, 32, 33, .66)"
    };

    public static DeskPalette GruvboxLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#F2E5BC",
        Surface1 = "#FBF1C7",
        Surface2 = "#EBDBB2",
        Surface3 = "#D5C4A1",
        TextPrimary = "rgba(60, 56, 54, .92)",
        TextSecondary = "rgba(60, 56, 54, .82)",
        TextTertiary = "rgba(60, 56, 54, .36)",
        Accent = "#076678",
        AccentHover = "#065C6C",
        OnAccent = "#FBF1C7",
        StatePositive = "#98971A",
        StateNegative = "#CC241D",
        StateWarning = "#D79921",
        StatePositiveInk = "#66620C",
        StateWarningInk = "#84560F",
        StateNegativeInk = "#9D0006",
        AccentInk = "#0A6374",
        Separator = "rgba(60, 56, 54, .12)",
        ChartNeutral = "#928374",
        ChartNeutralDim = "#BDAE93",
        Overlay = "rgba(60, 56, 54, .30)"
    };


    // ---- Tokyo Night ----------------------------------------------------------
    // Night by night, Day by day. The accent is the palette's blue in both: #7AA2F7 is pale enough
    // that a filled control takes the ground as ink; Day's #2E7DE9 is deepened until white reads.

    public static DeskPalette TokyoNightDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#16161E",
        Surface1 = "#1A1B26",
        Surface2 = "#24283B",
        Surface3 = "#292E42",
        TextPrimary = "rgba(192, 202, 245, .92)",
        TextSecondary = "rgba(192, 202, 245, .69)",
        TextTertiary = "rgba(192, 202, 245, .32)",
        Accent = "#7AA2F7",
        AccentHover = "#93B4F9",
        OnAccent = "#1A1B26",
        StatePositive = "#9ECE6A",
        StateNegative = "#F7768E",
        StateWarning = "#E0AF68",
        StatePositiveInk = "#9ECE6A",
        StateWarningInk = "#E0AF68",
        StateNegativeInk = "#F7768E",
        AccentInk = "#7AA2F7",
        Separator = "rgba(192, 202, 245, .10)",
        ChartNeutral = "#737AA2",
        ChartNeutralDim = "#414868",
        Overlay = "rgba(22, 22, 30, .66)"
    };

    public static DeskPalette TokyoNightLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#E1E2E7",
        Surface1 = "#F2F3F6",
        Surface2 = "#D0D5E3",
        Surface3 = "#C4C8DA",
        TextPrimary = "rgba(52, 59, 88, .92)",
        TextSecondary = "rgba(52, 59, 88, .83)",
        TextTertiary = "rgba(52, 59, 88, .34)",
        Accent = "#2A73D6",
        AccentHover = "#276BC8",
        OnAccent = "#FFFFFF",
        StatePositive = "#587539",
        StateNegative = "#E1275D",
        StateWarning = "#B15C00",
        StatePositiveInk = "#385F0D",
        StateWarningInk = "#8C4900",
        StateNegativeInk = "#8C4351",
        AccentInk = "#2959AA",
        Separator = "rgba(52, 59, 88, .12)",
        ChartNeutral = "#68709A",
        ChartNeutralDim = "#A8AECB",
        Overlay = "rgba(52, 59, 88, .30)"
    };


    // ---- Dracula --------------------------------------------------------------
    // Dracula by night, Alucard — the spec's own light variant — by day. Purple is the accent in
    // both: pale on Dracula, where a filled control takes near-black ink, deeper on Alucard's cream,
    // where it takes white. The states are the palette's own green, red and orange.

    public static DeskPalette DraculaDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#21222C",
        Surface1 = "#282A36",
        Surface2 = "#343746",
        Surface3 = "#424450",
        TextPrimary = "rgba(248, 248, 242, .92)",
        TextSecondary = "rgba(248, 248, 242, .61)",
        TextTertiary = "rgba(248, 248, 242, .30)",
        Accent = "#BD93F9",
        AccentHover = "#CAA8FA",
        OnAccent = "#191A21",
        StatePositive = "#50FA7B",
        StateNegative = "#FF5555",
        StateWarning = "#FFB86C",
        StatePositiveInk = "#50FA7B",
        StateWarningInk = "#FFB86C",
        StateNegativeInk = "#FF7979",
        AccentInk = "#C6A3F8",
        Separator = "rgba(248, 248, 242, .10)",
        ChartNeutral = "#6272A4",
        ChartNeutralDim = "#44475A",
        Overlay = "rgba(33, 34, 44, .66)"
    };

    public static DeskPalette DraculaLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#ECE9DF",
        Surface1 = "#FFFBEB",
        Surface2 = "#DEDCCF",
        Surface3 = "#CECCC0",
        TextPrimary = "rgba(31, 31, 31, .92)",
        TextSecondary = "rgba(31, 31, 31, .68)",
        TextTertiary = "rgba(31, 31, 31, .32)",
        Accent = "#644AC9",
        AccentHover = "#5A41B8",
        OnAccent = "#FFFFFF",
        StatePositive = "#14710A",
        StateNegative = "#CB3A2A",
        StateWarning = "#A34D14",
        StatePositiveInk = "#146F0A",
        StateWarningInk = "#994813",
        StateNegativeInk = "#AF3224",
        AccentInk = "#5A41B8",
        Separator = "rgba(31, 31, 31, .12)",
        ChartNeutral = "#8A8573",
        ChartNeutralDim = "#BCBAB3",
        Overlay = "rgba(31, 31, 31, .28)"
    };

    // ---- High contrast --------------------------------------------------------
    // Secondary text clears AAA (7:1), hairlines are visible at a glance, and the accent carries
    // ink that clears 7:1 on it. Tertiary still sits below AA: a hint is a hint on any desk.

    public static DeskPalette ContrastDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#000000",
        Surface1 = "#0A0A0A",
        Surface2 = "#1F1F1F",
        Surface3 = "#333333",
        TextPrimary = "rgba(255, 255, 255, 1)",
        TextSecondary = "rgba(255, 255, 255, .80)",
        TextTertiary = "rgba(255, 255, 255, .40)",
        Accent = "#4DB8FF",
        AccentHover = "#80CCFF",
        OnAccent = "#000000",
        StatePositive = "#3DDC6E",
        StateNegative = "#FF5C5C",
        StateWarning = "#FFB224",
        StatePositiveInk = "#3DDC6E",
        StateWarningInk = "#FFB224",
        StateNegativeInk = "#FF5C5C",
        AccentInk = "#4DB8FF",
        Separator = "rgba(255, 255, 255, .38)",
        ChartNeutral = "#A0A0A0",
        ChartNeutralDim = "#6E6E6E",
        Overlay = "rgba(0, 0, 0, .75)"
    };

    public static DeskPalette ContrastLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#E6E6E6",
        Surface1 = "#FFFFFF",
        Surface2 = "#D4D4D4",
        Surface3 = "#BDBDBD",
        TextPrimary = "rgba(0, 0, 0, 1)",
        TextSecondary = "rgba(0, 0, 0, .80)",
        TextTertiary = "rgba(0, 0, 0, .45)",
        Accent = "#0050C8",
        AccentHover = "#003F9E",
        OnAccent = "#FFFFFF",
        StatePositive = "#007A1F",
        StateNegative = "#C8001E",
        StateWarning = "#A35A00",
        StatePositiveInk = "#006A1B",
        StateWarningInk = "#884B00",
        StateNegativeInk = "#B9001C",
        AccentInk = "#0050C8",
        Separator = "rgba(0, 0, 0, .40)",
        ChartNeutral = "#6E6E6E",
        ChartNeutralDim = "#A8A8A8",
        Overlay = "rgba(0, 0, 0, .45)"
    };


    // ---- Paper --------------------------------------------------------------------
    // A ledger by lamplight and by day: ivory laid paper and iron-gall ink, with one blue-black pen as the accent.

    public static DeskPalette PaperDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#15100B",
        Surface1 = "#1C1610",
        Surface2 = "#261E16",
        Surface3 = "#30271D",
        TextPrimary = "rgba(238, 226, 204, .92)",
        TextSecondary = "rgba(238, 226, 204, .62)",
        TextTertiary = "rgba(238, 226, 204, .30)",
        Accent = "#3E5F96",
        AccentHover = "#4466A0",
        OnAccent = "#F7F0E1",
        StatePositive = "#7C9A4E",
        StateNegative = "#B4452F",
        StateWarning = "#C99A3A",
        StatePositiveInk = "#9DB86E",
        StateWarningInk = "#D9AE55",
        StateNegativeInk = "#E58A6F",
        AccentInk = "#92ACD8",
        Separator = "rgba(238, 226, 204, .11)",
        ChartNeutral = "#8C7F6B",
        ChartNeutralDim = "#5A5044",
        Overlay = "rgba(21, 16, 11, .66)"
    };

    public static DeskPalette PaperLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#E8E0CC",
        Surface1 = "#FAF6EC",
        Surface2 = "#EEE7D6",
        Surface3 = "#E1D8C3",
        TextPrimary = "rgba(40, 30, 20, .94)",
        TextSecondary = "rgba(40, 30, 20, .70)",
        TextTertiary = "rgba(40, 30, 20, .32)",
        Accent = "#2A4A80",
        AccentHover = "#244170",
        OnAccent = "#FBF7EE",
        StatePositive = "#4E7A33",
        StateNegative = "#A63A2A",
        StateWarning = "#A8701A",
        StatePositiveInk = "#3F6629",
        StateWarningInk = "#84560F",
        StateNegativeInk = "#963223",
        AccentInk = "#2A4A80",
        Separator = "rgba(40, 30, 20, .13)",
        ChartNeutral = "#8A7D68",
        ChartNeutralDim = "#C4B89E",
        Overlay = "rgba(40, 30, 20, .30)"
    };

    // ---- Midnight -----------------------------------------------------------------
    // True black for an OLED panel, surfaces told apart by hairlines; an electric cyan by night, ultramarine on stark white by day.

    public static DeskPalette MidnightDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#000000",
        Surface1 = "#050505",
        Surface2 = "#0C0C0D",
        Surface3 = "#18181A",
        TextPrimary = "rgba(255, 255, 255, .95)",
        TextSecondary = "rgba(255, 255, 255, .60)",
        TextTertiary = "rgba(255, 255, 255, .30)",
        Accent = "#00C2FF",
        AccentHover = "#40D2FF",
        OnAccent = "#000000",
        StatePositive = "#00E07A",
        StateNegative = "#FF4D5E",
        StateWarning = "#FFB000",
        StatePositiveInk = "#00E07A",
        StateWarningInk = "#FFB000",
        StateNegativeInk = "#FF4D5E",
        AccentInk = "#00C2FF",
        Separator = "rgba(255, 255, 255, .15)",
        ChartNeutral = "#8A8A8E",
        ChartNeutralDim = "#48484C",
        Overlay = "rgba(0, 0, 0, .75)"
    };

    public static DeskPalette MidnightLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#F3F3F3",
        Surface1 = "#FFFFFF",
        Surface2 = "#F0F0F0",
        Surface3 = "#E1E1E1",
        TextPrimary = "rgba(0, 0, 0, .96)",
        TextSecondary = "rgba(0, 0, 0, .64)",
        TextTertiary = "rgba(0, 0, 0, .32)",
        Accent = "#0040FF",
        AccentHover = "#0036D9",
        OnAccent = "#FFFFFF",
        StatePositive = "#00A04A",
        StateNegative = "#E0001E",
        StateWarning = "#E07800",
        StatePositiveInk = "#007A36",
        StateWarningInk = "#A65500",
        StateNegativeInk = "#CC001B",
        AccentInk = "#0040FF",
        Separator = "rgba(0, 0, 0, .15)",
        ChartNeutral = "#7A7A7A",
        ChartNeutralDim = "#BDBDBD",
        Overlay = "rgba(0, 0, 0, .30)"
    };

    // ---- Obsidian -----------------------------------------------------------------
    // A terminal's carbon: blue-black panels ruled by slate hairlines, an electric sky accent and signal states; its own printout by day.

    public static DeskPalette ObsidianDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#090A0D",
        Surface1 = "#111318",
        Surface2 = "#1B1F26",
        Surface3 = "#272C36",
        TextPrimary = "rgba(241, 245, 249, .95)",
        TextSecondary = "rgba(203, 213, 225, .68)",
        TextTertiary = "rgba(203, 213, 225, .34)",
        Accent = "#38BDF8",
        AccentHover = "#63CCFA",
        OnAccent = "#06121A",
        StatePositive = "#00E676",
        StateNegative = "#FF5C5C",
        StateWarning = "#F5A524",
        StatePositiveInk = "#00E676",
        StateWarningInk = "#F5A524",
        StateNegativeInk = "#FF7070",
        AccentInk = "#38BDF8",
        Separator = "rgba(148, 163, 184, .15)",
        ChartNeutral = "#8590A2",
        ChartNeutralDim = "#3F4756",
        Overlay = "rgba(0, 0, 0, .70)"
    };

    public static DeskPalette ObsidianLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#EEF1F5",
        Surface1 = "#FFFFFF",
        Surface2 = "#E8ECF1",
        Surface3 = "#D8DEE6",
        TextPrimary = "rgba(15, 23, 42, .94)",
        TextSecondary = "rgba(15, 23, 42, .68)",
        TextTertiary = "rgba(15, 23, 42, .34)",
        Accent = "#0369A1",
        AccentHover = "#035C8E",
        OnAccent = "#FFFFFF",
        StatePositive = "#00A651",
        StateNegative = "#D92D2D",
        StateWarning = "#D97706",
        StatePositiveInk = "#00633A",
        StateWarningInk = "#8F4400",
        StateNegativeInk = "#B41818",
        AccentInk = "#075985",
        Separator = "rgba(15, 23, 42, .13)",
        ChartNeutral = "#64748B",
        ChartNeutralDim = "#B6C0CE",
        Overlay = "rgba(15, 23, 42, .30)"
    };

    // ---- Synthwave ----------------------------------------------------------------
    // Neon on an indigo sky: hot magenta keys with the night as their label, laser-green, sunset and warning-light states; pale lavender by day.

    public static DeskPalette SynthwaveDark { get; } = new()
    {
        IsDark = true,
        Surface0 = "#110A22",
        Surface1 = "#180F31",
        Surface2 = "#221643",
        Surface3 = "#2D1D56",
        TextPrimary = "rgba(247, 232, 255, .94)",
        TextSecondary = "rgba(247, 232, 255, .64)",
        TextTertiary = "rgba(247, 232, 255, .32)",
        Accent = "#FF3DC1",
        AccentHover = "#FF66CF",
        OnAccent = "#14092A",
        StatePositive = "#3DFF9A",
        StateNegative = "#FF5A3C",
        StateWarning = "#FFD23F",
        StatePositiveInk = "#3DFF9A",
        StateWarningInk = "#FFD23F",
        StateNegativeInk = "#FF6E54",
        AccentInk = "#FF6BD0",
        Separator = "rgba(247, 232, 255, .12)",
        ChartNeutral = "#8E7DBE",
        ChartNeutralDim = "#4E3D7E",
        Overlay = "rgba(17, 10, 34, .66)"
    };

    public static DeskPalette SynthwaveLight { get; } = new()
    {
        IsDark = false,
        Surface0 = "#E8DFF7",
        Surface1 = "#F7F2FF",
        Surface2 = "#E9DFF9",
        Surface3 = "#DCCEF3",
        TextPrimary = "rgba(38, 16, 82, .94)",
        TextSecondary = "rgba(38, 16, 82, .72)",
        TextTertiary = "rgba(38, 16, 82, .36)",
        Accent = "#C2148F",
        AccentHover = "#AD1080",
        OnAccent = "#FFFFFF",
        StatePositive = "#00996A",
        StateNegative = "#D42A1E",
        StateWarning = "#E06A00",
        StatePositiveInk = "#006E53",
        StateWarningInk = "#9E4800",
        StateNegativeInk = "#BA2419",
        AccentInk = "#980D70",
        Separator = "rgba(38, 16, 82, .13)",
        ChartNeutral = "#8A7CAE",
        ChartNeutralDim = "#C5B8E3",
        Overlay = "rgba(38, 16, 82, .30)"
    };
}
