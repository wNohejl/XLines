// InlineConfirm's focus, on the way out.
//
// The question takes the place of the key that asked, so that key is usually gone by the time the
// question is answered, and the key drawn back in its place is a new element: .NET has nothing to
// call FocusAsync on. Left alone, focus fell to <body> on Cancel and on the answer alike, and a
// keyboard started again from the top of the page.
//
// So the question remembers where it stood (its parent) and what had focus before it. When it
// goes, and only if focus was dropped rather than taken somewhere on purpose, focus returns to
// what had it, or failing that to the first key now standing where the question was.

const held = new Map();

const focusable = 'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

/// The question appeared: remember its place and the key that asked, before Cancel takes focus.
export function hold(id) {
    const ask = document.getElementById(id);
    if (!ask) return;

    const group = ask.closest('.confirm') ?? ask;
    held.set(id, { place: group.parentElement, asker: document.activeElement });
}

/// The question went. Waits for the render that draws what replaces it.
export function release(id) {
    const entry = held.get(id);
    held.delete(id);
    if (!entry) return;

    requestAnimationFrame(() => requestAnimationFrame(() => {
        const active = document.activeElement;

        // Focus went somewhere on purpose (a sheet, the next field): leave it there.
        if (active && active !== document.body && active.isConnected) return;

        if (entry.asker && entry.asker !== document.body && entry.asker.isConnected) {
            entry.asker.focus();
            return;
        }

        if (entry.place?.isConnected)
            entry.place.querySelector(focusable)?.focus();
    }));
}
