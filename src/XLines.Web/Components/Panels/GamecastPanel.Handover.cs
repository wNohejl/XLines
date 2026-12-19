using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The change of possession, shown (2026-12-10, MIN at NE: an interception landed and the window
/// had an empty field and a three-letter "INT" in the drive chart to say so).
///
/// <para>
/// The field draws one drive, the one in progress, and the play that gives the ball away is the
/// last of a drive that is over the moment it lands — usually after the scoreboard has already
/// handed the ball to the other side. So the play the game turned on was the one play the field
/// never played out. Three things answer that, all from one reading of the plays held
/// (<see cref="GamecastTelemetry.TakeawayOf"/>), and none of them a new read:
/// </para>
///
/// <list type="bullet">
/// <item>The drive that ended is <b>held</b> on the field for <see cref="HandoverHold"/> from the
/// moment its last play lands in this window (<see cref="HeldDrive"/>): the play flies and is
/// called there as any play is, and only then does the field go to the new drive.</item>
/// <item>The new drive's field, empty until its first snap, carries the <b>takeaway</b>
/// (<see cref="FieldFrame.Takeaway"/>): where the ball was taken and by whom, and the line under
/// the field says the same in words. This part needs no arrival: a window opened between the
/// turnover and the next snap shows it too.</item>
/// <item>The title, which stays in view while the plays scroll, says it for a few seconds beside
/// the next snap: "Interception · MIN ball" (<see cref="Handover.Words"/>).</item>
/// </list>
///
/// <para>
/// A turnover that scored is the score's to show (the title's "+7", the hero's tag), and a kick's
/// is not one side handing the other the ball where it lies; neither is a handover
/// (<see cref="GamecastTelemetry.TakeawayOf"/>).
/// </para>
/// </summary>
public partial class GamecastPanel
{
    /// <summary>
    /// How long the drive that ended stays on the field once its last play lands: the longest
    /// flight (1.8 seconds), the call's hold and fade, and a beat to read where the ball went,
    /// before the field is the other side's.
    /// </summary>
    public static readonly TimeSpan HandoverHold = TimeSpan.FromSeconds(8);

    /// <summary>
    /// A turnover that landed in this window: the play, the drive it ended, when it landed, a
    /// number of its own so the title's tag is drawn (and runs) once, and the tag's words.
    /// </summary>
    private sealed record Handover(long PlayId, int Drive, DateTimeOffset Since, int Key, string Words);

    /// <summary>
    /// Whether the field is seen from above, not as a broadcast shows it (FieldGraphic's Broadcast),
    /// which is how a window opens. The window's, not the field's: the live field and a replayed
    /// drive are two fields, and the choice is one. Kept for as long as the window is open.
    /// </summary>
    private bool _overhead;

    private void SetView(bool broadcast) => _overhead = !broadcast;

    private Handover? _handover;
    private int _handovers;

    /// <summary>
    /// After an append that added plays to a live game: when the game now stands on a takeaway
    /// this window did not hold before, the handover starts — the title says it, and the drive is
    /// held on the field. A takeaway already held (a correction read again) starts nothing, and a
    /// read that brought the turnover and the next snap together is past it already.
    /// </summary>
    private void MarkHandover(IReadOnlyList<GamecastPlay> held)
    {
        if (Frame.Takeaway is not { } taken || _handover?.PlayId == taken.Play.Id)
            return;

        for (var i = held.Count - 1; i >= 0; i--)
        {
            if (held[i].Id == taken.Play.Id)
                return;
        }

        var taker = taken.HomeGave ? _header?.Away.Abbrev : _header?.Home.Abbrev;
        var handover = new Handover(taken.Play.Id, DriveKeyOf(taken.Play), Now, ++_handovers,
            GamecastText.HandoverTag(taken.Call, taker));

        _handover = handover;
        _ = RedrawAfterHoldAsync(() => _handover?.Key == handover.Key);
    }

    /// <summary>
    /// The drive held on the field through the change of possession: the one the handover's play
    /// ended, for <see cref="HandoverHold"/> from when it landed, while the game still stands on
    /// that takeaway (no snap since) and the operator has not put another drive on the field.
    /// Null otherwise, and for a play filed under no drive, or a drive of neither side.
    /// </summary>
    private GamecastDrive? HeldDrive(FieldFrame frame, DateTimeOffset now)
        => _handover is { } handover && frame.Replay is null
           && frame.Takeaway is { } taken && taken.Play.Id == handover.PlayId
           && now - handover.Since < HandoverHold
           && _driveBySequence.TryGetValue(handover.Drive, out var drive)
           && PlaysOf(drive.Sequence).Count > 0
            ? drive
            : null;

    /// <summary>
    /// The window drawn again once the hold is over, so the field goes to the new drive without
    /// waiting for the feed's next notice. Nothing it does escapes: a window gone meanwhile, or a
    /// later hold of the same kind (<paramref name="still"/> says whether this one is still the
    /// one held), and it does nothing. The one timer for every hold on the field: a handover, a
    /// drive's end (<see cref="MarkDriveEnd"/>) and the last play's replay (<see cref="ReplayLastPlay"/>).
    /// </summary>
    private async Task RedrawAfterHoldAsync(Func<bool> still)
    {
        try
        {
            await Task.Delay(HandoverHold + TimeSpan.FromMilliseconds(50), Clock);

            if (_disposing || !still())
                return;

            await InvokeAsync(StateHasChanged);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or TaskCanceledException)
        {
            // The window went with its circuit: there is no field to draw again.
        }
    }

    /// <summary>The takeaway the game stands on, for a live football game; the same instance while the play is the same, so the field is not redrawn for it.</summary>
    private FieldTakeaway? ComputeTakeaway(FieldTakeaway? was)
    {
        if (_game?.Status != GameStatus.Live || _header is null || !Shape.HasDrives || _playsOf != GameId)
            return null;

        var now = GamecastTelemetry.TakeawayOf(_plays, _header.Home.Id, _header.Away.Id);
        return now is not null && was is not null && ReferenceEquals(was.Play, now.Play) ? was : now;
    }

    /// <summary>The line under the field while the game stands on a takeaway: "NE drive over: Interception by Demmings. MIN ball."</summary>
    private string TakeawayLine(FieldTakeaway taken)
        => GamecastText.TakeawayLine(
            taken.HomeGave ? _header?.Home.Abbrev : _header?.Away.Abbrev,
            taken.Words,
            taken.HomeGave ? _header?.Away.Abbrev : _header?.Home.Abbrev);
}
