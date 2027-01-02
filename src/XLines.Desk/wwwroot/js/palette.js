// The parts of the palette only the browser can do (CommandPalette.razor): the selection
// following the pointer, the chosen result kept in view, and focus held while the palette is open
// and given back when it closes.
//
// A pointer that is only resting must not choose. The browser sends enter and move events to
// whatever appears under a still pointer, so a list drawn there, or redrawn as each letter
// narrows it, moved the selection off the first result and Enter opened the wrong one. Only a
// pointer that has changed place counts: the first event says where it rests, and moves nothing.

let opener = null;
const held = new WeakSet();

/// Called before the field takes focus: remembers what holds it, and keeps Tab inside. The field is
/// the palette's only tab stop, so Tab would otherwise leave a modal for the page behind it.
export function take(input) {
    const palette = input?.closest('.palette');
    if (!palette) return;

    // Asked for again while it is already open: what opened it first is still the one to go back to.
    const active = document.activeElement;
    if (!palette.contains(active)) opener = active === document.body ? null : active;

    if (held.has(palette)) return;
    held.add(palette);

    palette.addEventListener('keydown', event => {
        if (event.key !== 'Tab') return;
        event.preventDefault();
        input.focus({ preventScroll: true });
    });
}

/// The palette has gone, and the focus in it went to the page. Focus already put somewhere real —
/// by what the chosen result opened, or by the operator — stays there.
export function giveBack() {
    const back = opener;
    opener = null;

    const active = document.activeElement;
    if (active && active !== document.body) return;
    if (back?.isConnected) back.focus({ preventScroll: true });
}

/// The results scroll, and the keyboard's choice moves past their edge without moving focus, so
/// nothing else would bring it into view.
export function reveal(list) {
    list?.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' });
}

export function followPointer(list, dotNetRef) {
    if (!list) return;

    let rest = null;

    list.addEventListener('pointermove', event => {
        const moved = rest !== null && (event.screenX !== rest.x || event.screenY !== rest.y);
        rest = { x: event.screenX, y: event.screenY };
        if (!moved) return;

        const option = event.target.closest?.('[role="option"]');
        if (!option || option.getAttribute('aria-selected') === 'true') return;

        const index = [...list.querySelectorAll('[role="option"]')].indexOf(option);
        // The circuit may have gone while the pointer moved; there is nothing left to select.
        dotNetRef.invokeMethodAsync('OnPointed', index).catch(() => { });
    });
}
