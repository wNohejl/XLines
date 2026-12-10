// The play log's rows under the pointer (PlayLog.razor), told to the server once the pointer
// settles rather than at every row it crosses.
//
// A row under the pointer lights its play on the field or the court (PlayPointer), and that is a
// round trip to the server. With a Blazor handler on each row, a pointer swept down a quarter of a
// hundred and twenty rows sent a hundred and twenty enters and as many leaves. Here one listener on
// the list hears every row, and only the row the pointer rests on for a moment (the delay handed
// in) is sent, or null once it has left the rows. A row that is the one already sent sends nothing.
// Rows are found by their data-seq, so a virtualised list's spacers, which carry none, read as no
// row. Once per list: a redraw keeps the element, and a second listener would send everything
// twice. A list whose component has gone (its .NET reference disposed) is let be.

export function hear(list, dotnet, delay) {
    if (!(list instanceof Element) || list.hasAttribute('data-hover-heard')) {
        return;
    }

    list.setAttribute('data-hover-heard', '');

    let timer = 0;
    let pending = null;
    let sent = null;

    const send = () => {
        timer = 0;
        if (pending === sent) {
            return;
        }

        sent = pending;
        dotnet.invokeMethodAsync('Hover', sent).catch(() => {
            // The log went with its component, or the circuit with the page: nothing to tell.
        });
    };

    const settle = sequence => {
        pending = sequence;
        clearTimeout(timer);
        timer = setTimeout(send, delay);
    };

    list.addEventListener('pointerover', e => {
        const row = e.target instanceof Element ? e.target.closest('[data-seq]') : null;
        const sequence = row && list.contains(row) ? Number(row.getAttribute('data-seq')) : null;
        settle(Number.isFinite(sequence) ? sequence : null);
    });

    list.addEventListener('pointerleave', () => settle(null));
}
