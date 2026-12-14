description: A new check compares the six documentation blocks that are copied word for word out of one of the product's own source files with the real thing, so a value in the published copy can no longer drift away and stay wrong for years. Ten code blocks elsewhere that were labelled as the wrong language were relabelled.
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-d4-check/check_quotes.py, tools/docs-d4-check/test_check_quotes.py, tools/docs-d4-check/README.md, .github/workflows/docs.yml, AGENTS.md, docs/contributing/writing-docs.md, docs/contributing/release-checklist.md, docs/reference/libraries/Frontend.md, docs/reference/libraries/SQLDevice.md, docs/reference/system-library/operators/System.Change.md, docs/reference/system-library/operators/System.DeleteUpgrade.md, docs/reference/system-library/operators/System.DependentObjects.md, docs/reference/system-library/operators/System.RequiredObjects.md, docs/reference/system-library/operators/System.iIndexer.md
difficulty: medium
----
# What landed

`tools/docs-d4-check/check_quotes.py`, a fifth documentation gate, compares each of the six `create type` statements the Developer's Guide copies word for word out of `src/engine/DAE/Schema/DataTypes.d4` with the statement it copies. The comparison is between **token sequences**, so tabs against spaces, CRLF against LF and a clause moved onto another line are all invisible; and each quoted statement is found by **name** on both sides, so nothing rots when something in the source file moves. Three deliberate presentation differences are declared in the manifest as **edits to the source text**, each of which must still match that statement's tokens exactly once.

Nothing in the product changed. **No .NET build or test run is owed and none was made**: nothing under `src/`, `libraries/` or `tests/` is touched — `src/engine/DAE/Schema/DataTypes.d4` is only read, and its only appearance in the diff is as a new entry in the documentation workflow's two `paths:` filters.

Alongside it, ten fenced blocks under `docs/` that were labelled `d4` and hold a result table or SQL rather than D4 were relabelled `text` (nine) and `sql` (one) — ten one-word edits to fence info strings and nothing else.

## How to verify it

Every command below is seconds, Python only.

```
python tools/docs-d4-check/check_quotes.py                                              # 6 quoted statements checked, 0 errors
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt   # 573 files, 1094 class names, 0 errors
python -m unittest discover -s tools/docs-d4-check                                      # Ran 27 tests ... OK
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
python tools/path-hygiene-check/check_paths.py
```

All seven were run and all pass. The class-name count is still **1,094** with **0 errors**, which is the ticket's acceptance check that relabelling the ten blocks took nothing away from that gate; it was also confirmed directly, by reading the seven relabelled pages at `HEAD` and in the working tree — 88 `d4` blocks became 78, and the class names on them stayed at 68, none lost.

**The drift this exists to catch, reproduced.** Changing the page's `dynamic Frontend.Width = "11"` back to `"10"` — the defect as it stood until 2026-12 — produces exactly

```
docs/developers-guide/d4-programming-topics.md:284: error: quoted Date differs from src/engine/DAE/Schema/DataTypes.d4: page has '"10"', source has '"11"'
```

and nothing else, exit 1. Re-run after the last refactor; the page was restored and `git status` is clean for `docs/developers-guide/`.

**Token counts, as the acceptance check against the plan stage's prototype.** All twelve match: page 87 / 189 / 119 / 105 / 112 / 75, source 100 / 189 / 119 / 105 / 112 / 91, every difference accounted for exactly by that quote's declared edits. One thing to know before recounting by hand: **the terminating `;` is deliberately excluded** from a statement's compared tokens. Both sides are found by consuming to a `;`, so it can never be a difference; counting it would add one to every figure and would have put every count one above the prototype's, which is the discrepancy that surfaced first and was tracked down rather than accepted.

The tool was also run from outside the repository, to confirm it resolves the manifest's paths by walking up from its own folder.

## Tests added

`tools/docs-d4-check/test_check_quotes.py`, 17 cases on small inline fixtures, discovered by `hygiene.yml`'s *Tool unit tests* step like its neighbour. The whole folder is 27 tests. Each one, and what it pins:

**The tokenizer** — six cases, because it is the only part where whitespace and punctuation are sometimes content.

- whitespace and indentation are not compared — tabs/CRLF against spaces/LF with a clause moved, the design's whole premise.
- a string literal is one token as written — quotes included, a doubled quote character escapes itself, and `'x'` is not `"x"`.
- a `//` inside a string literal does not open a comment.
- a nested `/* /* */ */` ends where D4 ends it. The failure mode this guards is the one that would make the check pass by looking at nothing: comments are dropped from both sides, so a non-nesting skipper hides a difference *inside* a comment silently.
- a `//` inside a block comment hides a `*/` behind it. Odd, and matched on purpose because `Lexer.SkipComments` does it; pinned because the obvious simplification is to delete that arm.
- a quote inside a comment does not open a string.
- case is compared exactly, D4's keyword check being ordinal.

**The statement splitter** — two.

- a `;` inside a `begin … end` accessor does not end the statement. No file in the tree has one, which is exactly why it needs a test rather than inspection.
- the name is read whole however it is qualified: `System.String`, and `ID` out of `create type ID like Integer`.

**What it reports** — eight, one per finding kind, each built from a miniature of the real `Money` shape.

- a quote that matches its source reports nothing.
- a changed value is reported at the **page's** line with both tokens.
- a page that has run out reports `(end of statement)`. This is the `String` quote's shape with its `static tags` edit removed.
- two statements of the same name are a finding, not a silently-picked first match — both arms, on the page and in the source file.
- a `create type` that reaches no terminating `;` is a finding, never a silent run to end of text.
- a declared edit that matches zero times is a finding naming the edit and the count — the finding that fires when the engine changes exactly the text a page deliberately omits.
- a declared edit that matches **twice within one statement** is a finding. Built deliberately, because "exactly once" is scoped to the statement and not the file, and that scope is the only thing keeping the real `Money` edit unambiguous — `dynamic Frontend.Width = "10"` is in both the `Money` and the `Time` statements of the source.
- a file that cannot be read is a finding, not a traceback.

**CI** — one.

- every source file the manifest quotes appears in `.github/workflows/docs.yml`. A plain substring search, no YAML parser. This is the half of the gate that is easy to lose: without the source file in **both** `paths:` filters, a documentation edit gets a run but an engine change that moves the published value away from the page gets none. Asserted in the test rather than in the checker, so the checker keeps no knowledge of CI.

No test for argument parsing, the summary line or the file walk, and none that runs the real manifest over the real tree — the workflow runs the script itself on every push that touches these paths, so such a test would only duplicate it. No engine or D4 test is owed: a fence's language label affects only syntax highlighting.

## Where a reviewer should push

- **The tokenizer is the whole trust boundary.** If it mis-tokenizes one side, the check either cries wolf (visible, harmless) or compares something it should not (silent). The string and comment arms are the places to read closely; the `WORD` set splits `<=` into two tokens on purpose, which is safe only because both sides split identically.
- **`statement_name` and the `create type`-only splitter are matched to today's six quotes.** A quote of a `create table` or an `alter type` would need both widened. That is parked as a `NOTE:` in `create_type_statements` and again in the README, in the style of the existing `ConnectionClass` note.
- **The page is searched under the name the *edited* tokens declare**, not the manifest's name, which is how the `String` quote renames `String` to `System.String` with no second manifest field. Worth a look — it is the one piece of indirection in the design.
- **The README was restructured**, not just appended to: it now opens on both checks, has a shared *What counts as a D4 example* section, then one section per check. No page links to its anchors (only plain links to the file, from `writing-docs.md`), so nothing broke, but the prose is the part most worth a careful read.

## Figures that moved, including one this ticket did not cause

- The README's tree-wide figures were re-measured and re-dated to 2026-12-14: **573 Markdown files, 405 with D4 examples, 1,228 blocks, 1,094 class names of 780 distinct strings**, against the inventory's 1,521 classes. The 2026-12-13 sentence said 571 / 405 / 1,238 / 1,094 / **783**.
- The block count fell by exactly the ten relabelled blocks. **The distinct-string count did not move because of this ticket** — it was 780 before the relabelling too, since the ten blocks hold no class names and the total of 1,094 is unchanged on either side of the diff. So `783` was already stale on 2026-12-13's own terms or counted something slightly different; this is recorded here so the change is not read as a regression. Nothing acts on that number.
- The parse check's numbers (of 1,227 blocks, 1,170 parse and 57 do not) are **left as the 2026-12-09 measurement they are**, because re-taking them needs a .NET parse run this ticket does not make. The README now says so, and adds that one bucket of the 57 — the fences holding SQL or a result table — was relabelled on 2026-12-14 and is no longer among the `d4` blocks, so a re-run would find fewer than 57.

## Review findings

- **Tripwire, parked as a `NOTE:` in `tools/docs-d4-check/check_quotes.py` (in `create_type_statements`) and in `tools/docs-d4-check/README.md`.** Only `create type` statements are read. That covers all six quotes and every candidate the tree-wide sweep found, but a quote of some other kind of statement would need the splitter and the name reader widened. Measured 2026-12-14; no page quotes one today.
- **Noticed, not filed:** `tickets/backlog/bug-the-guides-still-carry-damage-from-their-conversion.md` says "the four documentation gates in `.github/workflows/docs.yml` still pass" and lists the four commands. There are five now. That sentence is a record of what *that* ticket verified when it was filed, so it was left alone rather than rewritten — but whoever works it should run `python tools/docs-d4-check/check_quotes.py` as well, which matters because that ticket also edits `docs/developers-guide/d4-catalog.md`, the page carrying the `Money` quote. If the `Money` block moves, this check reports it loudly rather than passing, which is the behaviour we want.

## What this deliberately does not include

- **No migration note.** Nothing an application, a deployment script or a custom extension could notice changes; a fence's language label affects only how a page is highlighted. `check_notes.py` passes unchanged.
- **No page under `docs/architecture/`.** The home for how this check works is the tool's own README, as it is for the four checks beside it. `check_size.py` reports 0 over the limit; none of the pages edited here is in a gated set.
- **No gate for "is this `d4` block actually D4".** That is the parse check `debt-doc-d4-examples-are-unchecked` prototyped and deliberately did not take; the relabelling was a one-time sweep of blocks that were simply mislabelled.

## Not provable from here

Only a push proves the *Quoted source blocks* step runs in CI. The workflow was re-parsed with `yaml.safe_load`, and its step list and both `paths:` filters were read back — five steps, `src/engine/DAE/Schema/DataTypes.d4` present in the push and the `pull_request` copies, the command matching the one run locally, the header comment updated from four checks to five — but the run itself is the gardener's next CI check.

## TODO for review

- Read `check_quotes.py`'s tokenizer and statement splitter against `src/engine/DAE/Language/Lexer.cs` and `docs/reference/d4-grammar.md`; they are where a silent failure would live.
- Re-run the seven commands above, and the drift reproduction (change `"11"` to `"10"` on line 284 of `docs/developers-guide/d4-programming-topics.md`, run the check, restore, confirm `git status` is clean).
- Read the restructured `tools/docs-d4-check/README.md` end to end — it is the home for both checks' rules now, and the only place the manifest's reasons are written out in prose.
- Check the four enumerations of the documentation checks agree with each other and with the workflow: `AGENTS.md` (the `tools/` table row and the new bullet under *Rules that are easy to break*), `docs/contributing/writing-docs.md` (*The four checks*, and the "fifth" in the paragraph after), `docs/contributing/release-checklist.md` (the command list and "All five also run"), and `.github/workflows/docs.yml`'s header comment.
