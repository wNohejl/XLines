using Microsoft.AspNetCore.Components;
using XLines.Desk.Primitives;
using XLines.Desk.Theming;

namespace XLines.Desk.Windowing;

/// <summary>The Window manager's state and its setters. The markup is <c>WindowManagerPanel.razor</c>.</summary>
public partial class WindowManagerPanel
{
    [Inject] private WindowManager Manager { get; set; } = default!;
    [Inject] private ThemeService Theme { get; set; } = default!;
    [Inject] private IDeskAccess Access { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    // Not PanelBase: that is the application's, and carries its data plumbing — change signals,
    // loads and retries, the formatting of its own records. This window needs two things from it,
    // the cascaded window id that puts its count on its own pulse and a disposal hook, and holds
    // them itself so the Desk can ship it.
    [CascadingParameter(Name = "WindowId")]
    private string? WindowId { get; set; }

    /// <summary>Reports this window's state to its chrome. No-op when hosted outside a window.</summary>
    private void Report(PulseState state, string? status = null)
    {
        if (WindowId is not null)
            Manager.SetPulse(WindowId, state, status);
    }

    private DeskSettings S => Manager.Settings;

    /// <summary>The limit is set above what this desk fits at a readable width.</summary>
    private bool Crowded => S.MaxConcurrentWindows > Manager.RecommendedCapacity;

    private string? _workspaceName;

    /// <summary>
    /// The heading the theme tiles are filtered to — the empty string for All, where the card
    /// opens: the card spans the rest of a wide row, and one heading's two tiles in it were a large
    /// empty box. A choice of filter is kept for as long as the window is open.
    /// </summary>
    private string ThemeGroup { get; set; } = string.Empty;

    /// <summary>Why Save cannot be pressed yet, or null when it can.</summary>
    private string? SaveWaitsFor =>
        string.IsNullOrWhiteSpace(_workspaceName) ? "Name the desk first."
        : !Manager.Windows.Any(w => w.Parameters.Count == 0) ? "Open a window that is not about a single subject first."
        : null;

    private void SaveWorkspace()
    {
        if (Manager.SaveWorkspace(_workspaceName ?? string.Empty) is not null)
            _workspaceName = null;
    }

    // Dark first, because it is the desk the product is: the gate reads left-to-right as
    // "what it was, the alternative, let the machine decide".
    private static readonly IReadOnlyList<DeskSwitchOption<DeskThemeMode>> _themes =
    [
        new(DeskThemeMode.Dark, "Dark"),
        new(DeskThemeMode.Light, "Light"),
        new(DeskThemeMode.System, "System")
    ];

    // Each look's gate, its positions in the descriptor's order — default first, because it is the
    // desk the product is — by stored name. Built once per look, so a render hands DeskSwitch the
    // same list rather than a new one.
    private static readonly IReadOnlyDictionary<DeskLook, IReadOnlyList<DeskSwitchOption<string>>> _lookOptions =
        DeskLooks.All.ToDictionary(
            look => look,
            look => (IReadOnlyList<DeskSwitchOption<string>>)look.Options.Select(o => new DeskSwitchOption<string>(o.Stored, o.Label)).ToList());

    private static IReadOnlyList<DeskSwitchOption<string>> LookOptions(DeskLook look) => _lookOptions[look];

    // Interface starts at 90%, not 80%: a laptop running a four-window desk is the case for
    // shrinking, but at 80% the desk's captions fall under 10px, below the type floor, and a
    // caption nobody can read saves no room. Text starts at 90% for the same reason — the
    // footnote is already 11px and going smaller only makes it unreadable.
    private static readonly IReadOnlyList<DeskSwitchOption<double>> _uiScales =
    [
        new(0.9, "90%"),
        new(1.0, "100%"),
        new(1.25, "125%"),
        new(1.5, "150%")
    ];

    private static readonly IReadOnlyList<DeskSwitchOption<double>> _textScales =
    [
        new(0.9, "90%"),
        new(1.0, "100%"),
        new(1.1, "110%"),
        new(1.25, "125%"),
        new(1.4, "140%")
    ];

    private static readonly IReadOnlyList<DeskSwitchOption<ResolutionMode>> _modes =
    [
        new(ResolutionMode.Auto, "Follow browser"),
        new(ResolutionMode.Fixed, "Declare a size")
    ];

    private static readonly IReadOnlyList<DeskSwitchOption<(int W, int H)>> _presets =
    [
        new((1280, 720), "1280×720"),
        new((1920, 1080), "1920×1080"),
        new((2560, 1440), "2560×1440"),
        new((3440, 1440), "3440×1440")
    ];

    protected override void OnInitialized()
    {
        // In words: a bare "2/2" beside a tab group's "2 tabs" read as one figure nobody could decode.
        Report(PulseState.Idle, $"{Manager.ColumnCount} of {S.MaxConcurrentWindows} columns");

        // The machine's own preference can move while this panel is open, and under
        // System that changes both the cap's position and the sentence beneath it.
        // Neither is a parameter, so nothing else would ask this panel to look again.
        Theme.Changed += OnThemeChanged;

        // The desk's measured size moves under this panel too, and a scale change is the case
        // that makes it visible: the click re-renders the panel at once, but the browser only
        // reports the desk's new layout width after the zoom has landed — so "Desk" and "Fits
        // readably" would describe the desk as it was until the next click. The manager says
        // when it has relaid out; this panel is the one that reports on it.
        Manager.Changed += OnManagerChanged;
    }

    private Task OnThemeChanged() => InvokeAsync(StateHasChanged);

    private void OnManagerChanged() => InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        Theme.Changed -= OnThemeChanged;
        Manager.Changed -= OnManagerChanged;
    }

    // The bounds the field, the stepper and a typed value all keep to.
    private const int MinWindows = 1;
    private const int MaxWindows = 12;

    /// <summary>
    /// A typed count, held to the same bounds. A cleared field is not a request for zero
    /// windows, so it changes nothing.
    /// </summary>
    private void SetMax(int? count)
    {
        if (count is { } n)
            Manager.UpdateSettings(s => s.MaxConcurrentWindows = Math.Clamp(n, MinWindows, MaxWindows));
    }

    private void MatchRecommended()
    {
        var target = Manager.RecommendedCapacity;
        Manager.UpdateSettings(s => s.MaxConcurrentWindows = target);
    }

    private void OnPrimaryChanged(string key)
        => Manager.UpdateSettings(s => s.PrimaryWindowKey = string.IsNullOrEmpty(key) ? null : key);

    private void OnShareChanged(double percent)
        => Manager.UpdateSettings(s => s.PrimaryShare = percent / 100d);

    private void SetUiScale(double scale) => Manager.UpdateSettings(s =>
        s.UiScale = DeskSettings.ClampScale(scale, DeskSettings.MinUiScale, DeskSettings.MaxUiScale));

    private void SetTextScale(double scale) => Manager.UpdateSettings(s =>
        s.TextScale = DeskSettings.ClampScale(scale, DeskSettings.MinTextScale, DeskSettings.MaxTextScale));

    /// <summary>A dimmed key refuses the press: with nothing off its default there is nothing to put back.</summary>
    private Task ResetAppearanceAsync()
        => Theme.IsDefaultAppearance ? Task.CompletedTask : Theme.ResetAppearanceAsync();

    private void ResetScale() => Manager.UpdateSettings(s =>
    {
        s.UiScale = 1;
        s.TextScale = 1;
    });

    private void SetMode(ResolutionMode mode)
        => Manager.UpdateSettings(s => s.ResolutionMode = mode);

    private void ApplyPreset(int width, int height) => Manager.UpdateSettings(s =>
    {
        s.CustomWidth = width;
        s.CustomHeight = height;
    });

    private void OnWidthChanged(int? value)
    {
        if (value is { } width)
            Manager.UpdateSettings(s => s.CustomWidth = Math.Clamp(width, 640, 7680));
    }

    private void OnHeightChanged(int? value)
    {
        if (value is { } height)
            Manager.UpdateSettings(s => s.CustomHeight = Math.Clamp(height, 480, 4320));
    }
}
