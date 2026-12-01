description: Give every entry in the list of changes that existing applications will notice a short field naming the words to search an application for, so that checking an application becomes a search rather than a 40,000-word read. This first step builds the field and the helper tools and fills in the smallest section.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/, tools/docs-size-check/README.md, AGENTS.md, docs/contributing/writing-docs.md, tickets/rules/10-dataphor.md
difficulty: medium
----
## Why this exists

`docs/migration-notes.md` is the running record of every change an existing application, a deployment script or a custom C# extension can notice in the move from 3.1 to 4.0. Someone - or some agent - holding a customer's D4 libraries, form documents and extension source has to find out which of those changes touch *their* application. Today the only way is to read the whole document.

The fix decided for this record is to make each entry say what to search for. An agent then greps the application for those words and reads only the entries that matched. This ticket builds that field, builds the two small tools the rest of the chain uses, states the rule for new entries, and fills in the one section small enough to serve as the worked example.

Splitting the document into pages is the end of this chain (`debt-split-the-migration-notes`). It comes last on purpose: every entry has to be read once to decide its search words, and the same read decides which page the entry belongs on, so both are recorded in one pass per section and nothing is read twice.

## What the record looks like now - measured 2026-11-30

Measured with the word rule the size check uses (`prose_words` in `tools/docs-size-check/check_size.py`, which agrees with `wc -w` here):

- the whole document: **39,616 words**, 243 entries, 275 lines;
- `## Platform and deployment` 5,512 words / 36 entries; `## D4, catalog and libraries` 14,465 / 69; `## Custom C# extensions` 12,916 / 90; `## Forms and the Windows client` 5,104 / 37; `## Building from source` 1,471 / 11.

**The figures quoted in earlier documents are stale and must not be reused.** `tools/docs-size-check/README.md` and the plan ticket this chain replaces both say 18,573 words, measured 2026-11-23; the document has grown 2.1 times since. The other rows of that README's table are stale the same way - re-measured 2026-11-30 with the same rule, `docs/modernization-plan.md` is **70,655** words where the table says 36,895, and `docs/coverage-report.md` is **3,567** where it says 3,270 (`docs/perf-baseline.md`'s 3,565 is still right). Correcting all of them is part of this ticket: a wrong number in a tracked table is what caused this work to be planned at half its real size, and leaving a known-wrong one in place invites the same mistake next time. Correcting the figure is not planning the plan's own split - that stays with `debt-split-the-modernization-plan`.

Every entry is one row of one of five three-column Markdown tables, `| Status | Change | What to do |`, each row on a single line (the project forbids hard-wrapped Markdown). There are no sub-headings and no prose between the tables.

Also measured, because the tools depend on it:

- Each entry holds a median of 6 and a mean of 7.2 distinct backtick-quoted tokens; 16 of the 243 hold none. So the search words are mostly in the text already and the work is curation, not research.
- **Four rows hold more than the four pipe characters a three-column row has.** Two escape the extra one (`\|` - the rows about `DBFileMenuItem` and about the engine's output folders) and **two do not**: the row about `dataphor server` contains an unescaped pipe inside `` `--logging on|off` ``, and the row about `dataphor d4 repl` contains two, inside `` `\o text|json` `` and `` `echo select 1; | dataphor d4 repl` ``. An unescaped pipe inside a code span still splits a GitHub table cell, so **those two rows render today with extra columns** - a live defect this ticket fixes, and one that would make any column-editing script insert the new cell in the wrong place.
- The file is UTF-8 with **no byte-order mark**; it is **CRLF in the working copy and LF in the index** (`.gitattributes` deliberately declares no `text` rule for Markdown, and `core.autocrlf` does the conversion). A script that rewrites it must read and write with `newline=''` so untouched lines keep the terminator they already have; otherwise the diff is all 275 lines and the project's no-reformatting rule is broken.

## The shape of the new field

The decision this chain implements says to add a `Look for:` line to each entry. An entry here is a **table row**, and a Markdown table cell cannot hold a line break - the document uses no `<br>` anywhere and should not start. So the per-entry slot is a **cell**, and the field is a fourth column, third of the four:

```
| Status | Change | Look for | What to do |
|---|---|---|---|
```

That keeps every existing cell byte-identical, which is what "no entry is lost or rewritten" asks for, and it puts the field in a fixed position so a tool can read it. `Look for` sits before `What to do` because it answers "does this touch me?", which a reader asks before "what do I do about it?".

**What goes in the cell.** The literal strings an application would contain if the change affects it, backtick-quoted and comma-separated - a D4 operator, type, class or metadata tag name, a `.d4l` attribute, a setting name, an error code, a CLR type or member name, a file or assembly name. Not a description, not a subsystem name, not prose. An error code written as a bare number in the entry (`error 130103`) is a search word and goes in as the number.

**An entry with nothing greppable says so**, in this form: `nothing literal - <how to tell instead>`. An entry saying every assembly is now version 4.0.0.0, for instance, has no string an application contains; the way to tell is that the application references a Dataphor assembly at all. Sixteen entries are expected to need this form.

**Keep the cell short.** Three or four words is normal; the point is a grep list, not a second copy of the entry. Prefer the strings an application's *author* wrote over the ones the product wrote: `ODBCConnection.ODBCConnection` appears in an application's D4, `System.Data.Odbc` does not.

## The page assignment, recorded in the same pass

Each ticket in this chain also records, for every entry it reads, which page that entry will move to when the record is split. That goes in `tools/docs-migration-notes/pages.tsv`, one line per entry:

| Column | What |
|---|---|
| `section` | the `##` heading the entry is under today, verbatim |
| `key` | the first 12 hex digits of the SHA-1 of the entry's `Change` cell, so appending an entry never renumbers another and a changed entry is detected |
| `page` | the target page, repository-relative under `docs/migration-notes/` |
| `first_words` | the first eight words of the `Change` cell, so a human can read the file |

**The declared page set.** The split is by *what an application contains*, not by who reads it, because the reader this record is for walks an application's artifacts. These fourteen first-level pages are declared here and fixed for the rest of the chain:

| Page under `docs/migration-notes/` | The artifacts it covers |
|---|---|
| `d4-language.md` | D4 statements, expressions and operator signatures; the D4 class names the shipped libraries register; printed and emitted D4; error codes an application's handlers test |
| `d4-transactions.md` | transactions, application transactions, isolation levels, commit and rollback; rights and object ownership |
| `d4-values.md` | what an application sees of value lifetime - binary and graphic values, lists, rows, cursors, assignment |
| `catalog-and-libraries.md` | the catalog store; `.d4l` descriptors; registering, attaching, upgrading and dropping libraries; the System library's version; library assemblies and their dependencies |
| `devices-and-connections.md` | the SQL Server, PostgreSQL and ODBC devices and connections; the ones that are parked; what reaches a back end differently |
| `forms-and-the-windows-client.md` | form documents and node behaviour, script actions, the Windows client's own behaviour, drawing at the display's real resolution |
| `extensions-engine.md` | public engine, compiler and runtime types a custom C# extension builds against |
| `extensions-catalog.md` | the catalog device session, the store abstraction, schema object identity |
| `extensions-client-and-protocol.md` | the WCF contracts and hosts, the client, the native CLI, the ADO.NET provider |
| `extensions-user-interface.md` | the controls, the Frontend client and the development environment's public surface |
| `extensions-platform.md` | assembly names, versions and strong names; .NET APIs that are gone or throw at run time; third-party package versions |
| `deployment-and-hosting.md` | the host executables and the Windows service, instance folders and settings, ports and secured connections |
| `command-line-tools.md` | the `dataphor` tool's commands and the five 3.1 executables |
| `building-from-source.md` | the repository layout, the projects and the packages |

**A second level appears only where measurement needs one.** The verifier reports each page's running word total, and a page that passes the limit (below) is split by the ticket that fills it: a child page under a folder named after the parent, the shape `docs/architecture/` already has. `forms-and-the-windows-client.md` is the likeliest to need it - the entries about drawing at the display's real resolution are a coherent block of about ten. Do not create a child page before the parent's total needs one, and do not invent a first-level page beyond the fourteen above; if an entry fits none of them, say so in the handoff rather than adding a page quietly.

**One entry, one page.** An entry touching two artifacts goes on the page of the artifact an application is most likely to be searched for, and the root index's preamble is where a reader is told a search may need more than one page. Duplicating an entry onto two pages makes two things to maintain and is not done.

## The word limit this record is gated at, and why it is not 1,500

The architecture pages are capped at 1,500 words by `tools/docs-size-check`, and the decision text for this work said to add the migration-notes pages to that same set. **That was decided against the stale 18,573-word figure.** At the measured 39,616 words a 1,500-word cap forces about twenty-seven leaf pages, and - because the artifact taxonomy above has only fourteen members - the extra splits would have to be made *by subsystem*, which is the producer's taxonomy this record's criterion rejects. It also multiplies the one failure mode that hurts a later reader most: an entry filed on the wrong page when it lands. Fourteen artifact-named pages are a choice a landing agent makes correctly from "which artifact did I change"; twenty-seven subsystem-named ones are not.

So the record gets **its own limit of 4,000 words**, in its own checked set, and the architecture set keeps 1,500 unchanged. 4,000 words is about 5,300 tokens - a page stays cheap to read whole in order to use one entry - and it leaves today's content at about a dozen pages with room to grow by roughly half again before any page splits. The split-do-not-raise rule is the same: a page over the limit becomes a parent page beside a folder of its own name; the limit is not raised and no exception is added.

The alternative kept in view: if a dozen pages later proves too coarse for an agent pass, lowering this limit splits them further without moving anything else, because the taxonomy is unchanged and only leaf boundaries move. Climbing back out of twenty-seven subsystem pages is the expensive direction, which is why this is the way round to start.

**The gate change lands with the split, not before.** `docs/migration-notes.md` is 39,616 words today, so adding it to a checked set now turns the documentation workflow red until the split lands. The second checked set and its limit are therefore part of `debt-split-the-migration-notes`, in the same commit as the pages.

## The two tools

A new folder `tools/docs-migration-notes/`, standard-library Python 3 only and no network, in the shape of `tools/docs-size-check/` and `tools/docs-link-check/`: one script per job, a `README.md`, tests beside them.

**`look_for_candidates.py`** - prints, for each entry of a named section, the entry's index, its first words and its distinct backtick-quoted tokens in the order they appear. It exists so the tickets that fill the cells curate a list instead of hunting through prose. It reads only; it never writes the document.

**`check_notes.py`** - the invariant checker the rest of the chain leans on. It reports, and exits 1 on, anything that would silently break the record:

- a table row whose cell count differs from its table's header row, counting **unescaped** pipes only (`\|` is content, a bare `|` is a separator). This is the one failure no existing check catches and it breaks a whole table's rendering;
- a bare `|` inside a code span anywhere in a row - the defect two rows have today;
- an entry missing from `pages.tsv`, an entry in `pages.tsv` that is not in the document, or a `key` whose entry text has changed;
- a `page` value that is not a declared page or a child of one;
- the per-page word totals, with the limit, so the chain can see a page approaching it.

While the back-fill is in progress an **empty `Look for` cell is reported and is not an error** - that is how each ticket finds its remaining work. Making it an error belongs to `debt-split-the-migration-notes`.

Tests (`test_check_notes.py`, run by `python -m unittest discover -s tools/docs-migration-notes`) cover the two things that branch and are easy to get wrong: counting cells in a row that mixes escaped and unescaped pipes, and detecting an entry whose text has changed under its key. Nothing else here needs a test - the rest is reading a file and printing it.

## Edge cases & interactions

- **The two rows with an unescaped pipe inside a code span must be fixed first**, before any script edits columns, or the new cell lands inside the wrong cell. Verified by `check_notes.py` refusing a row with a bare pipe in a code span, and by eye on the rendered table.
- **The two rows that already escape their pipe must not be escaped twice.** Any split must be on unescaped pipes only. Verified by the cell-count test over a fixture holding both forms in one row.
- **Five separator rows and five header rows, not one.** A table whose separator row keeps three columns while its data rows have four renders broken, and neither the link check nor the size check looks at tables. Verified by the cell-count check, which compares every row of a table against that table's own header.
- **Line endings and encoding.** CRLF working copy, LF index, no byte-order mark, no `text` rule for Markdown in `.gitattributes`. Read and write with `newline=''`; confirm with `git diff --stat` that the changed-line count is the rows actually touched and not 275.
- **The rule has to change in the same commit as the column**, or a ticket landing tomorrow adds an entry with no `Look for` cell and the verifier reports it as missing work that is in fact new. Three documents state the rule - `AGENTS.md`, `docs/contributing/writing-docs.md` and `tickets/rules/10-dataphor.md`. `docs/contributing/README.md` carries a pointer with no rule in it and needs no change.
- **Neither existing documentation check is affected.** The size check does not include this file (`CHECKED` is the architecture set only), so more words cannot turn it red; the link check adds no links. Run both anyway, since rule documents under `docs/` change.
- **An entry whose `Change` cell is edited by another ticket** changes its `pages.tsv` key. The verifier reports that as a changed entry rather than silently dropping it; the fix is to update the key, not to re-decide the page.
- **Nothing in `tickets/complete/` is touched.** Those are archives of landed work; their references to this document are history, not links to maintain.

## TODO

Phase 1 - make the document safe to edit by script

- Escape the two unescaped pipe characters inside code spans (today's `dataphor server` and `dataphor d4 repl` rows), so every data row has exactly four unescaped pipes. Check the rendered table.
- Confirm by script that all 243 data rows, 5 header rows and 5 separator rows then agree on cell count.

Phase 2 - the tools

- Add `tools/docs-migration-notes/` with `look_for_candidates.py`, `check_notes.py`, `README.md` and `test_check_notes.py`, standard library only, in the shape of `tools/docs-size-check/`.
- Declare the fourteen first-level pages and the 4,000-word record limit in one place in `check_notes.py`, and say in the `README.md` what the limit is, why it is not the architecture set's 1,500, and that a page over it is split rather than excepted.
- Create `pages.tsv` with its header row.

Phase 3 - the column

- Add the `Look for` column to all five tables - header row, separator row and every data row - leaving the cell empty where this ticket does not fill it.
- Fill the `Look for` cell for the eleven entries of `## Building from source`, and record each one's target page in `pages.tsv`.

Phase 4 - the rule, and the stale figure

- Update the migration-notes rule in `AGENTS.md`, `docs/contributing/writing-docs.md` and `tickets/rules/10-dataphor.md`: a new entry carries a `Look for` cell naming the literal strings an application would contain, or the `nothing literal - …` form.
- Re-measure every row of the "deliberately outside the set" table in `tools/docs-size-check/README.md` with the tool itself and correct the stale figures - `docs/migration-notes.md` 39,616, `docs/modernization-plan.md` 70,655, `docs/coverage-report.md` 3,567 - with today's date on the measurement line. Change only the numbers: the reason each document is outside the set is unchanged, and the plan's own split stays with `debt-split-the-modernization-plan`.

Phase 5 - checks

- `python tools/docs-migration-notes/check_notes.py`, `python -m unittest discover -s tools/docs-migration-notes`, `python tools/docs-link-check/check_links.py docs`, `python tools/docs-size-check/check_size.py`.
- `git diff --stat`, to confirm no file was reformatted.
- In the handoff: the entry counts the verifier reports per section, how many cells are still empty, and the per-page word totals so far.
