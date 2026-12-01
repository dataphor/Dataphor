description: The thirty-six entries about platform and deployment in the list of changes existing applications will notice now say what words to search an application for, and each one records which page it will move to.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, tickets/implement/57-debt-split-the-migration-notes.md
----
## What landed

`docs/migration-notes.md` is the running record of every change an existing application, a deployment script or a custom C# extension can notice in the move from 3.1 to 4.0. Its `Look for` cell names the literal strings an application would contain if the change affects it, so that "does this touch me?" is a grep rather than a 40,000-word read. This ticket filled that cell for the record's `## Platform and deployment` section and decided each entry's future page.

Landed by `ticket(implement): debt-migration-notes-look-for-platform`:

- **All 36 entries of the section carry a `Look for` cell.** 30 hold backtick-quoted terms; 6 use the documented `nothing literal - <how to tell instead>` form (the new interactive D4 prompt, .NET 10, client/server version pairing, ClickOnce, stopping a console host through standard input, and the keep-alive sweep) — all six being entries that genuinely change no string an application contains.
- **`tools/docs-migration-notes/pages.tsv` gained a line per entry**, keyed on a hash of the entry's `Change` text so that an append renumbers nothing and an edit is reported rather than silently inheriting another entry's page. Distribution: `deployment-and-hosting.md` 16, `command-line-tools.md` 7, `extensions-platform.md` 5, `extensions-client-and-protocol.md` 4, `catalog-and-libraries.md` 4. No entry fitted none of the fourteen declared pages, so no page was added and no child page was needed.
- **Nothing else in the record changed.** Verified mechanically in review rather than taken on trust: parsing the pre-change and post-change record and comparing cell by cell gives 243 entries on both sides, zero differences in any `Status`, `Change` or `What to do` cell, zero entry-key changes, and exactly 36 `Look for` cells moved. The two rows whose pipes are escaped (`dataphor server`, `dataphor d4 repl`) are untouched and the section's cell counts are unchanged.

Added in this review pass:

- **`tools/docs-migration-notes/README.md` records the one mechanical cross-check a reviewer of this chain can run** — listing each cell's terms that appear nowhere in the entry's own row — together with the reason it is deliberately *not* a `check_notes.py` rule and how to read its hits. Four back-fill tickets (196 cells) still run through this README, and without the note each of their reviews re-derives the check or skips it.
- **The README's two undated uses of the record's word count are no longer exact figures.** Filling a cell adds words to the record, so `40,011 words` goes stale on every ticket of this chain; the two places where the exact value carries no argument now read `roughly 40,000`, and the one dated measurement says what it was measured before. `tools/docs-size-check/README.md` carries the same number in a table that states its own measurement date, so it is a snapshot rather than a stale claim and was left alone.

## Review findings

**What was checked.** The implement diff was read before the handoff summary. Then: that no cell but `Look for` moved (by parsing both revisions and comparing every cell, above); that every backtick-quoted term is really a string that exists, including the two read out of git history; that no cell is prose, carries a comma or a pipe inside a term, or leaves text outside its backticks; that the page assignment agrees with each page's declared scope and with the implement ticket's own steer; that the encodings and line endings are as they were (record UTF-8, no byte-order mark, all-CRLF working copy; `pages.tsv` all-LF with a final newline); and that the three claims the handoff made about other files hold — the 17-row positional-reference grep, the per-page word totals, and the arm appended to `tickets/implement/57-debt-split-the-migration-notes.md`.

**Defects found: none.** Every claim in the handoff is true as stated, including the two it flagged as needing scrutiny: `Alphora.Dataphor.Frontend.Client.Web` and `Alphora.Dataphor.Frontend.Client.Silverlight` are the `AssemblyName` of the deleted projects, confirmed in each project file at the commit before its deletion, so neither is an invented symbol. The host-side and client-side binding hooks are both real and are not interchangeable (`DataphorServiceHostHooks.BuildBindingCall` in `src/engine/Server.Hosting/`, `DataphorServiceUtility.BuildBindingCall` in `src/protocol/Common/Contracts/`), and the two entries that mention both picked the side their own subject is on.

**Fixed in this pass (minor).** The README's stale word count, and the missing record of the reviewer cross-check — both described under *What landed*. Nothing in the record or in `pages.tsv` needed changing.

**Weighed and deliberately left.** Each of these is a one-line change to `pages.tsv` or to one cell, and re-deciding any of them on taste would churn the chain's conventions for no measurable gain:

- **The page splits the handoff flagged.** All five follow the implement ticket's own direction, which this review re-read: it said the catalog-store entries go to `catalog-and-libraries.md`, that "the entry about the SQLite store's three files is a deployment fact", that the `ServiceUtility` entry is an extension fact, and that the removed-client entries go to `extensions-platform.md`. The one departure from that ticket's text — a fifth page, `extensions-client-and-protocol.md`, where the ticket predicted four — is sound: the ticket said "an extension fact" without naming which extensions page, and `ServiceUtility` lives in `Alphora.Dataphor.DAE.Host`, which is that page's declared "hosts".
- **A grep for `catalogstoreconnectionstring` will land on two pages** (lines 20, 28 and 29 on `catalog-and-libraries.md`; 32 and 33 on `deployment-and-hosting.md`). That is the intended consequence of the ticket's steer, and the README's "One entry, one page" paragraph already tells a reader that a search may need more than one page's terms — so there is nothing to park and nothing to fix.
- **Three cells carry a generic term** (`net start`/`net stop`, `-run`/`-name`, `Transport`). What these risk is a false positive — a reader reading an entry that does not affect them — which is the harmless direction; the harmful one is a term that misses, and the README says so.
- **Row 11 lists three of the four 3.1 executables, omitting `DAEService.exe`, to fit `dataphor.exe` inside the README's three-or-four-term guidance.** No reader is lost by it: a deployment that ships the service also ships the console host or the runner, and six other rows of the section carry `DAEService.exe` anyway.
- **`DAEService.exe -i` and `DAEService.exe -u` are composed two-token terms** and so are fragile to a script's spacing, but they are also what distinguishes "you register the service from a script" from "you merely run it", and `DAEService.exe` alone hits most of the section.

**Conditional concerns: none parked, with a reason.** Two were considered and neither is a tripwire, because the response to each is already built and documented. `command-line-tools.md` at 2,189 of 4,000 words from only 7 entries is the densest page so far, and — on reading tickets 52 through 56, none of which forecasts further entries for it — `extensions-client-and-protocol.md` (702 words from 4 entries) is the likelier one to pass the limit once the extensions sections land. Either way `check_notes.py` already reports `over`, ticket 56 is told to split a page that is over, and the README already forbids raising the limit. A `NOTE:` naming a page that may or may not trip would duplicate a mechanism that exists.

**Not re-filed.** `.gitattributes` sets no `text` rule for Markdown while `core.autocrlf` is on, so a Markdown file that is LF in the index (this README is) warns on every edit and would come out of a fresh clone as CRLF. That file's own comment records the decision — renormalizing existing files is forbidden by `docs/modernization-plan.md#ws12-repository-hygiene` — so it is an accepted tradeoff at its site, and the edits here kept the README LF rather than disturbing it.

**No new tests.** The invariants over these cells and over `pages.tsv` are already enforced by `check_notes.py`, whose seven tests landed with it in `debt-migration-notes-look-for-column` and all pass. The one invariant that is *not* enforced — that a cell's terms are not invented — cannot be made into a rule: the same cross-check that catches an invented symbol reported six rows in this section, of which five are correct curation, so as a gate it would be a mostly-false-positive check that readers learn to ignore. It is documented as a reviewer's aid instead, which is the honest home for it. Nothing here ports or changes a subsystem's behaviour, so the project's characterization-test rule does not apply.

## Validation

```
dotnet build Dataphor.slnx                                           # 0 errors, 204 warnings (unchanged from implement)
python tools/docs-migration-notes/check_notes.py                     # 243 entries, 47 filled, 196 to fill, 0 errors
python tools/docs-migration-notes/check_notes.py --section "Platform and deployment"
python tools/docs-migration-notes/look_for_candidates.py "Platform and deployment"
python -m unittest discover -s tools/docs-migration-notes            # 7 tests, OK
python tools/docs-size-check/check_size.py                           # 23 files, 0 over the limit
python -m unittest discover -s tools/docs-size-check                 # 7 tests, OK
python tools/docs-link-check/check_links.py docs                     # 521 files, 3876 links, 0 errors
python -m unittest discover -s tools/docs-link-check                 # 14 tests, OK
```

No `pending`, `form` or `over` finding for this section, and no error anywhere in the record. The README's own relative links were checked by hand as well, since nothing gates links outside `docs/`: all resolve. The Python snippet the README now carries was run verbatim before being written down.

No C# test was run, deliberately: the diff is one Markdown record, one tab-separated data file and one tool README, no C# or project file is touched, and the tests that cover these files are the three Python suites above, all of which ran. The build was run because the project rules ask for one, and its warning count is identical to the implement stage's.

## Known gaps, carried forward

- **Seventeen entries of the record point at another entry by position** — "the entry below", "the entries above", "see the next section", "see the entries under *Platform and deployment*" — which name nothing a reader can follow once the entries are on separate pages, and four of them point at an entry this chain has assigned to a *different* page. The arm appended to `tickets/implement/57-debt-split-the-migration-notes.md` records the grep, the count and the collision with that ticket's "no entry's text is rewritten" rule. The decision stays that ticket's; the grep was re-run in this review and still reports 17.
- **The page assignment is a plan, not a file.** Nothing verifies that a page reads coherently until `debt-split-the-migration-notes` writes it, so a misassignment surfaces there. `pages.tsv` keys on a hash of the `Change` cell precisely so that a re-decided page is a one-line edit.
- **196 cells remain**, in tickets 52 through 56. Each of those reviews should run the cross-check the README now documents.
