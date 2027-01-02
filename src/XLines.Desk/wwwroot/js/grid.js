// A table's order, said as well as drawn (DeskGrid.razor).
//
// MudBlazor shows the sorted column with an arrow whose class names the direction, and sets no
// aria-sort, so a screen reader heard nothing of a sort. This reads that class, the one
// mud-bridge.css already draws the arrow by, and says it on the heading. Watched rather than called
// for, because a press on a heading redraws MudDataGrid and not the component that imported this.
// The observer is the grid element's own and goes with it.

const watched = new WeakSet();

function mark(grid) {
    for (const heading of grid.querySelectorAll('thead th')) {
        const order = heading.querySelector('.mud-direction-asc') ? 'ascending'
            : heading.querySelector('.mud-direction-desc') ? 'descending'
            : null;

        if (order === heading.getAttribute('aria-sort')) continue;

        if (order) heading.setAttribute('aria-sort', order);
        else heading.removeAttribute('aria-sort');
    }
}

export function announceSort(grid) {
    if (!grid || watched.has(grid)) return;
    watched.add(grid);

    // Rows arriving and leaving are most of what changes in a grid; only a change that is in a
    // heading row, or brings one, is worth a look.
    const concerns = record => record.target.closest?.('thead')
        || [...record.addedNodes].some(node => node instanceof Element && (node.matches('thead') || node.querySelector('thead')));

    new MutationObserver(records => { if (records.some(concerns)) mark(grid); })
        .observe(grid, { subtree: true, childList: true, attributes: true, attributeFilter: ['class'] });

    mark(grid);
}
