// Two gestures on the desk, deliberately on two different hit targets so neither is ever
// triggered by accident:
//
//   - drag a TAB (a window's title bar)  -> reorders the row, or, let go over the middle of
//     another window, joins that window's column as a tab
//   - drag a group's TAB KEY, or a ROW of its menu -> carries that one tab: onto another window
//     it joins that column; into a gap of the row, while a column is free, it takes its own
//
// While a title bar is dragged the rest of the row slides aside, live, to open the gap it would
// land in, and on release it glides into that gap before .NET has heard of it.
//   - drag a DIVIDER (the gutter between two expanded columns) -> resizes the row
//
// Both run entirely in the browser and tell .NET only the final result, on pointerup.
// Blazor Server runs over a SignalR circuit, so routing every pointermove through it would
// put a network round trip inside each frame and the interaction would visibly lag the
// cursor. The DOM is therefore ahead of the .NET model mid-gesture; nothing else writes
// these properties during a drag, so the eventual commit simply reconciles them.
//
// The viewport is reported on the same principle. A browser window dragged wider fires resize
// several times a frame, and each report is a trip over the circuit and a relayout in .NET, so
// resizing is coalesced to one report a frame (onResize, below).

let dotNet = null;

export function initialise(dotNetRef) {
    dotNet = dotNetRef;
    window.addEventListener('resize', onResize, { passive: true });
    window.removeEventListener('keydown', deskHotkeys);
    window.addEventListener('keydown', deskHotkeys);
    document.removeEventListener('keydown', holdTabStripKeys);
    document.addEventListener('keydown', holdTabStripKeys);
    document.removeEventListener('pointerdown', beginTabCarry, true);
    document.addEventListener('pointerdown', beginTabCarry, true);
    document.removeEventListener('mousedown', holdMiddlePress);
    document.addEventListener('mousedown', holdMiddlePress);
    document.removeEventListener('auxclick', closeOnMiddleClick);
    document.addEventListener('auxclick', closeOnMiddleClick);
    reportViewport();
}

// The desk component is going (Desk.DisposeAsync): the page keeps living under enhanced
// navigation, and listeners left on window and document would call into a released .NET
// reference on the next key or resize.
export function dispose() {
    window.removeEventListener('resize', onResize);
    window.removeEventListener('keydown', deskHotkeys);
    window.removeEventListener('popstate', onPopState);
    document.removeEventListener('keydown', holdTabStripKeys);
    document.removeEventListener('pointerdown', beginTabCarry, true);
    document.removeEventListener('mousedown', holdMiddlePress);
    document.removeEventListener('auxclick', closeOnMiddleClick);
    dotNet = null;
}

// A tab group's key opens its menu with Down or Up (WindowTabs.razor); the same keys scroll the
// desk under it when the row overflows. Prevented here, as the divider's are, because Blazor's
// preventDefault cannot tell these keys from Tab.
const STRIP_KEYS = new Set(['ArrowDown', 'ArrowUp']);

function holdTabStripKeys(e) {
    if (!STRIP_KEYS.has(e.key) || e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.target instanceof Element && e.target.closest('.wtabs__key')) e.preventDefault();
}

// The desk's chords, in one handler. This file only recognises them; what each one does — which
// window moves, what opens, whether there is anything to undo — is decided in Desk.razor, where
// a test can reach it.
//
//   Ctrl/Cmd+K             command palette   (anywhere, fields included)
//   Ctrl/Cmd+,             settings          (anywhere, fields included)
//   Ctrl/Cmd+Z             undo              (not in a field)
//   Ctrl/Cmd+Shift+Z, Ctrl+Y  redo           (not in a field)
//   Ctrl+Alt+Left/Right    move the focused window one place (not in a field)
//   Ctrl/Cmd+Shift+[ and ] the focused column's last and next tab (not in a field)
//   Alt+R, Alt+W           the focused window's Refresh and Close (not in a field)
//   Ctrl/Cmd+[ and ]       the focused window's Back and Forward (not in a field), as Finder
//                          and Safari have them; the keys on each window's bar do the same
//
// The palette and settings work from inside a field because that is where a hand already on the
// keyboard usually is, and neither chord means anything to a field. Undo and the arrows do — a
// field's own undo, a word-jump — so in a field they are left to it, unprevented. The browser's
// own uses of Ctrl+K (address-bar search) and Ctrl+, (nothing, in most) are the ones given up.
function deskHotkeys(e) {
    if (e.defaultPrevented || !dotNet) return;

    const mod = e.ctrlKey || e.metaKey;

    // Alt+R and Alt+W: the focused window's Refresh and Close. The browser keeps Ctrl+R and
    // Ctrl+W for the page and its own tab, and neither can be had from it; Alt is free of both.
    // By physical key, because Option on a Mac turns the letter into a symbol.
    if (!mod && e.altKey && !e.shiftKey && !inField(e.target)) {
        const letter = e.code || (e.key.length === 1 ? `Key${e.key.toUpperCase()}` : '');

        if (letter === 'KeyR') return send(e, 'OnRefreshRequested');
        if (letter === 'KeyW') return send(e, 'OnCloseRequested', null);
    }

    if (!mod) return;

    const key = e.key.length === 1 ? e.key.toLowerCase() : e.key;

    if (!e.altKey && !e.shiftKey && key === 'k') {
        return send(e, 'OnPaletteRequested');
    }

    if (!e.altKey && !e.shiftKey && key === ',') {
        return send(e, 'OnSettingsRequested');
    }

    if (inField(e.target)) return;

    if (!e.altKey && !e.shiftKey && key === 'z') {
        return send(e, 'OnUndoRequested');
    }

    if (!e.altKey && ((e.shiftKey && key === 'z') || (e.ctrlKey && !e.shiftKey && key === 'y'))) {
        return send(e, 'OnRedoRequested');
    }

    if (e.ctrlKey && e.altKey && !e.shiftKey && !e.metaKey
        && (key === 'ArrowLeft' || key === 'ArrowRight')) {
        return send(e, 'OnMoveWindowRequested', key === 'ArrowLeft' ? -1 : 1);
    }

    if (!e.altKey && !e.shiftKey && (key === '[' || key === ']')) {
        return send(e, 'OnPageRequested', key === '[' ? -1 : 1);
    }

    // The same pair with Shift turns the focused column's tabs, as Safari's does: ] to the next,
    // [ to the one just left. By physical key — with Shift held the character is a brace.
    // A keyboard that reports no code (some remote and on-screen ones) still sends the brace, or
    // the bracket with Shift held.
    const left = e.code === 'BracketLeft' || (!e.code && (key === '{' || key === '['));
    const right = e.code === 'BracketRight' || (!e.code && (key === '}' || key === ']'));

    if (!e.altKey && e.shiftKey && (left || right)) {
        return send(e, 'OnTabRequested', left ? -1 : 1);
    }
}

// A middle click closes what it lands on, as it closes a tab in a browser: a window's bar (not
// the keys on it), or an open window's key in the header. The press is held so the browser does
// not start its autoscroll under a pointer that only meant to close.
function closeTarget(e) {
    if (e.button !== 1 || !(e.target instanceof Element)) return null;

    const key = e.target.closest('[data-close-window]');
    if (key) return key.dataset.closeWindow || null;

    if (e.target.closest('[data-window-control]')) return null;

    const win = e.target.closest('[data-tab-handle]')?.closest('.win');
    return win ? managerId(win.id) : null;
}

function holdMiddlePress(e) {
    if (closeTarget(e)) e.preventDefault();
}

function closeOnMiddleClick(e) {
    const id = closeTarget(e);
    if (!id || !dotNet) return;

    e.preventDefault();
    dotNet.invokeMethodAsync('OnCloseRequested', id);
}

function send(e, method, ...args) {
    e.preventDefault();
    dotNet.invokeMethodAsync(method, ...args);
}

function inField(target) {
    return target instanceof Element
        && (target.isContentEditable || target.closest('input, textarea, select') !== null);
}

// The desk is laid out in layout pixels, and under the UI scale (CSS zoom on <html>) that is not
// what getBoundingClientRect or a pointer's clientX report — both come back in visual pixels,
// while offsetWidth and anything written to style.left are layout pixels. Every place below that
// turns a measured rectangle or a pointer distance into a width or a position divides by this.
// currentCSSZoom is the zoom in effect at the element, whoever set it, so a browser's own zoom
// on top (Ctrl +/−) does not enter into it; engines without it have no CSS zoom to undo.
function zoomOf(element) {
    return element?.currentCSSZoom || 1;
}

export function reportViewport() {
    const desk = document.querySelector('[data-desk]');
    if (!desk || !dotNet) return;

    const rect = desk.getBoundingClientRect();
    const zoom = zoomOf(desk);
    dotNet.invokeMethodAsync('OnViewportChanged', rect.width / zoom, rect.height / zoom);
}

// One report a frame, however many resize events arrive before it. The first event of a burst
// asks for a frame and the rest find it already asked for; the desk is measured when the frame
// comes, after every event in the burst, so the size reported is the last one — nothing is
// dropped from the trailing edge. An event after that frame asks for the next. A hidden tab gets
// no frames, so a resize there is reported on the first frame it is shown, before it is seen.
// applyScale does not come through here: a scale is one change, and is reported at once.
let resizePending = false;
let resizeSettle = 0;

// While the browser is being resized the row is re-laid every frame, and the columns' own slide
// (.win's left/width transition) left them trailing the window's edge. The slide stands down until
// the edge has been still for a beat.
const RESIZE_SETTLE_MS = 200;

function onResize() {
    document.body.classList.add('viewport-resizing');
    clearTimeout(resizeSettle);
    resizeSettle = setTimeout(() => document.body.classList.remove('viewport-resizing'), RESIZE_SETTLE_MS);

    if (resizePending) return;
    resizePending = true;

    requestAnimationFrame(() => {
        resizePending = false;
        reportViewport();
    });
}

// ------------------------------------------------------------------ scale (apply) ----

// The Window manager's two scales, set where the stylesheet reads them (desk.css, "Scale").
// The desk's width in layout pixels changes with the UI scale, so the viewport is reported again
// straight away rather than waiting for a resize that is not coming. Anything else that measured
// the page — desk-glide.js's marble — hears desk:rescaled, since no DOM changed for it to see.
export function applyScale(ui, text) {
    const root = document.documentElement.style;
    root.setProperty('--ui-scale', String(ui));
    root.setProperty('--text-scale', String(text));
    reportViewport();
    window.dispatchEvent(new Event('desk:rescaled'));
}

// ---------------------------------------------------------------- layout (persist) ----

// The desk's layout lives in localStorage so a reload, or a restarted server, puts the row
// back as it was. Guarded like the theme: storage throws outright in a private window or under
// blocked site data, and a forgotten layout is not worth a broken desk.

export function loadLayout(key) {
    try {
        return localStorage.getItem(key);
    } catch {
        return null;
    }
}

export function saveLayout(key, json) {
    try {
        localStorage.setItem(key, json);
    } catch {
        /* forgotten, not fatal */
    }
}

// ---------------------------------------------------------------- divider (resize) ----

/**
 * Wires every divider in the desk that is not wired yet, reading its pair from data-left and
 * data-right. A divider is drawn afresh whenever its pair comes back — after a restore from
 * maximised, a column expanded, a reorder undone — under the same key, so wiring by "has the set
 * of pairs changed" left those new elements deaf to the pointer. Marking the element instead
 * wires exactly the ones that need it, and is cheap enough to call on every render.
 */
export function attachAllDividers(containerSelector) {
    const container = document.querySelector(containerSelector);
    if (!container) return;

    container.querySelectorAll('.divider[data-left][data-right]').forEach((handle) => {
        const leftId = handle.dataset.left;
        const rightId = handle.dataset.right;

        if (handle.__deskSplit && handle.__deskSplitPair === `${leftId}|${rightId}`) return;

        attachDivider(handle, leftId, rightId);
        handle.__deskSplitPair = `${leftId}|${rightId}`;
    });
}

/** Wires one divider. Safe to call repeatedly — rebinds cleanly on re-render. */
export function attachDivider(handle, leftId, rightId) {
    if (!handle) return;

    detachDivider(handle);

    const onDown = (e) => beginSplit(e, handle, leftId, rightId);
    handle.addEventListener('pointerdown', onDown);
    handle.addEventListener('keydown', holdSplitKeys);
    handle.__deskSplit = onDown;
}

export function detachDivider(handle) {
    if (!handle || !handle.__deskSplit) return;

    handle.removeEventListener('pointerdown', handle.__deskSplit);
    handle.removeEventListener('keydown', holdSplitKeys);
    handle.__deskSplit = null;
}

// The divider's own keys (Desk.razor, SplitByKey) are also the desk's scroll keys: the desk
// scrolls sideways when the row overflows, and Home or an arrow pressed on a divider moved the
// columns and scrolled the desk under them in the same keystroke. Prevented here rather than
// with Blazor's preventDefault, which cannot tell these keys from Tab.
const SPLIT_KEYS = new Set(['ArrowLeft', 'ArrowRight', 'Home', 'End']);

function holdSplitKeys(e) {
    if (!SPLIT_KEYS.has(e.key) || e.ctrlKey || e.metaKey || e.altKey) return;
    e.preventDefault();
    showReadoutBriefly(e.currentTarget);
}

// The readout floats over both columns' edges, so it is shown while the divider is being moved —
// for as long as a drag holds it, and for a beat after each key — not for as long as focus rests
// there: a focused divider kept the pills over the neighbouring window's text indefinitely (HIG
// audit, 17 November). The lit seam says "focused"; the divider's value says the widths aloud.
const READOUT_LINGER_MS = 1200;

function showReadoutBriefly(handle) {
    handle.classList.add('divider--keyed');
    clearTimeout(handle.__deskReadoutTimer);
    handle.__deskReadoutTimer = setTimeout(() => handle.classList.remove('divider--keyed'), READOUT_LINGER_MS);
    handle.addEventListener('blur', hideReadout, { once: true });
}

function hideReadout(e) {
    clearTimeout(e.currentTarget.__deskReadoutTimer);
    e.currentTarget.classList.remove('divider--keyed');
}

// The readout's two figures, written as the drag goes. The server draws them too, on every
// render; these only keep them current between the pointer moving and the server hearing of it,
// and are set as attributes (the stylesheet draws them) so the next render simply overwrites them.
function showWidths(handle, left, right) {
    handle.querySelector('[data-split-left]')?.setAttribute('data-width', String(Math.round(left)));
    handle.querySelector('[data-split-right]')?.setAttribute('data-width', String(Math.round(right)));
}

function beginSplit(event, handle, leftId, rightId) {
    if (event.button !== 0) return;

    const left = document.getElementById(`win-${leftId}`);
    const right = document.getElementById(`win-${rightId}`);
    if (!left || !right) return;

    event.preventDefault();

    const startX = event.clientX;
    const zoom = zoomOf(handle);
    const leftStart = left.offsetWidth;
    const rightStart = right.offsetWidth;
    const rightOrigin = parseFloat(right.style.left) || 0;

    const leftMin = parseFloat(left.dataset.minWidth) || 260;
    const rightMin = parseFloat(right.dataset.minWidth) || 260;

    // Neither column may cross the other's minimum, so the travel is bounded up front
    // rather than clamped per-frame — the divider simply stops where it must. On a desk too
    // narrow for both minimums the columns already sit under them; there a column may grow
    // but not shrink further, rather than the bounds crossing and the divider jumping.
    const lowerBound = Math.min(leftMin - leftStart, 0);
    const upperBound = Math.max(rightStart - rightMin, 0);

    handle.classList.add('divider--active');
    document.body.classList.add('splitting');

    const onMove = (e) => {
        const delta = Math.min(Math.max((e.clientX - startX) / zoom, lowerBound), upperBound);

        left.style.width = `${leftStart + delta}px`;
        right.style.left = `${rightOrigin + delta}px`;
        right.style.width = `${rightStart - delta}px`;
        handle.style.transform = `translateX(${delta}px)`;
        showWidths(handle, leftStart + delta, rightStart - delta);
    };

    const onUp = () => {
        handle.removeEventListener('pointermove', onMove);
        handle.removeEventListener('pointerup', onUp);
        handle.removeEventListener('pointercancel', onUp);

        handle.classList.remove('divider--active');
        document.body.classList.remove('splitting');

        // The server recomputes every column from weights, which will place this handle
        // again — drop the visual offset so it does not double up.
        handle.style.transform = '';

        if (dotNet) {
            dotNet.invokeMethodAsync(
                'OnSplitCommitted', leftId, rightId, left.offsetWidth, right.offsetWidth);
        }
    };

    handle.addEventListener('pointermove', onMove);
    handle.addEventListener('pointerup', onUp);
    handle.addEventListener('pointercancel', onUp);

    capture(handle, event.pointerId);
}

// ------------------------------------------------------------------ tabs (reorder) ----

const DRAG_THRESHOLD = 6;

// The width at which desk.css stacks the columns into one scrolling list (its 720px block).
const STACKED = window.matchMedia('(max-width: 720px)');

/**
 * Wires every window's title bar inside the desk as a reorder handle. Idempotent — each
 * handle is marked once it is wired, so calling this again after a render only picks up
 * newly-opened windows.
 */
export function attachAllTabs(containerSelector) {
    const container = document.querySelector(containerSelector);
    if (!container) return;

    container.querySelectorAll('.win').forEach((win) => {
        const handle = win.querySelector('[data-tab-handle]');
        if (!handle || handle.__deskTabWired) return;

        handle.__deskTabWired = true;
        handle.addEventListener('pointerdown', (e) => beginTabDrag(e, win, handle));
    });
}

function beginTabDrag(event, win, handle) {
    // Only the primary button, and never when the press started on a title-bar control
    // (minimise/maximise/close) — those are clicks, not drags. A group's tab key is one of
    // those: a drag off it carries the tab alone (beginTabCarry), not the column.
    if (event.button !== 0 || event.target.closest('[data-window-control]')) return;

    const desk = document.querySelector('[data-desk]');
    if (!desk) return;

    // Only a row has places to drag between. Stacked on a narrow screen every column shares one
    // left edge, and a sideways nudge of a bar sent the window to the top or the bottom of the
    // stack; a maximised column is alone in view, and a drag of it moved its column to the front
    // of the row it would be restored to.
    if (STACKED.matches || desk.querySelectorAll('.win:not(.win--behind)').length < 2) return;

    const startX = event.clientX;
    const startY = event.clientY;
    const zoom = zoomOf(win);
    const originLeft = parseFloat(win.style.left) || 0;
    const width = win.offsetWidth;
    const deskWidth = desk.getBoundingClientRect().width / zoom;

    let dragging = false;
    let row = null;
    let plan = null;
    let target = null;

    // Heard at the document from the press on, never at the bar: the pointer is not captured
    // until the press travels (so one that stays still clicks and double-clicks what it landed
    // on), and a press that slipped off the bar first left listeners on it that later dragged
    // the window under a hovering pointer. Every gesture ends here, whatever ends it.
    const stop = () => {
        document.removeEventListener('pointermove', onMove, true);
        document.removeEventListener('pointerup', onUp, true);
        document.removeEventListener('pointercancel', onUp, true);
    };

    const end = () => {
        clearZones(row);
        win.removeAttribute('data-drag-lifted');
        document.body.classList.remove('tab-dragging');
        markTarget(target, null);
    };

    const onMove = (e) => {
        if (e.pointerId !== event.pointerId) return;

        // The button came up somewhere the page never heard of it (outside the browser).
        if (e.buttons === 0) return onUp({ type: 'pointercancel', pointerId: e.pointerId });

        const dx = (e.clientX - startX) / zoom;

        if (!dragging) {
            if (Math.hypot(e.clientX - startX, e.clientY - startY) < DRAG_THRESHOLD) return;

            // Past the threshold: this is a drag, not a click. Lift the window so it floats in
            // front of whatever it passes over, and read the row once: every slot below is
            // reckoned from where the columns stood when it began, so the gap opening under the
            // pointer never moves the goalposts. The lift is a data attribute, not a class: the
            // server redraws the window's class when the press focuses it, and took the lift away.
            dragging = true;
            row = readRow(desk, win);
            win.setAttribute('data-drag-lifted', '');
            document.body.classList.add('tab-dragging');
            markZones(row, win, false);
        }

        // The server laid the row out again under the drag — a window opened or closed, the
        // browser resized. Its places win: the drag stops where it is, and nothing it wrote is
        // left standing over what the server drew.
        if (relaidOut(row)) {
            stop();
            end();
            restoreRow(row, true);
            return;
        }

        const max = Math.max(0, deskWidth - width);
        place(row, win, `${Math.min(Math.max(originLeft + dx, 0), max)}px`);

        plan = planDrop(row, e.clientX, e.clientY);
        target = markTarget(target, plan.into);

        // The rest of the row slides aside, live, to open the gap the window would land in;
        // over the middle of another window the row stands where it began, and that window lights.
        if (plan.into) restoreRow(row);
        else openGap(row, plan.order);
    };

    const onUp = (e) => {
        if (e.pointerId !== event.pointerId) return;

        stop();

        if (!dragging)
            return;

        // The press ended as a drag: the click that follows must not also land on the bar.
        swallowNextClick();
        end();

        const unchanged = !plan || plan.into || plan.order.every((el, i) => el === row.order[i]);

        // Cancelled, let go where it began, or dropped into another column: every column goes
        // back to exactly where the server put it — the strings it wrote, not a sum of widths —
        // and the manager's redraw places anything that moved.
        if (e.type === 'pointercancel' || unchanged) {
            restoreRow(row, true);

            if (e.type !== 'pointercancel' && plan?.into)
                dotNet?.invokeMethodAsync('OnTabDropped', managerId(win.id), managerId(plan.into.id));
            return;
        }

        // Settle: the window glides into the gap now, rather than after the round trip, and the
        // manager's redraw writes the same places, so nothing moves twice.
        const lefts = openGap(row, plan.order);
        place(row, win, `${lefts.get(win)}px`);

        dotNet?.invokeMethodAsync('OnReordered', plan.order.map((el) => managerId(el.id)));
    };

    document.addEventListener('pointermove', onMove, true);
    document.addEventListener('pointerup', onUp, true);
    document.addEventListener('pointercancel', onUp, true);
}

/**
 * The row as it stood when a drag began: the columns left to right (one element each — a tab
 * behind another shares its column's box), their boxes in visual pixels, their left edges and
 * widths in layout pixels as the server wrote them (fractional: offsetWidth would round them),
 * the style strings to put back, what the drag itself last wrote to each, and the gutter
 * between columns. The page lists windows in the order they were opened, not the row's
 * (Desk.razor keeps them still so none loses its scroll), so the row is read by place.
 */
function readRow(desk, dragged) {
    const order = [...desk.querySelectorAll('.win:not(.win--behind)')]
        .sort((a, b) => a.getBoundingClientRect().left - b.getBoundingClientRect().left);

    const boxes = new Map(order.map((el) => [el, el.getBoundingClientRect()]));
    const styles = new Map(order.map((el) => [el, el.style.left]));
    const sizes = new Map(order.map((el) => [el, el.style.width]));
    const lefts = new Map(order.map((el) => [el, parseFloat(el.style.left) || 0]));
    const widths = new Map(order.map((el) => [el, parseFloat(el.style.width) || el.offsetWidth]));
    const gutter = order.length > 1
        ? Math.max(0, lefts.get(order[1]) - lefts.get(order[0]) - widths.get(order[0]))
        : 0;

    return {
        desk, dragged, order, boxes, styles, sizes, lefts, widths, gutter,
        written: new Map(styles), start: lefts.get(order[0]) ?? 0
    };
}

/** Writes a column's left edge for the drag, and notes it, so a write by the server can be told apart. */
function place(row, el, left) {
    if (el.style.left !== left) el.style.left = left;
    row.written.set(el, el.style.left);
}

/** Whether the server has redrawn any column's place or width since the drag last wrote it. */
function relaidOut(row) {
    return row.order.some((el) => !el.isConnected
        || el.style.left !== row.written.get(el)
        || el.style.width !== row.sizes.get(el));
}

/**
 * Where a drag at (x, y) would land, from the row as it began: over the middle half of another
 * window, into its column; anywhere else, the place among the others whose midpoint the pointer
 * has not yet passed. A pointer that keeps still is always answered the same.
 */
function planDrop(row, x, y) {
    const others = row.order.filter((el) => el !== row.dragged);

    for (const el of others) {
        const r = row.boxes.get(el);
        if (x < r.left || x > r.right || y < r.top || y > r.bottom) continue;

        const margin = r.width * (1 - MERGE_ZONE) / 2;
        if (x >= r.left + margin && x <= r.right - margin) return { into: el, order: row.order };
        break;
    }

    let index = others.length;

    for (let i = 0; i < others.length; i++) {
        const r = row.boxes.get(others[i]);
        if (x < r.left + r.width / 2) {
            index = i;
            break;
        }
    }

    const order = [...others];
    if (row.dragged) order.splice(index, 0, row.dragged);
    return { into: null, order, index };
}

/**
 * Lays the row out in <order> at the widths it began with, moving every column but the dragged
 * one there (their own left transition makes it a slide). A column whose place in the order is
 * the one it began in keeps the very string the server wrote, so the server's redraw — which
 * writes nothing for a column it did not move — has nothing to correct. The tabs behind a column
 * stay where they were until the manager's redraw moves them; they are not drawn meanwhile.
 * Returns each column's new left edge, the dragged one's included.
 */
function openGap(row, order) {
    const lefts = new Map();
    let left = row.start;

    for (const el of order) {
        lefts.set(el, left);
        left += row.widths.get(el) + row.gutter;
    }

    order.forEach((el, i) => {
        if (el === row.dragged) return;
        place(row, el, row.order[i] === el ? row.styles.get(el) : `${lefts.get(el)}px`);
    });

    return lefts;
}

/**
 * Puts the columns back exactly where the server drew them — the dragged one too when <all> —
 * but only those still showing what the drag wrote: one the server has since redrawn already
 * stands where it belongs, and the drag-start string would undo it.
 */
function restoreRow(row, all = false) {
    for (const el of row.order) {
        if (el === row.dragged && !all) continue;
        if (el.style.left !== row.written.get(el)) continue;
        place(row, el, row.styles.get(el));
    }
}

/** Stops the click a finished drag would otherwise deliver to whatever it was pressed on. */
function swallowNextClick() {
    const swallow = (c) => { c.stopPropagation(); c.preventDefault(); };
    window.addEventListener('click', swallow, { capture: true, once: true });
    setTimeout(() => window.removeEventListener('click', swallow, { capture: true }), 0);
}

// Strip the "win-" prefix the DOM id carries back down to the manager's own id.
function managerId(elementId) {
    return elementId.replace(/^win-/, '');
}

// ------------------------------------------------------------- tabs (carried alone) ----

// How much of a window's width, centred, takes a dragged title bar as a tab. The outer quarters
// on either side still mean "beside it", so reordering the row keeps working as it always has.
const MERGE_ZONE = 0.5;

// Drag state on a window is a data attribute, never a class: the server owns a window's class
// and rewrites it whole on any redraw — a press focusing it, a pulse — and took the marks away.
function markTarget(previous, next) {
    if (previous === next) return next;
    previous?.removeAttribute('data-drag-target');
    next?.setAttribute('data-drag-target', '');
    return next;
}

/**
 * The accent rule that says where a carried tab would take a column of its own: in the gutter
 * before the column at <index>, or after the last. One element, made on demand, in the windows'
 * own positioned box so the row's left edges place it as they place them.
 */
function markSlot(row, index) {
    const surface = row.order[0]?.parentElement ?? row.desk;
    let rule = surface.querySelector(':scope > .tab-slot:not(.tab-slot--hint)');

    if (index === null || row.order.length === 0) {
        rule?.remove();
        return;
    }

    if (!rule) {
        rule = document.createElement('div');
        rule.className = 'tab-slot';
        rule.setAttribute('aria-hidden', 'true');
        surface.appendChild(rule);
    }

    const cols = row.order;
    const last = cols[cols.length - 1];
    const at = index < cols.length
        ? row.lefts.get(cols[index]) - row.gutter / 2
        : row.lefts.get(last) + row.widths.get(last) + row.gutter / 2;

    rule.style.left = `${at}px`;
}

/**
 * Where a dragged tab can go, lit for as long as it is carried: every other window it could join
 * ringed faintly, and — when it could take a column of its own — a faint rule in every gap of the
 * row. The one it would land in now is drawn over them at full strength (markTarget, markSlot).
 */
function markZones(row, exclude, gaps) {
    for (const el of row.order) {
        if (el !== exclude) el.setAttribute('data-drag-candidate', '');
    }

    if (!gaps || row.order.length === 0) return;

    const surface = row.order[0].parentElement ?? row.desk;
    const last = row.order[row.order.length - 1];

    for (let i = 0; i <= row.order.length; i++) {
        const at = i < row.order.length
            ? row.lefts.get(row.order[i]) - row.gutter / 2
            : row.lefts.get(last) + row.widths.get(last) + row.gutter / 2;

        const hint = document.createElement('div');
        hint.className = 'tab-slot tab-slot--hint';
        hint.setAttribute('aria-hidden', 'true');
        hint.style.left = `${at}px`;
        surface.appendChild(hint);
    }
}

function clearZones(row) {
    if (!row) return;
    for (const el of row.order) el.removeAttribute('data-drag-candidate');
    row.desk.querySelectorAll('.tab-slot--hint').forEach((el) => el.remove());
}

/**
 * A tab carried on its own: pressed on a group's tab key (the window it shows) or on a row of
 * its menu, both marked data-tab-drag-id, and dragged. A label lifted off it follows the pointer
 * and says, as it goes, what letting go would do: over the middle of another window, join that
 * column (the window lights); between two columns or past either end, take a column of its own
 * there (a rule marks the gap) — or, with every column in use, nothing, and the label says why.
 * A press that does not travel stays the click it was. Captured at the document, once, so keys
 * and rows drawn later need no wiring.
 */
function beginTabCarry(event) {
    if (event.button !== 0 || !(event.target instanceof Element)) return;

    const source = event.target.closest('[data-tab-drag-id]');
    // A row's close glyph is a click, never a drag.
    if (!source || event.target.closest('.menu__remove')) return;

    const desk = document.querySelector('[data-desk]');
    if (!desk) return;

    const id = source.getAttribute('data-tab-drag-id');
    const column = document.getElementById(`win-${id}`)?.dataset.column;
    const home = (column && desk.querySelector(`.win:not(.win--behind)[data-column="${column}"]`)) || source.closest('.win');
    const name = source.getAttribute('data-tab-drag-name')
        || source.querySelector('.menu__label')?.textContent?.trim()
        || 'Tab';
    // The menu it was lifted from — or the key's own, open while the key is dragged — stands over
    // the windows it is about to be dropped on, and closes as the drag begins.
    const closesMenu = source.closest('[role="menu"]') !== null || source.getAttribute('aria-expanded') === 'true';
    const startX = event.clientX;
    const startY = event.clientY;

    let ghost = null;
    let hint = null;
    let row = null;
    let drop = null;
    let target = null;

    const where = (x, y) => {
        const plan = planDrop(row, x, y);

        if (plan.into) {
            if (plan.into === home) return { none: 'Already here' };
            return { into: plan.into, say: `Join ${titleOf(plan.into)}` };
        }

        // Only over the row's own band: a drop far above or below it is a drop nowhere.
        const boxes = [...row.boxes.values()];
        if (y < Math.min(...boxes.map((r) => r.top)) || y > Math.max(...boxes.map((r) => r.bottom))) return null;

        // A gap only means something in a row: not stacked, not while one column holds it.
        if (STACKED.matches || desk.dataset.maximised === 'true') return null;
        if (desk.dataset.columnsFree !== 'true') return { none: 'Every column is in use' };

        return { at: plan.index, say: 'New column here' };
    };

    const onMove = (e) => {
        if (e.pointerId !== event.pointerId) return;

        // The button came up where the page never heard of it (outside the browser).
        if (e.buttons === 0) return onUp({ type: 'pointercancel', pointerId: e.pointerId });

        if (!ghost) {
            if (Math.hypot(e.clientX - startX, e.clientY - startY) < DRAG_THRESHOLD) return;

            row = readRow(desk, null);
            ghost = document.createElement('div');
            ghost.className = 'tab-ghost';
            ghost.textContent = name;
            hint = document.createElement('span');
            hint.className = 'tab-ghost__hint';
            ghost.appendChild(hint);
            document.body.appendChild(ghost);
            document.body.classList.add('tab-dragging');
            home?.setAttribute('data-drag-source', '');
            markZones(row, home, desk.dataset.columnsFree === 'true' && desk.dataset.maximised !== 'true' && !STACKED.matches);

            if (closesMenu) document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
        }

        ghost.style.left = `${e.clientX}px`;
        ghost.style.top = `${e.clientY}px`;

        drop = where(e.clientX, e.clientY);
        target = markTarget(target, drop?.into ?? null);
        markSlot(row, drop && 'at' in drop ? drop.at : null);
        hint.textContent = drop?.say ?? drop?.none ?? '';
        ghost.classList.toggle('tab-ghost--nowhere', !drop?.say);
    };

    const onUp = (e) => {
        if (e.pointerId !== event.pointerId) return;

        document.removeEventListener('pointermove', onMove, true);
        document.removeEventListener('pointerup', onUp, true);
        document.removeEventListener('pointercancel', onUp, true);

        if (!ghost) return;

        ghost.remove();
        document.body.classList.remove('tab-dragging');
        home?.removeAttribute('data-drag-source');
        clearZones(row);
        markTarget(target, null);
        markSlot(row, null);

        // The press ended as a drag: the click that follows must not also open or choose.
        swallowNextClick();

        if (e.type === 'pointercancel' || !drop?.say || !id || !dotNet) return;

        if (drop.into) dotNet.invokeMethodAsync('OnTabDropped', id, managerId(drop.into.id));
        else dotNet.invokeMethodAsync('OnTabDetached', id, drop.at);
    };

    document.addEventListener('pointermove', onMove, true);
    document.addEventListener('pointerup', onUp, true);
    document.addEventListener('pointercancel', onUp, true);
}

/** What a window is called on its bar: a plain window's title, or a group's tab key's. */
function titleOf(win) {
    return win.querySelector('.win__title')?.textContent?.trim() || 'this column';
}

// ---------------------------------------------------------------------------- shared ----

/**
 * Pointer capture keeps a drag alive when the cursor outruns its small handle, which it
 * routinely does. Attempted after the move listeners are registered and never allowed to
 * throw: on a stale or synthetic pointer id it raises NotFoundError, and if that propagated
 * it would abort the gesture right after the element took its "dragging" class — it would
 * look like it started and then refuse to move.
 */
function capture(element, pointerId) {
    try {
        element.setPointerCapture(pointerId);
    } catch {
        // Without capture the gesture still works while the cursor stays over the handle.
    }
}

// ------------------------------------------------------------------ history ----
//
// The desk is one route, so the browser's Back button used to leave the application, and
// nothing inside it went back either: a window closed to make room was simply gone. The desk
// keeps its own history (WindowManager.Back), and each step it takes is mirrored here as a
// browser history entry carrying the depth it was taken at. Back, Forward, Alt+Left and the
// mouse's back key then all arrive as popstate, and .NET walks the desk to that depth.

export function trackHistory(depth) {
    history.replaceState({ ...(history.state ?? {}), deskDepth: depth }, '');
    window.addEventListener('popstate', onPopState);
}

export function pushHistory(depth) {
    history.pushState({ ...(history.state ?? {}), deskDepth: depth }, '');
}

function onPopState(e) {
    const depth = e.state?.deskDepth;

    if (typeof depth === 'number')
        dotNet?.invokeMethodAsync('OnHistoryTraversed', depth);
}
