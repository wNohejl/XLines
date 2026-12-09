// Holds the keys the field's play map answers (FieldGraphic.razor) from the window beneath it.
//
// The field is one Tab stop, a slider over the drive's plays: Right and Up move it to the next
// play and Left and Down to the one before (a slider's arrows, not a radiogroup's), Home and End to
// the ends, and Enter or Space presses the play it is on. Left to the browser, the same keys would
// also scroll the window's body under it, so the play moved and the page jumped. Blazor's
// preventDefault is one flag for every key and would swallow Tab with them, so the keys are held
// here, exactly those, and never with Ctrl, Alt or Meta, which are the browser's (Roving, in C#,
// says the same). Only while the field is a slider: a live field between drives stays focusable as
// an image with nothing to move over, and its arrows scroll the page as any image's would. Once per
// element: a redraw keeps the element, and a second listener would only hold the same keys twice.

const KEYS = new Set(['ArrowRight', 'ArrowDown', 'ArrowLeft', 'ArrowUp', 'Home', 'End', ' ', 'Enter']);

export function holdKeys(element) {
    if (!(element instanceof Element) || element.hasAttribute('data-keys-held')) {
        return;
    }

    element.setAttribute('data-keys-held', '');
    element.addEventListener('keydown', e => {
        if (KEYS.has(e.key) && !e.ctrlKey && !e.metaKey && !e.altKey && element.getAttribute('role') === 'slider') {
            e.preventDefault();
        }
    });
}
