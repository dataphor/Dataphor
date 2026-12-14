description: A new check compares the six documentation blocks that are copied word for word out of one of the product's own source files with the real thing, so a value in the published copy can no longer drift away and stay wrong for years. Ten code blocks elsewhere that were labelled as the wrong language were relabelled.
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-d4-check/check_quotes.py, tools/docs-d4-check/test_check_quotes.py, tools/docs-d4-check/README.md, .github/workflows/docs.yml, AGENTS.md, docs/contributing/writing-docs.md, docs/contributing/release-checklist.md, docs/reference/libraries/Frontend.md, docs/reference/libraries/SQLDevice.md, docs/reference/system-library/operators/System.Change.md, docs/reference/system-library/operators/System.DeleteUpgrade.md, docs/reference/system-library/operators/System.DependentObjects.md, docs/reference/system-library/operators/System.RequiredObjects.md, docs/reference/system-library/operators/System.iIndexer.md
difficulty: medium
----
# What landed

`tools/docs-d4-check/check_quotes.py`, a fifth documentation gate, compares each of the six `create type` statements the Developer's Guide copies word for word out of `src/engine/DAE/Schema/DataTypes.d4` with the statement it copies. The comparison is between **token sequences**, so tabs against spaces, CRLF against LF and a clause moved onto another line are all invisible; and each quoted statement is found by **name** on both sides, so nothing rots when something in the source file moves. Three deliberate presentation differences are declared in the manifest as **edits to the source text**, each of which must still match that statement's tokens exactly once.

Nothing in the product changed. `src/engine/DAE/Schema/DataTypes.d4` is only read, and its only appearance in the diff is as a new entry in the documentation workflow's two `paths:` filters.

Alongside it, ten fenced blocks under `docs/` that were labelled `d4` and hold a result table or SQL rather than D4 were relabelled `text` (nine) and `sql` (one) — ten one-word edits to fence info strings and nothing else.

The gate catches the drift it was written for. Changing the page's `dynamic Frontend.Width = "11"` back to `"10"` — the defect as it stood until 2026-12 — produces exactly

```
docs/developers-guide/d4-programming-topics.md:284: error: quoted Date differs from src/engine/DAE/Schema/DataTypes.d4: page has '"10"', source has '"11"'
```

and nothing else, exit 1. Reproduced twice in the review stage, before and after its own edits; the page was restored each time and `git status` confirmed clean.

## How to verify it

Every command is seconds, Python only, and all seven pass.

```
python tools/docs-d4-check/check_quotes.py                                              # 6 quoted statements checked, 0 errors
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt   # 573 files, 1094 class names, 0 errors
python -m unittest discover -s tools/docs-d4-check                                      # Ran 27 tests ... OK
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
python tools/path-hygiene-check/check_paths.py
```

## Tests

`tools/docs-d4-check/test_check_quotes.py`, 17 cases on small inline fixtures, discovered by `hygiene.yml`'s *Tool unit tests* step like its neighbour; the whole folder is 27 tests. Six cases pin the **tokenizer**, which is the only part where whitespace and punctuation are sometimes content: whitespace and indentation are not compared, a string literal is one token as written with a doubled quote escaping itself, a `//` inside a string does not open a comment, a nested `/* /* */ */` ends where D4 ends it, a `//` inside a block comment hides a `*/` behind it, and case is compared exactly. Two pin the **statement splitter**: a `;` inside a `begin … end` accessor does not end the statement, and a qualified name is read whole. Eight pin **what it reports**, one per finding kind, each built from a miniature of the real `Money` shape — a match reports nothing, a changed value is reported at the page's line with both tokens, a page that has run out reports `(end of statement)`, two statements of one name are a finding on either side, an unterminated statement is a finding, a declared edit matching zero or two times is a finding, and an unreadable file is a finding rather than a traceback. One pins the **CI obligation** that every source file the manifest quotes is in the workflow's `paths:` filters.

No test for argument parsing, the summary line or the file walk, and none that runs the real manifest over the real tree — the workflow runs the script itself on every push that touches these paths. No engine or D4 test is owed: a fence's language label affects only syntax highlighting, and the review confirmed statically and by running the fixtures that no .NET test reads any of the relabelled blocks.

## Review findings

**Read first, in this order:** the implement diff, then `src/engine/DAE/Language/Lexer.cs` and `docs/reference/d4-grammar.md` against the tokenizer and the statement splitter, then the handoff. Checked beyond that: manifest coverage against an independent tree-wide sweep, every measured figure in the README, the five enumerations of the documentation checks, the coupling between the relabelled fences and the .NET fixtures that read those pages, and the error paths.

**Two findings, both fixed in this pass.**

- **The test that was supposed to keep CI in step with the manifest asserted nothing.** `test_check_quotes.py` searched the whole of `.github/workflows/docs.yml` for each quoted source path with `assertIn`. `src/engine/DAE/Schema/DataTypes.d4` occurs three times in that file — the two `paths:` entries and the *Quoted source blocks* step's own comment — so **both filter entries could be deleted and the test would still pass**, which is exactly the hole it exists to close: without the source file in both filters, an engine change that moves the published value away from the page gets no run at all. The test now reads the entries of each `paths:` list (no YAML parser; the standard library has none) and requires every quoted source in each, and requires at least two lists so a deleted `pull_request:` filter is caught too. Proved by deleting the `pull_request` copy of that entry: the old test stayed green, the new one fails naming the filter. Workflow restored.
- **A measured claim in a `NOTE:` did not hold as written.** Both copies — in `create_type_statements` and in the README — said only `create type` statements are read and that "no page quotes one today (measured 2026-12-14, by sweeping every `create` statement in a ```d4 block under docs/ against every .d4 file)". Re-running that sweep returns **722 exact token-sequence matches of ten tokens or more**, including `create operator`, `create table` and `create aggregate`, so a reader taking the parenthetical at face value would expect an empty result and find the opposite. The claim that is both true and mechanically checkable is narrower: of every `create` statement in a `d4` block under `docs/`, **none but a `create type` matches a statement in a file under `src/` token for token**. Both copies now say that, and point at the README's account of why the sample- and test-library matches are not quotes.

**Tripwire, parked in `tools/docs-d4-check/README.md`** (a third bullet in *What belongs in the manifest*, which is the only site this has): `docs/users-guide/tutorial-movie-rental.md` tracks `samples/Sample.Rental/Documents/*.d4` closely — of its twenty-four `create` statements, **ten match a sample statement token for token and twelve match one by name and differ** (measured 2026-12-14). It is a parallel telling rather than a quote: the tutorial grows each table over several teaching steps, so registering it would want a declared edit per step. `docs/developers-guide/implementing-data-types.md` has two blocks in the same relationship with `samples/Sample.Shipping/Documents/Schema.DataTypes.d4`. Recorded so that whoever widens the manifest next meets this before registering a progression as a quote.

**The implement stage's own tripwire stands** — only `create type` statements are read, and some other kind of quoted statement would need the splitter and the name reader widened. Re-measured, now with the sharper wording above.

**Noticed, not filed.** The tutorial tells a reader to `create type Description like String` with `Storage.Length = "50"`, where the sample library it walks through declares the same thing as `StrLth50` (`samples/Sample.Rental/Documents/MovieTypeTable.d4`), and nothing checks that a guide and the sample library it teaches still agree. Below the filing bar: both are valid D4, the tutorial is self-contained, and there is no defect behind it — a human may still want it tidied. Also still true, and still deliberately left alone, is `tickets/backlog/bug-the-guides-still-carry-damage-from-their-conversion.md` saying "the four documentation gates … still pass": that sentence is a record of what *that* ticket verified when it was filed. Whoever works it should run `check_quotes.py` as well, because it edits `docs/developers-guide/d4-catalog.md`, the page carrying the `Money` quote.

**Nothing found in the checker itself**, which is the part a silent failure would live in, so this is stated with the reasons rather than as "looks good":

- The tokenizer agrees with `Lexer.cs` on every point it claims. Nesting block comments and the `SkipLineComments` call on every turn of the block-comment loop (`"Line comments may be /* block delimiters"`) are both there, so the odd behaviour one test pins is real behaviour and not an invention; the string arm accepts both quoting forms, a doubled quote escaping itself, and a literal spanning lines, which is what the tokenizer does. Line counting inside comments and multi-line literals was read through and is right. An unterminated string or comment running to end of text needs no finding of its own, as the docstring argues: either the comparison differs or the statement reaches no `;`, and both are findings.
- The statement splitter's depth set (`(`, `{`, `[` and `begin`, `case`, `try`) matches the grammar's `end`-closed productions; `if`, `while`, `for` and `do` do open no `end`. Comparing `end` as a whole word token is safe because the tokenizer splits words the same way on both sides.
- Searching the page under the name the *edited* tokens declare — the one piece of indirection, and how the `String` quote renames `String` to `System.String` with no second manifest field — is sound: the edits are applied first, and a name an edit destroyed would produce a finding rather than a crash.
- Every finding path comes straight from the manifest, so output is repo-relative with forward slashes on Windows with no `display()` logic needed; every file read goes through `_read_or_none`, so an unreadable file is a finding; and a source file wanted by several quotes is read once and reported once.
- The "pass by looking at nothing" failure mode `check_d4.py` guards against (an inventory that came back empty) has no analogue here: the manifest is a literal table in the source, not a generated file, and the summary line names the number checked.

**Manifest coverage is complete, independently.** Sweeping every `create type` statement in a `d4` block under `docs/` against `DataTypes.d4` finds exactly the manifest's six as near-exact matches and nothing else; the two near misses the implement stage named as deliberately out — `docs/developers-guide/modeling-process-logic.md`'s `create type Error` and `docs/reference/system-library/types/System.Binary.md` — share 10 of 83 and 11 of 35 tokens with their namesakes, which is the gap between an illustration and a quote.

**Every measured figure in the README was re-derived and is exact**: 573 Markdown files, 405 with D4 examples, 1,228 blocks, 1,094 class names of 780 distinct strings, against an inventory of 1,521 classes; and all twelve token counts (page 87/189/119/105/112/75, source 100/189/119/105/112/91). The handoff's account of the stale `783` is right — the distinct-string count is 780 both before and after the relabelling, so that figure did not move for this ticket's reasons.

**The relabelling is complete and harmless.** No `d4`-labelled block under `docs/` still contains a dashed result-table header row, so that class is now empty; a further sweep for blocks with no D4 keyword returned 92 hits, every one spot-checked or recognisable as real D4 (`System.Sleep(1000);`, `X := 5 * 3;`, a single operator call). `ReferenceSignatureGoldenTest` is the only .NET fixture that reads a `d4` fence under `docs/`, and its `Block()` reader takes only the fence on the first non-blank line after a `**Declarations**` or `**Type Declaration**` heading and deliberately never reaches forward; every such heading on the seven edited pages still opens a `d4` fence, confirmed by reading them.

**Tests: none cut, none added, one tightened.** The 17 cases each pin a distinct behaviour of the tokenizer, the splitter or one finding kind, on inline fixtures with nothing mocked; none restates the implementation. The one that did not earn its place was the CI assertion, which is now a real assertion rather than a restatement of a comment.

**Enumerations agree.** `AGENTS.md` (the `tools/` row and the new bullet), `docs/contributing/writing-docs.md` (*The four checks*, and the fifth checker in the paragraph after), `docs/contributing/release-checklist.md` ("All five also run") and `.github/workflows/docs.yml`'s header comment all tell the same story, and the workflow's step list matches the commands.

## Tests run

**Build** `dotnet build Dataphor.slnx` — 0 errors, 203 pre-existing warnings, 45 s. Run although the diff compiles nothing, because the rule is absolute.

**The ring, once, after the review's own edits**: all five documentation gates and path hygiene (quoted blocks 6/0 errors; D4 examples 573 files, 1,094 names, 0 errors; links 4,313 checked, 0 errors; size 0 of 65 over; migration notes 360 entries, 0 errors; paths 4,123 files, 0 findings); every tool's Python tests as `hygiene.yml` runs them — 7 folders, 115 tests, all pass; and `dotnet test tests/DAE.Server.Tests --no-build --filter "Name~ReferenceSignature|Name~RegisteredClass"` — 6 passed, 9 s, which is the ring one wider here because `ReferenceSignatureGoldenTest` is the only fixture that reads a `d4` fence under `docs/` and `RegisteredClassInventoryTest` produces the inventory the class-name gate resolves against. No coverage scripts and no part commands are owed: the diff touches no engine area, no lexer, parser or compiler, and no build or test infrastructure.

## What this deliberately does not include

- **No migration note.** Nothing an application, a deployment script or a custom extension could notice changes; a fence's language label affects only how a page is highlighted. `check_notes.py` passes unchanged.
- **No page under `docs/architecture/`.** The home for how this check works is the tool's own README, as it is for the four checks beside it. `check_size.py` reports 0 over the limit; none of the pages edited here is in a gated set.
- **No gate for "is this `d4` block actually D4".** That is the parse check `debt-doc-d4-examples-are-unchecked` prototyped and deliberately did not take; the relabelling was a one-time sweep of blocks that were simply mislabelled. Its 2026-12-09 numbers (of 1,227 blocks, 1,170 parse and 57 do not) are left as the measurement they are, because re-taking them needs a .NET parse run; the README says so and notes that one bucket of the 57 has since been relabelled, so a re-run would find fewer.

## Not provable from here

Only a push proves the *Quoted source blocks* step runs in CI. The workflow was read back — five steps, `src/engine/DAE/Schema/DataTypes.d4` in both the push and the `pull_request` filters, the command matching the one run locally — and the filter obligation is now asserted by a test that actually fails when it is broken. The run itself is the gardener's next CI check.
