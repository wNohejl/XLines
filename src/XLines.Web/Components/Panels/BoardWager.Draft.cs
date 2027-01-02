using XLines.Web.Services;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The bet kept across a reload (<see cref="WagerDraft"/>): written after a render that changed
/// it, read once when the window is built again.
/// </summary>
public partial class BoardWager
{
    // What the door alone gives, so a window nobody has touched keeps nothing. Null on a window
    // that came back with a draft: from then on whatever it holds is kept.
    private string? _doorDraft;

    private bool _applying;

    /// <summary>Only a window of its own has a place to keep a draft: an embedded form's window is its host's.</summary>
    private bool KeepsDraft => !Embedded && WindowId is not null;

    private WagerDraft? KeptDraft()
        => KeepsDraft ? WagerDraft.Read(Manager.Find(WindowId!)?.Draft) : null;

    protected override void OnAfterRender(bool firstRender)
    {
        // Not while a door is being applied, when half of it would be kept, nor while the game
        // could not be read, when keeping the blank window would lose the bet to a failed query.
        if (!KeepsDraft || _applying || _doorFailed || _saving || _door is null || (_gameId is not null && Row is null))
            return;

        var now = DraftNow().Write();
        Manager.KeepDraft(WindowId!, now == _doorDraft ? null : now);
    }

    private WagerDraft DraftNow()
    {
        // A price the window typed for the operator from the close is not theirs until they change
        // it: left out, the window types it again and says again where it came from.
        var typed = Typing && (!_fromClose || _typed.Edited);

        return new WagerDraft
        {
            GameId = _gameId,
            Market = _market,
            Outcome = _outcome,
            Book = _book,
            Manual = _manual && typed,
            Price = typed ? _typed.Price : null,
            Line = typed ? _typed.Line : null,
            TypedBook = typed ? _typed.BookKey : null,
            Stake = _stake,
            Note = string.IsNullOrWhiteSpace(_note) ? null : _note,
            NoGame = _noGame,
            Described = _described,
            SideChosen = _sideChosen,
            Card = OnSlip ? _banked!.Card : null
        };
    }

    /// <summary>The window as it was left, in place of the door it was opened by, which it had moved on from.</summary>
    private async Task ApplyDraftAsync(WagerDraft kept)
    {
        _gameId = kept.GameId;
        await ReadRowAsync();

        _noGame = kept.NoGame;
        _described = kept.Described;
        _market = kept.Market;
        _outcome = kept.Outcome;
        _book = kept.Book;
        _manual = kept.Manual;
        _stake = kept.Stake;
        _note = kept.Note;
        _sideChosen = kept.SideChosen;

        if (kept.Price is not null || kept.Line is not null || kept.TypedBook is not null)
            _typed.Restore(kept.Price, kept.Line, kept.TypedBook);

        Reprice();
        TypeOverClose();

        if (kept.Card is { } card && ShapeNow is { } shape)
            _banked = new Banking(card, shape, Restored: true);

        SyncUnsaved();
        await ReadPriorAsync();
    }
}
