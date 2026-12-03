# Patterns — how common tasks behave

Patterns are the HIG's answer to "what happens when someone…". Each section states Apple's guidance in plain terms, then the web/Blazor translation. For the full page: `https://developer.apple.com/design/human-interface-guidelines/<slug>.md` (slug in each heading).

Contents: [Navigation](#navigation) · [Modality](#modality-modality) · [Loading](#loading-loading) · [Feedback](#feedback-feedback) · [Entering data](#entering-data-entering-data) · [Searching](#searching-searching) · [Settings](#settings-settings) · [Onboarding & launching](#onboarding-and-launching-onboarding-launching) · [Undo & redo](#undo-and-redo-undo-and-redo) · [Offering help](#offering-help-offering-help) · [Managing accounts](#managing-accounts-managing-accounts) · [Notifications](#managing-notifications-managing-notifications) · [Drag & drop](#drag-and-drop-drag-and-drop) · [Charting data](#charting-data-charting-data) · [File management & printing](#file-management-and-printing) · [Collaboration & sharing](#collaboration-and-sharing-collaboration-and-sharing) · [Multitasking & full screen](#multitasking-and-full-screen) · [Privacy](#privacy-privacy)

---

## Navigation

(Not a single HIG page; synthesized from *Designing for iOS/macOS*, *Tab bars*, *Sidebars*, *Navigation bars*, *Split views*.)

Apple recognizes three navigation styles. Pick **one** primary style per app and keep it stable:

| Style | Shape | Phone idiom | Desktop idiom |
|---|---|---|---|
| **Hierarchical** | drill down: list → detail → sub-detail, back out | Navigation bar with Back; push/pop transitions | Split view: list on left, detail on right; breadcrumb or back in the toolbar |
| **Flat** | a few peer sections | Tab bar (3–5 tabs, always visible, labeled) | Sidebar (source list) with sections and groups |
| **Content-driven** | the content itself is the map (a game, a book, a canvas) | custom, but still with an obvious exit | same |

Rules:
- **Always show where people are.** The nav bar title or the selected sidebar/tab item is the current location. `aria-current="page"` on it.
- **One path forward, always a way back.** Hierarchical pages have a Back control at the leading edge; its label is the *previous page's title* (or just a chevron + "Back" if long). Browser back must work (use real routes, not state-only navigation).
- **Tabs switch context, they don't act.** A tab never opens a modal or performs an action; it shows a section. Keep each tab's own navigation stack (returning to a tab restores where you were).
- **Don't mix** a tab bar and a sidebar for the same sections; adapt instead: sidebar ≥ ~700px, tab bar below.
- **Large titles** on top-level phone screens (34px, collapses to 17px semibold centered when scrolling) — they signal "you're at the top of this section".
- **Toolbar/nav-bar actions:** 1–3 on the trailing edge; overflow to a "more" (ellipsis) menu. Don't put a primary action in both the nav bar and the content.
- **Search** belongs in the navigation bar (phone) or toolbar (desktop), see *Searching*.
- **Modals are not navigation.** Don't push a page inside a sheet to go "deeper" into the app; a sheet is a focused side task (see *Modality*).

Web/Blazor: use the router for every screen that someone could want to link to or return to; sidebar + `NavLink` with `Match="NavLinkMatch.Prefix"`; animate route changes with a view-transition or a short opacity/translate, not a full-page flash.

---

## Modality (`modality`)

A modal view takes over until dismissed. Apple is restrictive about it.

**Use modality when** the task is self-contained, needs full attention, or must be completed/cancelled explicitly (composing a message, picking a date range, confirming deletion, a critical error). **Avoid it** for things people may want to do alongside the main content, for "info" that could sit inline, and for navigation.

Presentation types, lightest to heaviest:
| Type | Web equivalent | When |
|---|---|---|
| **Popover** (desktop/tablet) | anchored floating panel, `popover` attribute or `<dialog>` positioned at the anchor | small choices, pickers, quick settings for a control; dismisses on outside click; becomes a sheet on phone |
| **Sheet** | bottom-anchored panel on phone (with grabber, medium/large detents); centered card on desktop | a scoped task with Cancel/Done; most forms and composers |
| **Full-screen modal** | route or full-viewport `<dialog>` | immersive/multistep tasks: media viewing, editing, a multi-page wizard |
| **Alert** | small centered `<dialog role="alertdialog">` | a critical decision or information that must be acknowledged; ≤ 2–3 buttons |
| **Action sheet / confirmation dialog** | bottom-anchored list of buttons (phone) / popover list (desktop) | choose among a few actions in response to a tap, especially destructive confirmation |

Rules:
- **Clear exit.** Every modal has Cancel/Close (leading edge on phone, or an ⓧ) and an obvious primary action. Esc closes; clicking the dimmed backdrop closes *unless* unsaved changes exist, in which case ask ("Discard changes?").
- **One at a time.** Never stack sheets. If a sheet must lead to another, close the first.
- **Title the task.** "New reminder", "Edit profile", "Delete 3 items?" — not "Modal".
- **Keep it shallow.** A sheet with its own navigation stack is a sign you want a full-screen flow or a page.
- **Alerts are rare.** They interrupt; reserve for consequences people must know. Titles are a full sentence or question; message one or two lines; buttons are verbs; destructive button in red and not the default; Cancel on the left (web/macOS convention) with the confirming button on the right. Never an "OK" that just dismisses something that could have been a toast.
- **Confirmation for destructive actions** names what is lost: "Delete 'Q3 report'? This can't be undone."
- **Focus and accessibility:** trap focus, return focus to the opener on close, `aria-labelledby` the title, `aria-describedby` the message.

Web implementation: native `<dialog>` with `showModal()` gives focus trapping, Esc, and the top layer for free. Style the `::backdrop` as `rgba(0,0,0,.4)` (light) / `.6` (dark). Animate: sheet from `translateY(100%)` on phone, from `scale(.96) opacity 0` on desktop. See `blazor-js-implementation.md › Dialogs and sheets`.

---

## Loading (`loading`)

"The best loading finishes before people notice." When they will notice:
- **Show the content's shape**, not a spinner, when the layout is known: skeleton rows in the list, gray blocks where images go. Keep headers, nav, and tabs live during loading so people can leave.
- **Spinner** (indeterminate activity indicator) only when shape is unknown and duration short; put it where the content will appear, or inside the button that started the work (label changes to "Saving…").
- **Progress bar** (determinate) when duration or steps are known; show remaining steps/time if useful.
- **Don't block the whole screen** for a local action; disable the specific control and show activity inline.
- **Delay the indicator** ~150–300ms so fast loads never flicker a spinner.
- **Cache and prefetch** so returning to a screen shows the last state instantly, then refreshes.
- **Launch:** show the first useful screen immediately (static shell first), no splash screens beyond the system one, restore previous state when possible.
- **Errors while loading** turn into an inline message with a Retry action, not an alert.

Blazor: render the skeleton in the component's initial render, kick off data in `OnInitializedAsync`, replace when ready; a `<Deferred Delay="250">` wrapper component prevents flicker (see implementation reference). Server-side Blazor: use streaming rendering or `@attribute [StreamRendering]` so the shell paints first.

---

## Feedback (`feedback`)

- **Acknowledge every action immediately** — press state, then result. Hover (desktop) and press (touch) states on everything interactive.
- **Status in place.** A toggle flips, a row updates, a badge count changes — show the result where the action happened. Reserve toasts (small transient bars at the bottom) for actions whose result isn't visible (e.g. "Copied", "Message sent", "Moved to Trash — Undo").
- **Success is quiet;** errors are specific and actionable; warnings prevent errors before they happen (inline validation, disabled primary button until requirements met *with* an explanation).
- **Don't over-alert.** An alert for every success trains people to dismiss without reading.
- **Haptics** are iOS-only (`navigator.vibrate` is Android-only and coarse); a subtle sound is also not standard on web — skip both.
- **Empty states** are feedback too: explain what the area is for and give the first action (illustration optional and understated).
- **Keep undo close** to destructive or bulk actions (see *Undo*).

Toast spec: bottom-center (phone) or bottom-leading (desktop), 14–15px text on `bg-tertiary` with a hairline, 10–12px radius, auto-dismiss 3–5s, pause on hover, `aria-live="polite"`, at most one visible, optional single action ("Undo"). Never stack five toasts.

---

## Entering data (`entering-data`)

- **Ask only for what you need, when you need it.** Defaults, prefill, and remembered values beat blank fields. Don't require an account to do the first useful thing.
- **Labels always visible.** Placeholder text is a hint, not a label (it disappears on focus). On phone-style grouped forms the label sits at the leading edge of the row, the value at the trailing edge; on desktop forms labels sit above or right-aligned to the left of the field.
- **Right input, right keyboard:** `type="email"`, `inputmode="numeric"`, `autocomplete` tokens (`name`, `email`, `one-time-code`, `postal-code`…), `<input type="date">`/pickers for dates, steppers/sliders for bounded numbers, segmented control for 2–5 options, pull-down/`<select>` for more.
- **Validate kindly:** inline, on blur (not on every keystroke, unless formatting), with specific messages next to the field in red + icon; never clear what was typed; never block typing. Mark required fields only if most are optional; otherwise mark optional ones.
- **Make the primary action available** as soon as it can succeed; if disabled, say why nearby.
- **Secure fields** show/hide toggle; OTP fields auto-advance; avoid asking to retype email.
- **Lists of values** → pickers; dates → calendar/date picker; choose from own data → search field with suggestions.
- **Save progress** in long forms; restore after navigation or crash.

Web/Blazor: `EditForm` + `DataAnnotationsValidator` + per-field `ValidationMessage`; style `.invalid` only after a field has been touched (`@bind:after` / `oninput` to mark touched); put the error text beneath the field in Footnote style, red.

---

## Searching (`searching`)

- **Search field where people expect it:** phone — under the large title (scrolls with content, pins on focus) or in the tab bar's trailing position (iOS 26 style); desktop — in the toolbar, trailing side.
- **Instant results** as people type (debounced ~150–250ms); show **recent searches** and **suggestions** before typing; show **scope** chips/segmented control if there are distinct domains ("All · Files · People").
- **Cancel/clear** controls: an ⓧ clears text; Cancel (phone) exits search and restores the view.
- **Results keep context:** highlight the matching text; group by type if mixed.
- **Empty results** say so plainly with the query ("No results for 'invoce'") and offer a fix (check spelling, broaden scope).
- **Keyboard:** `/` or ⌘K/Ctrl K focuses search on desktop; arrows move through results; Enter opens; Esc clears/exits.

---

## Settings (`settings`)

- **Settings change instantly** — toggles and pickers apply on change; no Save button, no "Apply". If something *must* be confirmed (deleting an account), it's an action row that leads to a confirmation.
- **Grouped lists** with short uppercase-ish or sentence-case **section headers** and **footers** that explain a non-obvious setting in one sentence (Footnote style, secondary color).
- **Row anatomy:** optional leading icon (28px rounded-square, tinted), label (Body), trailing control: toggle, current value + chevron (navigates), value only (read-only), or a menu/`<select>`.
- **Put the most used at top;** destructive/rare ("Sign out", "Delete account") at the bottom, red text, in their own group.
- **No duplicated system settings** — on the web, follow `prefers-color-scheme`, `prefers-reduced-motion`; only expose app-specific preferences.
- **Search** settings when there are more than ~3 screens of them.
- **Reflect state back**: if a setting is disabled by another, dim it and explain in the footer.

---

## Onboarding and launching (`onboarding`, `launching`)

- **Launch fast into something usable.** Restore the last state; don't show a splash beyond the system's; don't ask for sign-in or permissions before people see value.
- **Teach through doing**, not a tour. If onboarding is needed, keep it to 1–3 screens, skippable, with one idea each, and never repeat it.
- **Ask for permissions in context** with a reason, at the moment the feature is used, never on launch.
- **Empty states and gentle tips** (a dismissable inline callout) replace tutorials.
- **Web specifics:** first paint under ~1s with a static shell; respect deep links (a shared URL lands on the thing, then offers sign-in only if required).

---

## Undo and redo (`undo-and-redo`)

- **Make destructive and bulk actions reversible** where feasible; prefer "Undo" in a toast over a confirmation alert for low-stakes deletions (move to Trash, archive, remove tag).
- **Confirm only the irreversible**, and say that it's irreversible.
- **Keyboard:** ⌘Z/Ctrl Z and ⌘⇧Z/Ctrl Y in editors; an Edit menu or toolbar buttons expose the same on desktop.
- **Scope undo to the task**: undoing in a text field doesn't undo a navigation.
- **Name the action** when possible ("Undo delete").

---

## Offering help (`offering-help`)

- **The best help is not needed.** Clear labels, sensible defaults, and inline hints come first.
- **Tooltips** on desktop for icon-only controls (short noun phrase, appears after ~0.5s hover, never contains the only path to understanding).
- **Contextual help** — a small "?" button (macOS idiom) or an info (i) that opens the relevant help topic, placed in the lower corner of a settings pane or dialog, at most one per view.
- **Inline explanations** as Footnote text under a control, not as a modal.
- **Don't** explain the obvious or bury help in a separate app.

---

## Managing accounts (`managing-accounts`)

- **Delay sign-up** until it's needed; allow browsing/trial first.
- **Explain the benefit** of an account at the moment you ask.
- **Minimal fields**; offer Sign in with Apple/Google/passkeys; support autofill (`autocomplete="username"`, `"current-password"`, `"new-password"`, `"webauthn"`).
- **Account deletion** is as easy to find as creation (a red row at the bottom of Account settings) and confirms irreversibility.
- **Never** block the whole app behind a login wall when some content is public.

---

## Managing notifications (`managing-notifications`)

- **Ask permission in context**, explaining what people will get; let them choose types.
- **Each notification is actionable and brief**; group related ones; badge counts reflect truly unread items and clear when seen.
- **In-app notification settings** mirror the categories.
- **Web:** web push permission prompt only after an in-app explanation and an explicit "Enable notifications" tap; never on page load.

---

## Drag and drop (`drag-and-drop`)

- **Visible drag preview** (a lifted, slightly scaled copy with shadow); **clear drop targets** (highlighted with `fill` or tint outline); **spring-loaded** containers optional.
- **Move vs copy** semantics match the system (same app = move; across = copy); show a "+" badge for copy.
- **Always offer a non-drag alternative** (context menu "Move to…", keyboard reordering) — required for accessibility.
- **Web:** native HTML5 drag events for cross-app; pointer events for in-app reordering (smoother); announce reorders with `aria-live`.

---

## Charting data (`charting-data`)

- **Choose the chart for the question** (trend → line; comparison → bar; part-of-whole → use sparingly; distribution → histogram). Prefer simple.
- **Title the chart with the takeaway** ("Steps up 12% this week"), axis labels in Caption style, secondary color; gridlines faint (`separator`).
- **One accent series**, others in gray or a restrained palette; semantic colors only for semantic meaning (red = below target).
- **Interactive details on demand:** tap/hover shows value; keep a text summary and an accessible table (`<table class="visually-hidden">` or `aria-describedby`).
- **Match the type scale and spacing** of the surrounding screen; charts are content, not decoration — no glass.
- (If the `dataviz` skill is available, use it for palette validation and chart specifics.)

---

## File management and printing

(`file-management`, `printing`)
- Use the system's file picker (`<input type="file">`, File System Access API where available), show file name/type/size, support drag-in, and show progress for uploads with cancel.
- Don't invent a custom file browser when the OS one works.
- Printing: provide a print stylesheet (`@media print`) that strips chrome, shows URLs for links, and preserves tables; expose "Print…" with an ellipsis.

---

## Collaboration and sharing (`collaboration-and-sharing`)

- **One Share action** (standard share icon) that opens the system share sheet (`navigator.share` with fallback to copy link / share dialog).
- **Show who's here** with small avatars; show presence and changes gently (cursor colors, "Alex is editing"); avoid interrupting.
- **Links share state**, not just the page (include the selected item/filter in the URL).

---

## Multitasking and full screen

(`multitasking`, `going-full-screen`)
- Design layouts that survive narrow widths (iPad split view, browser side-by-side windows): the same adaptive breakpoints as responsive design; don't assume a wide window on desktop.
- Full-screen mode for media/focus: hide chrome, reveal on hover/tap at the edge, Esc exits, keep a visible exit affordance.
- Preserve state across resizes and when the window is backgrounded.

---

## Privacy (`privacy`)

- Collect the minimum; explain why at the moment of asking; make it easy to revoke.
- Show privacy-relevant state (camera/mic/location in use) with the standard indicators and never hide them.
- Prefer on-device/local processing when possible; be clear when data leaves the device.
