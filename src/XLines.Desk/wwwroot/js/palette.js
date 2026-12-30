// The palette's selection following the pointer (CommandPalette.razor).
//
// A pointer that is only resting must not choose. The browser sends enter and move events to
// whatever appears under a still pointer, so a list drawn there, or redrawn as each letter
// narrows it, moved the selection off the first result and Enter opened the wrong one. Only a
// pointer that has changed place counts: the first event says where it rests, and moves nothing.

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
