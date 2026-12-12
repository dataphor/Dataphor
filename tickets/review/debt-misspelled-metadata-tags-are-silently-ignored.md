description: Six behaviour switches in our own database scripts were spelled wrong, so the engine quietly ignored them and the behaviour they were meant to turn on never happened. The spellings are corrected and a test now proves the engine applies them.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Schema/SystemCatalog.d4, libraries/SimpleDevice/Documents/Register.d4, samples/Sample.Shipping/Documents/Schema.ContactTables.d4, tests/DAE.Server.Tests/OperatorCharacteristicTagTest.cs, tests/DAE.Server.Tests/MetadataTagNameTest.cs, tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs, tests/goldens/reference/system-library/operators/, docs/migration-notes/d4-language.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
# What landed

A metadata tag whose name begins `DAE.` is a switch the engine reads off a D4 object; a name it does not recognise it keeps as metadata and never reads. Six declarations said something through a misspelled name and so said nothing at all. All six are corrected, and the engine's answer for each is now asserted by a test.

| Where | Was | Is | What the engine does now |
|---|---|---|---|
| `src/engine/DAE/Schema/SystemCatalog.d4:350-352`, list `Insert`, `Remove`, `RemoveAt` | `DAE.Functional = "False"` | `DAE.IsFunctional = "False"` | all three are non-functional, like their siblings `Add` and `Clear` |
| `src/engine/DAE/Schema/SystemCatalog.d4:499`, `Evaluate(Integer, String)` | `DAE.IsRemotabe = "False"` | `DAE.IsRemotable = "False"` | non-remotable, like its five sibling overloads |
| `src/engine/DAE/Schema/SystemCatalog.d4:520`, `EvaluateOn(Name, String)` | `DAE.IsRemotabe = "False"` | `DAE.IsRemotable = "False"` | non-remotable, like its two sibling overloads |
| `libraries/SimpleDevice/Documents/Register.d4:11`, `LoadTable` | `DAE.IsFuntional = "False"` | `DAE.IsFunctional = "False"` | non-functional, like SimpleDevice's four other operators |

Also: the stale `DAE.Translate` in a comment at `samples/Sample.Shipping/Documents/Schema.ContactTables.d4:379` now reads `DAE.ShouldTranslate`, which is what the operator below it actually carries. No behaviour change, no migration note.

The three entries that recorded these misspellings are drained from `MetadataTagNameTest.RecordedTagsTheEngineDoesNotRead`, leaving its one non-misspelling entry (`DAE.Test` in a coverage script). The `MisspellingOwner` constant is gone with them; the tuple's `Owner` field stays, for the next misspelling whose correction belongs to another ticket.

Each file's tabs, CRLF endings and byte-order-mark state are unchanged - every edit was a byte replacement of the tag name, verified before and after.

## The corrections are live, and measured

`System.Insert(var list, …)`, `System.Remove(var list, …)` and `System.RemoveAt(var list, …)` were `IsFunctional = true` in a running catalog before this change and are `false` now; `System.Evaluate(Integer, String)` and `System.EvaluateOn(Name, String)` were `IsRemotable = true` and are `false`; `SimpleDevice.LoadTable(Name, Name)` was `IsFunctional = true` and is `false`. Their correctly-spelled siblings already carried the right values and are unchanged.

## What review should check, and what to exercise

**The reproduction is real.** Revert any one of the six tag names in a scratch copy and `TheOnceMisspelledDeclarationsAreAppliedNow` fails naming that operator, the tag and the two values. Delete one outright (rather than misspelling it) and the same case fails on a different arm - that is the one failure mode no general walk and no source-side name check can see.

**The behaviour an application can notice is propagation, not direct use.** All four now-non-functional operators return nothing, so none can sit in an expression itself. What changes is that a D4 operator whose body calls one of them is non-functional too, and the engine refuses a non-functional expression in a table, view or catalog constraint (error 105185), in a type's `special` value (105186) and in an `order` or sort comparison (105187); `Evaluate` and `Open` refuse an expression whose characteristics are weaker than their own declared ones (104233). A worthwhile exercise: write a D4 operator that returns something and calls `RemoveAt` on a list it did not build, use it in a table constraint, and confirm it is refused now where it compiled before.

**The blast-radius search, so you can repeat or widen it.** Over every tracked non-C# file in `libraries/`, `samples/` and `tests/libraries/`, for both call forms (`Insert(`-style and `LList.Insert(`-style, and the same for `Remove` and `RemoveAt`): the only D4 that mutates a list is in `tests/libraries/TestFramework.Coverage.Scripts/Documents/`. Of those, `ListLibrary.d4` (lines 54, 58, 62, 95, 99, 103, 136, 140, 144) and `StreamValues.d4:631` are bare `begin … end` blocks, not operators, so no operator's characteristics change. The one D4 **operator** that mutates a list is `TestListOperators` in `SerializationOperators.d4:305-320`, and it calls `Add` and `Clear` as well, both non-functional before this change - so it was never functional and nothing about it moves. No shipped library or sample contains such an operator at all; the one hit in `samples/` (`Sample.DetailAdd/Documents/DetailBrowse.dfdx`) is C# in a script action calling the client-side `DataView.Insert()`, unrelated. `src/` D4 contains no call site either.

**One non-obvious reader of both characteristics, verified unaffected.** `Schema.Operator.ShouldTranslate` (`src/engine/DAE/Schema/Operator.cs:390`) defaults to `(Block.BlockNode != null) && !IsRemotable && !IsFunctional` - so it reads both of the characteristics this ticket changed. It cannot move for any of the six, because all six are host-class operators with no D4 body, which makes the first conjunct false. Worth re-checking rather than trusting, since it is the application-transaction translation decision.

## Tests

| Test | What it verifies |
|---|---|
| `OperatorCharacteristicTagTest.TheOnceMisspelledDeclarationsAreAppliedNow` (new) | This defect's reproduction: each of the six once-misspelled declarations is applied. Fails on all six before the correction; still fails if one of the six tags is deleted rather than re-misspelled. Keyed on the operator's display name, with a "nothing in the catalog has this name" arm so a renamed overload cannot make it pass vacuously. |
| `OperatorCharacteristicTagTest.EveryDeclaredCharacteristicIsApplied` (new) | The general contract the defect broke: over every operator in the catalog, each of `DAE.IsLiteral`, `DAE.IsFunctional`, `DAE.IsDeterministic`, `DAE.IsRepeatable`, `DAE.IsNilable` and `DAE.IsRemotable` that the operator declares equals the property its `Schema.Operator` carries. 1,095 operators and 750 declared characteristics in this fixture's catalog, with a floor assertion so a pass cannot mean an empty walk. |

Both cases are on `InProcessTestFixture`, reading the catalog object graph through `((ServerProcess)Process).Catalog` under the same lock `ConcurrentDDLTest` takes, and parsing a tag value with the `Convert.ToBoolean` the compiler uses, so `"false"` and `"False"` read as the compiler reads them.

No test for the remote **emission** that `IsRemotable` controls - see the gaps below.

## Gaps and corrections to the plan, to read before reviewing

**The plan's test design does not reproduce the defect, and the fixture has two cases because of it.** The plan expected the generalized walk ("each declared characteristic agrees with the operator's property") to fail on the five System operators before the correction. It cannot: a misspelled tag declares nothing *under the name the engine reads*, so those operators looked to that walk exactly like operators declaring no characteristic at all, and the case passed before the correction as it does after. That is the nature of the defect. I kept the generalized case - it is the contract, it is cheap, and it covers failure modes the source-side check cannot (a reader deleted, a reader wired up and doing nothing) - and added `TheOnceMisspelledDeclarationsAreAppliedNow`, which names the six and is what actually fails beforehand. Reviewers who think the named case is not worth its keep should weigh it against the project rule that a bug fix owes its reproduction: this is the only arm that provides one.

**The fixture registers SimpleDevice, where the plan said "no libraries".** Without it the sixth correction (`SimpleDevice.LoadTable`) would have had no live-engine assertion at all, only the source-side name check. SimpleDevice requires only `System` and needs no database server, so the cost is one library copy and one registration; the fixture runs in about 5 s.

**Four goldens changed, not the five the plan predicted.** `System.EvaluateOn` has no golden file: goldens are generated per *documented* page (`Blocks()` walks `PageNames`), and `EvaluateOn` is one of the 301 undocumented System operator names, present only as a line in `operator-inventory.txt`. That line - name, 3 overloads, undocumented - did not change, and neither did any other line of the inventory, and nothing under `docs/` changed at all. The four that changed (`System.Insert`, `System.Remove`, `System.RemoveAt`, `System.Evaluate`) each changed by exactly the one tag name and nothing else; the diff is in the commit and worth reading rather than taking on trust.

**Three of the plan's historical claims were wrong and are corrected in the code comments.** Read these against the comments, which now say what git history says: (a) the three list operators carried `DAE.IsLocallyFunctional` at the 2008 open-source import (361ebd83), not `DAE.Functional` - equally unread, so the characteristic was never applied either way, but the misspelling itself arrived during 3.x; (b) `System.EvaluateOn` did not exist at 361ebd83 at all - it was added during 3.x already misspelled; (c) the plan said someone corrected one `Evaluate` overload "since" the help file was published, which is right, but the correction was *before* the 2008 import, not during 3.x: the first overload is already `DAE.IsRemotable` at 361ebd83.

**The plan said a default must be functional; there is no such check.** The functional-and-deterministic requirement sites are constraints (`Compiler.cs:3728`, `:5549`, `:7479`), a type's `special` (`:5601`) and sort/order comparisons (`:6155`, `:6210`, `:6277`), plus `Evaluate` and `Open` at `SystemNodes.cs:1323` and `:1705`. Nothing requires a column or type **default** to be functional. The migration note states only what was verified.

**Not covered by any test: the remote emission.** `Schema.Operator.EmitStatement` writes an empty body in place of the host class definition when emitting a non-remotable operator for a client (`Operator.cs:556`), so a client's cached catalog copy of `Evaluate(Integer, String)` and `EvaluateOn(Name, String)` no longer carries `class "System.SystemEvaluateNode"` / `"System.SystemEvaluateOnNode"`. Nothing in `tests/` asserts the remote form of any operator's declaration, for any operator, so this rests on the argument that five sibling overloads of `Evaluate` and two of `EvaluateOn` already behaved exactly this way. The out-of-process protocol passes drive a real client against a real server and are the nearest thing to a check; **I did not run them** - they are review's to run.

**`Sample.Shipping` could not be exercised.** Its corpus case needs a live SQL Server (`DATAPHOR_TEST_MSSQL`) and reports Skipped without one. The change to that file is a comment only, so nothing can turn on it, but nobody has executed the file.

**A tripwire is parked, not filed.** The compiler turns `IsDeterministic` off for a non-repeatable operator and `IsLiteral` off for a non-deterministic one *after* reading the tags, so a future declaration of `DAE.IsLiteral = "True"` beside `DAE.IsDeterministic = "False"` would fail `EveryDeclaredCharacteristicIsApplied` legitimately. Measured 2026-12-12 over `src`, `libraries`, `samples` and `tests/libraries`: the only positive characteristic claims in the tree are 4 `DAE.IsFunctional = "True"` and 43 `DAE.IsNilable = "True"`, neither of which is forced, so it cannot bite today. Recorded as a `NOTE:` at the comparison site in the new fixture, with the fuller account in its remarks.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors (203 warnings, all pre-existing; the two in `tests/` are `ApplicationTransactionTest.cs`'s obsolete `TestDelegate` calls, untouched here).

Targeted tests, with the filters:

- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~OperatorCharacteristicTagTest|FullyQualifiedName~MetadataTagNameTest|FullyQualifiedName~ReferenceSignatureGoldenTest|FullyQualifiedName~ParserRoundTripCorpusTest"` - 710 passed, 19 skipped, 0 failed. The 19 are `ParserRoundTripCorpusTest`'s parked documents, which it reports as Skipped either way.
- `--filter "Name=ListLibrary|Name=SerializationOperators|Name=StreamValues|Name=DynamicEvaluation|Name=Operators|Name=SystemCatalogOperators|Name=OperatorText|Name=OperatorSourceText"` - 9 passed. The coverage scripts for the list and dynamic-evaluation areas, which are the areas the corrections touch.
- `--filter "FullyQualifiedName~CliCatalogCommandTest"` - 14 passed. The fixture that registers `SimpleDevice` from a command line, so its corrected `Register.d4` is executed on that path too.
- `--filter "FullyQualifiedName~SamplesCorpusTest"` - 11 passed, with `Sample.Forum`, `Sample.Pubs` and `Sample.Shipping` reporting Skipped and the reason (no SQL Server configured).
- `DATAPHOR_UPDATE_REFERENCE_GOLDENS=1 … --filter "FullyQualifiedName~ReferenceSignatureGoldenTest"` - the regeneration run, which fails by design; it wrote 4 goldens and deleted 0, and wrote 0 table pages.

Docs checks: `python tools/docs-migration-notes/check_notes.py` - 320 entries on 30 pages, 0 errors (the new entry has its `pages.tsv` line, key `aae8453f844a`). `python tools/docs-size-check/check_size.py` - 56 files checked, 0 over the limit.

Nothing was pre-existing-failing, so `tickets/.pre-existing-error.md` was not written.

## The wider pass this leaves to review

Beyond the ring above, the fixtures and scripts a regression from these two characteristics would show up in:

- The constraint, special and sort areas, which are where a non-functional expression is refused: the `Constraints`, `TransitionConstraints`, `TransitionConstraintWithNamedRowVariables`, `TestAdornedConstraints`, `DeferredConstraintChecking`, `Sorts`, `Orders`, `Types` and `Domains` coverage scripts, and `CreateStatementTagRerunTest`.
- The application-transaction area, because `ShouldTranslate` reads both changed characteristics: `ApplicationTransactionTest`, and the `ApplicationTransactions`, `RemoteATOperatorEvaluation` and `TestNetworkApplicationTransactions` scripts.
- `OutOfProcessProtocolTest` and `AbandonedClientProcessTest`, the only passes where a real client reads a real server's catalog - the nearest check on the remote-emission change named in the gaps above.
