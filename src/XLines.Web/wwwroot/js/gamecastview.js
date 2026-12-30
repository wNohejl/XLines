// The Gamecast's view card in the browser: the timeline's pointer and the card's own keys. Both are
// heard here so that the circuit carries a play reached and not every move of the pointer, and a key
// only when it is one the card answers.

/** The timeline: tells .NET the item under the pointer as it changes, a press, and the strip's breadth. */
export function watchTimeline(element, owner) {
    if (!(element instanceof Element)) {
        return null;
    }

    let on = -1;
    const tell = (name, ...args) => owner.invokeMethodAsync(name, ...args).catch(() => { });
    const under = event => {
        const count = Number(element.dataset.count);
        const box = element.getBoundingClientRect();
        if (!(box.width > 0) || !(count > 0)) {
            return -1;
        }

        return Math.min(count - 1, Math.max(0, Math.floor((event.clientX - box.left) / box.width * count)));
    };
    const move = event => {
        const at = under(event);
        if (at !== on) {
            on = at;
            tell('PointAt', at);
        }
    };
    const leave = () => {
        if (on >= 0) {
            on = -1;
            tell('PointAt', -1);
        }
    };
    const press = event => {
        const at = under(event);
        if (at >= 0) {
            tell('PressAt', at);
        }
    };

    element.addEventListener('mousemove', move);
    element.addEventListener('mouseleave', leave);
    element.addEventListener('click', press);

    // How wide the period row is in ems of its own type, for which names have room.
    let ems = 0;
    const row = element.querySelector('[data-periods]');
    const observer = row && typeof ResizeObserver === 'function'
        ? new ResizeObserver(([entry]) => {
            const type = parseFloat(getComputedStyle(row).fontSize);
            const wide = type > 0 ? Math.round(entry.contentRect.width / type) : 0;
            if (wide > 0 && wide !== ems) {
                ems = wide;
                tell('MeasuredAt', wide);
            }
        })
        : null;
    observer?.observe(row);

    return {
        stop() {
            element.removeEventListener('mousemove', move);
            element.removeEventListener('mouseleave', leave);
            element.removeEventListener('click', press);
            observer?.disconnect();
        }
    };
}

/** Whether a key pressed here is meant for what it was pressed in: a field's text, a menu's rows. */
function spokenFor(target) {
    if (!(target instanceof Element) || target.closest('[role="menu"]')) {
        return true;
    }

    // A switch is an input too, and types nothing.
    return target.isContentEditable || target.matches('textarea, select, input:not([type="checkbox"])');
}

/** What a key is called on the card: null for one that is not the card's. */
function named(event) {
    const key = event.key.toLowerCase();
    if (event.shiftKey) {
        return { arrowleft: 'drive-back', arrowright: 'drive-next' }[key] ?? null;
    }

    return { p: 'play', l: 'live' }[key] ?? null;
}

/** Play turns to Pause as it is pressed, and is the same key. */
function keyName(key) {
    return key.matches('.gamecastdeck__autoplay')
        ? 'play'
        : key.getAttribute('aria-label') ?? key.getAttribute('title') ?? key.textContent.trim();
}

/**
 * The card's keys: P, L, and Shift with Left and Right, each only while the card's body lists it in
 * data-viewkeys. Heard on the way down, before the graphic's slider, which would take Shift with an
 * arrow. Focus lost with a key the card redrew away goes to the same key as drawn now, else to the
 * graphic, since the keys are heard only from inside the card.
 */
export function watchViewKeys(body, owner) {
    const card = body instanceof Element ? body.closest('.gc__viewcard') ?? body : null;
    if (!card) {
        return null;
    }

    const press = event => {
        if (event.ctrlKey || event.altKey || event.metaKey || spokenFor(event.target)) {
            return;
        }

        const name = named(event);
        if (!name || !(body.dataset.viewkeys ?? '').split(' ').includes(name)) {
            return;
        }

        event.preventDefault();
        event.stopPropagation();

        // Held down, P is one press.
        if (!event.repeat || name !== 'play') {
            owner.invokeMethodAsync('OnViewKey', name).catch(() => { });
        }
    };
    card.addEventListener('keydown', press, true);

    let last = null;
    const note = event => { last = { key: event.target, name: keyName(event.target) }; };
    card.addEventListener('focusin', note);
    const redrawn = new MutationObserver(() => {
        if (!last || last.key.isConnected || document.activeElement !== document.body) {
            return;
        }

        const to = [...body.querySelectorAll('button:not(:disabled)')].find(key => keyName(key) === last.name)
            ?? body.querySelector('.fieldgraphic__svg, .court__svg');
        last = null;
        to?.focus({ preventScroll: true });
    });
    redrawn.observe(card, { childList: true, subtree: true });

    return {
        stop() {
            card.removeEventListener('keydown', press, true);
            card.removeEventListener('focusin', note);
            redrawn.disconnect();
        }
    };
}
