# Modality — when to interrupt

Read this **before** adding any dialog, sheet, or alert.

---

## The decision rule

As it is written into `DeskSheet.razor`, where anyone adding a sheet
will read it:

> Use a sheet when the task is self-contained and completing it is the only goal.
> Use `DeskDialog`, which floats, when the operator needs to see or compare other
> things while working. **Comparison is never modal. If you are unsure, do not be
> modal.**

Modality is a claim that nothing else in the application matters until this is
answered. That claim is true far less often than dialogs are built.

---

## The three tiers

| Tier | Modal? | For | Template |
|---|---|---|---|
| **Floating panel** | no | anything the operator compares, references, or works alongside | `DeskDialog.razor` |
| **Sheet** | yes | one self-contained task — a form that must complete or cancel, a multi-step configuration | `DeskSheet.razor` |
| **Alert** | yes | the operator must decide *before anything else happens* | `DeskAlert.razor` + `DeskAlerts.cs` |

The modal tier sits **beside** a floating layer; it does not replace it. An
application whose core workflow is comparing two things has no business making
either of them modal — that is a workflow you have broken, not a dialog you have
styled.

---

## Recipe: the floating panel

`DeskDialog` is the panel: a title bar to drag it by, a close key, and your content. The
rules that make it work with this system:

- Opaque body for anything holding data; a material only if it is chrome.
- It does **not** take the scrim, and it does not trap focus.
- Multiple can be open at once. That is the point.
- If you find yourself adding a scrim "just for this one", you wanted a sheet.

---

## Recipe: the sheet

```csharp
// IDeskSheets Sheets, injected
var sheet = await Sheets.ShowAsync<MyTaskSheet>(parameters, width: "480px");
var result = await sheet.Result;

if (result is { Canceled: false, Data: true }) { /* committed */ }
```

`IDeskSheets` decides the scrim, the dismissal rules and the maximum width once, so no
call site carries a block of `DialogOptions`. Inside, `DeskSheet` gives you `Title`, `Subtitle`, body content and a `Footer`.

- **Exactly one `Filled` button in the footer** — the one that completes the task.
  Cancel is `Plain` beside it.
- **A sheet that cannot be cancelled is a trap.** Always leave a way out: the
  close button, Escape, or both.
- **Width**: `MudDialog` owns its outer element, so the sheet cannot wrap itself in
  a sized container. The real width comes from `DialogOptions.MaxWidth`, which
  `DeskSheets` sets to `Small`. The `Width` parameter applies `min-width` to the inner body, which only keeps a thin
  sheet from collapsing to a tooltip. Do not try to size the dialog from inside.
- The entrance rises from slightly below and settles — the motion says it came
  from the task, not from the edge of the screen.

---

## Recipe: the alert

One `await` at the call site. That is the entire design goal:

```csharp
if (!await Alerts.ConfirmAsync(
        heading: "Delete this run?",
        message: "Its output and logs are removed. This cannot be undone.",
        confirmLabel: "Delete run",
        cancelLabel: "Keep it",
        destructive: true))
{
    return;
}
```

Without a service like this, every confirmation is six lines of
`DialogParameters` and a cast — enough friction that call sites quietly **skip the
confirmation** instead. The service exists so guarding a destructive action costs
one `await`.

An alert is confirmations and destructive gates, **nothing else**. It is not a
place to show information the operator did not ask about. A step that is easy to take back
needs no alert: `InlineConfirm` asks in place, puts focus on Cancel, and returns it when
answered.

---

## The four conventions that are load-bearing

### 1. Destructive confirms are red and are never the default

Making the dangerous button answer Enter is how people delete things they meant to
keep. `Destructive="true"` renders the confirm red **and** refuses it the default.

### 2. The default button is focused on open — literally

"Default" must mean *focused*, not *painted*.

A `box-shadow` copied from `--focus-ring`, drawn on the confirm button while focus
sits somewhere else entirely and Enter activates nothing, is indistinguishable
from a real ring to a keyboard operator. That is **worse than no marking at all**,
and it shipped once before it was caught.

So `DeskAlert` focuses the default button in `OnAfterRenderAsync(firstRender)`.
Enter then activates it *because it is focused*, and the ring that appears is the
browser's own `:focus-visible` — earned rather than drawn. It appears when a
keyboard opened the alert and stays away when a pointer did.

A destructive alert focuses its **own panel**, not a button: Return does nothing, neither
key is the default, and convention 1 holds in the keyboard channel too and not only in
the paint. Tab reaches the keys, and Escape still cancels.

Two mechanics behind this:

- MudBlazor's dialog traps the tab ring but **does not choose a starting point**,
  and the HTML `autofocus` attribute is not honoured for content the renderer
  inserts after load. So focus must be set in code.
- **`DeskButton` exposes a `FocusAsync()` forwarder** for this. `@ref` on a
  component hands back the *component*, not an element, so a parent has no other
  route through the boundary. It passes the call to the `MudButton`, or to the plain
  `<button>` where `DeskNative.Button` is on, and is a safe no-op before the first
  render has produced an element.

### 3. Labels name the consequence, not the acknowledgement

**"Delete run"**, not **"OK"**. A button that says OK is asking the operator to
remember what they clicked — and by the time they are reading the buttons, they
have often stopped reading the heading.

The cancel label is worth writing too: "Keep it" beats "Cancel" when the heading
is a question about deleting.

### 4. Read the `DialogResult`. Never rely on `OnCancel`

This is the one that produces silent data loss.

**Escape and a backdrop click go through MudBlazor's own cancel path and never
reach your component's handlers.** An `OnCancel` callback, an `OnClosed` on the
component, a flag the sheet sets on its way out — all of them are bypassed by the
two dismissal routes operators actually use.

So the outcome is read from the result, at the call site:

```csharp
var result = await dialog.Result;
return result is { Canceled: false, Data: true };
```

An unanswered question is a **no**. Only an explicit confirm reads as true.

`OnCancel` on `DeskSheet` is still useful — for cleanup the sheet itself owns. It
is not useful for knowing what happened.

---

## `BackdropClick` — the tradeoff

`DialogOptions.BackdropClick` decides whether clicking outside dismisses.

| | `BackdropClick = false` | `BackdropClick = true` |
|---|---|---|
| **Use for** | alerts | sheets |
| **Why** | a decision is not dismissed by missing the alert | trapping an operator behind a panel they only wanted to glance past is its own hostility |

`DeskAlerts` sets `BackdropClick = false` and `CloseOnEscapeKey = true`. That
pairing is deliberate: Escape is a **deliberate** dismissal and reads as "no";
a stray click near the edge of a modal is not a decision at all.

`DeskSheets` sets `BackdropClick = true` for every sheet: every dismissal reads as
cancelled, so a stray click costs the draft and never a bad write. Input too costly to lose
that way belongs in a window, which keeps a draft.

---

## Before you add a modal, in order

1. Does the operator need to see anything else while doing this? → **not modal**.
2. Is it a question with two answers? → **alert**.
3. Is it one self-contained task that must complete or cancel? → **sheet**.
4. Still unsure? → **not modal.**
