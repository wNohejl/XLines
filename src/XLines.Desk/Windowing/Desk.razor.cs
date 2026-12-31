using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using XLines.Desk.Primitives;

namespace XLines.Desk.Windowing;

/// <summary>The desk's code: its wiring to windowing.js, the chords it answers and the layout it saves. The markup is <c>Desk.razor</c>.</summary>
public partial class Desk
{
    [Inject] private WindowManager Manager { get; set; } = default!;
    [Inject] private DeskFollowUps FollowUps { get; set; } = default!;
    [Inject] private DeskBrand Brand { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private IDeskAlerts Alerts { get; set; } = default!;

    private IJSObjectReference? _module;
    private DotNetObjectReference<Desk>? _self;
    private string _wiredDividers = string.Empty;
    private string _wiredTabs = string.Empty;
    private long _historyVersion;

    /// <summary>The window each column shows, left to right: what the dividers sit between.</summary>
    private List<WindowInstance> Row =>
        Manager.Columns.Select(c => c.Showing).ToList();

    private bool Maximised => Manager.MaximisedColumn is not null;

    /// <summary>
    /// Everything that decides which dividers are drawn: the row's order, which columns are
    /// collapsed, and whether one holds the row. Each change of it can draw a divider afresh.
    /// </summary>
    private string DividerSignature()
        => string.Join(",", Row.Select(w => w.Minimised ? $"{w.Id}-" : w.Id)) + "|" + Manager.MaximisedColumn?.Id;

    private bool Fixed => Manager.Settings.ResolutionMode == ResolutionMode.Fixed;

    private WindowDefinition? Primary
        => Manager.Catalog.Find(Manager.Settings.PrimaryWindowKey ?? Manager.Catalog.DefaultPrimary);

    private string PrimaryTitle => Primary?.Title ?? "a window";

    private string PrimaryHint => Manager.Settings.PrimaryWindowKey is null
        ? "every column gets an equal share."
        : $"{PrimaryTitle} is primary, so it takes the larger share wherever it sits.";

    private static string Px(double value)
        => $"{value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px";

    protected override void OnInitialized()
    {
        Manager.Changed += OnManagerChanged;
        Manager.DraftKept += SaveLayoutSoon;
    }

    /// <summary>Per product, so two desks served from one origin in development never share a row.</summary>
    private string LayoutKey => Brand.LayoutKey;

    private string? _savedLayout;
    private bool _saveQueued;

    // What the page was last told. 1 is what the stylesheet declares, so a desk at 100% never
    // makes the call at all.
    private double _appliedUiScale = 1;
    private double _appliedTextScale = 1;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _module = await JS.InvokeAsync<IJSObjectReference>("import", DeskAssets.Module("windowing.js"));
            _self = DotNetObjectReference.Create(this);

            // Before initialise: the first viewport report sets a default window ceiling unless
            // the operator chose one, and a restored layout carries that choice.
            _savedLayout = await _module.InvokeAsync<string?>("loadLayout", LayoutKey);
            if (DeskLayout.Parse(_savedLayout) is { } layout && Manager.Windows.Count == 0)
                Manager.Restore(layout);

            await _module.InvokeVoidAsync("initialise", _self);

            _historyVersion = Manager.HistoryVersion;
            await _module.InvokeVoidAsync("trackHistory", Manager.HistoryDepth);
        }

        if (_module is null)
            return;

        // The scale is the manager's setting and the page's zoom; this is the one place that
        // owns both the setting and the module, so it is the one place that keeps them agreed.
        // Compared rather than pushed on every render, because every change to the row
        // re-renders the desk — a resize, a focus, a divider drag.
        var (ui, text) = (Manager.Settings.UiScale, Manager.Settings.TextScale);
        if (ui != _appliedUiScale || text != _appliedTextScale)
        {
            (_appliedUiScale, _appliedTextScale) = (ui, text);
            await _module.InvokeVoidAsync("applyScale", ui, text);
        }

        // A new step on the desk becomes a browser history entry, so Back has somewhere to go.
        // A walk back or forward changes the depth but not the version, and is already an entry.
        if (Manager.HistoryVersion != _historyVersion)
        {
            _historyVersion = Manager.HistoryVersion;
            await _module.InvokeVoidAsync("pushHistory", Manager.HistoryDepth);
        }

        // Dividers are wired by element, not by pair: a pair that comes back (restored from
        // maximised, a column expanded) is a new element under the same key. The script skips
        // every divider already wired, so a drag's own renders never rewire it mid-gesture. Asked
        // only when what could have drawn a divider changed, not for a status line.
        var dividerSignature = DividerSignature();
        if (dividerSignature != _wiredDividers)
        {
            _wiredDividers = dividerSignature;
            await _module.InvokeVoidAsync("attachAllDividers", "[data-desk]");
        }

        // Tab-drag wiring only needs the id, not neighbours, so it only needs rebinding
        // when the set of open windows changes — not on every reorder or resize render. A
        // window outside a maximised column draws no bar, so a restored row has new bars to
        // wire: the column holding the row is part of the signature.
        var tabSignature = string.Join(",", Row.Select(w => w.Id)) + "|" + Manager.MaximisedColumn?.Id + "|" + Manager.ColumnCount;
        if (tabSignature != _wiredTabs)
        {
            _wiredTabs = tabSignature;
            await _module.InvokeVoidAsync("attachAllTabs", "[data-desk]");
        }
    }

    /// <summary>Called from JS when a divider drag ends. See windowing.js.</summary>
    [JSInvokable]
    public void OnSplitCommitted(string leftId, string rightId, double leftWidth, double rightWidth)
        => Manager.AdjustSplit(leftId, rightId, leftWidth, rightWidth);

    /// <summary>Called from JS when a tab drag ends with the row's new left-to-right order.</summary>
    [JSInvokable]
    public void OnReordered(string[] orderedIds)
        => Manager.Reorder(orderedIds);

    /// <summary>
    /// Called from JS when a tab — a window's title bar, or a row of a group's tab menu — is
    /// dropped on another window: it joins that window's column as a tab. See windowing.js.
    /// </summary>
    [JSInvokable]
    public void OnTabDropped(string id, string targetId)
    {
        if (Manager.MoveIntoColumn(id, targetId))
            Manager.RequestTabFocus(id);
    }

    /// <summary>
    /// Called from JS when a tab carried on its own — a group's tab key, or a row of its menu — is
    /// dropped in a gap of the row, or at either end of it, while a column is free: the window
    /// takes a column of its own there, <paramref name="at"/> counted from 0 along the row.
    /// </summary>
    [JSInvokable]
    public void OnTabDetached(string id, int at)
    {
        if (Manager.MoveToOwnColumn(id, at))
            Manager.RequestTabFocus(id);
    }

    /// <summary>Ctrl+K or ⌘K, from anywhere on the page. See windowing.js.</summary>
    [JSInvokable]
    public void OnPaletteRequested() => Manager.RequestPalette();

    /// <summary>Ctrl+, or ⌘, — the platform's settings chord, from anywhere. See windowing.js.</summary>
    [JSInvokable]
    public void OnSettingsRequested() => OpenSettings(Manager);

    /// <summary>
    /// Ctrl+Z or ⌘Z outside a field. Through the browser's history rather than straight to
    /// <see cref="WindowManager.Back"/>, so the chord, the header's Back, the browser's own and
    /// Alt+Left all walk one list: a step taken behind the browser's back would leave its entry
    /// standing, and the next Back pressed anywhere would land on it and do nothing.
    /// </summary>
    [JSInvokable]
    public async Task OnUndoRequested()
    {
        if (Manager.CanGoBack)
            await JS.InvokeVoidAsync("history.back");
    }

    /// <summary>⇧⌘Z, Ctrl+Shift+Z or Ctrl+Y outside a field; the same road as undo, the other way.</summary>
    [JSInvokable]
    public async Task OnRedoRequested()
    {
        if (Manager.CanGoForward)
            await JS.InvokeVoidAsync("history.forward");
    }

    /// <summary>
    /// Ctrl+Alt+← or → outside a field: the keyboard's tab drag. Without it the row's order was
    /// pointer-only. See <see cref="MoveFocused"/>.
    /// </summary>
    [JSInvokable]
    public void OnMoveWindowRequested(int delta) => MoveFocused(Manager, delta);

    /// <summary>
    /// Ctrl+[ or Ctrl+] outside a field: the focused window's own Back or Forward, the keys on
    /// its bar. See <see cref="PageFocused"/>.
    /// </summary>
    [JSInvokable]
    public void OnPageRequested(int delta) => PageFocused(Manager, delta);

    /// <summary>Alt+R outside a field: the focused window's Refresh key. See windowing.js.</summary>
    [JSInvokable]
    public void OnRefreshRequested()
    {
        if (Manager.FocusedId is { } id)
            Manager.Refresh(id);
    }

    /// <summary>
    /// Alt+W outside a field closes the focused window; a middle click on a window's bar, or on
    /// its key in the header, closes that one (<paramref name="id"/>). Both take the close key's
    /// road, so a window holding unsaved input asks first.
    /// </summary>
    [JSInvokable]
    public async Task OnCloseRequested(string? id)
    {
        if (_askingToClose || (id ?? Manager.FocusedId) is not { } target || Manager.Find(target) is not { } window)
            return;

        _askingToClose = true;

        try
        {
            await WindowClosing.CloseAsync(Manager, Alerts, window);
        }
        finally
        {
            _askingToClose = false;
        }
    }

    /// <summary>One question at a time: a second Alt+W while the alert is up does not stack another.</summary>
    private bool _askingToClose;

    /// <summary>
    /// Ctrl+Shift+] and Ctrl+Shift+[ outside a field: the focused column's next tab, or the one
    /// just left (<see cref="WindowManager.CycleTab"/>). A plain window has no tabs, and the
    /// chord does nothing.
    /// </summary>
    [JSInvokable]
    public void OnTabRequested(int delta)
    {
        if (Manager.FocusedId is { } id)
            Manager.CycleTab(id, delta);
    }

    /// <summary>
    /// Turns the focused window back or forward a page. Nothing focused, or nowhere to go, is a
    /// chord that does nothing — the same answer its dimmed key gives.
    /// </summary>
    public static bool PageFocused(WindowManager manager, int delta)
    {
        if (manager.FocusedId is not { } id)
            return false;

        return delta < 0 ? manager.PageBack(id) : manager.PageForward(id);
    }

    /// <summary>
    /// The catalogue key of the desk's settings window — the Window manager. The desk names it
    /// rather than the application because Ctrl+, is the desk's chord; a catalogue without an
    /// entry under it simply has no settings to open, and the chord does nothing.
    /// </summary>
    public const string SettingsKey = "desk";

    /// <summary>Opens the Window manager, or focuses it if it is already on the desk.</summary>
    public static void OpenSettings(WindowManager manager)
    {
        if (manager.Catalog.Find(SettingsKey) is { } settings)
            manager.Open(settings);
    }

    /// <summary>
    /// Shifts the focused window one place along the row. Nothing focused, or already at that
    /// end, is a key that does nothing — and leaves the row untouched rather than reordering it
    /// into the order it already had.
    /// </summary>
    public static void MoveFocused(WindowManager manager, int delta)
    {
        if (manager.FocusedId is not { } id)
            return;

        // The row is columns: a window in a group moves its column, tabs and all.
        var order = manager.Columns.Select(c => c.Showing.Id).ToList();
        var shifted = Shifted(order, id, delta);

        if (!shifted.SequenceEqual(order))
            manager.Reorder(shifted);
    }

    /// <summary>
    /// <paramref name="order"/> with <paramref name="id"/> moved <paramref name="delta"/> places,
    /// clamped to the row: at either end, or for an id not in it, the same order comes back. The
    /// row does not wrap, because the end of a list on the platform is a stop, not a door.
    /// </summary>
    public static IReadOnlyList<string> Shifted(IReadOnlyList<string> order, string id, int delta)
    {
        var from = order.ToList().IndexOf(id);
        var to = from + delta;

        if (from < 0 || delta == 0 || to < 0 || to >= order.Count)
            return order;

        var moved = order.ToList();
        moved.RemoveAt(from);
        moved.Insert(to, id);
        return moved;
    }

    /// <summary>The browser's Back or Forward landed on a desk entry. See windowing.js.</summary>
    [JSInvokable]
    public async Task OnHistoryTraversed(int depth)
    {
        // A walk refused for unsaved input leaves the browser on an entry the desk is not at;
        // send it back to the desk's own, or the next Back would be counted from the wrong place.
        if (HistoryCorrection(Manager, depth) is var steps and not 0)
            await JS.InvokeVoidAsync("history.go", steps);
    }

    /// <summary>
    /// Walks the desk to the browser's <paramref name="depth"/> and says how far the browser must
    /// then move to agree with it: zero when the walk happened, and the refused distance back
    /// when it did not. The landing fires popstate at the desk's own depth, which walks nowhere.
    /// </summary>
    public static int HistoryCorrection(WindowManager manager, int depth)
        => manager.TraverseTo(depth) ? 0 : manager.HistoryDepth - depth;

    [JSInvokable]
    public void OnViewportChanged(double width, double height)
        => Manager.SetViewport(width, height);

    /// <summary>
    /// Keyboard equivalent of a divider drag. A pointer-only resize would put column widths
    /// out of reach for anyone not using a mouse.
    /// </summary>
    private void OnDividerKey(KeyboardEventArgs e, WindowInstance left, WindowInstance right)
    {
        if (SplitByKey(e.Key, e.ShiftKey, left, right, Manager.MinWidthOf(left), Manager.MinWidthOf(right)) is var (leftWidth, rightWidth))
            Manager.AdjustSplit(left.Id, right.Id, leftWidth, rightWidth);
    }

    /// <summary>
    /// Where a key on the divider between <paramref name="left"/> and <paramref name="right"/>
    /// moves it, as the two widths it leaves; null for a key that does not move it, or a move
    /// that is already at its stop. The arrows step 16px, 48px with Shift; Home and End go to
    /// either stop, as they do on any slider.
    ///
    /// <para>
    /// The pair's combined width never changes, and neither column crosses its minimum — the
    /// bounds a drag has (windowing.js). The keys once clamped each column on its own, so a
    /// press at a stop grew one column without shrinking the other, and the row's other
    /// columns paid for a divider that was meant to be local.
    /// </para>
    /// </summary>
    public static (double Left, double Right)? SplitByKey(string key, bool shift, WindowInstance left, WindowInstance right,
        int? leftMin = null, int? rightMin = null)
    {
        var step = shift ? 48d : 16d;
        var total = left.Width + right.Width;

        // As the drag bounds them: on a desk too narrow for both minimums a column may grow
        // but not shrink further, rather than the bounds crossing. A tab group's minimum is its
        // widest tab's (WindowColumn.MinWidth), which the caller passes.
        var lowest = Math.Min((leftMin ?? left.Definition.MinWidth) - left.Width, 0);
        var highest = Math.Max(right.Width - (rightMin ?? right.Definition.MinWidth), 0);

        var delta = key switch
        {
            "ArrowLeft" => -step,
            "ArrowRight" => step,
            "Home" => lowest,
            "End" => highest,
            _ => 0d
        };

        delta = Math.Clamp(delta, lowest, highest);

        if (delta == 0)
            return null;

        return (left.Width + delta, total - (left.Width + delta));
    }

    /// <summary>
    /// The divider between two columns read as a slider: the leading column's width now, the
    /// least and most it can be while both keep their minimums, and the pair's combined width.
    /// Whole pixels, because that is how a reader hears them and how the readout draws them.
    /// </summary>
    public readonly record struct SplitRange(int Now, int Min, int Max, int Total)
    {
        public static SplitRange Of(WindowInstance left, WindowInstance right, int? leftMin = null, int? rightMin = null)
        {
            var now = (int)Math.Round(left.Width);
            var total = (int)Math.Round(left.Width + right.Width);

            // A desk too narrow for both minimums already has a column under its own; the range
            // still contains where the divider stands rather than claiming a value outside it.
            var min = Math.Min(leftMin ?? left.Definition.MinWidth, now);
            var max = Math.Max(total - (rightMin ?? right.Definition.MinWidth), now);

            return new SplitRange(now, min, max, total);
        }
    }

    /// <summary>
    /// The workspaces an empty desk offers, in the order given, each with the windows it opens
    /// said in words. A window the catalogue does not hold for this person — an operator's, at a
    /// visitor's desk — is left out of the words, and a workspace left with none is not offered:
    /// a choice that would open nothing is not a choice.
    /// </summary>
    public IReadOnlyList<OfferedWorkspace> OfferedWorkspaces(IEnumerable<Workspace> workspaces)
        => workspaces
            .Select(w => (Workspace: w, Titles: w.WindowKeys
                .Select(k => Manager.Catalog.Find(k)?.Title)
                .OfType<string>()
                .Distinct()
                .ToList()))
            .Where(w => w.Titles.Count > 0)
            .Select(w => new OfferedWorkspace(w.Workspace, w.Titles, WindowsSentence(w.Titles)))
            .ToList();

    /// <summary>"One", "One and Two", "One, Two and Three"; past five, the first four "and 3 more".</summary>
    public static string WindowsSentence(IReadOnlyList<string> titles)
    {
        if (titles.Count == 0)
            return string.Empty;

        var named = titles.Count > 5 ? titles.Take(4).Append($"{titles.Count - 4} more").ToList() : titles.ToList();

        return named.Count == 1
            ? named[0]
            : $"{string.Join(", ", named.Take(named.Count - 1))} and {named[^1]}";
    }

    private void Apply(Workspace workspace) => Manager.ApplyWorkspace(workspace);

    private void OpenPrimary()
    {
        if (Primary is not null)
            Manager.Open(Primary);
    }

    private void OnManagerChanged()
    {
        InvokeAsync(StateHasChanged);
        SaveLayoutSoon();
    }

    private void SaveLayoutSoon()
    {
        // Changed fires for focus, the notice and every resize as well as for the layout, so
        // saving is deferred and only written when the layout itself differs from what the
        // browser already holds. A window's status is not on it (WindowChanged): the desk
        // neither redraws nor saves for one, and each window redraws itself.
        if (_module is null || _saveQueued)
            return;

        _saveQueued = true;
        _ = SaveLayoutSoonAsync();
    }

    private async Task SaveLayoutSoonAsync()
    {
        await Task.Delay(500);
        _saveQueued = false;

        await InvokeAsync(async () =>
        {
            var json = Manager.Capture().Serialise();
            if (json == _savedLayout || _module is null)
                return;

            try
            {
                await _module.InvokeVoidAsync("saveLayout", LayoutKey, json);
                _savedLayout = json;
            }
            catch (JSDisconnectedException)
            {
                // The browser has gone; the last saved layout stands.
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        Manager.Changed -= OnManagerChanged;
        Manager.DraftKept -= SaveLayoutSoon;

        if (_module is not null)
        {
            try
            {
                await _module.InvokeVoidAsync("dispose");
                await _module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // Circuit already gone; nothing to release in the browser.
            }
        }

        _self?.Dispose();
    }
}
