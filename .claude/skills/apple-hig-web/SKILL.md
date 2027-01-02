---
name: apple-hig-web
description: Use when designing, building, restyling or reviewing anything on the Desk (the XLines.Desk package, its source in src/XLines.Desk, or a window in an application on it) or any Apple-like web UI — which control the job calls for and how it is grouped, labelled, sized and coloured; the Desk's tokens, Desk* primitives and MudBlazor seam that draw it; when to be modal; Apple's HIG patterns (navigation, loading, feedback, search, settings, undo); reading a live HIG page as Markdown; and the audit before "done".
---

# Apple HIG on the Desk

Apple's Human Interface Guidelines, applied to a browser app built on MudBlazor. The design
system is **already built** and ships as the `XLines.Desk` package (`dotnet new deskapp` starts
an application on it). This skill exists so that every new window, panel and primitive lands
*inside* that system rather than beside it, and so that each one is the right control, grouped
the way the HIG groups it.

The work has three questions, and the references are filed by them:

| Question | Folder | Read |
|---|---|---|
| **What is drawn?** Which control, how grouped and labelled, the audit | `references/house/` | `components.md` for the control you are about to draw, `forms.md` when the screen asks for anything, `wizards.md` for a task in steps, `type-color-layout.md` for sizes and colours, `audit.md` before "done" |
| **How does the Desk draw it?** Tokens, primitives, modality, the MudBlazor seam | `references/desk/` | `tokens.md` once, `components.md` for each primitive's conventions, `modality.md` before any dialog, sheet or alert, `mudblazor-seam.md` before touching an unstyled Mud component |
| **What does Apple say?** Foundations, patterns, the component catalogue | `references/hig/` | `patterns.md` for navigation, loading, feedback, entering data, searching, settings, undo; `foundations.md` and `components.md` when the house rules do not settle it |

Where `house/` and `hig/` disagree, `house/` wins: it is the HIG as this Desk has ruled on it.
`hig/` uses `--color-*` token names to explain Apple's roles; they are not the Desk's names.

## Where the system lives

The Desk is read in one of two places. **In an application on the package** (one `dotnet new
deskapp` made), the Desk is a NuGet package: its stylesheets, scripts, README and design ADRs are
in the package folder, `~/.nuget/packages/xlines.desk/<version>/` (on Windows
`%USERPROFILE%\.nuget\packages\xlines.desk\<version>\`), its API is the XML documentation beside
the assembly, and every primitive is live in the **Parts bin** window. **In the Desk's own
repository** it is source, under `src/XLines.Desk/`. Read the column for where you are; the
`_content/XLines.Desk/…` path the page loads, the namespaces and the assembly are the same in both.

| The system's part | In an application on the package | In the Desk's repository |
|---|---|---|
| The manual: wiring, every primitive, the tokens, the rules | `README.md` in the package folder | `src/XLines.Desk/README.md` |
| Tokens — surfaces, materials, type ramp, spacing, motion, depth, z | `staticwebassets/css/desk.css` (first token block) | `src/XLines.Desk/wwwroot/css/desk.css` |
| Theme families (dark + light blocks per family) and each family's accents | `staticwebassets/css/themes.css`, `themes-more.css`, `themes-accents.css` | the same files in `src/XLines.Desk/wwwroot/css/` |
| Control recipes — buttons, fields, the gate, tags, sheet, alert, steps | `staticwebassets/css/controls.css` and `desk.css`'s parts (`desk-shell`, `-windows`, `-primitives`, `-feedback`, `-appearance`) | the same files in `src/XLines.Desk/wwwroot/css/` |
| The MudBlazor seam (re-points Mud's variables at the tokens; never `!important`) | `staticwebassets/css/mud-bridge.css` — loads **last** | `src/XLines.Desk/wwwroot/css/mud-bridge.css` |
| Why the system is shaped this way | `docs/adr/` in the package folder | `docs/adr/` (0007, 0008, 0013, 0016, 0020; in this repository also 0030, 0032 and 0034) |
| Primitives, their parameters, and the enums (`DeskEmphasis`, `DeskRole`, `DeskKeySize`, `DeskState`) | `lib/net10.0/XLines.Desk.xml`, the README's Primitives table, and the Parts bin | `src/XLines.Desk/Primitives/` |
| Window chrome — Desk, AppWindow, WindowBar, header, footer, rail, palette, Parts bin | the README's Wiring section | `src/XLines.Desk/Windowing/` |
| The C# palette MudBlazor and the charts read | `DeskPalettes`, `DeskTheme`, `ThemeService` in the XML docs | `src/XLines.Desk/Theming/` |
| The application's own sheet (spends tokens; defines none) | `wwwroot/css/app.css` | `src/XLines.Web/wwwroot/css/xlines.css` |
| Render tests on the `DeskTestContext` bench, and the Desk's conventions as calls | a test project on `XLines.Desk.Testing` (`DeskConventions.All`) | `tests/XLines.Desk.Tests/`, `tests/XLines.Web.Tests/` |
| Fonts — SF via `-apple-system`, self-hosted Inter elsewhere | `staticwebassets/fonts/` | `src/XLines.Desk/wwwroot/fonts/` |

**An application never edits the package's files.** A change the Desk needs — a new primitive,
a token, a fix to a recipe — is made in the Desk's repository and released; the application's
sheet only spends tokens and lays out its own windows.

## Deciding what to draw

1. **Name the job, then the component.** Picking one of a few? Segmented control (2–5
   segments, all visible) or radio buttons. Picking one of many? Pop-up button. On or off?
   Checkbox (macOS forms) or switch (a list row). Small text? Text field with a label.
   An amount that nudges? Stepper beside a field. `house/components.md` has a component for
   every job; a grid of buttons is never the answer to "pick one".

2. **Group by the weakest device that works.** The HIG's order is: negative space, then a
   container shape (a fill), then a separator line. Reach for the next device only when the
   one before fails. The house rule (October 2026, after a borderless pass was rejected) is
   that **a group or card is a fill with one 1px hairline edge** — macOS System Settings
   draws its grouped forms this way, and the HIG's Boxes page allows "a visible border or
   background color". What it forbids is the box inside the box. Rows inside a group are
   divided by **inset separators** and padding, never framed again; a card may hold groups and
   a group holds rows, and nothing below that carries an edge.
   **A section is one card with its name inside it** (November 2026): a header bar at its top,
   the title in the headline style and at most one quiet thing trailing, divided from the rows
   by one full-width hairline — a divider inside the one card, not a second box. The footer that
   explains it sits inside the card too, under the rows. A window of several sections flows them as cards: **more
   width is more columns, never wider cards**. `house/forms.md` has the rules.

3. **One prominent action per view.** Prominence is style, not size. At most one or two
   prominent buttons; the rest are plain. The primary role goes to the likely, non-destructive
   choice. Destructive is red at any weight and never primary.

4. **Say hierarchy with the four label levels and the text styles, not with caps, colour
   or boxes.** Label, secondary, tertiary, quaternary; title 2 / title 3 / headline / body /
   subheadline / footnote. Sentence case throughout — control labels as well as copy, the house
   rule in `house/components.md` — and no all-caps eyebrows.

5. **Colour is for state and for the one accent.** Don't rely on colour alone; don't reuse
   the accent for anything that is not interactive; put the accent on a primary button's
   background, not on its text; keep content layers opaque.

6. **Hit regions are 44pt; controls sit at least a space apart.** Rows in a form are 28–44pt
   tall; fields match their expected input and share widths within a group.

7. **Progressive disclosure.** Show the step being worked; fold what is done to one line
   and what is waiting to one line. Never a control that cannot be used yet.

8. **A pattern the house rules do not cover** — navigation, loading, feedback, searching,
   settings, onboarding, undo — is in `hig/patterns.md`.

## Building it on the Desk

1. **Read `desk/tokens.md`** once, then the token block of `desk.css`. Every colour, radius,
   shadow and duration in new work is a token from there. If the token you need does not
   exist, add it to **every** theme block in `themes.css` and to its C# mirror, and run
   `DeskThemeTests`; never write a literal. `DeskCssConventionTests` fails a literal colour.
2. **Build on the primitives.** A new panel is a `DeskPanelBase` window with `PanelTitle`,
   `PanelHeader`, `PanelSection` and `PanelToolbar`; its sections are `FormGroup` cards (in a
   `.wflow` when there are two or more); its controls are `DeskButton`, `DeskField`,
   `DeskSelect`, `DeskSwitch`, `DeskToggle`, `DeskTabs`, `DeskSteps`; its data is `DeskGrid`,
   `Metric`/`MetricRow` or `DeskChart`; its empty and failed states are `EmptyState` and
   `PanelLoadFailure`; its actions end in a `KeyRow`. Open the Parts bin (catalogue key
   `parts`) to see each one live on the current theme. `desk/components.md` has the
   conventions each carries.
3. **A field is a plain element carrying `.field`**, so `@bind`, validation and native
   attributes keep working. `DeskField` wraps the labelled case; it does not replace the rule.
4. **Read `desk/modality.md` before adding any dialog, sheet or alert.** The desk is never
   modal for comparison (`DeskDialog` floats); `DeskSheet` is for one self-contained task;
   `DeskAlert`, through `IDeskAlerts`, for one decision that names its consequence.
5. **Read `desk/mudblazor-seam.md` before touching an unstyled Mud component.** The failure
   mode is a correct rule that loses the cascade; the eight instances are catalogued.
6. **Write the render test on `DeskTestContext`** in the same commit, and run the host's
   `DeskConventionTests` (every field has a name; the app sheet spends tokens).
7. **Run `house/audit.md`, then the review checklist below,** and screenshot both themes.

## The shape to copy

In any application on the Desk, the **Parts bin** window is the live reference: its Anatomy,
Form group, Steps, Key row and Inline confirm sections draw `house/forms.md` and
`house/wizards.md` with the Desk's own primitives — `FormGroup` and `FormRow` for a grouped form
(the name in the card's header bar, label column leading, controls trailing, the footer in the
card under its rows, one edge per group), `DeskSteps` for a wizard, `KeyRow` for the keys and the reason the
Filled one waits. Build a new form or wizard from those primitives rather than from class names,
and it lands in the shape. The **Window manager** is the live reference for a window of several
sections: section cards in a flow that gains columns as it widens, a split row, a card that takes
the rest of the row for a grid of tiles, and a filter in a card's bar.

In the Desk's own repository, the XLines wager window (`BoardWager.razor`) is the worked
example the references cite: a grouped form in three steps, a segmented control per market,
each group a fill with one hairline.

## The rules that are not negotiable

These are the decisions that make the system cohere. Breaking one does not produce a
variation; it produces an interface that looks like MudBlazor wearing a costume.

- **One accent.** Interactivity, focus and selection, and nothing else. *Which* accent is
  the operator's, from the showing family's own list (Standard's: Blue, Teal, Indigo, Purple,
  Graphite); a component never names the hue.
- **Exactly one Filled key per context,** last in its row. If a panel seems to need two, one
  of them is not the primary action. `KeyRow` holds the order.
- **Hue is not an affordance channel.** State colours (green, red, orange) belong on values,
  tags and status — not on the controls that act on them. `DeskRole.Destructive` is the one
  exception, and it is a role, not a tone.
- **One edge.** A group or card carries one 1px hairline where it is defined; rows inside are
  divided by inset hairlines and padding, never framed again; a bordered thing inside a
  bordered thing is wrong; buttons and fields carry no outline at rest.
  `DeskCssConventionTests` holds it. A section card's header bar is not a second edge.
- **A section is a card with its name inside it, and a window of sections is a flow.**
  `FormGroup` puts the title in the card's header bar and the footer under its rows, inside it; two or
  more sections sit in `.wflow`, and no window is capped with a max-width column.
  `desk/components.md`, "Section cards and the flow" (ADR 0032).
- **Materials are for things that float.** Menus, popovers, dialogs, sheets and chrome.
  Anything holding data stays opaque, because legibility beats depth.
- **Motion says where a thing came from.** Sheets rise, popovers drop out of their anchor,
  controls settle. Nothing moves for decoration, and everything stops under
  `prefers-reduced-motion`.
- **Never `!important` in `mud-bridge.css`.** If a rule needs it, the override is in the
  wrong place. The one legitimate `!important` in the system is the `prefers-reduced-motion`
  block, because a preference a component can out-specify is not a preference.
- **No domain in the Desk.** Its code and documentation name no application's records
  (`DeskVocabularyTests`). Anything that knows about the application's own records lives in
  the application (in XLines, `XLines.Web`).

## The second theme, and the others

A theme family is three things that must agree: a dark and a light block in `themes.css`
(each redeclaring every colour token of the Standard dark block and nothing else), a member
of `DeskThemeFamily`, and its two palettes in `DeskPalettes`. No component, selector or C#
call site knows how many themes there are; if adding one requires touching anything below
the token blocks, the token that made it necessary was named for a colour.

The light surface ramp **re-derives rather than inverts** — grey ground, white content on it,
interactive tiers darkening — because a ground lighter than white does not exist. Hover and
press **deepen** instead of lightening. And a forgotten token **fails nowhere**: it silently
keeps its dark value, so `DeskThemeTests` and `ThemeContrastTests` hold the mirror mechanically
in both directions. `desk/tokens.md` has the full second-theme section.

## The one warning worth reading twice

When you change a design system **in place**, the dominant failure mode is not a missing
rule. It is **a correct rule that silently loses the cascade** — right property, right
value, out-specified by a MudBlazor compound selector or shadowed by source order, so nothing
appears wrong in the source and everything is wrong on screen. Eight separate instances
occurred in one migration; they are catalogued in `desk/mudblazor-seam.md`. Grep finds your
tokens. Only the rendered page finds these — screenshot both themes before "done".

## When not to bend it

The HIG is written for Apple platforms; this desk is a browser app on Windows and Mac. Keep
macOS's density (13pt body, 28–36pt rows) rather than iOS's (17pt, 44pt rows) because the
operator sits at a desk with a pointer, but keep iOS's grouped-list *shape* because a browser
has no NSBox and the fill-and-inset-separator form reads correctly in both themes. The Desk
borrows Apple's principles and component vocabulary; it does not fake a status bar or a
Dynamic Island.

## Reading the live HIG

Apple's HIG site is a JavaScript app, so a plain fetch returns only "This page requires
JavaScript." **Append `.md` to any HIG URL and you get the full page as Markdown**, e.g.
`https://developer.apple.com/design/human-interface-guidelines/buttons.md`. Section index pages
(`foundations.md`, `patterns.md`, `components.md`, and groups such as `presentation.md` or
`selection-and-input.md`) list every child page; each article ends with a change log. When a
question is not settled by the references here, fetch the page rather than guessing.

## Review checklist

Run `house/audit.md` first; then this whole-window pass. Each item names the HIG topic to cite.

**Foundations**
- [ ] Every colour is a Desk token and holds in both themes of every family (*Color*, *Dark Mode*)
- [ ] One accent marks interactivity; red reserved for destructive; status colours paired with text or a symbol (*Color*)
- [ ] Type uses the Desk's ramp; body 13px; nothing under 11px; no Light or Thin weights (*Typography*)
- [ ] Layout reflows at 200% text — `rem`, no fixed-height text boxes (*Typography*, *Accessibility*)
- [ ] Spacing from `--space-*`; concentric corner radii (*Layout*)
- [ ] Targets ≥28px tall (dense desktop) with ≥8px between them (*Layout*, *Accessibility*)
- [ ] Materials only on things that float, never on data (*Materials*)
- [ ] Transitions use the motion tokens; `prefers-reduced-motion` honoured (*Motion*)
- [ ] Icons match adjacent text weight and have accessible names or are `aria-hidden` (*Icons*)
- [ ] Contrast ≥4.5:1 text, ≥3:1 UI; visible focus ring; keyboard operable; semantic landmarks (*Accessibility*)

**Patterns**
- [ ] Current location is always visible; navigation is flat or hierarchical, not both for the same content (*Navigation*)
- [ ] Modality per `desk/modality.md`; every sheet has an obvious dismiss; destructive confirmations name the consequence (*Modality*, *Alerts*)
- [ ] Loading shows the content's shape and never blocks the window for a local action; progress is determinate when the duration is known (*Loading*)
- [ ] Feedback is immediate and in place; success is quiet; errors are specific, recoverable and blame no one (*Feedback*, *Writing*)
- [ ] Forms: labels always visible, right input types, inline validation, input never cleared on error (*Entering data*)
- [ ] Settings save instantly, grouped with headers and footers (*Settings*)
- [ ] Destructive or bulk actions are undoable or confirmed (*Undo and redo*)
- [ ] Empty states say what the area is for and offer the first action (*Feedback*)

**Components**
- [ ] One Filled key per context, last in its `KeyRow`; labels are verbs in sentence case (*Buttons*)
- [ ] Toggles for on/off, segmented controls for 2–5 exclusive choices, pop-ups for longer lists (*Toggles*, *Segmented controls*, *Pickers*)
- [ ] A button that opens another window ends in "…" (*Buttons*)
- [ ] Status: tags for state, progress for duration, secondary label colour for metadata (*Status*)
