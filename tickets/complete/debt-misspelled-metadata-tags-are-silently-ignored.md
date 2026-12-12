description: Six behaviour switches in our own database scripts were spelled wrong, so the engine quietly ignored them and the behaviour they were meant to turn on never happened. The spellings are corrected, a test proves the engine applies them, and the note telling application owners what changed now lists every effect the change really has.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Schema/SystemCatalog.d4, libraries/SimpleDevice/Documents/Register.d4, samples/Sample.Shipping/Documents/Schema.ContactTables.d4, tests/DAE.Server.Tests/OperatorCharacteristicTagTest.cs, tests/DAE.Server.Tests/MetadataTagNameTest.cs, tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs, tests/goldens/reference/system-library/operators/, docs/migration-notes/d4-language.md, tools/docs-migration-notes/pages.tsv
----
# What landed

A metadata tag whose name begins `DAE.` is a switch the engine reads off a D4 object; a name it does not recognise it keeps as metadata and never reads. Six declarations said something through a misspelled name and so said nothing at all. All six are corrected, and the engine's answer for each is now asserted by a test.

| Where | Was | Is | What the engine does now |
|---|---|---|---|
| `src/engine/DAE/Schema/SystemCatalog.d4:350-352`, list `Insert`, `Remove`, `RemoveAt` | `DAE.Functional = "False"` | `DAE.IsFunctional = "False"` | all three are non-functional, like their siblings `Add` and `Clear` |
| `src/engine/DAE/Schema/SystemCatalog.d4:499`, `Evaluate(Integer, String)` | `DAE.IsRemotabe = "False"` | `DAE.IsRemotable = "False"` | non-remotable, like its five sibling overloads |
| `src/engine/DAE/Schema/SystemCatalog.d4:520`, `EvaluateOn(Name, String)` | `DAE.IsRemotabe = "False"` | `DAE.IsRemotable = "False"` | non-remotable, like its two sibling overloads |
| `libraries/SimpleDevice/Documents/Register.d4:11`, `LoadTable` | `DAE.IsFuntional = "False"` | `DAE.IsFunctional = "False"` | non-functional, like SimpleDevice's four other operators |

A stale `DAE.Translate` in a comment at `samples/Sample.Shipping/Documents/Schema.ContactTables.d4:379` now reads `DAE.ShouldTranslate`, which is the tag the operator three lines below it actually carries - verified by reading the declaration.

Two tests hold the engine to this: `OperatorCharacteristicTagTest.TheOnceMisspelledDeclarationsAreAppliedNow`, this defect's reproduction, which names the six declarations and fails on all six before the correction and also if one of the tags is deleted rather than re-misspelled; and `OperatorCharacteristicTagTest.EveryDeclaredCharacteristicIsApplied`, the general contract, which walks every operator in a running catalog and holds each of the six `DAE.Is...` characteristics it declares against the property the operator carries. The three entries that recorded these misspellings are drained from `MetadataTagNameTest.RecordedTagsTheEngineDoesNotRead`, which is what forced them to be corrected here. Four reference goldens were regenerated; `System.EvaluateOn` has none, being an undocumented operator.

The implement handoff (`ticket(implement): debt-misspelled-metadata-tags-are-silently-ignored`) is accurate about all of that, and its account of the history, the blast-radius search and the four golden files was re-checked and stands.

# Review findings

## What was checked

The implement diff was read before the handoff summary. Each of the six tag edits was compared with the correctly spelled siblings beside it; each file's tabs, CRLF endings and byte-order-mark state are unchanged.

The compiler's own reading of these tags: `src/engine/DAE/Compiling/Compiler.cs` reads the same six names at four sites (lines 6747, 6842, 7176 and 7380), and the two forcing rules - a non-repeatable operator cannot be deterministic, a non-deterministic one cannot be literal - sit immediately after the first of them, which is exactly what the new fixture's `NOTE:` tripwire says. `Schema.Operator.ShouldTranslate` was re-verified rather than taken on trust: its default begins `Block.BlockNode != null`, so it cannot move for any of the six, all of which are host-class operators.

The blast radius was re-run rather than accepted. `TestListOperators` in `tests/libraries/TestFramework.Coverage.Scripts/Documents/SerializationOperators.d4:305` does call `Add` and `Clear` alongside the three corrected mutators, so it was never functional and nothing about it moves. No D4 operator anywhere in the tree calls `Evaluate` with a process ID; the only callers of `EvaluateOn(Name, String)` are bare statements in the `ServerLink` coverage script, which no characteristic rule reaches.

Documentation was read rather than assumed current. The `DAE.Is...` table in `docs/developers-guide/modeling-process-logic.md:950` describes each tag as overriding an inferred characteristic, which is still true and unaffected. `docs/reference/tags.md` has never documented the six characteristic tags at all - a pre-existing gap in a page that mirrors the 2007 help file, left alone here. `docs/reference/system-library/operators/System.Evaluate.md` still spells `DAE.IsRemotabe` on two overloads by design, and the golden fixture's difference table accounts for it. `System.EvaluateOn` really has no golden page: it is one of the undocumented names, carried only as an unchanged line of `operator-inventory.txt`.

The fixture itself: `MetadataTagNameTest`'s `Owner` field is still read, in that check's failure message, so keeping it after the misspelling entries drained is not dead weight; the new fixture's six characteristics are exactly the six the compiler reads, and the two node-level tags (`DAE.IsUniquePreserving`, `DAE.IsOrderPreserving`) are correctly left out, being read into the plan node rather than onto the operator.

## Found and fixed in this pass

**The migration note under-reported what the change does, in three ways.** The note is the record an application owner greps to find their exposure, so an incomplete list of consequences is the finding, not a wording preference. All three were measured on a running engine with `dataphor d4 run --in-process` over a copied library folder, using a pair of hand-made operators - one tagged with the misspelling `DAE.Functional` / `DAE.IsRemotabe`, one tagged correctly - so that the before and after are visible in one engine without rebuilding the old tree.

- **Non-functionality is also refused in two places the note did not name.** A transition constraint's `on insert`, `on update` or `on delete` expression must be functional and repeatable (`Compiler.cs:3818`, `:3848`, `:3876`, error 105276), and a representation selector and a property's read accessor must be functional, deterministic *and* remotable (`Compiler.cs:4786`, `:4832`, errors 105240 and 105241). Measured: a transition constraint over an operator tagged with the misspelling compiles and the same constraint over the correctly tagged one is refused with *Transition constraint expression must be repeatable and have no side effects.*
- **"Nothing to do for the two non-remotable overloads" was wrong.** `Schema.Object.DetermineRemotable` (`src/engine/DAE/Schema/Schema.cs:592`) marks any object non-remotable if any object it depends on is non-remotable, so non-remotability spreads exactly as non-functionality does: a D4 operator whose body calls `Evaluate(Integer, String)` or `EvaluateOn(Name, String)` is not remotable now, and a representation selector, a property read accessor or a property write accessor that reaches it stops compiling (105240, 105241, 105242 - the write accessor needs only deterministic and remotable, `Compiler.cs:4880`). Measured: a read accessor calling a D4 operator whose body calls `Evaluate(ProcessID, '1')` is refused with *Read accessor ... must be deterministic, have no side effects and be evaluable in isolation*, and the same accessor over an operator carrying the misspelled tag compiles.
- **One consequence is not a refusal at all, and is the one an application would not notice.** `RestrictNode.DetermineIsScanable` (`src/engine/DAE/Runtime.Instructions/RestrictNode.cs:400`) requires a functional argument, so a `where` condition comparing a column against an expression that reaches one of the four now-non-functional operators still compiles but falls back to filtering every row where it used to scan a range of an order. An equality over a whole key is unaffected, `DetermineIsSeekable` having no such requirement. **How much slower the filter is was not measured** - the plan XML for the two cases differs only in the characteristics string, the algorithm choice being internal to the node - so the note says so in those words rather than claiming a magnitude.

The entry's `Change` cell, its `What to do` cell and its `pages.tsv` key are updated together (`key d97ea9fab185`); `python tools/docs-migration-notes/check_notes.py` reports 320 entries on 30 pages, 0 errors, and `python tools/docs-size-check/check_size.py` 56 files, 0 over the limit.

## Major findings

None. Nothing reached the filing bar: the correction itself is right, the three omissions above are one documentation site and were fixed in place rather than queued, and no finding named a class-level invariant that is missing - the class is already guarded from both sides, by `MetadataTagNameTest` on the source and `OperatorCharacteristicTagTest.EveryDeclaredCharacteristicIsApplied` on a running catalog.

## Tripwires

No new code tripwire was parked. The existing one, at the comparison site in the new fixture, was verified against `Compiler.cs:6754-6757` and is correctly stated. The restrict-scan effect above is a present consequence for an application rather than a conditional one, so it went into the migration note where that reader will meet it, not into a `NOTE:` in engine code the ticket never touched.

One thing a future ticket will meet rather than this one: `docs/migration-notes/d4-language.md` measures 3,844 words after this edit, of the 4,000 the size check allows (3,635 before; `python tools/docs-size-check/check_size.py`, and `prose_words` for the per-file figure). The page was last split on 11 December 2026 and the method for the next split is written down in `tools/docs-migration-notes/README.md`; the next entry's owner will need it. Not a ticket - a page split belongs to whichever ticket runs out of room.

## Accepted tradeoffs

None encountered: no `NOTE:` at any site this review touched recorded a declined finding.

## Tests

Both new cases were kept and no test was added or cut. The reproduction is owed by the project's testing rule and `TheOnceMisspelledDeclarationsAreAppliedNow` is the only arm that provides one - the implement handoff is right that the generalized walk cannot fail on a misspelled name, because such a name declares nothing under the name the engine reads. `EveryDeclaredCharacteristicIsApplied` is kept as the class-level invariant: it covers failure modes neither the reproduction nor the source-side name check can see, over 1,095 operators and 750 declared characteristics, with a floor assertion against a vacuous pass. Nothing was added for the three consequences documented above: each is pre-existing engine behaviour that this change merely reaches, and a test for them would pin the compiler's own refusal conditions, which this ticket does not touch.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors, 203 warnings, all pre-existing.

One test set, run once, 3 m 21 s: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~OperatorCharacteristicTagTest|FullyQualifiedName~MetadataTagNameTest|FullyQualifiedName~ReferenceSignatureGoldenTest|FullyQualifiedName~ParserRoundTripCorpusTest|FullyQualifiedName~CliCatalogCommandTest|FullyQualifiedName~SamplesCorpusTest|FullyQualifiedName~CreateStatementTagRerunTest|FullyQualifiedName~ApplicationTransactionTest|FullyQualifiedName~OutOfProcessProtocolTest|FullyQualifiedName~AbandonedClientProcessTest|Name=ListLibrary|Name=SerializationOperators|Name=StreamValues|Name=DynamicEvaluation|Name=Operators|Name=SystemCatalogOperators|Name=OperatorText|Name=OperatorSourceText|Name=Constraints|Name=TransitionConstraints|Name=TransitionConstraintWithNamedRowVariables|Name=TestAdornedConstraints|Name=DeferredConstraintChecking|Name=Sorts|Name=Orders|Name=Types|Name=Domains|Name=ApplicationTransactions|Name=RemoteATOperatorEvaluation|Name=TestNetworkApplicationTransactions|Name=ServerLink"` - **772 passed, 0 failed, 20 skipped**. The 20 are the parked corpus documents and the three samples that need a SQL Server, both of which report Skipped either way.

That set is the implement stage's targeted set plus one ring: the constraint, special, sort and order areas where a non-functional expression is refused; the application-transaction area, because `ShouldTranslate` reads both changed characteristics; `ServerLink`, which is the only script that calls the changed `EvaluateOn(Name, String)` overload; and `OutOfProcessProtocolTest` with `AbandonedClientProcessTest`, the only passes that drive a real client against a real server and so the nearest check on the remote-emission change the handoff left to review. The part commands were not run: the change touches no build or test infrastructure and nothing every script goes through.

Docs checks: `python tools/docs-migration-notes/check_notes.py` - 320 entries on 30 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 56 files, 0 over the limit.

Nothing failed that was not mine, so `tickets/.pre-existing-error.md` was not written.

# Still not covered

`Sample.Shipping` has not been executed by anybody: its corpus case needs a live SQL Server and reports Skipped without one. The change to that file is a comment, so nothing can turn on it.

Nothing in `tests/` asserts the remote *form* of any operator's declaration, for any operator, so the empty body that `Schema.Operator.EmitStatement` now writes for `Evaluate(Integer, String)` and `EvaluateOn(Name, String)` rests on the out-of-process protocol passes going green and on the argument that five sibling `Evaluate` overloads and two sibling `EvaluateOn` overloads already behaved this way. A fixture over the remote emission would be a new test for a surface this ticket did not change, so none was written.
