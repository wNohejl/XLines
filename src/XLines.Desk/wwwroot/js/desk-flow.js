// The card flow's packing (ADR 0032, addendum 2026-12-13). A .wflow is a grid of tracks, and a
// grid's rows are as tall as their tallest card: a tall matchup card beside a short score card
// left a hole the height of the difference under the short one, and the next row started below
// the tall one, so a window of five cards stood half empty (user screenshot, Dec 13). Packed, the
// flow's rows are 2px and each card spans as many as its height and margins need, so a card sits
// straight under the one above it in its track. The tracks, column spans and dense placement stay
// the CSS's; this only says how tall each card is. A card's row placement is therefore the
// script's: nothing else in a flow may set grid-row on a card (a row span set beside this one is
// discarded by the grid, and the card collapses to a row or two).
//
// Delegated like the glide: a MutationObserver finds flows as Blazor draws them and lets go of
// the ones it removes, a ResizeObserver re-measures a card that folds, unfolds or grows, and a
// flow's width change re-measures every card in it. Without this script the flow is the plain
// grid it always was.
//
// Heights are layout pixels (offsetHeight), the grid's own unit: html is zoomed by the UI scale,
// and getBoundingClientRect's visual pixels made every span short below a scale of 1 (cards
// overlapping) and long above it (the holes back). offsetHeight also ignores the enlarged card's
// entry transform.
//
// Styling lives in desk-primitives.css beside .wflow, under .wflow[data-packed].

(function () {
    'use strict';

    if (typeof ResizeObserver !== 'function' || typeof MutationObserver !== 'function') return;

    const ROW = 2; // px, the packed flow's grid-auto-rows
    const flows = new Map(); // flow -> last width; a Map so a removed flow can be let go of

    // Packed in the observer's own callback, not a frame later: the stale layout would otherwise
    // paint once — every card of a window just shown piled on 2px rows, a card that grew over its
    // neighbour. Writing grid-row-end changes no observed size (cards align to the start of their
    // area; the flow is filtered on width), so this cannot loop.
    const resize = new ResizeObserver(function (entries) {
        const dirty = new Set();
        for (const entry of entries) {
            const el = entry.target;
            if (flows.has(el)) {
                const width = entry.contentRect.width;
                if (flows.get(el) !== width) {
                    flows.set(el, width);
                    dirty.add(el);
                }
            }
            // A flow can be a card of another flow: its height moves its parent's packing too.
            const parent = el.parentElement;
            if (parent && flows.has(parent)) dirty.add(parent);
        }
        dirty.forEach(pack);
    });

    function pack(flow) {
        if (!flow.isConnected) return;
        if (!flow.hasAttribute('data-packed')) flow.setAttribute('data-packed', '');
        for (const card of flow.children) {
            const height = card.offsetHeight;
            // Hidden (a window behind another, or set aside while a card is enlarged): keep the
            // last span, so the card comes back where it was rather than on one row.
            if (height === 0) continue;
            const style = getComputedStyle(card);
            const margins = (parseFloat(style.marginTop) || 0) + (parseFloat(style.marginBottom) || 0);
            const value = 'span ' + Math.max(1, Math.ceil((height + margins) / ROW));
            if (card.style.gridRowEnd !== value) card.style.gridRowEnd = value;
        }
    }

    function adopt(flow) {
        if (flows.has(flow)) return;
        flows.set(flow, -1);
        resize.observe(flow);
        for (const card of flow.children) resize.observe(card);
    }

    function release(flow) {
        if (!flows.has(flow)) return;
        flows.delete(flow);
        resize.unobserve(flow);
        for (const card of flow.children) resize.unobserve(card);
    }

    function flowsIn(root, each) {
        if (!(root instanceof Element)) return;
        if (root.classList.contains('wflow')) each(root);
        if (root.firstElementChild) root.querySelectorAll('.wflow').forEach(each);
    }

    const mutation = new MutationObserver(function (records) {
        for (const record of records) {
            const target = record.target;
            const isFlow = flows.has(target);
            for (const removed of record.removedNodes) {
                if (!(removed instanceof Element)) continue;
                if (isFlow) resize.unobserve(removed);
                flowsIn(removed, release);
            }
            for (const added of record.addedNodes) {
                if (!(added instanceof Element)) continue;
                // A card arrived: observing it reports its size, which packs the flow.
                if (isFlow) resize.observe(added);
                flowsIn(added, adopt);
            }
            if (isFlow && record.removedNodes.length) pack(target);
        }
    });

    function start() {
        flowsIn(document.body, adopt);
        mutation.observe(document.body, { childList: true, subtree: true });
    }

    if (document.body) start();
    else document.addEventListener('DOMContentLoaded', start);
})();
