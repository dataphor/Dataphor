description: Six code blocks in the guides are copied word for word out of one of the product's own source files, and nothing compares them, so a value in the published copy can drift away from the real one and stay wrong for years. Add a check that compares them, and fix ten code blocks elsewhere that are labelled as the wrong language.
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-d4-check/check_quotes.py, tools/docs-d4-check/test_check_quotes.py, tools/docs-d4-check/README.md, .github/workflows/docs.yml, docs/developers-guide/d4-programming-topics.md, docs/developers-guide/d4-catalog.md, src/engine/DAE/Schema/DataTypes.d4, docs/reference/libraries/SQLDevice.md, docs/reference/libraries/Frontend.md, docs/reference/system-library/operators/System.Change.md, docs/reference/system-library/operators/System.DeleteUpgrade.md, docs/reference/system-library/operators/System.DependentObjects.md, docs/reference/system-library/operators/System.RequiredObjects.md, docs/reference/system-library/operators/System.iIndexer.md, docs/contributing/writing-docs.md, docs/contributing/release-checklist.md, AGENTS.md
difficulty: medium
----
# Compare the documentation's copied-from-source blocks with the source

Two sections of the developers' guide teach how a scalar type is put together by showing a real one, copied word for word out of `src/engine/DAE/Schema/DataTypes.d4`. Nothing compares the copy with the original, and a copy can drift in a way no other check can see: every name in it is spelled correctly and the block parses, so neither the class-name gate nor a parser reports it. In 2026-12 the `Date` block was found publishing a width of `10` where the engine has had `11` since 2008, and the `Date` and `Time` blocks had dropped the `dynamic` qualifier from five tags. All of that is already fixed. This ticket adds the gate that keeps the pages right, and sweeps up ten blocks elsewhere that are labelled `d4` and are not D4.

## The question the plan stage was to settle first: keep copying, or stop?

**Keep copying.** The alternative - replace the blocks with a sentence naming the source file - was weighed and rejected for one concrete reason: `developers-guide/` is in `installer/image/installed-docs.txt`, so these pages ship with the product, and `src/engine/DAE/Schema/DataTypes.d4` does not. A reader of the installed guide has no source tree to open. Beyond that, the blocks are the *subject* of the prose around them, not a reference: the paragraphs that follow walk through the representations one at a time, by name. Deleting the blocks would gut two sections of the guide.

## There are six quoted statements, not five

The plan ticket named five, all on `docs/developers-guide/d4-programming-topics.md`. A sweep of every `create type` statement in a `d4` block under `docs/` against every `.d4` file in the tree (2026-12-14) found a sixth: `docs/developers-guide/d4-catalog.md` line 567 quotes `create type Money` from the same source file, identical for 74 tokens and then stopping two tags early.

The same sweep found three other pages whose `create type` statement shares a name with one in the source but is **not** a copy, and they must stay out of the manifest:

- `docs/developers-guide/modeling-process-logic.md` line 671 shows `create type Error` with every accessor and the conveyor stripped out, keeping only the four component names the prose discusses. A deliberate simplification, not a copy.
- `docs/reference/system-library/types/*.md` - all twenty pages - carry a *catalog dump* of the type's declaration, in a form the source never writes (`} selector class "…"`, no read or write accessors). `System.Binary.md` is the one page in that set that writes the type name unqualified, which is why it turned up in the sweep; the other nineteen write the rooted `create type .System.X` form. These are generated-looking abridgements of the catalog, not quotes of the source file.
- Every other name match in the sweep is a coincidence: a sample library and a guide example that both happen to define a type called `Degree`, `Coordinate` or `ContactID`.

A sentence in the README should say what distinguishes a quote from an illustration, so the next person does not try to register the reference pages: a quote is a block the page presents *as* the product's own text, which the surrounding prose then explains line by line.

## The design: compare tokens, and declare each difference as an edit

Compare the two sides as **token sequences**, not as text and not as line ranges.

Tokenizing first is what makes the check survive ordinary edits. The source file is tabs and CRLF; the page is four-space indents and LF; the page puts a closing brace and the following clause on one line where the source splits them. All of that is whitespace between tokens, so none of it is visible to the comparison, and no normalizer has to be written or later loosened. Matching each quoted statement by **name** rather than by a line range is what keeps the check from rotting the moment anything in `DataTypes.d4` moves.

Three differences remain that whitespace does not explain, and each one is a deliberate presentation choice. Rather than loosening the comparison until they pass, the manifest **declares each one as an edit to the source text**, with its reason. The check applies a quote's declared edits to the source statement's token stream and then requires the result to equal the page's token stream *exactly*. One uniform mechanism covers all three; there is no second rule and no fuzzy matching.

Each edit is a pair of source-text snippets, "what the source says" and "what the page says instead". An edit must match **exactly once** inside that statement's tokens, or the check fails - so if the engine later adds another tag beside the ones a page omits, or changes the text a page deliberately replaces, somebody is told rather than the difference being swallowed.

### The manifest

Six entries, all quoting `src/engine/DAE/Schema/DataTypes.d4`. Keep it as a table in `check_quotes.py` itself rather than a separate data file: six entries do not pay for a file format, a parser and a missing-file failure mode, and the reason for each declared edit wants to sit next to it as a comment.

| page | statement | declared edits |
| --- | --- | --- |
| `docs/developers-guide/d4-programming-topics.md` | `String` | `create type String` → `create type System.String`; and `static tags { Catalog.Comment = "System String", Storage.Length = "20" }` → nothing |
| `docs/developers-guide/d4-programming-topics.md` | `TimeSpan` | none |
| `docs/developers-guide/d4-programming-topics.md` | `DateTime` | none |
| `docs/developers-guide/d4-programming-topics.md` | `Date` | none |
| `docs/developers-guide/d4-programming-topics.md` | `Time` | none |
| `docs/developers-guide/d4-catalog.md` | `Money` | `, dynamic Frontend.Width = "10", dynamic Frontend.NumericTextBox.MaxWidth = "10"` → nothing |

The reasons, for the comments beside them:

- The `String` block writes the type name qualified because the section's prose and its links call the type `System.String` throughout. The page omits the statement's `static tags` because the section is about representations and the storage-length tag would need a digression to explain.
- The `Money` block is introduced as illustrating the native-accessor metadata tags (`DAE.AsString`, `DAE.AsDisplayString`); the two `Frontend.*` tags the source carries after them are about form layout and are off that paragraph's topic.

Note what is **not** in the list. Under token comparison, the `String` block's habit of putting `}` and the conveyor clause on one line is not a difference at all - it was counted as one when this was first described, and it disappears once whitespace stops being compared.

### Verified before filing

A prototype of exactly this algorithm was run over all six quotes on 2026-12-14: all six pass, with those three declared edits and nothing else. Token counts, as the acceptance check - `String` 87, `TimeSpan` 189, `DateTime` 119, `Date` 105, `Time` 112, `Money` 75; the source statements are 100, 189, 119, 105, 112 and 91 tokens, and each difference is accounted for exactly by its declared edits.

The drift the check exists to catch was also reproduced: changing the page's `dynamic Frontend.Width = "11"` back to `"10"` - the defect as it stood until 2026-12 - produced

```
docs/developers-guide/d4-programming-topics.md:284: error: quoted Date differs from src/engine/DAE/Schema/DataTypes.d4: page has '"10"', source has '"11"'
```

and nothing else. The working tree was restored; nothing of that experiment is in the repository.

### Where it lives, and what it shares

A new `tools/docs-d4-check/check_quotes.py`, beside `check_d4.py`, importing `d4_blocks`, `_normalise` and `_read_or_none` from it. Both checks want the contents of the same `d4` fences out of the same pages, so sharing the extractor is right here - the README's argument against importing it from `tools/docs-link-check` was that *that* checker wants the opposite thing of the same rule, which does not apply within one folder. Run as a script, Python puts the script's own folder on the import path, so no path manipulation is needed; `test_check_d4.py` already relies on the same thing under `unittest discover`.

Not a new tool folder: `tools/docs-d4-check/` is named in both `paths:` filters of the documentation workflow, in `AGENTS.md`, and in two pages under `docs/contributing/`, and renaming it buys nothing. Its README's title does need widening - it currently says "the class names in the documentation's D4 examples", which the folder has now outgrown.

### Tokenizer

It is a comparison tokenizer, not a lexer: it only has to agree with itself on both sides, so it need not know D4's operator set - splitting `<=` into two tokens is harmless because both sides split it the same way. Three things it must get right, because they are the only places where whitespace and punctuation are content rather than separators:

- **String literals.** `'` or `"`, a doubled quote char escapes itself, and a literal may span lines (`src/engine/DAE/Language/Lexer.cs`, the `TokenType.String` arm around line 694). Compare a string token's text **as written, quotes included**: a change of quoting form is a difference a person should declare, not one the tool should silently accept.
- **Comments.** `//` to end of line, and `/* */` which **nests** in D4 (`Lexer.SkipComments`, around line 363 of the same file). A non-nesting skipper would end a nested comment at the first `*/` and compare the text after it, which can hide a difference inside the comment - comments are dropped from both sides, so the hiding is silent. Both sides' comments are dropped, which is what lets the `DateTime` block omit the source's two commented-out tag lines.
- **The two in combination.** A `//` inside a string literal does not open a comment, and a quote inside a comment does not open a string. Scanning left to right with the string alternative tried before the comment alternative gets both right.

Case is compared exactly: D4's keyword check is ordinal, so `Create` is a syntax error rather than a synonym.

### Statement splitting

Do not split the file on `;`. A D4 accessor may be a `begin … end` block whose statements are `;`-terminated (`docs/reference/d4-grammar.md`, `<accessor block> ::= <class definition> | <expression> | <block>`), so a naive split cuts a statement in half. Instead find each `create` `type` token pair and consume tokens to the first `;` at depth zero, where depth counts `(`, `{` and `[` and also the keywords `begin`, `case` and `try`, each of which closes with `end` and nothing else does (`<block>`, `<case statement>`, `<case expression>`, `<try finally statement>` and `<try except statement>` in the grammar; `if`, `while`, `for` and `do` open no `end`).

Only `create type` statements are read. That covers all six quotes and every candidate the sweep found. If a quote of some other kind of statement is ever registered, this is the place that needs widening - say so as a `NOTE:` in the README, in the style of the existing one about `ConnectionClass`.

### What it reports

One line per finding in `check_d4`'s shape, `path:line: error: message`, then a summary line; every finding in a run, not just the first; exit 0 clean, 1 with findings, 2 for a usage error. Paths relative to the repository root with forward slashes. The findings:

- **A difference**, at the page line of the first differing token, naming the statement, the source file, and both tokens - the form shown above. Where one side has run out, say `(end of statement)` for it rather than printing nothing.
- **No statement of that name in a `d4` block on the page**, or more than one. Both are errors; more than one is not a pass, for the same reason an ambiguous class name is not.
- **No statement of that name in the source file**, or more than one.
- **A declared edit that no longer matches the source statement exactly once**, naming the edit and how many times it matched. This is the finding that fires when the engine changes exactly the text a page deliberately omits.
- **A page or source file that cannot be read**, as a finding rather than a traceback.

Resolve the manifest's repo-relative paths against the repository root, found by walking up from the script's own folder, so the command works from any directory.

### CI, and the half of the gate that is easy to miss

A new *Quoted source blocks* step in `.github/workflows/docs.yml`, after the *D4 examples* step, and the workflow's header comment goes from four checks to five.

`src/engine/DAE/Schema/DataTypes.d4` must be added to **both** `paths:` filters in that workflow. Without it the gate only works in one direction: a documentation edit is caught, but an engine change that moves the published value away from the page gets no run at all, because the documentation workflow is the only one that runs this check and `build.yml` ignores `docs/**` on purpose. This is the same two-sided arrangement `tests/goldens/registered-classes.txt` already has in that filter, and it is the reason that file is there.

Keeping the filter in step with the manifest is then a standing obligation, so assert it in the tests rather than trusting a README sentence: a test that reads `.github/workflows/docs.yml` and fails if any source file the manifest names does not appear in it. A plain substring search for the path is enough and needs no YAML parser. Put the assertion in the test rather than in the checker, so the checker keeps no knowledge of CI.

## The other half: ten blocks labelled `d4` that are not D4

The plan ticket named two, on `docs/reference/libraries/SQLDevice.md`. Sweeping the tree for `d4` blocks holding a result table or SQL (2026-12-14) found ten, in eight pages. All ten were read and confirmed. Relabel each: `sql` for the one that is SQL, `text` for the nine that are result tables printed by a script above them.

| page | fence opens at line | holds | label |
| --- | --- | --- | --- |
| `docs/reference/libraries/Frontend.md` | 185 | a result table whose one cell contains a D4 declaration | `text` |
| `docs/reference/libraries/SQLDevice.md` | 405 | the SQL the device emits | `sql` |
| `docs/reference/libraries/SQLDevice.md` | 412 | a result table | `text` |
| `docs/reference/system-library/operators/System.Change.md` | 121 | two result tables under headings | `text` |
| `docs/reference/system-library/operators/System.DeleteUpgrade.md` | 55 | a result table | `text` |
| `docs/reference/system-library/operators/System.DependentObjects.md` | 53 | a result table | `text` |
| `docs/reference/system-library/operators/System.DependentObjects.md` | 59 | a result table | `text` |
| `docs/reference/system-library/operators/System.RequiredObjects.md` | 49 | a result table | `text` |
| `docs/reference/system-library/operators/System.RequiredObjects.md` | 58 | a result table | `text` |
| `docs/reference/system-library/operators/System.iIndexer.md` | 96 | prose and a result table | `text` |

The line numbers are where the fence line itself sits; re-derive them rather than trusting them if anything else has edited these pages first.

**No gate for this.** "Is this `d4` block actually D4" is the parse check `debt-doc-d4-examples-are-unchecked` prototyped and deliberately did not take - 57 of 1,227 blocks do not parse and all but one are legitimate fragments, so a gate would demand 56 annotations to find nothing. The README already records that decision; this is a one-time sweep of the blocks that are simply mislabelled.

None of the ten contains a `class "…"` string, so relabelling them takes nothing away from the class-name check. Confirm that by re-running it: the class-name count must still be **1,094**, with 0 errors.

## Figures in the README that this ticket makes stale

`tools/docs-d4-check/README.md` carries measured numbers, and relabelling ten blocks changes one of them.

- "571 Markdown files, 405 of them with D4 examples, 1,238 blocks, 1,094 class names of 783 distinct strings", dated 2026-12-13. The file count is already 573 as of 2026-12-14 (two pages added since) and the block count becomes 1,228 after the relabelling. Re-measure all of these - it is a Python-only measurement - and re-date the sentence.
- The parse-check section's "of 1,227 blocks, 1,170 parse and 57 do not", dated 2026-12-09, with a breakdown ending "and thirteen others including a few fences holding SQL or a result table rather than D4". That figure cannot be re-measured without a .NET parse run, which this ticket is not going to do. Do not invent a new number: leave the 2026-12-09 measurement as the dated measurement it is, and add that the SQL and result-table fences in that bucket were relabelled on 2026-12-14 and are no longer among the `d4` blocks.

## Edge cases and interactions

Verify each by the means named; most are pinned by a test, a few only need to be got right once.

- **Two statements of the same name on one page, or in the source file.** Must be a finding, not a silently-picked first match. *Test.*
- **A declared edit that matches zero times, or twice.** A finding naming the count. Note that the "exactly once" requirement is scoped to **that statement's** tokens, not the whole file - `dynamic Frontend.Width = "10"` appears in both the `Money` and the `Time` statements of the source, and only the per-statement scope keeps the `Money` edit unambiguous. *Test, with the two-occurrence case built deliberately.*
- **A page statement shorter or longer than the source's.** Report at the page line of the extra token, or at the page's last line with `(end of statement)` when it has run out. This is the `String` case with its `static tags` edit removed, so a test can build it from the real shape. *Test.*
- **A `begin … end` accessor whose inner `;` must not end the statement.** *Test* - no file in the tree has one, which is exactly why it needs a test rather than inspection.
- **A `create type` that never reaches a depth-zero `;`.** Must be a finding naming the file and the statement, never a silent run to end of text. *Test.*
- **A `//` inside a string literal; a nested `/* /* */ */`.** *Tests* - the nested case can hide a difference silently, which is the one failure mode of this design that would make it pass by looking at nothing.
- **CRLF, LF and a byte-order mark.** The source file is CRLF with tabs and no BOM; `d4-programming-topics.md` is LF with four-space indents and no BOM. `_normalise` and `utf-8-sig` reading already handle all of it, inherited from `check_d4`. *By inspection, reusing the existing helpers.*
- **Tabs against spaces, and a clause moved onto another line.** Invisible to a token comparison - this is the design's whole point, and the six real quotes exercise it. *By the six manifest entries passing.*
- **A quote spread across two fences.** Not supported; reported as "no statement named X". No page does this. *By inspection.*
- **Running the tool from somewhere other than the repository root.** *By inspection*, and worth one manual run from another directory.
- **The relabelled blocks drop out of the class-name check too.** Confirmed in advance - none holds a `class "…"` - and re-confirmed by the class-name count staying at 1,094.
- **`bug-the-guides-still-carry-damage-from-their-conversion`** (in `backlog/`) also edits `docs/developers-guide/d4-catalog.md`, for link labels and for three type entries buried in the wrong place. It does not touch the `Money` block, and this ticket does not edit that page at all - it only reads it. If that ticket lands first and the block has moved, the check reports it loudly rather than passing, which is the behaviour we want.
- **`debt-device-settings-tables-are-unchecked`** (in `backlog/`) also touches `docs/reference/libraries/SQLDevice.md`, but its subject is the device settings table in the page's prose, not the example fences at lines 405-416. No overlap.

## Tests

`tools/docs-d4-check/test_check_quotes.py`, discovered by the *Tool unit tests* step of `hygiene.yml` like its neighbour. One test per behaviour, built on small inline fixtures the way `test_check_d4.py` does, plus the workflow-filter assertion above. The cases are the ones marked *Test* in the list above. No test for argument parsing, the summary line or the file walk.

No test that runs the real manifest over the real tree: the documentation workflow runs the script itself on every push that touches these paths, so such a test would only duplicate it.

No engine or D4 test is owed. Nothing in the product changes: this ticket adds a checker and edits fence labels.

## What this ticket does not need

- **No migration note.** Nothing an application, a deployment script or a custom extension could notice changes - a fence's language label affects only how the page is syntax-highlighted.
- **No page under `docs/architecture/`.** The home for how this check works is the tool's own README, as it is for the four checks beside it.
- **No change to `docs/`'s word-count gate.** None of the pages edited here is in a gated set.

## TODO

- Write `tools/docs-d4-check/check_quotes.py`: the tokenizer, the `create type` statement splitter, the manifest of six quotes with their three declared edits and the reason beside each, the comparison, the findings and the exit codes described above. Import the fence extractor and the file readers from `check_d4`.
- Run it. All six quotes must pass with no finding. Check the token counts against the table above; a mismatch means the tokenizer disagrees with the prototype and the difference is worth understanding before going on.
- Re-inject the historical `Date` drift by hand (`"11"` to `"10"` on the page), confirm the finding names line 284 and both tokens, and restore the page. Confirm `git status` is clean afterwards.
- Write `tools/docs-d4-check/test_check_quotes.py` with the cases listed under *Edge cases and interactions*, plus the assertion that every source file the manifest names appears in `.github/workflows/docs.yml`. Run `python -m unittest discover -s tools/docs-d4-check` - both test modules must pass.
- Add the *Quoted source blocks* step to `.github/workflows/docs.yml`, add `src/engine/DAE/Schema/DataTypes.d4` to both `paths:` filters, and update the workflow's header comment from four checks to five.
- Relabel the ten fences in the table above. Preserve each page's line endings and indentation; these are one-word edits to the fence info string and nothing else.
- Re-run `python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt`: 0 errors, and the class-name count still 1,094.
- Update `tools/docs-d4-check/README.md`: widen the title and the opening paragraph to cover both checks, add a section for this one (the design, the manifest with its reasons, what distinguishes a quote from an illustration, the `create type`-only `NOTE:`, and the standing obligation to keep the workflow filter in step with the manifest), re-measure and re-date the tree-wide figures, and date-stamp the parse-check numbers as described above.
- Update the three places that enumerate the documentation checks: `AGENTS.md` (the `tools/` table row for `docs-d4-check/`, and a bullet under *Rules that are easy to break* beside the existing D4-examples one), `docs/contributing/writing-docs.md` (the *The three checks* heading and its "first / second / third / all three / the four checkers" prose, which all shift by one), and `docs/contributing/release-checklist.md` (the command list and its "All four also run" sentence).
- Run `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` and `python tools/docs-migration-notes/check_notes.py` - the documentation edits touch links and page structure, and these two are seconds each.
- No .NET build or test run is owed; nothing under `src/`, `libraries/` or `tests/` changes. Say so in the handoff rather than leaving the reviewer to wonder.
