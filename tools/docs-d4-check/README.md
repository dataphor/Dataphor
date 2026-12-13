# docs-d4-check — the class names in the documentation's D4 examples

Checks that every plug-in class a D4 example under `docs/` names is a class the product actually registers. An example that writes `class "Alphora.Dataphor.DAE.Device.Linter.LinterDevice,AlphoraLinterDevice"` fails on its second line for anybody who copies it — *Class alias "…" not found* — and eight pages had published exactly that since 2007, found only because somebody happened to be reading them for an unrelated reason. CI runs this as the *D4 examples* step of `.github/workflows/docs.yml`, the documentation workflow, because `build.yml` ignores `docs/**` on purpose. It needs nothing beyond Python 3: one file, standard library only, no network.

## Run it

```
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt
python tools/docs-d4-check/check_d4.py --classes tests/goldens/registered-classes.txt   # docs/
python -m unittest discover -s tools/docs-d4-check                                      # its tests
```

`ROOT` arguments default to `docs`; every `*.md` file under each root is scanned. Output is one line per finding, `path:line: error: message`, with paths relative to the repository root and forward slashes, then a summary line (files scanned, class names checked, errors). The line is the line of the `class "…"` itself, not the line the fence opens on. Exit code 0 when there are no errors, 1 when there are, 2 for bad arguments (a root that is not a folder, or a missing, unreadable or empty class list). Every finding in one run: the value of this check is the sweep, so it does not stop at the first.

- `--classes FILE` — the registered-class inventory, `tests/goldens/registered-classes.txt`. Required. Its first, tab-separated column is the class names; a line starting with `#` is a comment and blank lines are ignored, so the generated header costs no rule here. The other two columns (the library and the assembly each class comes from) are not read.

A missing, unreadable or empty inventory is a usage error and never a pass. This is the worst failure this design could have: an inventory that came back **short** would report every example in the tree as a defect, and one that came back **empty** would make the check pass by checking nothing — the same failure mode `check_links.py`'s `--installed-set` guards against. It is guarded at the producing end too, by `RegisteredClassInventoryTest`'s own assertions.

That test is what makes this a two-sided gate. A documentation edit is caught by this workflow directly. An engine or library change that *removes* a class is caught because that fixture regenerates `tests/goldens/registered-classes.txt`, which is in the docs workflow's `paths:` filter, so the inventory's own commit re-runs this check over every page. Neither workflow covers both directions alone.

## What is checked

Only ```` ```d4 ```` fenced blocks are read, so a class name in a prose table (`docs/reference/libraries/MSSQLDevice.md` has one) or in a generated row (`docs/coverage-report.md`) is not an example and is not reported. The fence rule is `tools/docs-link-check/check_links.py`'s: three or more backticks or tildes, closed by the same character at least as many times, a backtick fence's info string holding no backtick, and an unclosed fence running to the end of the file. The extractor is written again here rather than imported, because that checker *skips* fenced blocks where this one wants their contents. It differs from that rule in one way, deliberately, and the same way round as `tools/docs-size-check` differs from it: the link checker treats a fence indented four spaces or more outside a list item as an indented code block rather than a fence, and this tool takes it as a fence, because over-reading a block can only add a finding for a person to look at, where under-reading one would let a bad class name through. No block under `docs/` is indented that far today (measured 2026-12-13). The info string's first word is compared case-insensitively, so a block labelled ```` ```D4 ```` is gated rather than silently skipped.

Inside a block, each `class "…"` is a class definition as `docs/reference/d4-grammar.md` gives it (`<class definition> ::= class <class name> [<attributes>]`, the name a D4 string). Either quoting form is read. The keyword is matched lower-case and as a whole word, so an attribute *name* ending in `class` is not read as one.

Each name is then resolved the way a running engine resolves it. `ClassLoader.GetClass` looks the string up in `ClassLoader.Classes` through `Contains` → `IndexOf` → `InternalIndexesOf` (`src/engine/DAE/Schema/Schema.cs`), and that list is always past the size at which it builds its secondary name index — the System library alone registers over a thousand classes — so the rolled-over path is the only one that ever runs for a class name. It indexes each registered name under every suffix of itself that begins at a qualifier boundary. So:

- a name resolves when it **equals** a registered name, or is a **suffix** of one beginning at a `.` boundary. That is why `class "MSSQLDevice"` reaches `MSSQLDevice.MSSQLDevice` and `class "PostgreSQLDevice"` reaches `PostgreSQLDevice.PostgreSQLDevice`; three pages write those and an exact-string check would report them as defects.
- a name beginning with `.` is **rooted** and matches one registered name exactly, the dot dropped.
- the comparison is **case-sensitive**: the index is an ordinary string dictionary. Verified against a running engine — `class "system.memorydevice"` fails with *Class alias "system.memorydevice" not found.*
- **more than one match is a failure too**, not a pass: `IndexOf` raises *Ambiguous object reference* when two registered names share the suffix an example writes. None do today; the finding names the candidates if any ever do.

Files are read as UTF-8 with or without a byte-order mark, and CRLF line endings are handled; line numbers are those of the file. A file that is not valid UTF-8 is an error.

Measured over the whole tree on 2026-12-13, against the 1,521 classes the inventory holds: 571 Markdown files, 405 of them with D4 examples, 1,238 blocks, 1,094 class names of 783 distinct strings — **all of which resolve, none ambiguously**. The eight findings this tool was written for were the three forms of the pre-2.x assembly-qualified class name, on eight operator pages, and they are fixed in the commit that adds this tool. A false-positive rate of zero with no allow-list is the reason this check exists and the parse check below does not.

```
NOTE: only `class "…"` is read. Two device settings also name a registered class - `ConnectionClass`
and `ConnectionStringBuilderClass`, as attribute values - and a wrong one there would pass this
check. No page under docs/ sets either today (measured 2026-12-13); if one does, read attribute
values of those two names as class names as well, which needs no new resolution rule.
```

## The parse check, and why it is not here

The other check prototyped for this was to run each block through `Language.D4.Parser().ParseScript` and report the ones that do not parse. It is not here, and the numbers are the reason. Measured 2026-12-09: of 1,227 blocks, 1,170 parse and 57 do not — and all but one of the 57 are **deliberate fragments, not defects**. The documentation legitimately shows pieces of D4: two alternative expressions in one block separated by an `// is equivalent to` comment (23 blocks), accessor fragments beginning with a leading `.` (12), operator *signature* listings with no body on purpose (6), truncated excerpts of a longer script (3), and thirteen others including a few fences holding SQL or a result table rather than D4. The one real defect among the 57, an unterminated string literal on `docs/developers-guide/d4-programming-topics.md`, was fixed by `bug-guide-examples-contradict-the-engine`.

So a parse gate turned on today would find nothing and demand 56 annotations to say so, and it would need a .NET build in a workflow that has none. The condition that would change the answer: a convention for marking a block as a fragment arriving for some other reason, at which point the annotation is no longer a cost this check has to pay for on its own.
