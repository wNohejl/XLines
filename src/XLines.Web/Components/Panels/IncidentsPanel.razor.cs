using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using XLines.Core.Entities;
using XLines.Data.Changes;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Reliability;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The Incidents window's state, its load and the operator's writes: a timeline note, a resolve
/// and a mitigation. Each write handler is the operator's alone and says so first
/// (OperatorWriteGuardTests). The markup is <c>IncidentsPanel.razor</c>.
/// </summary>
public partial class IncidentsPanel : PanelBase
{
    [Inject] private XLines.Web.Services.DeskScopes ScopeFactory { get; set; } = default!;
    [Inject] private DeskToasts Toasts { get; set; } = default!;

    protected override IReadOnlySet<string> Watches { get; } = new HashSet<string> { DataTopics.Alerts };

    protected override Task RefreshAsync() => LoadAsync();

    /// <summary>Set when opened from an alert's incident reference elsewhere on the desk.</summary>
    [Parameter] public int? IncidentId { get; set; }

    private IReadOnlyList<Incident> _incidents = [];

    /// <summary>The work and the record, split once per read rather than per render.</summary>
    private IReadOnlyList<Incident> _openIncidents = [];
    private IReadOnlyList<Incident> _resolvedIncidents = [];

    private Incident? _selected;
    private IReadOnlyList<TimelineNote> _timeline = [];

    /// <summary>Distinct rules behind this incident. Usually one, but a source failing two ways at
    /// once is promoted from whichever alert was clicked and can accumulate more.</summary>
    private IReadOnlyList<string> _rules = [];
    private string _rootCause = string.Empty;
    private string _corrective = string.Empty;
    private string _newNote = string.Empty;
    private string? _error;

    /// <summary>Why the last timeline note was not added, said beside the note field.</summary>
    private string? _noteError;
    private int _open;
    private int _resolved;
    private string _mttr = "—";

    private bool CanResolve
        => !string.IsNullOrWhiteSpace(_rootCause)
           && !string.IsNullOrWhiteSpace(_corrective)
           && _selected?.Status != IncidentStatus.Resolved;

    /// <summary>Why the resolve key is grey, or null when it is not.</summary>
    private string? ResolveHint => CanResolve
        ? null
        : _selected?.Status == IncidentStatus.Resolved
            ? "This incident is already resolved."
            : "Both the cause and the corrective action are needed.";

    private int? _aimedAt;
    protected override async Task OnInitializedAsync()
    {
        _aimedAt = IncidentId;
        await LoadAsync();

        // Following an alert's incident number lands on that incident's RCA, not the list.
        if (IncidentId is { } id)
            await SelectAsync(id);
    }

    /// <summary>
    /// The window is a singleton, so following another incident re-aims this one rather than
    /// opening a second, and Back re-aims it at what it showed before. Both arrive here.
    /// </summary>
    protected override async Task OnParametersSetAsync()
    {
        if (IncidentId == _aimedAt)
            return;

        _aimedAt = IncidentId;

        if (IncidentId is { } id)
            await SelectAsync(id);
        else
        {
            _selected = null;
            SyncUnsaved();
        }
    }

    protected override string LoadSubject => "The incidents";

    private Task LoadAsync() => WithActivityAsync(ReadAsync,
        () => _open > 0 ? PulseState.Critical : PulseState.Healthy,
        () => _open > 0 ? $"{_open} open" : "none open");

    /// <summary>
    /// The load in flight, cancelled by the next: an alerts notice reloads this window, and a
    /// slower read must not land after the one that superseded it.
    /// </summary>
    private readonly LatestRead _reads = new();

    protected override void OnDispose() => _reads.Cancel();

    /// <summary>
    /// The list, handed over only by the latest load. The token is taken here, inside the work,
    /// so Try again, which repeats it, starts a read of its own.
    /// </summary>
    private async Task ReadAsync()
    {
        var ct = _reads.Next();

        await LatestRead.HandOverAsync(ct, async () =>
        {
            await using var scope = ScopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IncidentService>();

            // Every open incident, and the newest IncidentService.RecentLimit resolved ones: past
            // the cap, the Resolved tile and the median resolve read over those, not the whole record.
            return await service.GetAllAsync(ct: ct);
        },
        HandOver);
    }

    private void HandOver(IReadOnlyList<Incident> incidents)
    {
        _incidents = incidents;
        _openIncidents = _incidents.Where(i => i.Status != IncidentStatus.Resolved).ToList();
        _resolvedIncidents = _incidents.Where(i => i.Status == IncidentStatus.Resolved).ToList();
        _open = _openIncidents.Count;
        _resolved = _resolvedIncidents.Count;

        var durations = _incidents
            .Where(i => i.TimeToResolve is not null)
            .Select(i => i.TimeToResolve!.Value)
            .OrderBy(t => t).ToList();

        _mttr = durations.Count == 0 ? "—" : Duration(durations[durations.Count / 2]);
    }

    /// <summary>
    /// Opens an incident. Caught here: it runs from a row's click and a link's, and an exception
    /// out of an event handler ends the circuit, the whole desk with it.
    /// </summary>
    private async Task SelectAsync(int id)
    {
        try
        {
            await using var scope = ScopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IncidentService>();

            var shown = _selected?.Id;
            _selected = await service.GetAsync(id);
            _error = null;
            _noteError = null;

            // A note half-typed on one incident is not carried to the next, where Add would post it.
            // Nor is a half-written analysis; but the same incident read again, after a note or a
            // mitigation, keeps what is typed: the stored row does not hold it yet.
            if (shown != id)
            {
                _newNote = string.Empty;
                _rootCause = _selected?.RootCause ?? string.Empty;
                _corrective = _selected?.CorrectiveActions ?? string.Empty;
            }

            if (_selected is not null)
            {
                _timeline = IncidentService.Deserialise(_selected.Timeline);

                _rules = _selected.Alerts
                    .Select(a => a.RuleKey)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(k => k, StringComparer.Ordinal)
                    .ToList();
            }

            SyncUnsaved();
            Remember(_selected?.Id);
        }
        catch (Exception ex)
        {
            Log.LogError(ex, "Incident #{Id} did not open", id);
            _selected = null;
            SyncUnsaved();
            Remember(null);
            Toasts.Fail("The incident did not open. Try again.");
        }
    }

    /// <summary>
    /// Tells the window whether the analysis holds words the incident does not, so closing it asks first.
    /// </summary>
    private void SyncUnsaved()
        => MarkUnsaved(_selected is { } shown
                       && ((_rootCause ?? string.Empty) != (shown.RootCause ?? string.Empty)
                           || (_corrective ?? string.Empty) != (shown.CorrectiveActions ?? string.Empty)),
            "this root-cause analysis");

    private void BackToList()
    {
        _selected = null;
        SyncUnsaved();
        Remember(null);
    }

    /// <summary>
    /// Writes what the window shows into its own parameters, as the Odds window does. The desk
    /// re-aims a singleton only when it is asked for something its parameters do not already say:
    /// left holding the incident after All incidents, following that same incident again from Ops
    /// matched, changed nothing, and the window stayed on the list.
    /// </summary>
    private void Remember(int? id)
    {
        _aimedAt = id;

        if (WindowId is null || Manager.Find(WindowId) is not { } window)
            return;

        if ((window.Parameters.GetValueOrDefault(nameof(IncidentId)) as int?) == id)
            return;

        WindowManager.Aim(window.Parameters, id is { } aimed
            ? new Dictionary<string, object> { [nameof(IncidentId)] = aimed }
            : new Dictionary<string, object>());

        // A title naming the incident it was opened on would name the wrong one now.
        window.TitleOverride = null;
    }

    // One flag a write: a second press while the first is being stored would store it twice.
    private bool _noteBusy;
    private bool _resolveBusy;
    private bool _mitigateBusy;

    private async Task AddNoteAsync()
    {
        if (!Manager.Access.CanOperate)
            return;

        if (_selected is null || _noteBusy)
            return;

        _noteBusy = true;

        try
        {
            await using var scope = ScopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IncidentService>()
                .AddNoteAsync(_selected.Id, _newNote);

            _newNote = string.Empty;
            await SelectAsync(_selected.Id);
        }
        catch (Exception ex)
        {
            // The note stays in its field, so the operator sends it again rather than retyping it.
            Log.LogError(ex, "A note was not added to incident #{Id}", _selected?.Id);
            _noteError = "The note was not saved. Try again.";
        }
        finally
        {
            _noteBusy = false;
        }
    }

    private async Task ResolveAsync()
    {
        if (!Manager.Access.CanOperate)
            return;

        if (_selected is null || _resolveBusy)
            return;

        _resolveBusy = true;

        try
        {
            await using var scope = ScopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IncidentService>()
                .ResolveAsync(_selected.Id, _rootCause, _corrective);

            _error = null;
            var id = _selected.Id;
            await LoadAsync();
            await SelectAsync(id);

            // Resolving closes the loop somewhere the operator is not looking: the desk's open
            // count, the pulse, and the Ops window's incident metric all move. The status tag
            // on this page already confirms the resolve itself, so the notice reports the
            // wider consequence rather than repeating it.
            //
            // The failure path deliberately does not toast. A rejected resolve needs the
            // operator to edit the two fields above it, and a notice that has auto-dismissed
            // cannot be read next to the field it is about — that stays in _error, inline.
            Toasts.Success($"Incident #{id} resolved — {(_open == 0 ? "none" : _open.ToString())} still open.");
        }
        catch (ArgumentException ex)
        {
            // The service refuses a blank field; say which, in the desk's words, beside it.
            Log.LogWarning(ex, "Incident #{Id} was not resolved", _selected?.Id);
            _error = ex.ParamName == "correctiveActions"
                ? "A corrective action is needed to resolve the incident."
                : ex.ParamName == "rootCause"
                    ? "A root cause is needed to resolve the incident."
                    : "The incident was not saved. Try again.";
        }
        catch (Exception ex)
        {
            Log.LogError(ex, "Incident #{Id} was not resolved", _selected?.Id);
            _error = "The incident was not saved. Try again.";
        }
        finally
        {
            _resolveBusy = false;
        }
    }

    private async Task MitigateAsync()
    {
        if (!Manager.Access.CanOperate)
            return;

        if (_selected is null || _mitigateBusy)
            return;

        _mitigateBusy = true;

        try
        {
            await using var scope = ScopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IncidentService>()
                .SetStatusAsync(_selected.Id, IncidentStatus.Mitigated);

            await SelectAsync(_selected.Id);
        }
        catch (Exception ex)
        {
            // Inline, under the form whose key it was, as a failed resolve is.
            Log.LogError(ex, "Incident #{Id} was not marked mitigated", _selected?.Id);
            _error = "The incident was not updated. Try again.";
        }
        finally
        {
            _mitigateBusy = false;
        }
    }

    private static DeskState StatusState(IncidentStatus status) => status switch
    {
        IncidentStatus.Open => DeskState.Negative,
        IncidentStatus.Mitigated => DeskState.Warning,
        _ => DeskState.Positive
    };

    /// <summary>Critical reads as Negative; anything below it is Warning.</summary>
    private static DeskState SeverityState(AlertSeverity severity)
        => severity == AlertSeverity.Critical ? DeskState.Negative : DeskState.Warning;

    private static string Duration(TimeSpan t) => t.TotalMinutes switch
    {
        < 60 => $"{t.TotalMinutes:F0}m",
        < 1440 => $"{t.TotalHours:F1}h",
        _ => $"{t.TotalDays:F1}d"
    };
}
