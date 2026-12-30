# ADR 0035 — One database, one owner, and a signature on what leaves it

**Status:** Accepted. Built 2026-12-28.

**Builds on:** [ADR 0018](0018-an-operator-and-visitors.md), which declined accounts and an owner
column on every personal row, and [ADR 0025](0025-the-journal-merges-and-says-what-changed.md),
whose journal file and snapshot are the two things that leave a machine.

## Context

Performance — the record, the profit and the closing-line value — is read from `JournalEntries`
and `Parlays` in whichever database the desk is pointed at. Nothing in that database, in
`journal.json` or in the snapshot's manifest says whose bets they are. The file's `machine` was
the only mark, and where the export runs in the worker image it is a container's hostname,
different on every run.

That was harmless while one person had one journal. The repository is public now and other
people run the desk, each with their own database. Two things can go wrong, and neither is
noticed when it does:

- A journal file or a snapshot from one person's desk is merged into, or restored over,
  another's. The merge is by `SyncId`, so every bet arrives as new and the two records become
  one, with nothing to pull them apart again.
- A file is edited, cut short or damaged between the machine that wrote it and the one that
  reads it. A stake changed in `journal.json` merges as a newer copy of the bet.

## Options for tracking performance per person

**An owner column on every personal row, with accounts.** The usual multi-user answer: a `Users`
table, `OwnerId` on `JournalEntries`, `Parlays`, `AppSettings`, the tombstones and the audit, and
a filter in every reader. It is what a hosted product with many bettors in one database needs.
Here it costs a migration over the journal, a filter that Performance, the Journal, settlement,
the game window and the slip must each remember (ADR 0025 rejected a soft-delete column for the
same reason: one missed reader shows the wrong rows), and sign-in, which ADR 0018 deferred. It
also buys nothing: the project stays local, and no database holds two people's bets.

**A schema or a database per person on one server.** Isolation without the filter, but it needs
the same accounts to choose between them and a server that several people share. Nobody shares
one.

**One database is one person's, and says so; what leaves it is stamped and signed.** Chosen.
The isolation already exists, since each desk has its own Postgres. What was missing is the
mark. Performance needs no change: it is already per person because the database is.

## Decision

**An owner file, `data/personal/owner.json`**: an id (a uuid), a name, when it was made, and a
32-byte signing key. `publish-journal.ps1` and `publish-data.ps1` make it on their first run;
`-Owner <name>` names it, and without the flag it takes the private clone's `git config
user.name`, or the machine's user. `data/personal/` is ignored by this repository, so the file
is never committed here, and the scripts refuse to create it if that stops being true. For the
owner that folder is the clone of the private repository, and `-Commit` publishes `owner.json`
there beside the journal, which is how the key reaches the laptop.

**The database carries the stamp, not the key.** `AppSettings` holds `owner.id` and
`owner.name`, written by the first signed export from, or import into, a database. A database
stamped as one person's refuses another's owner file, on export and on import. The two settings
never travel in the journal file's `settings` (`JournalFile.OwnerSettings`): merged like a
setting, someone else's file would rename the database to theirs.

**The journal file carries `owner` and `signature`.** The signature is HMAC-SHA256, keyed with
the owner's key, over the file's JSON without the `signature` property, written compactly
(`JournalOwner.Canonical`). It is taken from the text, not from the typed file: git may rewrite
line endings in the private clone, and a property a later build adds must still be covered when
an older build checks. `signature` is the file's last property and one line, so the publish
script leaves it out, with the export time and machine, when it asks git whether the journal
itself changed.

**The snapshot's manifest carries `owner`, `sha256` and `signature`.** The hash is the dump's;
the signature is over the owner's id and that hash, so a dump swapped under a signed manifest
and a manifest re-stamped with another owner both fail. A `-DisplayableOnly` snapshot is made
for other people to read: it carries the hash and no owner.

**A reader checks before it changes anything.**

| What is read | On a desk with an owner file | On a desk without one |
|---|---|---|
| Signed by this owner, intact | merged or restored; "signature verified" | — |
| Stamped with another owner's id | refused | refused if the database is stamped as someone else's; otherwise merged, and the report says the signature went unchecked |
| Signed, then changed (or the dump's hash differs) | refused | the hash is still checked |
| Unsigned (a file from before this ADR, or a `-DisplayableOnly` snapshot) | refused, unless `-AllowUnsigned` / `--allow-unsigned true` | merged as before |

`restore-data.ps1` asks before it starts Postgres, since the restore drops the schema. The
journal import asks before it plans the merge, and the database's stamp is written in the
merge's own transaction, so a file that cannot be merged claims nothing.

The Worker takes `--owner <file>`, and otherwise uses the `owner.json` beside the journal file,
so the documented `docker compose run … --in /journal/journal.json` checks without another
argument. Where the export runs in the worker image the script copies the owner file into the
staging folder, which it deletes; an image built before this ADR ignores `--owner`, and the
script refuses its unsigned output and says to rebuild.

## Why an HMAC, and what it is not

An asymmetric signature (ECDSA) would let a machine verify without being able to sign. There is
no such machine: both of the owner's machines publish. It would also need a private key stored
exactly where the HMAC key is, and Windows PowerShell 5.1, which the snapshot scripts run under,
has no convenient way to make or check one. A bare SHA-256 catches damage and not a file from
someone else's desk made to look like this one's.

The key is as private as the private repository it travels in, which is the trust the journal
itself already has: whoever can read that repository can read every bet. The signature does not
protect the journal from that person. It answers "is this mine, and is it what my other machine
wrote", which is the question the merge could not ask.

## Consequences

- The first publish on each of the owner's machines after this lands creates or pulls
  `owner.json`. A laptop that pulls the owner file before the desktop has re-published a signed
  snapshot must restore with `-AllowUnsigned` once.
- Losing `owner.json` loses nothing but the ability to verify old files: make a new one, clear
  `owner.id` and `owner.name` from `AppSettings`, and publish again. There is deliberately no
  flag that overrides a mismatched stamp.
- Anyone else who publishes from their own desk gets an owner file of their own, in their own
  ignored `data/personal`, and their exports are theirs in the same way.
- If the project is ever hosted with several bettors in one database, the owner column is still
  the answer, and `owner.id` is the value the existing rows would be given.
