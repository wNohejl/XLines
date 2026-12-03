# Foundations — translated for the web

The HIG Foundations are the raw materials: color, typography, layout, materials, motion, icons, dark mode, accessibility, writing. This file explains each one the way Apple thinks about it, then gives the web equivalent. Values below are the long-standing Apple system values; for the authoritative current spec tables fetch `https://developer.apple.com/design/human-interface-guidelines/<topic>.md` (e.g. `color.md`, `typography.md`, `layout.md`).

Contents: [Token philosophy](#token-philosophy) · [Color](#color) · [Dark Mode](#dark-mode) · [Typography](#typography) · [Layout](#layout) · [Materials](#materials-and-liquid-glass) · [Motion](#motion) · [Icons & SF Symbols](#icons-and-sf-symbols) · [Images](#images) · [Accessibility](#accessibility) · [Writing](#writing) · [Branding](#branding)

---

## Token philosophy

Apple never names a color by its hue in UI code; it names it by its *job*: `label`, `secondaryLabel`, `systemBackground`, `separator`, `tint`. The actual value is resolved at runtime for the current appearance (light/dark), contrast setting, and transparency setting. Replicate this on the web with CSS custom properties that are **semantic** (`--color-label`) rather than descriptive (`--gray-900`), defined once for light and overridden in `@media (prefers-color-scheme: dark)`. On the Desk these roles are its own tokens (`../desk/tokens.md`), not the `--color-*` names used below; take the reasoning, not the names.

Naming scheme used throughout this skill:

```
--color-label, --color-label-secondary, --color-label-tertiary, --color-label-quaternary
--color-bg, --color-bg-secondary, --color-bg-tertiary            (plain backgrounds)
--color-bg-grouped, --color-bg-grouped-secondary, --color-bg-grouped-tertiary
--color-fill, --color-fill-secondary, --color-fill-tertiary, --color-fill-quaternary
--color-separator, --color-separator-opaque
--color-tint                                                     (the accent)
--color-red … --color-brown, --color-gray … --color-gray-6
--font-sans, --font-mono, --font-serif
--text-large-title … --text-caption-2  (size/line-height pairs)
--space-1 … --space-8  (4px grid), --radius-s/m/l/xl, --duration-fast/base/slow, --ease-out/in/standard
```

---

## Color

### How Apple uses color
- **One accent (tint) color** marks interactive elements: links, filled buttons, selected segments, toggles, the active tab. In Apple's own apps this is usually blue; a brand may substitute its own, but it must stay *one* color and must pass 4.5:1 on both backgrounds for text use.
- **Semantic colors** carry meaning: red = destructive/error, green = success/positive, orange/yellow = warning/caution. Never use the accent for errors or red for a normal action.
- **Neutral everything else.** Text is black/white at four opacity levels; surfaces are near-white/near-black grays. Color is scarce so it stays meaningful.
- **Don't rely on color alone** — pair with text, a symbol, or a shape (e.g. an error icon plus message, not just a red border).
- **Liquid Glass color:** on glass (toolbars, tab bars) keep button labels monochrome (label color) unless the control is the primary action; tinting glass surfaces is for rare, deliberate emphasis. Colorful content underneath already supplies color.
- **Test contrast in both appearances** and with Increase Contrast on. Minimum 4.5:1 for text, 3:1 for large text (≥24px regular / ≥19px bold) and UI boundaries; aim for 7:1 on small body text with custom colors.

### System palette (sRGB)
Apple's standard colors, light / dark. Dark variants are slightly brighter and more saturated so they read on black.

| Name | Light | Dark | Typical use |
|---|---|---|---|
| red | `#FF3B30` | `#FF453A` | destructive, errors, badges |
| orange | `#FF9500` | `#FF9F0A` | warnings, "in progress" |
| yellow | `#FFCC00` | `#FFD60A` | caution, starred |
| green | `#34C759` | `#30D158` | success, on-state alt |
| mint | `#00C7BE` | `#63E6E2` | accent variety |
| teal | `#30B0C7` | `#40C8E0` | accent variety |
| cyan | `#32ADE6` | `#64D2FF` | accent variety |
| blue | `#007AFF` | `#0A84FF` | **default tint**, links |
| indigo | `#5856D6` | `#5E5CE6` | accent variety |
| purple | `#AF52DE` | `#BF5AF2` | accent variety |
| pink | `#FF2D55` | `#FF375F` | accent variety |
| brown | `#A2845E` | `#AC8E68` | accent variety |
| gray | `#8E8E93` | `#8E8E93` | placeholder text, disabled |
| gray2 | `#AEAEB2` | `#636366` | |
| gray3 | `#C7C7CC` | `#48484A` | |
| gray4 | `#D1D1D6` | `#3A3A3C` | |
| gray5 | `#E5E5EA` | `#2C2C2E` | |
| gray6 | `#F2F2F7` | `#1C1C1E` | grouped background |

### Semantic colors (iOS-style, the ones you actually use)

| Token | Light | Dark | Use |
|---|---|---|---|
| label | `#000000` | `#FFFFFF` | primary text |
| label-secondary | `rgba(60,60,67,.60)` | `rgba(235,235,245,.60)` | subtitles, metadata |
| label-tertiary | `rgba(60,60,67,.30)` | `rgba(235,235,245,.30)` | placeholders, disabled |
| label-quaternary | `rgba(60,60,67,.18)` | `rgba(235,235,245,.16)` | watermarks, very faint |
| bg | `#FFFFFF` | `#000000` | page background (plain content, e.g. a list of mail) |
| bg-secondary | `#F2F2F7` | `#1C1C1E` | grouped sections, sidebars |
| bg-tertiary | `#FFFFFF` | `#2C2C2E` | cards inside secondary |
| bg-grouped | `#F2F2F7` | `#000000` | page background for *grouped* screens (settings, forms) |
| bg-grouped-secondary | `#FFFFFF` | `#1C1C1E` | the inset-grouped cell group |
| bg-grouped-tertiary | `#F2F2F7` | `#2C2C2E` | controls inside a group |
| fill | `rgba(120,120,128,.20)` | `rgba(120,120,128,.36)` | thin/small shapes (slider track) |
| fill-secondary | `rgba(120,120,128,.16)` | `rgba(120,120,128,.32)` | medium shapes (switch off-track) |
| fill-tertiary | `rgba(118,118,128,.12)` | `rgba(118,118,128,.24)` | large shapes (input background, gray buttons) |
| fill-quaternary | `rgba(116,116,128,.08)` | `rgba(116,116,128,.18)` | very large areas |
| separator | `rgba(60,60,67,.29)` | `rgba(84,84,88,.60)` | 1px hairlines (translucent) |
| separator-opaque | `#C6C6C8` | `#38383A` | hairlines where translucency is wrong |
| tint | blue | blue (dark) | accent |

**macOS density note:** macOS uses the same ideas with slightly different values (e.g. window background `#ECECEC`-ish light / `#1E1E1E`-ish dark, `controlAccentColor`, `selectedContentBackgroundColor`). For a desktop-first web app you can keep the iOS tokens — they read correctly on the web — and just tighten the type scale and spacing (see Typography and Layout).

### Choosing plain vs grouped backgrounds
- **Plain** (`bg` white / black): content lists where rows go edge to edge — mail, messages, feeds, tables.
- **Grouped** (`bg-grouped` gray / black, with white / `#1C1C1E` inset groups): settings, forms, detail screens, anything with sections and headers. Rounded 10–12px groups with 16px side margins.

---

## Dark Mode

- Dark is a **peer appearance**, not an afterthought. Define every color as a token with a dark override. Never ship a hard-coded `#fff` background or `#333` text in a component.
- **Not an inversion.** Backgrounds get darker, foregrounds brighter, but accents shift slightly brighter, and shadows mostly disappear (use a 1px lighter border or an elevated background instead).
- **Base vs elevated.** In dark mode a modal, sheet, popover, or card sits on an *elevated* background (`#1C1C1E` → `#2C2C2E`) so it reads as closer. Light mode uses shadow for the same job; dark mode uses luminance.
- **Soften white imagery** in dark mode (a `filter: brightness(.9)` on user photos with white backgrounds is a reasonable touch).
- **No in-app appearance toggle by default.** Follow `prefers-color-scheme`. If the product truly needs an override (e.g. a design tool), offer "System / Light / Dark" and persist it, but keep "System" the default.
- **Test** with Increase Contrast (`prefers-contrast: more`) and Reduce Transparency (`prefers-reduced-transparency`) — in dark mode the combination can push text contrast *down* on dark surfaces; bump `label-secondary` opacity under `prefers-contrast: more`.

CSS skeleton:
```css
:root { color-scheme: light dark; /* tokens for light */ }
@media (prefers-color-scheme: dark) { :root { /* dark overrides */ } }
[data-theme="light"] { /* light tokens, for an explicit override */ }
[data-theme="dark"]  { /* dark tokens */ }
```

---

## Typography

### The idea
Apple's system fonts (SF Pro on iPhone/iPad/Mac, SF Compact on Watch, New York as the serif) are paired with a fixed ladder of **text styles**. Each style is a (weight, size, line-height) triple and the whole ladder scales together when the person changes their text size (Dynamic Type). Hierarchy comes from this ladder plus weight and label color, not from ad-hoc pixel sizes.

### Web font stack
SF Pro is Apple's and not redistributable; the browser already has it on Apple devices and good fallbacks elsewhere:
```css
--font-sans: -apple-system, BlinkMacSystemFont, "SF Pro Text", "SF Pro Display",
             system-ui, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif;
--font-rounded: ui-rounded, "SF Pro Rounded", var(--font-sans);
--font-mono: ui-monospace, "SF Mono", Menlo, Consolas, monospace;
--font-serif: ui-serif, "New York", Georgia, "Times New Roman", serif;
```
`-apple-system`/`system-ui` gives real SF on Apple hardware with correct optical sizing and tracking. Do not download SF from third parties. Inter is the closest freely licensed alternative if the brand needs identical rendering everywhere; set `font-feature-settings: "cv11", "ss01"` for the more SF-like glyphs.

### The text-style ladder (iOS default "Large" size → CSS)
Use `rem` so user zoom/text-size settings scale everything. 1rem = 16px → 17px body = 1.0625rem.

| Style | Weight | Size (pt→px) | Line height | Emphasized | Typical use |
|---|---|---|---|---|---|
| Large Title | 400 | 34 | 41 | 700 | screen title, scrolls away into nav bar |
| Title 1 | 400 | 28 | 34 | 700 | section landing titles |
| Title 2 | 400 | 22 | 28 | 700 | card/group titles |
| Title 3 | 400 | 20 | 25 | 600 | subsection titles |
| Headline | 600 | 17 | 22 | 600 | row primary text, emphasized body |
| Body | 400 | 17 | 22 | 600 | paragraphs, row text, inputs |
| Callout | 400 | 16 | 21 | 600 | secondary paragraphs |
| Subheadline | 400 | 15 | 20 | 600 | row secondary text |
| Footnote | 400 | 13 | 18 | 600 | group footers, helper text |
| Caption 1 | 400 | 12 | 16 | 600 | timestamps, labels under icons |
| Caption 2 | 400 | 11 | 13 | 600 | the smallest allowed |

**macOS ladder** (desktop-dense; default body 13): Large Title 26/32, Title 1 22/26, Title 2 17/22, Title 3 15/20, Headline 13/16 **bold**, Body 13/16, Callout 12/15, Subheadline 11/14, Footnote 10/13, Caption 1 10/13, Caption 2 10/13 medium.

Pick one ladder per product based on platform idiom (SKILL.md step 1). A responsive site can use the macOS ladder above ~900px and the iOS ladder below; implement with `clamp()` or a media query that re-assigns the `--text-*` tokens.

### Rules
- **Minimums:** 11px on touch, 10px on desktop — and only for captions. Body never below 15px touch / 12px desktop.
- **Weights:** stay in 400–700. Avoid 100–300 (Ultralight/Thin/Light) — they vanish on glass and at small sizes.
- **Tracking:** SF has size-dependent tracking built in; on the web the system font handles it. If you use a fallback, tighten large display text slightly (`letter-spacing: -0.01em` to `-0.02em` above 28px) and loosen captions (`+0.01em` below 12px) — this matches Apple's tracking tables qualitatively.
- **Numbers:** use `font-variant-numeric: tabular-nums` in tables, timers, prices, and anything that updates in place.
- **Hierarchy survives scaling.** When text size grows, the title stays bigger than body; secondary text stays secondary via color, not just size.
- **Limit typefaces** to one sans (plus mono for code, optionally the serif for editorial). Mixing more reads as unfinished.
- **Leading:** default values above; for long multi-line body text loosen to ~1.4–1.5; for 2-line list rows you may tighten slightly; never tighten 3+ lines.
- **Dynamic Type on the web** = respect browser zoom and `font-size` preferences: never set `html { font-size: 16px }` in px (use `100%`), never fix the height of a text container, let rows grow, reduce column count at large sizes (`@container` or `@media (min-resolution)` won't tell you text size — use `max-width` in `ch`/`rem` so layouts reflow naturally).

---

## Layout

### Principles
- **Safe areas** → on the web, `env(safe-area-inset-*)` with `viewport-fit=cover`; also leave room for the browser chrome and keep fixed bars inside the safe area. Backgrounds extend under the safe area; content and controls stay inside it.
- **Margins:** 16px side margins on narrow screens (≤ ~700px), 20px on tablet-ish widths, 24–32px on desktop windows; readable text columns `max-width: 65–75ch`.
- **8-point grid.** Spacing steps of 4, 8, 12, 16, 20, 24, 32, 40, 48. Vertical rhythm: 8px between related items, 16px between groups, 24–32px between sections.
- **Alignment over decoration.** Left-align text; align leading edges of labels, icons, and controls on one vertical axis; right-align trailing values in rows.
- **Touch targets** ≥ 44×44px, with ≥ 8px between adjacent targets. Desktop-dense controls (macOS push buttons, table rows) may be 28–32px tall when pointer-only, but keep 44px on anything a finger will hit.
- **Concentric corners.** When a shape sits inside a rounded container, `inner-radius = outer-radius − inset`. Apple's recent design leans on this heavily (controls that echo the device's screen corners). In CSS: a card with `border-radius: 20px; padding: 8px` holds a button with `border-radius: 12px`.
- **Radius scale:** 6px (small chips, menu items) · 10px (inset-grouped lists, text fields) · 12–14px (cards, buttons) · 20–28px (sheets, large panels) · `9999px` capsules for pills, segmented controls, floating toolbars, and glass buttons.
- **Adaptive, not fixed.** Layout responds to width and text size: single column under ~600px, sidebar + content from ~700px, three-pane (sidebar + list + detail) from ~1100px. Keep the same information hierarchy at every size; reposition, don't remove.
- **Content width:** avoid lines longer than ~90 characters; center or left-anchor a `max-width` column and let margins grow.

### Common structures
- **Phone-first app:** top navigation bar (title, back, 1–2 actions) + scrolling content + bottom tab bar (3–5 tabs). Large title that collapses on scroll.
- **Desktop-first app (macOS idiom):** sidebar (source list, 200–260px) + toolbar across the top of the content area (title + actions, translucent) + content (table/outline/detail). Optional inspector panel on the right (~260px).
- **Marketing/landing site (apple.com idiom):** generous whitespace, huge type (48–80px headlines, 400–600 weight, tight tracking), one accent, centered hero → alternating full-bleed sections → sticky, translucent sub-nav for the product. Images are the hierarchy; copy is short.

---

## Materials and Liquid Glass

### What Apple means
A *material* is a translucent, blurred surface that lets color from behind pass through, creating depth and keeping people oriented. Since 2025 Apple has two kinds:

1. **Liquid Glass** — the material of the **functional layer**: tab bars, toolbars, sidebars, navigation bars, floating buttons, menus, sheets' chrome. It refracts/lenses the content beneath, adapts light↔dark from what is behind it, and *morphs* between states (a tab bar shrinks into a pill while scrolling; a toolbar button grows into a menu). Two variants:
   - **Regular** (default): blurs and adjusts luminosity so text stays legible; use for anything text-heavy (sidebars, popovers, alerts).
   - **Clear**: much more transparent; only over rich media (photos, video, maps) and usually with a ~35% dark dimming layer behind if the media is bright.
2. **Standard materials** — ultra-thin / thin / regular / thick blurs — for the **content layer**: backgrounds of grouped sections, card backgrounds on top of imagery, overlays inside content.

Rules Apple states plainly:
- **Never put Liquid Glass on content.** Glass is for the controls that float above content. A glass card in a list is wrong; a glass toolbar above the list is right. (Exception: a slider/toggle inside content may momentarily "lift" into glass while being dragged.)
- **Use it sparingly.** A few important controls, not everything. More glass = more distraction from content.
- **Legibility first.** Text on glass uses *vibrant* label colors (high-contrast, slightly brightened). When behind-content is busy, prefer regular over clear.
- **Respect user settings.** Reduce Transparency turns glass into a near-opaque surface; Increase Contrast adds borders. Provide both fallbacks.

### CSS recipe
```css
/* Regular glass: toolbars, tab bars, sidebars, floating action bars */
.glass {
  background: color-mix(in srgb, var(--color-bg) 62%, transparent);
  -webkit-backdrop-filter: saturate(180%) blur(20px);
  backdrop-filter: saturate(180%) blur(20px);
  box-shadow:
    inset 0 0 0 0.5px color-mix(in srgb, var(--color-label) 12%, transparent), /* hairline edge */
    0 1px 2px rgba(0,0,0,.04), 0 8px 24px rgba(0,0,0,.08);                     /* soft lift */
  border-radius: 9999px; /* capsule for floating; 0 for full-width bars */
}
/* Clear glass: only over media */
.glass-clear {
  background: color-mix(in srgb, var(--color-bg) 22%, transparent);
  backdrop-filter: blur(16px);
}
.glass-clear::before { /* optional 35% dim behind, when media is bright */
  content: ""; position: absolute; inset: 0; background: rgba(0,0,0,.35); z-index: -1;
}
/* "Lensing" highlight — a faint specular edge; keep subtle */
.glass::after {
  content: ""; position: absolute; inset: 0; border-radius: inherit; pointer-events: none;
  background: linear-gradient(180deg, rgba(255,255,255,.35), rgba(255,255,255,0) 40%);
  mix-blend-mode: soft-light;
}
@media (prefers-reduced-transparency: reduce) {
  .glass, .glass-clear { backdrop-filter: none; background: var(--color-bg-secondary); }
}
@media (prefers-contrast: more) {
  .glass, .glass-clear { box-shadow: inset 0 0 0 1px var(--color-label); }
}
```
Pair glass surfaces with a **scroll-edge effect**: as content scrolls under a glass bar, fade the bar's background from transparent (at top) to the glass value — `IntersectionObserver` on a sentinel element toggles a `.is-scrolled` class (see implementation reference). This is what makes Apple's bars feel attached to content.

**Morphing** (optional polish): a tab bar that condenses to a pill on scroll-down and expands on scroll-up — implement with a `data-condensed` attribute, `transition: all var(--duration-base) var(--ease-standard)`, animating `width`/`padding`/`gap`, with `prefers-reduced-motion` switching to opacity only.

---

## Motion

- **Purposeful.** Motion shows where something came from and where it went: a sheet rises from the bottom, a popover scales out of its anchor, a pushed page slides in from the trailing edge and the previous one slides partly out, a deleted row collapses, a toggle knob travels.
- **Short and eased.** 150ms (micro: hover, press), 250–300ms (standard: sheets, menus, page transitions), up to 400ms (large panels). Enter with ease-out (fast start, gentle settle), exit with ease-in, in-place changes with standard ease-in-out. Spring feel: `cubic-bezier(.2,.8,.2,1)` for entering elements.
- **Press feedback.** Buttons scale to ~0.97 and dim slightly on press; list rows highlight with `fill` color on press/hover; glass controls brighten.
- **Never block.** Don't make people wait for animations; interrupting an animation should feel fine (use CSS transitions, not timed JS sequences where possible).
- **Reduced motion.** `@media (prefers-reduced-motion: reduce)` → replace translations/scales with opacity cross-fades, kill parallax, keep durations ≤150ms. The information must still be conveyed (a toast still appears; it just fades).
- **No gratuitous motion** on page load — a landing page may stage a hero in, but an app's screens appear ready.

Tokens: `--duration-fast: 150ms; --duration-base: 250ms; --duration-slow: 350ms; --ease-out: cubic-bezier(.2,.8,.2,1); --ease-in: cubic-bezier(.4,0,1,1); --ease-standard: cubic-bezier(.4,0,.2,1);`

---

## Icons and SF Symbols

- **SF Symbols** is Apple's 6,000+ icon library drawn to match SF text in weight and alignment. They scale with text (`font-size`-relative), come in weights, and have variants (`.fill`, `.circle`, `.badge`). They are licensed for use *on Apple platforms* only, so on the web do not ship SF Symbols SVGs. Use them as the **vocabulary** and map to a free set with the same feel: **Lucide** or **Phosphor** (thin/regular/bold weights, 24px grid, rounded joins). Keep stroke width consistent (1.5–2px at 24px) and match it to the adjacent text weight.
- **Standard meanings** people already know (from `icons.md` › Standard icons): share = box with up arrow (`square.and.arrow.up`), add = plus, delete = trash, edit = pencil, search = magnifier, settings = gear, more = ellipsis in a circle, filter = three lines/decreasing, sort = arrows up/down, back = chevron left, forward/disclosure = chevron right, close = x in circle, info = i in circle, favorite = star/heart, refresh = circular arrow, cloud/download = cloud with arrow. Don't invent a new icon for a standard action.
- **Icon + label** beats icon alone for anything not in that list. Tab bar items always have labels. Toolbar icons get tooltips on desktop (`title` + visible tooltip component) and accessible names (`aria-label`).
- **Sizing:** 17–20px inline with body text; 24–28px in toolbars/tab bars; 44px+ hit area regardless.
- **Color:** monochrome label color by default; tint only the selected/primary one; multicolor only for app icons and illustrations.
- **Decorative icons** get `aria-hidden="true"`; functional icons get a name.

---

## Images

- Use images to carry meaning or mood, not as filler. Provide `alt` that describes purpose.
- Respect dark mode: avoid pure-white image backgrounds glowing in dark; supply dark variants via `<picture>` + `media="(prefers-color-scheme: dark)"` or soften with CSS.
- Serve at 2× for Retina (`srcset`), `loading="lazy"` below the fold, fixed `aspect-ratio` to avoid layout shift (Apple's loading guidance: content shouldn't jump).
- Rounded images use the same radius scale as cards; avatars are circles.

---

## Accessibility

Apple treats accessibility as the *default* path, not a mode. On the web:
- **Semantics:** real `<button>`, `<a href>`, `<input>` + `<label>`, `<nav>`, `<main>`, `<header>`, `<dialog>`, `<fieldset>`/`<legend>`, `<table>` with `<th scope>`. ARIA only to fill gaps (`aria-pressed`, `aria-expanded`, `aria-current="page"`, `role="switch"` + `aria-checked` for a toggle).
- **Keyboard:** everything reachable with Tab, activated with Enter/Space, dismissed with Esc, navigable with arrows inside composite widgets (tabs, segmented controls, menus). Focus is trapped inside modals and restored on close.
- **Focus visible:** 2px ring in `--color-tint` offset 2px (`outline: 2px solid var(--color-tint); outline-offset: 2px`) — use `:focus-visible` so mouse clicks don't show it.
- **Contrast:** 4.5:1 text, 3:1 large text and UI; test secondary label on grouped backgrounds (it passes; tertiary does not — tertiary is for placeholders only).
- **Text scaling:** 200% zoom without horizontal scroll; `rem` everywhere; no `user-scalable=no`.
- **Motion/transparency/contrast preferences** honored (see sections above).
- **Live regions:** `aria-live="polite"` for toasts and inline validation; `role="alert"` for errors that need attention now.
- **Hit targets:** 44px; link text that is a real phrase ("View invoice", not "here").
- **VoiceOver order** = DOM order; don't reorder visually with CSS in ways that break reading order (careful with `order` and `flex-direction: row-reverse`).
- **Reduced data / low power:** not a web media query, but avoid autoplaying heavy media.

---

## Writing

Apple's interface copy is short, specific, and calm.
- **Sentence case** for everything except proper nouns and (on macOS/iOS) *title-style* button and menu labels. For the web: titles and buttons in sentence case is the safer, more modern choice; be consistent within a product.
- **Verbs on buttons** that name the action: "Delete", "Save", "Add to cart", "Send". Avoid "OK"/"Yes"/"Submit" unless there is no better verb. "Cancel" is always "Cancel".
- **Titles ask or state** the decision: "Delete this note?" / "Keep editing?" with a one-line explanation of consequence.
- **Errors:** what happened + what to do. No blame ("Invalid input!"), no jargon (error codes go in a disclosure), no exclamation points. "Couldn't save. Check your connection and try again."
- **Empty states:** name what will appear here and offer the first step: "No projects yet — Create a project".
- **Avoid** "please", "sorry", "oops"; **avoid** ALL CAPS; use the serial comma; use numerals; ellipsis "…" on labels that open a further step ("Export…").
- **Terminology** stays consistent (don't alternate "remove"/"delete"/"trash").

---

## Branding

- Brand lives in the **accent color, typography flavor (rounded vs standard), imagery, tone of voice, and app icon** — not in custom-shaped controls or logos sprinkled on every screen.
- Keep the logo out of the navigation bar title area on inner screens; the content title belongs there.
- A brand color that fails contrast as text can still be the fill of a prominent button with white text, or the tint of selected states, while text links use a darker/lighter variant that passes.
- Defer to platform conventions over brand conventions whenever they conflict in *behavior* (how a sheet dismisses, where Cancel sits).
