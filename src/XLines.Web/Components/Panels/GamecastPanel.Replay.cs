using XLines.Core.Entities;
using XLines.Web.Services;
using Microsoft.AspNetCore.Components;

namespace XLines.Web.Components.Panels;

/// <summary>
/// A finished game opened to be watched back from the Replays window (ADR 0036): the cursor stands on
/// its first play, and Next walks the game from there. Opened from anywhere else a final keeps its own
/// choice, the last scoring drive.
/// </summary>
public partial class GamecastPanel
{
    [Inject] private GamecastCue Cue { get; set; } = default!;

    protected override void OnInitialized() => Cue.Asked += OnCue;

    /// <summary>Already on the desk with its plays, the window has no load coming to take the cue at.</summary>
    private void OnCue(int gameId)
    {
        if (gameId != GameId)
            return;

        _ = InvokeAsync(() =>
        {
            if (_released || _loading || _playsOf != GameId)
                return;

            TakeCue();
            StateHasChanged();
        });
    }

    /// <summary>Stands on the first play the graphic draws, when this game was asked for from the start.</summary>
    private void TakeCue()
    {
        if (!Cue.Take(GameId) || _game?.Status != GameStatus.Final)
            return;

        var first = Shape.HasDrives
            ? Steppable().FirstOrDefault()
            : _plays.FirstOrDefault(p => PlacedShot(p.Sequence));

        if (first is not null)
            PinPlay(first.Sequence);
    }
}
