using XLines.Core.Entities;
using XLines.Data.Changes;
using XLines.Data.Gamecast;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Web.Components.Desk;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Windowing;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace XLines.Web.Components.Panels;

/// <summary>The Replays window's read, its filters and its writes; the markup is <c>ReplaysPanel.razor</c>.</summary>
public partial class ReplaysPanel : PanelBase
{
    [Inject] private IReplays Replays { get; set; } = default!;
    [Inject] private GamecastCue Cue { get; set; } = default!;
    [Inject] private DeskToasts Toasts { get; set; } = default!;

    /// <summary>Why a game is on the list, as the Kept switch cuts by it.</summary>
    public enum KeptBy
    {
        All,
        Saved,
        Wagered
    }

    private static readonly IReadOnlyList<DeskSwitchOption<KeptBy>> KeptOptions =
    [
        new(KeptBy.All, "All", "Every game held"),
        new(KeptBy.Saved, "Saved", "Games you saved"),
        new(KeptBy.Wagered, "Wagered", "Games you have a wager on")
    ];

    private static int HeldDays => (int)ReplayService.HeldForWager.TotalDays;

    protected override string LoadSubject => "The saved games";

    /// <summary>
    /// A save, and a wager logged on a game, are <c>journal</c> notices; a game that starts or ends is a
    /// <c>games</c> one, any game's, since one saved ahead of its start is on no list until it starts.
    /// </summary>
    protected override IReadOnlySet<string> Watches { get; } = new HashSet<string>
        { DataTopics.Journal, DataTopics.Games, DataTopics.Plays };

    /// <summary>Plays only of the games listed: a Sunday's other games write one every few seconds.</summary>
    protected override IReadOnlyDictionary<string, IReadOnlySet<string>> WatchesIds => _ids;

    private IReadOnlyDictionary<string, IReadOnlySet<string>> _ids =
        new Dictionary<string, IReadOnlySet<string>> { [DataTopics.Plays] = new HashSet<string>() };

    private readonly LatestRead _reads = new();
    private IReadOnlyList<ReplayGame> _games = [];
    private KeptBy _kept = KeptBy.All;
    private string _sport = SportPicker.All;
    private bool _hideScores;
    private int? _writing;

    private bool Operator => Manager.Access.CanOperate;

    private IReadOnlyList<ReplayGame> Shown =>
    [
        .. _games.Where(g => (_sport.Length == 0 || g.Game.Sport?.Key == _sport)
                             && (_kept == KeptBy.All || (_kept == KeptBy.Saved ? g.Saved : g.Wagers > 0)))
    ];

    /// <summary>
    /// The leagues on the list, offered once there are two to choose between, and the one chosen
    /// though its last game has gone, so the filter that hides the rest is never out of sight.
    /// </summary>
    private IReadOnlyList<SportChoice> Sports
    {
        get
        {
            var keys = _games.Select(g => g.Game.Sport?.Key).OfType<string>()
                .Concat(_sport.Length > 0 ? [_sport] : []).Distinct().Order().ToList();
            return keys.Count > 1 || _sport.Length > 0 ? SportChoice.Of(keys) : [];
        }
    }

    private string? Message => _games.Count == 0
        ? null
        : Shown.Count == _games.Count ? Games(_games.Count) : $"{Shown.Count} of {Games(_games.Count)}";

    private static string Games(int n) => n == 1 ? "1 game" : $"{n:N0} games";

    private static string Count(int n) => n > 0 ? n.ToString("N0") : "—";

    private static string Verb(Game game) => game.Status == GameStatus.Live ? "Follow" : "Replay";

    /// <summary>Why a game cannot be watched back; null for one that can.</summary>
    private static string? NoReplay(ReplayGame held)
        => !GamecastSports.Covers(held.Game.Sport?.Key)
                ? $"No replay: the Gamecast does not draw {held.Game.Sport?.Key.ToUpperInvariant()} games"
            : !GamecastOffer.Offered(held.Game) ? "No replay yet: the game has not started"
            : held.Plays == 0 ? "No replay: no plays are held for this game"
            : null;

    protected override Task OnInitializedAsync() => LoadAsync();

    protected override Task RefreshAsync() => LoadAsync();

    private Task LoadAsync()
        => WithActivityAsync(ReadAsync,
            settle: () => _games.Count == 0 ? PulseState.Idle : PulseState.Healthy,
            status: () => _games.Count == 0 ? "nothing saved" : Games(_games.Count));

    private async Task ReadAsync()
    {
        var ct = _reads.Next();

        await LatestRead.HandOverAsync(ct, () => Replays.ListAsync(Operator, ct), games =>
        {
            _games = games;
            _ids = new Dictionary<string, IReadOnlySet<string>>
            {
                [DataTopics.Plays] = games.Select(g => g.Game.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet()
            };
        });
    }

    /// <summary>The Gamecast beside the list: a final at its first play, a game still on followed live.</summary>
    private void Watch(Game game)
    {
        if (game.Status == GameStatus.Final)
            Cue.FromTheStart(game.Id);

        Manager.OpenGamecast(game.Id, WindowShortcuts.Describe(game), beside: WindowId);
    }

    private void OpenBoard()
    {
        if (Manager.Catalog.Find(WindowCatalog.Board) is { } board)
            Manager.Open(board);
    }

    private void ShowEvery() => (_kept, _sport) = (KeptBy.All, SportPicker.All);

    private Task SaveAsync(Game game)
        => WriteAsync(game, async () =>
        {
            if (await Replays.SaveAsync(game.Id))
                Toasts.Success($"{WindowShortcuts.Describe(game)} is saved.");
            else
                Toasts.Fail($"{WindowShortcuts.Describe(game)} was not saved: the game is no longer held.");
        }, "was not saved");

    /// <summary>Lets a game go at once, with Undo on the notice rather than a question before it.</summary>
    private Task RemoveAsync(Game game)
        => WriteAsync(game, async () =>
        {
            await Replays.UnsaveAsync(game.Id);
            Toasts.Removed($"{WindowShortcuts.Describe(game)} is no longer saved.",
                () => _ = InvokeAsync(async () =>
                {
                    await WriteAsync(game, () => Replays.SaveAsync(game.Id), "was not saved again");
                    StateHasChanged();
                }));
        }, "is still saved");

    private async Task WriteAsync(Game game, Func<Task> write, string failed)
    {
        if (_writing is not null || !Operator)
            return;

        _writing = game.Id;
        try
        {
            await write();
        }
        catch (Exception ex)
        {
            Log.LogError(ex, "Game {GameId} {Failed}", game.Id, failed);
            Toasts.Fail($"{WindowShortcuts.Describe(game)} {failed}.");
        }
        finally
        {
            _writing = null;
        }

        await LoadAsync();
    }

    protected override void OnDispose() => _reads.Cancel();
}
