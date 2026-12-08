description: One page of the project's change log for the user interface has almost no room left under the word limit the project's own check enforces, so the next change that owes an entry there cannot add one. Move a related group of entries onto a child page so the page has room again.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes/extensions-user-interface.md, docs/migration-notes.md, docs/README.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
----
# The user-interface migration-notes page is full

## What is wrong

`docs/migration-notes/extensions-user-interface.md` holds **28 entries in 3,977 words**, measured 2026-12-08 with `python tools/docs-size-check/check_size.py`, which gates every page under `docs/migration-notes/` at **4,000 words**. That leaves 23 words of headroom. An entry of the record's usual size is 65 to 290 words (the 28 on this page average 140), so the page cannot take another one, and the next change to the controls, the Frontend client or the development environment's public surface owes one by the project's own rule.

The rule for a page that outgrows the limit is to split it, never to raise the limit — `tools/docs-size-check/README.md` says so, and the limit's value is stated in four other documents, so raising it is a five-file change nobody should be making to land an unrelated entry. The shape a split takes is already in the tree and already supported by the checker: a **child page in a folder named after the parent**. `docs/migration-notes/extensions-user-interface/resolution-and-dots.md` is that shape today, carved out when the resolution work filled the page the first time, and `page_is_declared` in `tools/docs-migration-notes/check_notes.py` accepts `<parent stem>/<anything>.md` for exactly this reason. So nothing new has to be invented or declared: `PAGES` in that script lists only first-level pages and needs no edit.

## What it should do

The page should have room for several more entries, and the entries that move should be a group a reader recognises as one subject, the way `resolution-and-dots.md` is.

**Recommended carve: the menu and toolbar entries.** Eight of the 28 are all one cause — the WinForms `ContextMenu`, `MenuItem`, `MainMenu`, `ToolBar` and `StatusBar` classes compile on .NET 10 and throw when constructed, so every menu in the product was rebuilt on the `…Strip` classes. Measured 2026-12-08, these eight rows are **859 words**:

| Entry begins | Words |
|---|---|
| WinForms `ContextMenu`, `MenuItem`, `MainMenu`, `ToolBar` and `StatusBar` compile on .NET 10 … (the `planned` umbrella entry) | 68 |
| The development environment's object-tree node base class (`…Dataphoria.BaseNode`) … | 159 |
| A new public member on the same class, `BaseNode.DefaultMenuItem` … | 99 |
| The three drag-and-drop menus of the development environment … | 148 |
| `DBGrid.HeaderContextMenu` (assembly `…DAE.Client.Controls`) is a `System.Windows.Forms.ContextMenuStrip` … | 113 |
| `DBFileMenuItem` and `DBImageAspectMenuItem` (same assembly) derive from `System.Windows.Forms.ToolStripMenuItem` … | 140 |
| `DBFile.BuildContextMenu()` and `DBImageAspect.BuildContextMenu()` are `protected` … | 65 |
| `DBFile` and `DBImageAspect` dispose the `ContextMenuStrip` they created … | 67 |

Moving them leaves the parent at about **3,120 words** — roughly 880 of headroom, six more entries of average size — and puts the child page at about 910, well clear of the limit itself. None of the eight rows contains a Markdown link, so the move is a cut and paste of whole table rows with no path to re-resolve (checked 2026-12-08: the only three rows on this page that carry links are ones that stay).

**The alternative, if a reader of the record prefers it:** carve the two *Help menu* entries instead (229 + 191 words), which is the subject the ticket that needs the headroom is about. It is a smaller carve — about 440 words of headroom — and it is a weaker group: two entries is thin for a page, where the menu-model group is eight entries with one cause behind them. Recommended only if moving the menu-model entries turns out to orphan cross-references that this measurement missed.

## Things a reader of this ticket should know

- **An entry's text must not change while it moves.** `tools/docs-migration-notes/pages.tsv` keys each entry by the first 12 hex digits of the SHA-1 of its `Change` cell, and `check_notes.py` reports `entry text has changed under key …` for an edited one. Move the rows byte-identically and only the `page` column of those eight lines changes; reword one and the key has to be recomputed, which is noise on top of a move. The lines in that file are ordered by page and, within a page, in the page's own order.
- **A child page has to be reachable from two indexes.** `check_notes.py` reports a page that neither `docs/migration-notes.md` nor `docs/README.md` links (its `unlinked` and `unlisted` findings). `resolution-and-dots.md` is listed in both — `docs/migration-notes.md:33` and `docs/README.md:161` — in the same one-line form, with a colon and a sentence saying what the page covers. Follow it.
- **The child page needs the parent's own preamble shape**: a `# Migration notes: …` heading, a line saying what it covers, the "Part of the [migration notes](../../migration-notes.md)" line (two levels up from a child page, not one), and the `| Status | Change | Look for | What to do |` header with its separator row. `resolution-and-dots.md` is the model.
- `split_record.py` in that folder is **not** the tool for this. It re-verifies the original one-file-to-22-pages split against a pre-split commit; a later carve is a hand move.
- The parent page is linked from entries on other pages and from architecture pages. Moving rows does not change the parent's own path, so nothing outside the record needs editing — but run the link check, because a moved row that *did* carry a link would break silently.

## TODO

- Measure first, do not trust the figures above: `python tools/docs-size-check/check_size.py` reports the page's size, and this ticket's numbers were measured 2026-12-08. If the page has grown since, the carve still works; if it has shrunk below the point where a split is needed, say so in the handoff and stop rather than splitting anyway.
- Create `docs/migration-notes/extensions-user-interface/menus-and-toolbars.md` with the preamble and table header shape `resolution-and-dots.md` uses, and a heading and one-line description naming the subject (the menu classes that throw on .NET 10 and what replaced them).
- Move the eight rows listed above out of `docs/migration-notes/extensions-user-interface.md` and into it, byte-identically, keeping their existing order.
- Change the `page` column of those eight lines in `tools/docs-migration-notes/pages.tsv`, and move the lines into page order and page-internal order.
- Link the new page from `docs/migration-notes.md` and from `docs/README.md`, in the same one-line form as `resolution-and-dots.md`, directly below it.
- Run `python tools/docs-migration-notes/check_notes.py` (clean, or only `form` findings, which are reports rather than errors), `python tools/docs-size-check/check_size.py` (0 over the limit) and `python tools/docs-link-check/check_links.py docs` (0 errors), and quote each result in the handoff with the page's new word count and the child page's.
- No test and no migration-notes entry of its own: this moves text between pages of the record and changes nothing an application, a script or an extension can observe.
