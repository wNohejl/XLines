// The slip, kept in this tab across a reload (SlipKeeper.razor).
//
// Session storage, not local: it belongs to the one tab and goes when the tab closes. In local
// storage a second tab holding an older copy could put back a slip already logged from the first,
// and logging it again would record every bet twice.

export function load(key) {
    try {
        return sessionStorage.getItem(key);
    } catch {
        return null;
    }
}

export function save(key, slip) {
    try {
        if (slip === null) sessionStorage.removeItem(key);
        else sessionStorage.setItem(key, slip);
    } catch {
        // Storage refused or full: the slip still works, it only will not survive a reload. The
        // old copy must not either, or a reload would bring back what has since been logged.
        try { sessionStorage.removeItem(key); } catch { /* nothing to remove it from */ }
    }
}
