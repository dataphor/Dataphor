description: A build check now reads the code examples in the documentation and fails when one names a plug-in class the product does not have; the eight pages it found are corrected.
architecture: docs/modernization-plan.md#ws8-documentation
files: tools/docs-d4-check/check_d4.py, tools/docs-d4-check/test_check_d4.py, tools/docs-d4-check/README.md, .github/workflows/docs.yml, docs/contributing/writing-docs.md, AGENTS.md, docs/reference/system-library/operators/System.CreateDeviceUser.md, docs/reference/system-library/operators/System.ChangeDeviceUserPassword.md, docs/reference/system-library/operators/System.CreateDeviceUserWithEncryptedPassword.md, docs/reference/system-library/operators/System.DeviceUserExists.md, docs/reference/system-library/operators/System.DropDeviceUser.md, docs/reference/system-library/operators/System.SetDeviceUserID.md, docs/reference/system-library/operators/System.SetDeviceUserPassword.md, docs/reference/system-library/operators/System.SetDeviceUserConnectionParameters.md
difficulty: medium
----
# A documentation example naming a class the product does not have now fails the build

`tools/docs-d4-check/check_d4.py` reads the `class "…"` string out of every D4 example under `docs/` and resolves it against `tests/goldens/registered-classes.txt`, the inventory `debt-registered-class-inventory` landed, by the rule a running engine uses. `.github/workflows/docs.yml` runs it as its *D4 examples* step, and `tests/goldens/registered-classes.txt` is in that workflow's `paths:` filter, so the gate has both directions: a documentation edit that writes a bad class name is caught, and an engine or library change that removes a class re-runs the check over every page when the inventory's own commit lands.

Measured over the tree on 2026-12-13 against the inventory's 1,521 classes: **571 Markdown files, 405 of them with D4 examples, 1,238 examples, 1,094 class names of 783 distinct strings.** Before the page fixes, 8 findings on 8 pages from 3 distinct bad strings; after them, **0 errors and 0 ambiguous, with no allow-list and no exemption mechanism anywhere in the tool**. That is what the ticket predicted and it is why this check was taken and the parse check was not.

## The one thing a reviewer should look at first: the ticket's prescribed example text was wrong, and I did not use it

The ticket's verified replacements wrote the device settings as metadata - `class "MSSQLDevice.MSSQLDevice" tags { Server = "(local)", Database = "Sales" }`. That is not how a device is configured, and `Server`/`Database` are not its settings:

- `docs/reference/d4-grammar.md` gives `<class definition> ::= class <class name> [<attributes>]` and `<attributes> ::= attributes "{"<ne attribute definition commalist>"}"`, each attribute name a *string*. `tags { … }` on a `create device` is the object's metadata, a different clause entirely - it parses and is accepted, which is almost certainly why the ticket's author saw the statement "run", but the device never reads it.
- The MSSQL device's settings are `ServerName` and `DatabaseName`, per the attribute table in `docs/reference/libraries/MSSQLDevice.md` and per every real script in the tree (`samples/Sample.Pubs/Documents/Register.d4`, `samples/Sample.Shipping/Source/Shipping.d4`, `docs/developers-guide/devices.md`, `docs/migration-notes/catalog-and-libraries.md`).

Publishing the ticket's text would have replaced one example that misleads a reader with another, which is the defect this ticket exists to retire. Every example was therefore rewritten in the `attributes { "ServerName" = …, "DatabaseName" = … }` form and **re-verified end to end against a running engine** rather than inherited from the ticket. If the reviewer disagrees with that call, the place to argue it is the grammar and the attribute table, not the fact that both forms are accepted by `create device`.

## What each page became, and how each was verified

All eight edits are inside a *Using …* block; no **Declarations** or **Type Declaration** block is touched, so `ReferenceSignatureGoldenTest` cannot change its verdicts - confirmed by running it, not asserted.

| Page | Change |
|---|---|
| `System.SetDeviceUserID`, `System.SetDeviceUserPassword` | one line each: the class string becomes `System.MemoryDevice` |
| `System.CreateDeviceUser`, `System.DeviceUserExists`, `System.DropDeviceUser` | the unshipped Linter device becomes a SQL Server device named `Sales`, keeping the example's shape and its user `JS1` |
| `System.CreateDeviceUserWithEncryptedPassword` | the same, plus the misspelled call `CreateDeviceUserWithEncrypedPassword` → `CreateDeviceUserWithEncryptedPassword` |
| `System.ChangeDeviceUserPassword` | the same device, and the operands corrected: the operator's second operand is the *old password*, not the device user id, and the device user is now created for the session's own user, which is whose password the operator changes |
| `System.SetDeviceUserConnectionParameters` | the whole block, which did not parse at all: a stray `;` after the class clause, a brace list that is not an `attributes` clause, `"DatebaseName"` misspelled |

Each corrected example was run as a whole through the built CLI - `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process --instance Verify --library-directory <copy of the layout's Libraries> --instance-directory <temp>`, one fresh instance directory per example, `RegisterLibrary("MSSQLDevice")` first where the example names that device. Every statement of every example reported *Statement executed successfully*; `DeviceUserExists("JS1", "Sales")` answered `True` and `EncryptPassword("DevicePassword")` answered `ENOq2MyVfW04WwuFthdVmu4=`, the value that page already publishes, so that value is right and stays. Creating a SQL Server device needs no database: `create device` does not start it. The defect was confirmed from the other side too - `create device Linter class "Alphora.Dataphor.DAE.Device.Linter.LinterDevice,AlphoraLinterDevice";` fails with *Class alias "Alphora.Dataphor.DAE.Device.Linter.LinterDevice,AlphoraLinterDevice" not found.*

One change beyond the class strings and the two operand defects: `System.DeviceUserExists.md`'s result block said `true` where the engine prints `True`. It is the output of the exact statement this diff rewrites, so leaving a known-wrong result beside a freshly verified example made no sense. Everything else noticed on those pages is listed under *Noticed and left alone* below.

## The tool

Python 3, standard library only, no network, one file beside its tests, in the shape of its three siblings: findings as `path:line: error: message` with repository-relative forward-slashed paths, a summary line, exit 0 clean / 1 with findings / 2 for bad arguments, `ROOT` defaulting to `docs`, every finding in one run rather than stopping at the first. The reported line is the line of the `class "…"` itself, not the line the fence opens on - the prototype behind the original measurement reported the fence and cost a reader minutes on a long page.

Two pieces carry the judgement, and they are where a reviewer's attention is worth most:

- **Resolution is not string equality.** A query resolves when it equals a registered name or is a suffix of one beginning at a `.` qualifier boundary, because `Schema.Objects.IndexObject` indexes each registered name under every such suffix and `ClassLoader.Classes` is always past the size at which that index is built. So `class "MSSQLDevice"` legitimately reaches `MSSQLDevice.MSSQLDevice` - three real pages write an unqualified name, and an exact-string check would report them as defects. A name beginning with `.` is rooted and matches exactly, the dot dropped. The comparison is case-sensitive. More than one match is a failure, not a pass, because `IndexOf` raises *Ambiguous object reference*. Read out of `src/engine/DAE/Schema/Schema.cs` (`InternalIndexesOf`, `InternalIndexOfName`, `IndexObject`, `Dequalify`, `GetQualifierCount`) and cross-checked against the engine for the case-sensitivity arm.
- **The fence extractor is written again rather than imported.** `check_links.py` *skips* fenced blocks where this tool wants their contents; the fence definition is matched deliberately (three or more backticks or tildes, closed by the same character at least as many times, a backtick fence's info string holding no backtick, an unclosed fence running to end of file). The info string's first word is compared case-insensitively so that a block labelled `D4` is gated rather than skipped.

`--classes FILE` is required, and a missing, unreadable or empty inventory is exit 2 and never a pass - a short inventory would report every example in the tree, an empty one would make the check pass by checking nothing.

## Tests added

One file, `tools/docs-d4-check/test_check_d4.py`, eight cases, discovered automatically by `hygiene.yml`'s *Tool unit tests* step (no workflow edit needed, and the tests sit beside the module as that rule requires). Each case and what it pins:

- `test_an_unqualified_name_resolves_to_the_registered_name_it_is_a_suffix_of` - the suffix rule, which is the whole reason this is not a string compare.
- `test_a_rooted_name_matches_the_whole_registered_name_and_nothing_else` - the leading-dot branch, both directions.
- `test_a_name_no_registered_class_ends_with_matches_nothing` - the defect this tool was written for.
- `test_a_suffix_two_registered_classes_share_is_ambiguous_rather_than_resolved` - ambiguity is a failure; nothing under `docs/` is ambiguous today, so only a test holds this arm.
- `test_the_comparison_is_case_sensitive` - covered by a test rather than left to be read off the code, because Ubuntu checks the tree out case-sensitively and an author edits on Windows where it is not.
- `test_only_a_d4_block_is_read` - prose and a `text` block are not examples.
- `test_an_unclosed_fence_runs_to_the_end_of_the_file` - both directions: an unclosed D4 block is still checked, and a D4 fence inside an unclosed block of another kind is not a block.
- `test_an_empty_inventory_is_exit_2_and_never_a_pass` - the worst failure this design could have.

No test for the argument parsing, the summary line or the file walk; no engine or D4 test is owed, because nothing in the product changes and the eight page corrections are documentation. The reproduction of the defect is the checker itself: it reported exactly the eight pages before they were fixed and reports nothing now.

## Tripwires parked

- **A D4 comment inside a block is not stripped**, so a class name written inside one would be checked as if it were code. `NOTE:` at the regex in `check_d4.py`. No block under `docs/` does that today - measured 2026-12-13, none of the 783 class strings follows a `//` or sits inside a `/* */`.
- **Only `class "…"` is read.** Two device settings also name a registered class, `ConnectionClass` and `ConnectionStringBuilderClass`, as attribute *values*; a wrong one there would pass. `NOTE:` in `tools/docs-d4-check/README.md`, with the measurement that no page under `docs/` sets either today.
- The test-only libraries (`LibraryLoadingProbe`, `TestFramework.*`) are in the inventory and not in a shipped product, so a page naming one of their classes would pass here and fail for a customer. `RegisteredClassInventoryTest` already carries that `NOTE:`; not duplicated.

## Decisions recorded rather than re-derived

`tools/docs-d4-check/README.md` carries the paragraph on why the companion **parse check was not taken**, with the numbers: of 1,227 blocks, 1,170 parse and 57 do not, and all but one of the 57 are deliberate fragments (23 two-alternative blocks separated by an `// is equivalent to` comment, 12 accessor fragments with a leading `.`, 6 signature listings with no body, 3 truncated excerpts, 13 others including SQL and result tables); the one real defect among them was already fixed by `bug-guide-examples-contradict-the-engine`. The stated condition that would change the answer is a fragment-marking convention arriving for some other reason. Those figures are the ticket's, measured 2026-12-09, and were **not** re-measured in this stage - the parse prototype no longer exists in the tree. A reviewer who wants them re-taken needs to rebuild that prototype, which is the one figure in this handoff that is inherited rather than re-measured.

## Noticed and left alone

Out of scope per the ticket, which asked for them in the handoff rather than in the diff:

- **Boolean result blocks across the operator reference are inconsistently cased**: 18 `True` / 11 `False` against 5 `true` / 4 `false`, measured over `docs/reference/system-library/operators/*.md`. The engine prints `True`/`False`. Only the one block whose statement this diff rewrites was corrected. Not filed - it is cosmetic and a point ticket for it would be worth less than the queue slot, but a future pass over those pages should normalise them.
- `System.DeviceUserExists.md`'s *Remarks* prose writes `true`/`false` in the same lower case; prose, not an example, and not on a line this diff touches.
- `System.CreateDeviceUserWithEncryptedPassword.md`'s `text` result block sits after the whole example rather than beside the `select EncryptPassword(…)` that produces it. Pre-existing page shape, left as found.

## No migration note

A page under `docs/`, a Python checker under `tools/`, a workflow step and two paragraphs of contributor documentation are not things an application, a deployment script or a custom C# extension can read, and no compatibility surface moves. `python tools/docs-migration-notes/check_notes.py` is clean.

## Commands run, all in the foreground

```
python tools/docs-d4-check/check_d4.py docs --classes tests/goldens/registered-classes.txt   # 0 errors
python -m unittest discover -s tools/docs-d4-check                                           # 8 tests, OK
python tools/docs-size-check/check_size.py                                                   # 63 files, 0 over
python tools/docs-migration-notes/check_notes.py                                             # 346 entries, 0 errors
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
python tools/path-hygiene-check/check_paths.py                                               # 0 findings
dotnet build Dataphor.slnx                                                                   # 0 errors
dotnet test tests/DAE.Server.Tests --no-build --filter "Name~ReferenceSignature|Name~RegisteredClass"
```

The link check reports 571 files, 4,303 links, 0 errors. The filtered test run is 6 passed, 0 failed, 13 s: the four cases of `ReferenceSignatureGoldenTest`, which reads seven of the eight pages this diff edits, and the two of `RegisteredClassInventoryTest`, whose file is the gate's whole premise (1,521 classes, 17 assemblies, 0 problems). Targeted, not regression, per this project's implement-stage rule; review's ring is the documentation gates plus those two fixtures, and the part commands are not owed - this diff touches no build or test infrastructure, no lexer, parser or compiler.

## Review the workflow wiring, which no local run exercises

`.github/workflows/docs.yml` gained the *D4 examples* step and two `paths:` entries in both the push and the pull_request copies; the YAML was parsed and the step list and filters read back, but only a push proves the step runs. `AGENTS.md` gained the fourth documentation-gate bullet under *Rules that are easy to break* and an entry in the `tools/` row of the repository-layout table; `docs/contributing/writing-docs.md`'s *The two checks* became *The three checks* with the command added (nothing linked to the old `#the-two-checks` anchor - checked). One wording trap met while writing those: a ```` ``` ```` run inside a paragraph is not a fence and does not render as one, so both pages say "a block fenced as `d4`" instead.
