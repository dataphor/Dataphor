description: The engine silently ignores any behaviour switch whose name it does not recognise, so a typo in one of our own database scripts does nothing at all, for ever. Add a test that reports a switch name the engine never reads, naming the file and the line.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/ParserRoundTripCorpusTest.cs, tests/DAE.Server.Tests/TestEnvironment.cs, src/engine/DAE/Language.D4/MetaData.cs, src/engine/DAE/Runtime.Data/NativeAccessor.cs, src/engine/DAE/Schema/Constraint.cs, src/engine/DAE/Schema/ScalarType.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Schema/SystemCatalog.d4, libraries/SimpleDevice/Documents/Register.d4
difficulty: medium
----
# Nothing checks the name of a `DAE.` metadata tag

A D4 object can carry metadata *tags* — `create operator Foo(...) tags { DAE.IsFunctional = "False" }` — and a tag whose name begins `DAE.` is a switch the engine reads: whether an operator changes anything (`DAE.IsFunctional`), whether its definition can be sent to a client (`DAE.IsRemotable`), whether calling it twice with the same arguments gives the same answer (`DAE.IsDeterministic`), and sixty-four more — sixty-seven names in all, counted below. A tag whose name the engine does not recognise is **not an error**. It is kept as metadata and never read — which is the right behaviour in general, because an application may hang its own tags on its own objects.

The consequence is that a misspelled `DAE.` tag in one of our own scripts does nothing at all, silently, for ever. Three such names are in the tree today (`DAE.Functional`, `DAE.IsFuntional`, `DAE.IsRemotabe`), the oldest of them since at least 2008, and nothing would catch a fourth. Correcting those three is a separate ticket — `debt-misspelled-metadata-tags-are-silently-ignored`, which names this one as its prerequisite. **This ticket lands the check and records the three as known, so that the check lands green and the other ticket drains the record.**

## Why this cannot be a text search

The name `DAE.` appears in a `.d4` file for three unrelated reasons, and only one of them is a tag:

- a tag name: `tags { DAE.IsFunctional = "False" }`
- a .NET class name the engine loads: `class "Alphora.Dataphor.DAE.Diagnostics.TestIndexNode"`
- prose in a comment: `// ... the DAE.Translate is used to force the operator to be translated ...`

Measured 2026-12-12 over the 323 `.d4` files under `src/engine`, `libraries`, `samples` and `tests/libraries`: 94 distinct `DAE.`-prefixed strings, of which only 26 are tag names. A grep reports the other 68 as unknown tags, and a check that cries wolf 68 times is a check someone turns off. So **the check parses the D4** and looks at tag names only. That also means it never sees the one in a comment, which is correct: a comment is not a tag.

## Where the check lives, and why

A test fixture in `tests/DAE.Server.Tests` that reads the repository tree through `TestEnvironment.RepositoryDirectory` and parses each file with the shipped `Parser`. This is the established shape — `ParserRoundTripCorpusTest`, `FormDocumentCorpusTest` and `SamplesCorpusTest` all read source files that way — it needs no server and no database, and CI runs it on every push.

**The alternative was rejected**: asking a running server for the set of tag names it recognises would be more robust than reading the engine's own source, but the engine exposes no such set today, and inventing a public surface on the engine so that a test can ask about it is a larger and more permanent change than the check is worth. If the engine ever grows that set for a reason of its own, this fixture should be repointed at it.

## How the check knows what the engine reads

Three sources, combined into one set of recognised names. The first two are derived, so that a tag reader added later does not need this fixture edited; the third is a short recorded list.

**Tag names that are string literals in the engine's own C#** — 48 of them, measured 2026-12-12 by matching `"DAE.<name>"` in every `.cs` file under `src/engine` and `libraries` (`DAE.ATHandlerName` through `DAE.WriteAccessorID`, including the one three-segment name, `DAE.Initialization.StackDisplacement`, read at `src/engine/DAE/Compiling/Compiler.cs:7091`). Scan exactly those two trees and no others: `src/client`, `src/windows` and `src/hosts` contain three quoted `DAE.` strings that are not tag names at all (two are `<see cref="DAE...."/>` inside documentation comments, one is a process name), and `tests/` contains three assembly names. Every one of the 48 from `src/engine` and `libraries` is a genuine tag name, with no false positive to filter.

**Tag names the engine composes at run time** — two families, both of which a literal scan cannot find and both of which can be built by reflection over the engine's own public types, so they stay correct by themselves:

| Family | Composed at | Built from | Count |
|---|---|---|---|
| `DAE.<native accessor name>` — `DAE.AsString`, `DAE.AsDisplayString`, … | `String.Format("DAE.{0}", nativeAccessor.Name)` in `src/engine/DAE/Schema/ScalarType.cs:437` and `:1504` | the public static `NativeAccessor` fields of `Alphora.Dataphor.DAE.Runtime.Data.NativeAccessors` | 13 |
| `DAE.<transition>.Message` and `DAE.<transition>.SimpleMessage` | `String.Format("DAE.{0}.Message", transition)` in `src/engine/DAE/Schema/Constraint.cs:615` and `:618` | `Enum.GetNames(typeof(Alphora.Dataphor.DAE.Schema.Transition))` — `Insert`, `Update`, `Delete` | 6 |

The second family is the one documented in `docs/reference/tags.md` as `DAE.[<transition>.]Message`; the ticket that filed this work listed `DAE.Insert.Message` as a name with no reader, and that was wrong — it has one, composed.

**Names declared on purpose and deliberately not read** — a recorded list, one entry today:

- `DAE.IsBuiltin`, on 276 operator declarations in `src/engine/DAE/Schema/SystemCatalog.d4`, `src/engine/DAE/Schema/DataTypes.d4` and `libraries/SQLDevice/Documents/Register.d4` (measured 2026-12-12). Nothing reads it: the compiler sets `Schema.Operator.IsBuiltin` itself, from `Instructions.Contains(Schema.Object.Unqualify(operatorName))`, at `src/engine/DAE/Compiling/Compiler.cs:6730`, `:6797` and `:7225`. The tag is descriptive and agrees with what the compiler computes — all 51 operators carrying it are named in `Alphora.Dataphor.DAE.Language.D4.Instructions` (measured, and the second arm below asserts it). So it is not a fourth misspelling and not a switch left behind by a removal; it is documentation of a computed characteristic, and the right answer is to record it rather than to delete 276 tags from the shipped catalog script.

**The recognised set is asserted against the derivation in both directions.** Keep the full set as a recorded list in the fixture and compare it with what the scan and the reflection produce: a derived name missing from the list fails (a new tag reader has landed and wants a line here, and a line in `docs/reference/tags.md` too), and a listed name the derivation no longer produces fails (a reader was deleted). Without that the list rots, and with the derivation alone a quoted `DAE.` string that lands in a comment one day would quietly widen what the check accepts.

## What the check reports, and how

For each file, parse it and walk the parse tree collecting every tag name; report each name beginning `DAE.` that is not in the recognised set, with the file, the tag name, and the line of the statement it sits on. The walk is a reflective one over the `Statement` tree, in the shape `ParserRoundTripCorpusTest.CompareNode` already uses: recurse over fields, and when the walk meets a `Tags`, read its entries through the indexer over `[0, Count)` rather than walking its backing array, which is oversized and holds unused slots. That reaches every tag on every object kind — operators, columns, keys, references, representations, table variables, views, device maps — and both halves of an `alter`: `AlterMetaData` holds `CreateTags`, `AlterTags` and `DropTags`, all three typed `Tags`, so a misspelled name in a `drop tag` (which is as much a no-op as a misspelled `create tag`) is reported too.

**Compare names ordinally, case included.** Tag lookup in the engine is case-sensitive — `Tags.IndexOfName` at `src/engine/DAE/Language.D4/MetaData.cs:149` compares with `==` — so `DAE.isfunctional` is exactly as dead as `DAE.IsFuntional` and must be reported. There is no such name in the tree today (measured) and the check is what keeps it that way.

## Which files, and the three that do not parse plainly

`.d4` files under `src/engine`, `libraries`, `samples` and `tests/libraries`. Three exclusions, each for a reason:

- **`legacy/`** — the parked trees. Nobody owns the D4 in them and `ParserRoundTripCorpusTest` already treats a parked document that will not parse as Ignored rather than failed.
- **`tests/goldens/reference`** — generated by `ReferenceSignatureGoldenTest` from a running catalog, so every tag in them was declared somewhere else. Covering them would report the same misspelling twice and name the generated file rather than the script that caused it.
- **`.d4l` files** — library descriptors are BOP XML, not D4, and carry no metadata tags; the five `DAE.` names in them are assembly and namespace names (measured over every `.d4l` in the tree).

Two files are `String.Format` templates rather than whole scripts — `libraries/MSSQLDevice/Source/SystemCatalog.d4` and `libraries/PGSQLDevice/Source/SystemCatalog.d4`, which carry 724 and 628 `DAE.` occurrences between them — and must be formatted before parsing, as their devices do. Fifteen more files in the supported tree are not whole scripts and the parser is right to refuse them. **Both sets are already recorded, correctly and held against the tree, in `ParserRoundTripCorpusTest`: `FormatTemplates` and `AllowList`.** Share them rather than copying them — widen those two members from `private static` to `internal static` (that fixture already exposes `TreesEqual` as `internal static`, so there is precedent) and have the new fixture use them. A second copy of either list is a second thing to keep in step, and the copy is the one that would rot.

## Edge cases & interactions

| Case | How it is covered |
|---|---|
| A tag on something other than an operator — a column, a key, a reference, a representation, a device map | The reflective walk reaches every `Tags` in the tree, whatever holds it. Verified by a hand-written case: parse a short script with a bad `DAE.` name on a column and on a key, and assert both are reported. |
| A `drop tag` naming a misspelled `DAE.` name | `AlterMetaData.DropTags` is a `Tags`, so the same walk reaches it. Same hand-written case, one more statement. |
| A three-or-more-segment name (`DAE.Initialization.StackDisplacement`, `DAE.Insert.Message`) | Whole-name exact match, never a prefix or a first-two-segments match. A test case over a script carrying both. |
| A name differing from a recognised one only in case | Ordinal comparison, so it is reported. One hand-written case; there is none in the tree. |
| A tag named exactly `DAE` or `DAEThing` | The prefix test is `DAE.`, with the dot. Covered by the same hand-written case. |
| An application's own tag — `MyApp.Whatever`, `Frontend.Title`, `Storage.Name` | Not reported: out of scope by design, the check is about the `DAE.` namespace. Covered by the hand-written case asserting a non-`DAE.` bad name is *not* reported. |
| A file the parser cannot read | Skipped, through the shared `ParserRoundTripCorpusTest.AllowList`, whose entries that fixture already holds against the tree in both directions. Assert that the set of files this fixture skipped is exactly that list's keys, so a newly unreadable file surfaces here rather than vanishing. |
| A `.d4` file added under a tree the walk does not cover | The walk takes the four trees by name. Assert each of the four contributed at least one file, so a rename does not make the check pass vacuously — the same guard `ParserRoundTripCorpusTest.TheParkedTreeIsNoLessReadableThanItWas` uses for its own walk. |
| A new tag reader lands in the engine | The derived set grows, the recorded list does not, the check fails naming the new name. One line to add — and the failure message should say to document the tag in `docs/reference/tags.md` at the same time. |
| The three known misspellings | On a recorded allow list naming `debt-misspelled-metadata-tags-are-silently-ignored` as their owner, asserted against the tree in both directions: an entry whose file no longer carries that name fails, so the other ticket cannot land without draining its entries. |

## Tests

Two test methods and one hand-written case, which is the whole fixture:

- **The corpus pass.** Every `.d4` in the four trees: no tag name beginning `DAE.` outside the recognised set, bar the recorded allow list. This is the check.
- **The recognised set is the engine's.** The recorded list equals the derived set (48 literals + 13 native accessors + 6 transition messages + the deliberately-unread list), asserted both ways.
- **`DAE.IsBuiltin` is descriptive, not dead.** Every operator in the tree carrying `DAE.IsBuiltin = "True"` has an unqualified name that `Instructions.Contains` accepts — the evidence for its entry on the deliberately-unread list, so that a divergence shows up here rather than as a reader nobody can find. Measured by hand first: 51 distinct operator names, all accepted.
- **The hand-written case** over a short in-memory script, covering the rows of the edge-case table that say "hand-written case": the walk reaches a column tag, a key tag and a `drop tag`; a dotted name matches whole; case matters; `DAE` and `DAEThing` are not `DAE.` names; a `MyApp.` name is not reported.

No test for the walk itself beyond that: a walk that missed a tag kind would fail the hand-written case, and the corpus pass is its own coverage.

## TODO

- Widen `ParserRoundTripCorpusTest.FormatTemplates` and `AllowList` to `internal static` and leave a one-line comment at each saying which other fixture now shares it.
- Add `tests/DAE.Server.Tests/MetadataTagNameTest.cs`, class `MetadataTagNameTest` in `Alphora.Dataphor.DAE.Server.Tests` (no server, no fixture base — it reads source files and reflects over engine types).
- Walk the four trees for `.d4` files, excluding `legacy/`, `tests/goldens` and the build folders, reusing the directory-exclusion shape of `ParserRoundTripCorpusTest.EnumerateD4Files`.
- Collect tag names by a reflective walk of the parse tree, reading each `Tags` through its indexer over `[0, Count)`.
- Build the recognised set: scan `src/engine` and `libraries` `.cs` files for `"DAE.<name>"`; reflect `NativeAccessors` and `Transition`; add the deliberately-unread list.
- Record the recognised set as a list in the fixture and assert it against the derivation in both directions, with a failure message that says to document a new tag in `docs/reference/tags.md`.
- Record the three known misspellings (6 occurrences: `DAE.Functional` on three operators and `DAE.IsRemotabe` on two in `src/engine/DAE/Schema/SystemCatalog.d4`, `DAE.IsFuntional` on one in `libraries/SimpleDevice/Documents/Register.d4`), each naming `debt-misspelled-metadata-tags-are-silently-ignored`, asserted against the tree both ways.
- Add the `DAE.IsBuiltin` evidence arm and the hand-written case.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests: `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~MetadataTagNameTest|FullyQualifiedName~ParserRoundTripCorpusTest"` — the second because this ticket edits that fixture. Name the filter in the handoff.
- No migration-notes entry: nothing an application contains changes. No architecture page either — the fixture documents itself, as the other corpus fixtures do, and `AGENTS.md` gets a line only if the suite's shape changes, which it does not.
