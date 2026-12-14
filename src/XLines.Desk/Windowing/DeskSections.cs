namespace XLines.Desk.Windowing;

/// <summary>
/// Which section cards of each window are folded to their bar and which one, if any, is enlarged
/// to fill the window (ADR 0032, addendum 2026-12-10). The card (<c>FormGroup</c>) asks and tells;
/// this keeps the answer.
///
/// <para>
/// Folds have two kinds of memory, because a window kind can be open twice. What a window shows is
/// its own: two windows of one kind side by side fold apart, so comparing them is never fought by
/// the other one. What the operator last chose is the kind's: it is written into the layout
/// (<see cref="DeskLayout.Sections"/>), survives a reload, and is what the next window of that kind
/// opens with. A window starts from its kind's memory the first time it is asked about.
/// </para>
///
/// <para>
/// An enlargement is the window's alone, in memory, and goes when the window closes (addendum,
/// 2026-12-11). Remembered for the kind, it opened the next window of that kind showing one card and
/// nothing else, which reads as a window that failed to draw; it is a moment's choice in one window, not a
/// preference. The layout never carries it, and a layout from before that does is read and ignored.
/// </para>
///
/// <para>
/// Only a fold that differs from the card's own default is remembered, so a card whose default
/// changes in a later release takes it unless the operator had said otherwise, and the stored
/// layout carries a few keys rather than every card ever drawn. The store holds what each card
/// drawn says of itself now (<see cref="Register"/>, called again whenever its parameters move): a
/// card that stops offering to enlarge while enlarged, or leaves the page, puts every card back, so
/// a window is never left standing aside for a card that cannot be restored.
/// </para>
/// </summary>
public sealed class DeskSections
{
    private readonly Action _remember;
    private readonly Dictionary<string, Memory> _kinds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Live> _windows = new(StringComparer.Ordinal);

    /// <param name="remember">Called after every change the layout should keep: the manager saves the desk.</param>
    internal DeskSections(Action remember) => _remember = remember;

    /// <summary>A store that keeps nothing beyond itself, for a card drawn with no window manager.</summary>
    public DeskSections()
        : this(static () => { })
    {
    }

    /// <summary>
    /// Raised with a window's scope whenever a card in it folds, unfolds, is enlarged or restored, or
    /// a card that was enlarged arrives or leaves: every card in that window redraws, because whether
    /// it stands aside depends on the others.
    /// </summary>
    public event Action<string>? Changed;

    /// <summary>
    /// Whether the card under <paramref name="key"/> is folded in this window: what the operator chose
    /// here, else what they last chose for this kind of window, else <paramref name="byDefault"/>.
    /// </summary>
    public bool IsCollapsed(string scope, string? kind, string key, bool byDefault)
        => LiveFor(scope, kind).Collapsed.TryGetValue(key, out var collapsed) ? collapsed : byDefault;

    /// <summary>Folds or unfolds a card, in this window and in its kind's memory.</summary>
    public void SetCollapsed(string scope, string? kind, string key, bool collapsed, bool byDefault)
    {
        var live = LiveFor(scope, kind);
        Write(live.Collapsed, key, collapsed, byDefault);

        if (kind is not null)
            Write(MemoryFor(kind).Collapsed, key, collapsed, byDefault);

        // Enlarged and folded at once would show a bar alone in the window.
        if (collapsed && live.Enlarged == key)
            live.Enlarged = null;

        Raise(scope, kind is not null);
    }

    /// <summary>
    /// Folds or unfolds every collapsible card drawn in the window at once: the Option-click (Alt-click
    /// on Windows) of a disclosure triangle, as the platform's outlines answer it.
    /// </summary>
    public void SetAllCollapsed(string scope, string? kind, bool collapsed)
    {
        var live = LiveFor(scope, kind);
        var memory = kind is null ? null : MemoryFor(kind);

        foreach (var (key, drawn) in live.Drawn)
        {
            if (!drawn.Collapsible)
                continue;

            Write(live.Collapsed, key, collapsed, drawn.ByDefault);
            if (memory is not null)
                Write(memory.Collapsed, key, collapsed, drawn.ByDefault);
        }

        if (collapsed)
            live.Enlarged = null;

        Raise(scope, kind is not null);
    }

    /// <summary>
    /// The key of the card enlarged in this window, while a card under it that may be enlarged now is
    /// drawn; null when none is.
    /// </summary>
    public string? Enlarged(string scope, string? kind)
    {
        var live = LiveFor(scope, kind);
        return live.Enlarged is { } key && live.Drawn.TryGetValue(key, out var drawn) && drawn.Enlargeable ? key : null;
    }

    /// <summary>
    /// Enlarges the card under <paramref name="key"/> — the one card a window shows enlarged, so one
    /// already enlarged gives way — or, with null, puts every card back. The window's own state:
    /// nothing is remembered for the kind, and the layout is not written for it.
    /// </summary>
    public void SetEnlarged(string scope, string? kind, string? key)
    {
        var live = LiveFor(scope, kind);
        var remember = false;

        // An enlarged card shows its rows: one folded by default unfolds to be enlarged.
        if (key is not null)
        {
            var byDefault = live.Drawn.TryGetValue(key, out var drawn) && drawn.ByDefault;
            remember = IsCollapsed(scope, kind, key, byDefault);
            Write(live.Collapsed, key, false, byDefault);
            if (kind is not null)
                Write(MemoryFor(kind).Collapsed, key, false, byDefault);
        }

        live.Enlarged = key;
        Raise(scope, remember && kind is not null);
    }

    /// <summary>
    /// A card under <paramref name="key"/> is on the page in this window, and what it says of itself
    /// now. Cards register as they are drawn, again whenever their parameters move, and leave as they
    /// go (<see cref="Unregister"/>). Two cards may share a key — paired branches of one window, each
    /// drawn in turn — and each is its own <paramref name="owner"/>, so the key is enlargeable while
    /// any card drawn under it is. One that stops being enlargeable while enlarged puts every card back.
    /// A caller that names no owner registers a card of its own each time, left by an
    /// <see cref="Unregister"/> that names none.
    /// </summary>
    public void Register(string scope, string? kind, string key, bool collapsible, bool byDefault, bool enlargeable = false, object? owner = null)
    {
        var live = LiveFor(scope, kind);
        var arrived = !live.Drawn.TryGetValue(key, out var drawn);

        if (arrived)
            live.Drawn[key] = drawn = new Drawn();

        var could = drawn!.Enlargeable;
        drawn.Cards[owner ?? drawn.Anonymous()] = enlargeable;
        drawn.Collapsible = collapsible;
        drawn.ByDefault = byDefault;

        if (live.Enlarged != key)
            return;

        if (could && !drawn.Enlargeable)
        {
            // The card the window stood aside for can no longer be restored by its own key or Escape.
            live.Enlarged = null;
            Changed?.Invoke(scope);
        }
        else if (!could && drawn.Enlargeable)
        {
            // The others drew before a card that could be enlarged arrived, with nothing to stand aside for.
            Changed?.Invoke(scope);
        }
    }

    /// <summary>
    /// A card under <paramref name="key"/> left the page. The last one gone while enlarged, or the last
    /// that could be enlarged, puts every card in the window back.
    /// </summary>
    public void Unregister(string scope, string? kind, string key, object? owner = null)
    {
        var live = LiveFor(scope, kind);

        if (!live.Drawn.TryGetValue(key, out var drawn))
            return;

        var could = drawn.Enlargeable;

        if (!drawn.Leave(owner))
            return;

        if (drawn.Cards.Count == 0)
            live.Drawn.Remove(key);

        if (live.Enlarged == key && (drawn.Cards.Count == 0 || (could && !drawn.Enlargeable)))
        {
            live.Enlarged = null;
            Changed?.Invoke(scope);
        }
    }

    /// <summary>What each kind of window remembers of its folds, for the layout. Null when nothing differs from a default.</summary>
    internal IReadOnlyDictionary<string, DeskLayoutSections>? Capture()
    {
        var kept = _kinds
            .Where(k => k.Value.Collapsed.Count > 0)
            .ToDictionary(
                k => k.Key,
                k => new DeskLayoutSections(new Dictionary<string, bool>(k.Value.Collapsed)),
                StringComparer.Ordinal);

        return kept.Count == 0 ? null : kept;
    }

    /// <summary>
    /// The layout's memory back: every kind's folds replaced, and each window asked about afresh, so a
    /// restored desk opens every window folded as it was left and with nothing enlarged.
    /// </summary>
    internal void Restore(IReadOnlyDictionary<string, DeskLayoutSections>? sections)
    {
        _kinds.Clear();
        _windows.Clear();

        foreach (var (kind, saved) in sections ?? new Dictionary<string, DeskLayoutSections>())
        {
            var memory = MemoryFor(kind);
            foreach (var (key, collapsed) in saved.Collapsed ?? new Dictionary<string, bool>())
                memory.Collapsed[key] = collapsed;
        }
    }

    /// <summary>Forgets every window that has closed, its enlargement with it; its kind's folds stand.</summary>
    internal void Forget(Func<string, bool> isOpen)
    {
        foreach (var id in _windows.Keys.Where(k => !isOpen(ScopeOf(k))).ToList())
            _windows.Remove(id);
    }

    private void Raise(string scope, bool remember)
    {
        Changed?.Invoke(scope);

        if (remember)
            _remember();
    }

    private static void Write(Dictionary<string, bool> into, string key, bool collapsed, bool byDefault)
    {
        if (collapsed == byDefault)
            into.Remove(key);
        else
            into[key] = collapsed;
    }

    private Memory MemoryFor(string kind)
    {
        if (!_kinds.TryGetValue(kind, out var memory))
            _kinds[kind] = memory = new Memory();

        return memory;
    }

    /// <summary>
    /// A window's own state, by its id and the kind it shows: a window that follows a link to another
    /// kind of page asks about that kind's cards, not the last page's. Seeded with its kind's folds,
    /// never with an enlargement.
    /// </summary>
    private Live LiveFor(string scope, string? kind)
    {
        var id = scope + "\n" + kind;
        if (_windows.TryGetValue(id, out var live))
            return live;

        live = new Live();
        if (kind is not null && _kinds.TryGetValue(kind, out var memory))
        {
            foreach (var (key, collapsed) in memory.Collapsed)
                live.Collapsed[key] = collapsed;
        }

        _windows[id] = live;
        return live;
    }

    private static string ScopeOf(string id) => id[..id.IndexOf('\n')];

    private sealed class Memory
    {
        public Dictionary<string, bool> Collapsed { get; } = new(StringComparer.Ordinal);
    }

    private sealed class Live
    {
        public Dictionary<string, bool> Collapsed { get; } = new(StringComparer.Ordinal);
        public string? Enlarged { get; set; }
        public Dictionary<string, Drawn> Drawn { get; } = new(StringComparer.Ordinal);
    }

    private sealed class Drawn
    {
        private readonly Stack<object> _anonymous = new();

        /// <summary>Each card drawn under the key, and whether it may be enlarged as it last said.</summary>
        public Dictionary<object, bool> Cards { get; } = new(ReferenceEqualityComparer.Instance);

        public bool Collapsible { get; set; }
        public bool ByDefault { get; set; }

        /// <summary>Whether any card drawn under the key may be enlarged now.</summary>
        public bool Enlargeable => Cards.ContainsValue(true);

        /// <summary>A stand-in owner for a caller that names none, left in turn by <see cref="Leave"/> with none.</summary>
        public object Anonymous()
        {
            var token = new object();
            _anonymous.Push(token);
            return token;
        }

        /// <summary>Takes the card off; false when it was not on.</summary>
        public bool Leave(object? owner)
        {
            if (owner is null)
                return _anonymous.TryPop(out var token) && Cards.Remove(token);

            return Cards.Remove(owner);
        }
    }
}
