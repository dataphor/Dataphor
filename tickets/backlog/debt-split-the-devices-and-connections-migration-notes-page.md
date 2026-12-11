description: One of the migration-note pages has reached the exact word limit the documentation rules set for it, so the next change to a database device or connection that owes readers a note has to break the page into two first. Splitting it now keeps that work off whatever change needs the note.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes/devices-and-connections.md, docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: easy
tradeoffs: Nothing is broken today and the checker is green, so a maintainer may reasonably leave the split to whichever change next needs the words - at the cost of that change paying for a page split it did not ask for, in the same commit as a device fix.
----

## The measurement

`docs/migration-notes/devices-and-connections.md` is at **exactly 4,000 words against the 4,000-word cap** that `tools/docs-size-check` applies to every page under `docs/migration-notes/`. It is the only page of that set with no headroom at all; `d4-language.md`, the next fullest, has 39 words.

```
python tools/docs-size-check/check_size.py              # 52 files checked, 0 over the limit
python tools/docs-size-check/check_size.py --limit 3900 # devices-and-connections.md: 4000 words (and d4-language.md: 3961)
```

Measured 2026-12-10, at the commit `ticket(implement): bug-mssql-device-time-renders-as-wrong-text`, which took the page from 3,870 words to 4,000 and only fitted its entry by cutting the example text and the format-string names out of the draft. The next word anyone adds fails the check, and the project's rule for that is to split the page rather than raise the cap.

Device work is live rather than finished, so the next entry is not far off: `bug-mssql-device-operator-coverage-failures` is in `tickets/fix/` with several arms that change what a SQL Server device sends, and `feat-mssql-datetime2-column-mapping`, `feat-pgsql-device-native-boolean-columns` and `feat-let-a-sql-device-key-a-binary-column` are all on this board. Every one of them owes an entry on this page.

## The seam

The page carries 16 entries about two database servers and one connection layer, and the subjects separate cleanly. Measured as `wc -w` counts the table rows, which is how the checker counts:

| subject | entries | words |
|---|---|---|
| the SQL Server device and its catalog store | 7 | 1,991 |
| the PostgreSQL device | 3 | 1,294 |
| every device, or both of them (the authentication setting, the derived-device fix) | 2 | 419 |
| the ODBC and other connection libraries, and the parked devices | 4 | 240 |
| the shared heading, intro and table header | - | 56 |

Moving either server's entries to a child page leaves the parent well clear of the cap with room for several more entries on both sides. Which of the two moves, and whether the parked-device and connection entries stay with the parent, is the splitter's call - as is whether this is one child page or two.

## What a split has to keep working

- **The page already has three child pages** under `docs/migration-notes/devices-and-connections/` - `adopting-an-existing-schema.md`, `column-types-a-device-declares.md` and the rest - so the method is established rather than invented here: move a subject's entries onto a child page, link the child from the parent, and move those entries' lines in `tools/docs-migration-notes/pages.tsv` with them.
- **`tools/docs-migration-notes/pages.tsv` is a record per entry, keyed by page.** Every moved entry needs its line's page column changed; `python tools/docs-migration-notes/check_notes.py` is what catches a line left behind.
- **`docs/migration-notes.md` is the index** and lists the pages; a new child page is listed there the way the existing children are.
- `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py` (both gated by `.github/workflows/docs.yml`) must pass, and `python -m unittest discover -s tools/docs-migration-notes` with them.

No entry's text needs rewriting to make the split work, and none should be cut: an entry is a reader's record that a change affected them, so the page gets longer over time by design and shortening it is not the fix.

## Related

`tools/docs-migration-notes/README.md` carries a note about this page having no headroom, under *The word limit is not here*; it can go when the split lands. `debt-docs-size-check-is-silent-until-a-page-is-over` is the reason this was found the hard way twice, and `debt-split-the-operand-ownership-architecture-page` is the same work for an architecture page. None of the three blocks another.
