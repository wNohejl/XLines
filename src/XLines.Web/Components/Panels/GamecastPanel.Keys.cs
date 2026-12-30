using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using XLines.Core.Entities;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The view card's keys (the Vue desk's <c>useViewKeys.js</c>): P plays and pauses, Shift with Left and
/// Right steps a drive, and L goes back to live, or off the play a final stands on. Heard only from
/// inside the card, by gamecastview.js, which leaves alone a key the card has no use for now
/// (<see cref="ViewKeys"/>), one held with Ctrl, Alt or Meta, and one meant for a field or a menu.
/// </summary>
public partial class GamecastPanel
{
    private ElementReference _viewEl;
    private string? _keysOn;
    private bool _keysTried;
    private DotNetObjectReference<GamecastPanel>? _self;
    private IJSObjectReference? _keys;

    /// <summary>Whether this render drew the card, so its element is there to listen on.</summary>
    private bool _viewDrawn;

    /// <summary>The keys that do something now, by the names the module has for them.</summary>
    private string ViewKeys()
    {
        var keys = new List<string>(4);
        if (Walkable > 0 && Replay.Ready)
            keys.Add("play");
        if (Shape.HasDrives)
            keys.AddRange(["drive-back", "drive-next"]);

        // Unspoiled there is no letting go of the play that does not show the final.
        if (!Unspoiled && (Reviewing || _chosenPlay is not null))
            keys.Add("live");
        return string.Join(' ', keys);
    }

    /// <summary>One of the card's keys was pressed.</summary>
    [JSInvokable]
    public void OnViewKey(string key)
    {
        if (_disposing || !ViewKeys().Split(' ').Contains(key))
            return;

        switch (key)
        {
            case "play":
                Replay.Toggle();
                break;
            case "drive-back":
                StepDrive(-1);
                break;
            case "drive-next":
                StepDrive(1);
                break;
            case "live" when _game?.Status == GameStatus.Live:
                FollowLiveDrive();
                break;
            case "live":
                ShowFinal();
                break;
        }

        StateHasChanged();
    }

    private async Task WatchKeysAsync()
    {
        if (!_viewDrawn || _keysTried && _keysOn == _viewEl.Id)
            return;

        (_keysTried, _keysOn) = (true, _viewEl.Id);
        await ReleaseKeysAsync();
        await QuietAsync(async () =>
        {
            var module = await JS.InvokeAsync<IJSObjectReference>("import", GamecastViewModule.Path);
            if (module is null || _disposing)
                return;

            await using (module)
                _keys = await module.InvokeAsync<IJSObjectReference>("watchViewKeys", _viewEl, _self ??= DotNetObjectReference.Create(this));
        });

        if (_disposing)
            await ReleaseKeysAsync();
    }

    private async Task ReleaseKeysAsync()
    {
        if (Interlocked.Exchange(ref _keys, null) is not { } keys)
            return;

        await QuietAsync(async () =>
        {
            await using (keys)
                await keys.InvokeVoidAsync("stop");
        });
    }

    /// <summary>A page that is not there, or a module that will not load, leaves the card's own keys drawn on it.</summary>
    private static async Task QuietAsync(Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or OperationCanceledException)
        {
        }
    }
}
