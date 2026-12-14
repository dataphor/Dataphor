# docs-d4-check — the D4 the documentation publishes

Two checks over the ```` ```d4 ```` examples under `docs/`, one Python file each. `check_d4.py` holds every plug-in class an example names to a class the product actually registers. `check_quotes.py` holds every block that quotes one of the product's own source files word for word to what that file says. CI runs them as the *D4 examples* and *Quoted source blocks* steps of `.github/workflows/docs.yml`, the documentation workflow, because `build.yml` ignores `docs/**` on purpose. Neither needs anything beyond Python 3: standard library only, no network.

Each exists because something had been published wrong for years with nothing able to see it. An example that writes `class "Alphora.Dataphor.DAE.Device.Linter.LinterDevice,AlphoraLinterDevice"` fails on its second line for anybody who copies it — *Class alias "…" not found* — and eight pages had published exactly that since 2007, found only because somebody happened to be reading them for an unrelated reason. The Developer's Guide published a `System.Date` whose `Frontend.Width` tag said `10` where the engine has had `11` since 2008, and `Date` and `Time` blocks that had dropped the `dynamic` qualifier from five tags, found in 2026-12 the same way.

## Run them

```
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
python tools/docs-d4-check/check_d4.py --classes tests/goldens/registered-classes.txt   # docs/
python tools/docs-d4-check/check_quotes.py
python -m unittest discover -s tools/docs-d4-check                                      # their tests
```

Both write one line per finding, `path:line: error: message`, with paths relative to the repository root and forward slashes, then a summary line. Exit code 0 when there are no errors, 1 when there are, 2 for bad arguments. Every finding in one run: the value of either check is the sweep, so neither stops at the first.

Both read files as UTF-8 with or without a byte-order mark, and handle CRLF line endings; line numbers are those of the file. A file that is not valid UTF-8 is an error. `check_quotes.py` takes no arguments: it finds the repository root by walking up from its own folder, so it runs from anywhere. `--repo-root` overrides that, for pointing it at a tree other than the one it lives in.

## What counts as a D4 example

Only ```` ```d4 ```` fenced blocks are read, so a class name in a prose table (`docs/reference/libraries/MSSQLDevice.md` has one) or in a generated row (`docs/coverage-report.md`) is not an example and is not reported. The fence rule is `tools/docs-link-check/check_links.py`'s: three or more backticks or tildes, closed by the same character at least as many times, a backtick fence's info string holding no backtick, and an unclosed fence running to the end of the file. The extractor is written again here rather than imported from that tool, because that checker *skips* fenced blocks where these want their contents; the two checks here share one copy of it, because within this folder there is no such difference. It differs from the link checker's rule in one way, deliberately, and the same way round as `tools/docs-size-check` differs from it: the link checker treats a fence indented four spaces or more outside a list item as an indented code block rather than a fence, and these take it as a fence, because over-reading a block can only add a finding for a person to look at, where under-reading one would let a defect through. No block under `docs/` is indented that far today (measured 2026-12-13). The info string's first word is compared case-insensitively, so a block labelled ```` ```D4 ```` is gated rather than silently skipped.

This is why a fence's **label matters**. Ten blocks under `docs/` were labelled `d4` and held a result table or SQL rather than D4; they were relabelled `text` and `sql` on 2026-12-14, which is also what a reader's syntax highlighting wants. There is no gate for mislabelling — see *The parse check, and why it is not here*.

## The class-name check

`ROOT` arguments default to `docs`; every `*.md` file under each root is scanned. The summary line counts files scanned, class names checked and errors. The line a finding reports is the line of the `class "…"` itself, not the line the fence opens on.

- `--classes FILE` — the registered-class inventory, `tests/goldens/registered-classes.txt`. Required. Its first, tab-separated column is the class names; a line starting with `#` is a comment and blank lines are ignored, so the generated header costs no rule here. The other two columns (the library and the assembly each class comes from) are not read.

A missing, unreadable or empty inventory is a usage error and never a pass. This is the worst failure this design could have: an inventory that came back **short** would report every example in the tree as a defect, and one that came back **empty** would make the check pass by checking nothing — the same failure mode `check_links.py`'s `--installed-set` guards against. It is guarded at the producing end too, by `RegisteredClassInventoryTest`'s own assertions.

That test is what makes this a two-sided gate. A documentation edit is caught by this workflow directly. An engine or library change that *removes* a class is caught because that fixture regenerates `tests/goldens/registered-classes.txt`, which is in the docs workflow's `paths:` filter, so the inventory's own commit re-runs this check over every page. Neither workflow covers both directions alone.

Inside a block, each `class "…"` is a class definition as `docs/reference/d4-grammar.md` gives it (`<class definition> ::= class <class name> [<attributes>]`, the name a D4 string). Either quoting form is read. The keyword is matched lower-case and as a whole word, so an attribute *name* ending in `class` is not read as one.

Each name is then resolved the way a running engine resolves it. `ClassLoader.GetClass` looks the string up in `ClassLoader.Classes` through `Contains` → `IndexOf` → `InternalIndexesOf` (`src/engine/DAE/Schema/Schema.cs`), and that list is always past the size at which it builds its secondary name index — the System library alone registers over a thousand classes — so the rolled-over path is the only one that ever runs for a class name. It indexes each registered name under every suffix of itself that begins at a qualifier boundary. So:

- a name resolves when it **equals** a registered name, or is a **suffix** of one beginning at a `.` boundary. That is why `class "MSSQLDevice"` reaches `MSSQLDevice.MSSQLDevice` and `class "PostgreSQLDevice"` reaches `PostgreSQLDevice.PostgreSQLDevice`; three pages write those and an exact-string check would report them as defects.
- a name beginning with `.` is **rooted** and matches one registered name exactly, the dot dropped.
- the comparison is **case-sensitive**: the index is an ordinary string dictionary. Verified against a running engine — `class "system.memorydevice"` fails with *Class alias "system.memorydevice" not found.*
- **more than one match is a failure too**, not a pass: `IndexOf` raises *Ambiguous object reference* when two registered names share the suffix an example writes. None do today; the finding names the candidates if any ever do.

Measured over the whole tree on 2026-12-14, against the 1,521 classes the inventory holds: 573 Markdown files, 405 of them with D4 examples, 1,228 blocks, 1,094 class names of 780 distinct strings — **all of which resolve, none ambiguously**. The eight findings this tool was written for were the three forms of the pre-2.x assembly-qualified class name, on eight operator pages, and they were fixed in the commit that added it. A false-positive rate of zero with no allow-list is the reason this check exists and the parse check below does not.

```
NOTE: only `class "…"` is read. Two device settings also name a registered class - `ConnectionClass`
and `ConnectionStringBuilderClass`, as attribute values - and a wrong one there would pass this
check. No page under docs/ sets either today (measured 2026-12-13); if one does, read attribute
values of those two names as class names as well, which needs no new resolution rule.
```

## The quoted-source check

Two sections of the Developer's Guide teach how a scalar type is put together by showing a real one, copied word for word out of `src/engine/DAE/Schema/DataTypes.d4`. Such a copy can drift in a way nothing else can see: every name in it is spelled correctly and the block parses, so neither the class-name check nor a parser reports it. `check_quotes.py` compares each quoted statement with the statement it quotes.

**Why the blocks are copies at all**, rather than a sentence naming the source file: `developers-guide/` is in `installer/image/installed-docs.txt`, so those pages ship with the product, and `src/engine/DAE/Schema/DataTypes.d4` does not — a reader of the installed guide has no source tree to open. The blocks are also the *subject* of the prose around them, which walks through the representations one at a time by name, not a reference the reader is sent to.

### Tokens, not text and not line ranges

The comparison is between **token sequences**. Tokenizing first is what lets the check survive ordinary edits: the source file is tabs and CRLF, the pages are four-space indents and LF, and the `String` block puts a closing brace and the following clause on one line where the source splits them. All of that is whitespace between tokens, so none of it is visible to the comparison and no normalizer has to be written or later loosened. Matching each statement by **name** rather than by a line range is what keeps the check from rotting the moment anything in the source file moves.

It is a *comparison* tokenizer, not a lexer: it only has to agree with itself on both sides, so it need not know D4's operator set — splitting `<=` into two tokens is harmless because both sides split it the same way. Three things it does have to get right, because they are the only places where whitespace and punctuation are content rather than separators:

- **String literals.** `'` or `"`, a doubled quote character escapes itself, and a literal may span lines (`src/engine/DAE/Language/Lexer.cs`, the `TokenType.String` arm). A string token's text is the literal **as written, quotes included**: a change of quoting form is a difference a person should declare, not one the tool should silently accept.
- **Comments.** `//` to end of line, and `/* */`, which **nests** in D4 (`Lexer.SkipComments`); a line comment inside a block comment runs to end of line, so a `*/` behind one does not close the block. A non-nesting skipper would end a nested comment at the first `*/` and compare the text after it — and because comments are dropped from both sides, that would hide a difference *inside* a comment silently. Dropping both sides' comments is what lets the `DateTime` block omit the source's two commented-out tag lines.
- **The two in combination.** A `//` inside a string literal does not open a comment, and a quote inside a comment does not open a string.

Case is compared exactly: D4's keyword check is ordinal (`Lexer.CheckSymbol`), so `Create` is a syntax error rather than a synonym.

Statements are **not** split on `;`. A D4 accessor may be a `begin … end` block whose statements are `;`-terminated (`docs/reference/d4-grammar.md`, `<accessor block> ::= <class definition> | <expression> | <block>`), so a naive split cuts a statement in half. Instead each `create` `type` token pair is consumed to the first `;` at depth zero, where depth counts `(`, `{` and `[` and also the keywords `begin`, `case` and `try`, each of which closes with `end` and nothing else does (`<block>`, `<case statement>`, `<case expression>`, `<try finally statement>` and `<try except statement>` in the grammar; `if`, `while`, `for` and `do` open no `end`). The `;` itself is left out of the compared tokens: both sides are read by consuming to one, so it can never be a difference.

```
NOTE: only `create type` statements are read, which covers all six quotes. A quote of some other
kind of statement - `create table`, `alter type` - would need the statement splitter and the name
reader widened. Nothing under docs/ needs that today, measured 2026-12-14 by comparing every
`create` statement in a ```d4 block under docs/ with every statement of every .d4 file in the tree:
none but a `create type` matches a statement in a file under src/ token for token. The same sweep
reports hundreds of exact matches against the sample and test libraries; the account of what
belongs in the manifest, below, says why those are not quotes.
```

### Declared edits

Three differences between the pages and the source are not whitespace, and each is a deliberate presentation choice. Rather than loosening the comparison until they pass, the manifest **declares each one as an edit to the source text**, as a pair of source-text snippets — what the source says, and what the page says instead. The check applies a quote's declared edits to the source statement's token stream and then requires the result to equal the page's token stream *exactly*. One uniform mechanism covers all three; there is no second rule and no fuzzy matching.

An edit must match **exactly once** inside that statement's tokens, or the check fails — so if the engine later adds another tag beside the ones a page omits, or changes the text a page deliberately replaces, somebody is told rather than the difference being swallowed. "Exactly once" is scoped to the statement and not to the file, which is what keeps the `Money` edit unambiguous: `dynamic Frontend.Width = "10"` is in both the `Money` and the `Time` statements of the source.

### The manifest

Six entries, all quoting `src/engine/DAE/Schema/DataTypes.d4`. It is a table in `check_quotes.py` itself rather than a separate data file: six entries do not pay for a file format, a parser and a missing-file failure mode, and the reason for each declared edit wants to sit next to it as a comment.

| page | statement | declared edits |
| --- | --- | --- |
| `docs/developers-guide/d4-programming-topics.md` | `String` | `create type String` → `create type System.String`; and `static tags { Catalog.Comment = "System String", Storage.Length = "20" }` → nothing |
| `docs/developers-guide/d4-programming-topics.md` | `TimeSpan` | none |
| `docs/developers-guide/d4-programming-topics.md` | `DateTime` | none |
| `docs/developers-guide/d4-programming-topics.md` | `Date` | none |
| `docs/developers-guide/d4-programming-topics.md` | `Time` | none |
| `docs/developers-guide/d4-catalog.md` | `Money` | `, dynamic Frontend.Width = "10", dynamic Frontend.NumericTextBox.MaxWidth = "10"` → nothing |

The `String` block writes the type name qualified because the section's prose and its links call the type `System.String` throughout, and it omits the statement's `static tags` because the section is about representations and the storage-length tag would need a digression to explain. The `Money` block is introduced as illustrating the native-accessor metadata tags (`DAE.AsString`, `DAE.AsDisplayString`); the two `Frontend.*` tags the source carries after them are about form layout and are off that paragraph's topic. The statement each entry names is the name in the **source**; the page is then searched for whatever name the edited tokens declare, so a quote that renames the type needs no second field to say so.

Measured over all six on 2026-12-14, as the figures to re-derive if the tokenizer is ever changed: the page statements are 87, 189, 119, 105, 112 and 75 tokens, the source statements 100, 189, 119, 105, 112 and 91, and each difference is accounted for exactly by that quote's declared edits.

**What belongs in the manifest is a *quote*** — a block the page presents *as* the product's own text, which the surrounding prose then explains line by line. Not every block that happens to declare a type of the same name is one, and registering an illustration as a quote would demand edits for every simplification its author made. Two kinds under `docs/` are deliberately out:

- `docs/developers-guide/modeling-process-logic.md` shows `create type Error` with every accessor and the conveyor stripped out, keeping only the four component names the prose discusses. A deliberate simplification.
- the twenty pages under `docs/reference/system-library/types/` carry a *catalog dump* of each type's declaration, in a form the source never writes (`} selector class "…"`, no read or write accessors). An abridgement of the catalog, not a quote of the source file.
- `docs/users-guide/tutorial-movie-rental.md` tracks `samples/Sample.Rental/Documents/*.d4` closely, and is a *parallel telling* rather than a quote: of its twenty-four `create` statements, ten match a sample statement token for token and twelve match one by name and differ, because the tutorial grows each table over several steps and calls its string type `Description` where the sample library calls the same declaration `StrLth50` (measured 2026-12-14). Registering those would want a declared edit for every teaching step. The two blocks of `docs/developers-guide/implementing-data-types.md` that match `samples/Sample.Shipping/Documents/Schema.DataTypes.d4` are the same case. Nothing checks that a guide and the sample library it walks through still agree; that is a different job from this one, and no page presents a sample library's text as a quotation.

### What it reports

One line per finding, in the class-name check's shape. The findings are: a **difference**, at the page line of the first differing token, naming the statement, the source file and both tokens (`page has '"10"', source has '"11"'`), with `(end of statement)` for a side that has run out; **no statement of that name**, or more than one, on the page or in the source file — more than one is an error for the same reason an ambiguous class name is, since nothing says which one is quoted; a `create type` that **reaches no terminating `;`**; a **declared edit that no longer matches the source statement exactly once**, naming the edit and the count, which is the finding that fires when the engine changes exactly the text a page deliberately omits; and a **page or source file that cannot be read**, as a finding rather than a traceback.

### Keeping the workflow filter in step with the manifest

Every source file the manifest quotes must be in **both** `paths:` filters of `.github/workflows/docs.yml`. Without it the gate only works in one direction: a documentation edit is caught, but an engine change that moves the published value away from the page gets no run at all, because this workflow is the only one that runs the check and `build.yml` ignores `docs/**` on purpose. It is the same two-sided arrangement `tests/goldens/registered-classes.txt` already has in that filter, and the reason that file is there. This is a standing obligation, so it is asserted by `test_check_quotes.py` rather than left to this sentence — in the test rather than in the checker, so the checker keeps no knowledge of CI.

## The parse check, and why it is not here

The other check prototyped for this was to run each block through `Language.D4.Parser().ParseScript` and report the ones that do not parse. It is not here, and the numbers are the reason. Measured 2026-12-09: of 1,227 blocks, 1,170 parse and 57 do not — and all but one of the 57 are **deliberate fragments, not defects**. The documentation legitimately shows pieces of D4: two alternative expressions in one block separated by an `// is equivalent to` comment (23 blocks), accessor fragments beginning with a leading `.` (12), operator *signature* listings with no body on purpose (6), truncated excerpts of a longer script (3), and thirteen others including a few fences holding SQL or a result table rather than D4. The one real defect among the 57, an unterminated string literal on `docs/developers-guide/d4-programming-topics.md`, was fixed by `bug-guide-examples-contradict-the-engine`.

Those numbers are the 2026-12-09 measurement and have not been re-taken, because re-taking them needs a .NET parse run. One bucket of them has since moved: the fences holding SQL or a result table were relabelled on 2026-12-14 and are no longer `d4` blocks at all, so a re-run would find fewer than 57.

So a parse gate turned on today would find nothing and demand 56 annotations to say so, and it would need a .NET build in a workflow that has none. The condition that would change the answer: a convention for marking a block as a fragment arriving for some other reason, at which point the annotation is no longer a cost this check has to pay for on its own.
