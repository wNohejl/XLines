# Components — the HIG vocabulary, built for the web

The HIG groups components into eight families. This file lists each family, says what each component is *for* (the HIG's main concern), and gives the web anatomy and CSS/behavior spec in this skill's token vocabulary. On the Desk each one is already a primitive (`../desk/components.md`). Full page per component: `https://developer.apple.com/design/human-interface-guidelines/<slug>.md`.

## Picker — which component?

| Need | Use | Not |
|---|---|---|
| Trigger an immediate action | **Button** | link (links navigate) |
| Go somewhere | **Link** / list row with chevron / tab / sidebar item | button |
| On/off | **Toggle** (switch) | checkbox (web forms only) |
| Pick 1 of 2–5 views/modes | **Segmented control** | tabs (tabs switch *sections*) |
| Pick 1 of many values | **Pop-up button** (`<select>`), **Picker** (wheel/date), **Menu** | radio list when > 5 |
| Pick several | **Checkboxes** (desktop) / list with checkmarks (phone) | toggles |
| Free text | **Text field** / **Text view** (multi-line) | contenteditable div |
| Find | **Search field** | text field |
| Scalar in a range | **Slider**; exact numbers → **Stepper** | text field |
| Show a scoped task | **Sheet** | new page |
| Light choice near a control (desktop) | **Popover** / **Menu** | sheet |
| Critical decision | **Alert** | toast |
| Choose among actions after a tap | **Action sheet / confirmation menu** | alert |
| Non-urgent confirmation | **Toast** (not a HIG component but the web idiom for a transient status) | alert |
| Top-level sections, phone | **Tab bar** | sidebar |
| Top-level sections, desktop | **Sidebar** | tab bar |
| Title + back + actions | **Navigation bar** | custom header |
| Actions for the current view | **Toolbar** | floating buttons everywhere |
| Rows of things | **List** (plain or inset-grouped) / **Table** (columns, desktop) | cards for everything |
| Grid of visual things | **Collection** | list |
| Expand/collapse | **Disclosure control** / **Outline view** | accordion with custom icons |
| Count/attention | **Badge** | red text |
| Duration known / unknown | **Progress bar** / **Activity indicator** | both at once |

---

## 1. Content

### Image views (`image-views`)
Fixed `aspect-ratio`, `object-fit: cover`, radius from the scale, `alt`. Loading placeholder = `fill-tertiary` block. Don't stretch; don't apply glass.

### Text views (`text-views`)
Multi-line editable text: `<textarea>` auto-growing (`field-sizing: content` with a JS fallback), Body size, 10px radius, `bg-grouped-tertiary` fill (phone) or 1px `separator-opaque` border (desktop), visible label, 16px padding. Rich text: a real editor library, with the toolbar on glass above the text.

### Web views (`web-views`)
Embedded `<iframe>`: give it a title, size it to content or full-bleed, never nest navigation chrome inside it.

### Charts (`charts`)
See `patterns.md › Charting data`.

---

## 2. Layout and organization

### Lists and tables (`lists-and-tables`)
The workhorse. Two styles:

**Plain list** (content): rows edge-to-edge on `bg`, 44px+ tall, 16px inset separators (`separator`), leading image/icon 28–40px, primary text Body/Headline, secondary text Subheadline in `label-secondary`, trailing accessory (chevron `label-tertiary` 14px, value `label-secondary`, badge, toggle). Row press/hover = `fill-quaternary` background. Swipe actions on touch; context menu on right-click.

**Inset-grouped list** (settings, forms, detail screens): page on `bg-grouped`; each group is a `bg-grouped-secondary` card, radius 10–12px, 16px side margin; rows 44px with 16px padding; separators inset to align with text; **header** above group (Footnote, `label-secondary`, uppercase on iOS / sentence case on macOS, 16px+ leading padding, 8px gap) and optional **footer** (Footnote, secondary, explains the group). 24–35px gap between groups.

Rules: short lists scan better — split long ones with headers or search; show a chevron *only* when the row navigates; a row that performs an action (e.g. "Sign out") is tint-colored text, centered or leading; destructive rows red; selection in a picker-style list = a trailing checkmark in tint, not a highlight.

**Table** (desktop, columns): `<table>` with sticky header, 13px text, row height 28–36px, alternating row backgrounds (macOS "bordered" style) or hairline separators, sortable headers (arrow indicator), resizable columns optional, selection highlight in `tint` at ~15% (unfocused: `fill`). Keep columns ≤ ~7; truncate with ellipsis and tooltip.

### Collections (`collections`)
Grid of visually distinct items (photos, cards). `display: grid; grid-template-columns: repeat(auto-fill, minmax(160px, 1fr)); gap: 16px`. Items have a consistent aspect; selection = tint outline or checkmark badge. Don't use for text-heavy rows.

### Split views (`split-views`)
Two- or three-column: sidebar (200–260px) | list (300–380px) | detail (flexible). Columns collapse progressively: under ~1100px hide the sidebar behind a toggle; under ~700px show one column at a time with push/pop navigation. The detail pane keeps a placeholder ("Select a message") when nothing is selected. Hairline `separator` between panes; sidebar on `bg-secondary` (plus glass if it floats over content).

### Tab views (`tab-views`)
Desktop content tabs *inside* a view (not app sections): a segmented control or underlined tabs at the top of the area. Use `role="tablist"`, arrow-key navigation, `aria-selected`.

### Boxes (`boxes`)
macOS grouping box: a labeled, lightly bordered or `bg-secondary` region with 10px radius, title in Headline above. Use sparingly; prefer whitespace and headers.

### Disclosure controls (`disclosure-controls`)
A chevron (points right when collapsed, down when expanded) + label; animates 150ms rotation. `<details>/<summary>` with custom marker is ideal. "Show more / Show less" links for text.

### Outline views (`outline-views`)
Hierarchical lists with disclosure triangles per row, indentation 20–24px per level. `role="tree"`.

### Column views (`column-views`)
Finder-style successive columns — rarely right for the web; prefer outline or split view.

### Labels (`labels`)
Static text. Primary Body/Headline; secondary Subheadline/Footnote in `label-secondary`. Truncate with ellipsis only when the full text is available elsewhere (tooltip, detail).

### Lockups (`lockups`)
tvOS composite cards; on the web a "media card": image + title + subtitle stacked, whole card is the link, focus ring on the image.

---

## 3. Menus and actions

### Buttons (`buttons`)
Three attributes: **style**, **content**, **role**.

Styles by prominence (use one *prominent* per view, at most two):
| Style | Look | Use |
|---|---|---|
| **Prominent / filled** | `tint` background, white label, 600 weight | the primary action |
| **Tinted** | `tint` at 15% background, `tint` label | secondary actions in a prominent area |
| **Gray / bordered** | `fill-tertiary` background, label color | secondary actions |
| **Plain / borderless** | no background, `tint` label | tertiary actions, toolbar text buttons, links-as-actions |
| **Glass** (toolbars, floating) | capsule glass, monochrome label; tint only if primary | floating actions above content |

Sizes: mini 28px / small 32px / regular 36–40px / large 50px tall (phone primary CTAs are 50px, full-width, 12–14px radius or capsule). Horizontal padding 16–20px. Icon-only buttons are square/circular with a 44px hit area (`::after` pseudo-element can enlarge the hit area beyond the visual 28–32px).

Roles: **primary** (responds to Enter in a dialog — the `<form>`'s first submit button), **cancel** (Esc), **destructive** (red label or red fill; never the default). Content: verb labels ("Add to cart"), optional leading symbol with the same weight as text; show an activity indicator inside the button and change the label to "Saving…" while working; disabled = 40% opacity, not hidden.

States (required): default, hover (desktop: slight background darken/lighten 5–8%), pressed (`transform: scale(.97)` + opacity .8 or darker fill, 100ms), focused (`:focus-visible` ring), disabled, loading.

### Pull-down buttons / menus (`pull-down-buttons`, `menus`, `context-menus`)
A button that reveals a list of actions (chevron.down or ellipsis). Menu panel: glass (regular) or `bg-tertiary` elevated, 10–12px radius, 4–6px padding, items 32–36px tall with 12px side padding, 6–8px item radius, hover = tint fill with white label (macOS) or `fill-quaternary` (iOS style), separators between groups, destructive items red, disabled dimmed, leading symbols aligned, keyboard shortcut hint at trailing edge in `label-secondary`, submenus with a chevron. Use `popover` attribute or a `role="menu"` with full arrow-key support. **Context menu** = same panel on right-click/long-press anchored at the pointer.

### Pop-up buttons (`pop-up-buttons`)
Choose one value from a list; the button shows the current value with an up/down chevron. Use native `<select>` styled as a gray/bordered button (`appearance: none` + chevron background) — this keeps native accessibility and mobile pickers.

### Toggles (`toggles`)
On/off switch: 51×31px (phone) / 26×15 (macOS-dense, or keep 42×26 for web), knob 27px white with soft shadow, off track `fill-secondary`, on track `green` (iOS) or `tint` (macOS/web — pick one per product and stick to it), 200ms ease transition. `role="switch" aria-checked`. Label on the leading side; the whole row toggles it. Instant effect, no Save. Use a **checkbox** only in desktop forms with many boolean fields.

### Segmented controls (`segmented-controls`)
2–5 mutually exclusive options; capsule or 8–9px-radius track in `fill-tertiary`, 2px padding, selected segment is a white (light) / `gray4` (dark) pill with a soft shadow that **slides** between positions (200ms). Labels Footnote-to-Subheadline 500 weight; equal-width segments; icons or text, not both mixed. `role="radiogroup"` or `tablist`, arrow keys move selection.

### Sliders (`sliders`)
Range input with a 4px track (`fill` / `tint` filled portion), 28px knob (white, shadow). Show the value when exact numbers matter; add min/max icons for meaning (speaker low/high). Steppers for precision.

### Steppers (`steppers`)
−/+ pair in a gray capsule with a value display; 44px hit areas; hold-to-repeat.

### Toolbars (`toolbars`)
Actions for the current view. Phone: bottom toolbar on glass (floating capsule in iOS 26 style, or full-width bar), 3–5 icon buttons, primary action may be a filled circle. Desktop: top of the content area, 52px tall, glass, title at leading or center, grouped icon buttons (28–32px) with 8px gaps, tooltips, overflow menu. Toolbar items never scroll away. Keep destructive actions out of the toolbar unless clearly labeled.

### Dock menus, Edit menus, Menu bar (`dock-menus`, `edit-menus`, `the-menu-bar`)
macOS-only; on the web the equivalents are the context menu (selection → Cut/Copy/Paste/Delete) and an app "menu bar" only in desktop-class web apps (a horizontal bar of pull-down menus at the top, 13px text, 30px tall).

---

## 4. Navigation and search

### Navigation bars (`navigation-bars`)
Top bar of a hierarchical screen. Phone: 44px (compact) with centered 17px semibold title, leading Back (chevron + previous title, tint), trailing 1–2 actions (tint, text or symbol); **large title** variant adds a 52px region below with the 34px bold title that collapses on scroll. The bar is glass and shows a hairline when content scrolls under it (scroll-edge effect). Desktop: the toolbar plays this role. `<header>` + `<h1>`.

### Tab bars (`tab-bars`)
Flat navigation, phone. 3–5 items, each symbol (24–28px) over a Caption label; selected item in `tint`, others `label-secondary`; bar on glass at the bottom, inside the safe area (`padding-bottom: env(safe-area-inset-bottom)`). iOS 26 style floats the bar as a capsule with a separate circular Search tab, condensing on scroll. Tabs never act, never change count, and persist their own stack. On wide screens convert to a sidebar. `<nav aria-label="Primary">` with `aria-current`.

### Sidebars (`sidebars`)
Desktop/tablet flat navigation. 200–260px, on `bg-secondary` (or glass over content), 28–32px rows, 10px padding, 6px row radius, leading symbol 17–20px tinted, Body/13px label, section headers in Footnote `label-secondary` with optional collapse, selected row = `fill` (unfocused) or tint 15% (focused window). Collapsible with a toolbar button; becomes a tab bar/drawer on phone. Supports badges at trailing edge.

### Path controls, Search fields, Token fields (`path-controls`, `search-fields`, `token-fields`)
- **Search field:** 36px capsule (phone) / 28px rounded (desktop), `fill-tertiary` background, magnifier at leading edge in `label-secondary`, placeholder "Search", clear ⓧ when text exists, Cancel button appears on focus (phone). `role="search"`, `<input type="search">`.
- **Token field:** chips inside a text field (recipients, tags): chip = tint 15% background, tint text, 6px radius, backspace removes.
- **Path control:** breadcrumb (`nav aria-label="Breadcrumb"`), chevron separators, last item current.

---

## 5. Presentation

### Action sheets / confirmation dialogs (`action-sheets`)
Phone: bottom-anchored stack of full-width buttons (56px tall, 14px radius grouped, white/elevated bg), optional title/message in Footnote above, destructive in red, **Cancel separated** below as its own button. Desktop: an anchored popover menu or a small dialog. Use for 2–4 choices in response to an action.

### Alerts (`alerts`)
270px (phone) / ~420px (desktop) centered dialog, 14px radius, `bg-tertiary` elevated (or glass regular), title Headline centered, message Footnote centered, buttons stacked (phone, 44px, separated by hairlines) or side-by-side at the bottom right (desktop, Cancel then confirm). ≤ 3 buttons; default button bold; destructive red; no icons; title states the decision. `<dialog role="alertdialog">`.

### Sheets (`sheets`)
Phone: slides from the bottom, 10–16px top radius, optional grabber (36×5px `label-tertiary` capsule, 8px from top), detents medium (~50%) and large (~full minus 20px with the parent scaled back slightly), nav bar inside with Cancel (leading) and Done (trailing; disabled until valid), swipe-down to dismiss (confirm if dirty). Desktop: centered card 480–640px wide, 12–14px radius, dimmed backdrop, Esc cancels, Enter confirms via primary button, Cancel at bottom-left of the button row and confirm at bottom-right (macOS places them bottom-right together; Cancel to the left of the default). Never stack sheets.

### Popovers (`popovers`)
Desktop/tablet: anchored floating panel with a small arrow (optional in modern style), glass regular or `bg-tertiary`, 12px radius, shadow, 8px from the anchor, dismisses on outside click/Esc. On phone it becomes a sheet. Use `popover="auto"` with CSS anchor positioning where supported, else a tiny positioning helper.

### Panels (`panels`)
macOS floating utility windows (inspector, find). Web: a non-modal side panel or floating card that stays while people work in the main area; glass, 12px radius, draggable optional, closable, remembers position.

### Scroll views (`scroll-views`)
Natural scrolling, thin overlay scrollbars (`scrollbar-width: thin`), `overscroll-behavior: contain` in panels, paging with `scroll-snap` for carousels, pull-to-refresh only if data is live. Content scrolls *under* glass bars with a scroll-edge fade.

### Windows (`windows`)
Desktop web app shell: a titled area, toolbar, sidebar; restore size/position; support multiple windows via multiple tabs with state in URLs.

---

## 6. Selection and input

### Text fields (`text-fields`)
Single-line input. Phone-grouped style: inside a list row, label leading, input trailing or full-width with the label above (Footnote); desktop: 28–32px tall, 6px radius, 1px `separator-opaque` border, `bg` fill, focus = 2px tint ring (`box-shadow: 0 0 0 3px tint@30%` is the macOS-like glow). Placeholder in `label-tertiary`; clear button when text; secure entry toggle; leading icon optional; error state = red border + Footnote message below. Always a visible `<label>`.

### Pickers (`pickers`)
Date/time: native `<input type="date|time|datetime-local">` (mobile gets wheels for free); custom calendar popover on desktop if needed. Value lists: `<select>`; a wheel picker is only for phone-style inline date/time.

### Color wells, Combo boxes, Image wells (`color-wells`, `combo-boxes`, `image-wells`)
- Color well: `<input type="color">` styled as a 28px rounded swatch with a hairline.
- Combo box: text field + list of suggestions (`datalist` or ARIA combobox); free text allowed.
- Image well: drop/paste target showing the current image, 10px radius, dashed `separator` border when empty.

### Digit entry views, Virtual keyboards, Keyboards (`digit-entry-views`, `virtual-keyboards`, `keyboards`)
- OTP/PIN: separate boxes, `inputmode="numeric"`, `autocomplete="one-time-code"`, auto-advance, paste fills all.
- Keyboard: choose `inputmode` and `enterkeyhint`; keep the primary action visible above the on-screen keyboard (`100dvh`, `env(keyboard-inset-height)` where supported).

---

## 7. Status

### Activity indicators (`activity-rings`, `progress-indicators`)
- **Indeterminate spinner:** 20px (inline) / 36px (area), `label-secondary` color, appears after a 150–300ms delay, `role="status"`.
- **Determinate progress bar:** 4px track `fill`, `tint` fill, 2px radius, animated width 150ms; optional percent/time label in Footnote; in a list row it sits under the title.
- **Circular progress** for compact spaces (downloads).
- **Activity rings** are watchOS-specific; don't imitate.

### Gauges (`gauges`)
Semicircular or linear with min/max labels; color by semantics (green→orange→red) only when the scale has such meaning.

### Rating indicators (`rating-indicators`)
Five stars, 20–24px, `tint` or `yellow`, hover/press preview, keyboard arrows, `role="radiogroup"`; show the numeric average + count beside it.

### Badges (not a standalone HIG page; see `tab-bars`, `sidebars`, *Managing notifications*)
Red circle (min 18px, 8px side padding), white 12px bold number, top-trailing on icons; in sidebars a gray `fill` capsule with `label-secondary` text. Dot badge (8px) for "new" without a count. Clear when seen.

---

## 8. System experiences

(`app-shortcuts`, `complications`, `controls`, `home-screen-quick-actions`, `live-activities`, `notifications`, `status-bars`, `top-shelf`, `watch-faces`, `widgets`)

Mostly native-only. Web equivalents worth doing:
- **Widgets → PWA/home-screen tiles:** supply a manifest with icons (maskable), `theme_color` matching `bg`, and a Live-Activity-like compact view if the app has a persistent state (a sticky mini-player, for example).
- **Notifications → web push** (see `patterns.md › Managing notifications`).
- **Status bar:** never draw a fake one; set `theme-color` meta for both color schemes so the browser chrome matches.
- **Quick actions → PWA `shortcuts`** in the manifest.
