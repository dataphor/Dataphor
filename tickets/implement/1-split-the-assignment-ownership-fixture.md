description: The single test file that records how the engine decides who owns a value has grown past the size at which this project splits a file, and a comment at its head asks for it to be split along the three rules it already covers before anything more is added.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/AssignmentValueOwnershipTest.cs, tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs, tests/DAE.Server.Tests/InProcessTestFixture.cs, AGENTS.md
difficulty: medium
----
## Why now

`tests/DAE.Server.Tests/AssignmentValueOwnershipTest.cs` is **1,857 lines** (measured with `wc -l` on `modernization` at `6bfb30fa`), of which the class summary alone is about sixty. The `NOTE:` at its head sets roughly 1,500 lines as the point to split it, names the partition to split along - the three rules the summary itself already names, *a slot*, *a call's operands*, *a scope* - and says the split is deferred only until one of the two tickets with cases in flight against the file is taken:

> Whichever of them is taken first should do the split before adding its cases, as the first of the two already says.

That has now happened: `bug-a-cursor-loop-variable-stays-stale-once-written` is in flight and adds a case here. This ticket is that split, taken on its own so that the fix ticket adds one case to a file of a sane size, and so that the other waiting ticket (`bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument`) finds the work already done rather than doing it again.

**Nothing about what is tested changes.** Every test method keeps its name, its body and its assertions; only the class it belongs to changes. The gate on this ticket is that the same set of test names runs and passes afterwards.

## The partition

Three fixtures, one per rule, over an abstract base holding what they share. The rules and the cases that belong to each, in the order they appear in the file today:

**A slot owns its value.** `AssigningABinaryVariableReleasesTheValueItReplaces`, `AssigningARowVariableReleasesTheRowItReplaces`, `AssigningToTheVariableOfAForEachOverACursorLeavesTheLoopIntact`, `AssigningAfterAForEachReleasesTheValueItReplaces`, `AForEachOverAVariableThatAlreadyHasAValueReleasesIt`, `NestedForEachesOverOneVariableLeaveTheOuterLoopsValueAlone`, `AssigningThroughAScalarPropertyReleasesTheValueItReplaces`.

**A call owns the values handed to its operands.** `AnOperatorThatAssignsToAVarParameterReleasesTheValueItReplaces`, `AnOperatorThatRaisesAfterAssigningToAVarParameterReleasesTheValueItReplaces`, `AnOperatorThatAssignsToAnInParameterReleasesTheValueItReplaces`, `TheSameVariablePassedTwiceByReferenceStillRuns`, `AForEachOverAnOperandLeavesTheCallersValueAlone`, `AVarOperandGivenTheCallersLoopVariableLeavesTheLoopsValueAlone`, `AnOperatorWithAResultThatAssignsToAnInParameterLeavesTheCallersValueAlone`, `TheSameVariablePassedTwiceToConstParametersLeavesNoStreamBehind`, `AConstOperandReleasesTheValueComputedForIt`, `AConstOperandGivenAVariableLeavesTheCallersValueAlone`, `AByValueOperandGivenARowsColumnLeavesTheRowsColumnAlone`, `ARowsColumnReadIntoSomethingThatOwnsItStaysReadable`, `IfNilReleasesTheValueComputedForIt`, `IfNilGivenAVariableLeavesTheCallersValueAlone`, `IfNilWithAnImplicitConversionLeavesTheCallersRowAlone`, `RowEqualityReleasesTheRowsItCompares`, `RowEqualityGivenVariablesLeavesTheCallersRowsAlone`, `RowEqualityWithAnImplicitConversionLeavesTheCallersRowsAlone`, `CompoundScalarEqualityReleasesTheValuesItCompares`, `ACallWhoseLaterArgumentRaisesReleasesTheArgumentsAlreadyEvaluated`, `AFailedCallLeavesAVarOperandEvaluatedBeforeTheRaiseAlone`.

**A scope releases what it declared.** `ABlockLeftByARaiseReleasesTheValuesItDeclared`, `ABlockLeftByARaiseCaughtInD4ReleasesTheValuesItDeclared`, `AForEachBodyLeftByContinueReleasesTheValuesItDeclared`, `AnOperatorBodyLeftByARaiseReleasesTheValuesItDeclared`, `AFunctionLeftByARaiseReleasesTheResultItAssigned`, `AnAggregateLeftByARaiseReleasesTheResultItAssigned`, and `AForEachOverACursorReleasesTheStackItCopied`.

That last case is the one the summary calls a *fourth* owner - a cursor, which copies the whole stack window it is opened over and must release that copy when it closes. It is one case and it is about the stack, so put it with the scope fixture and say in that fixture's summary that it is a fourth owner filed here rather than a fourth file. A fixture of one case is not worth a server start.

## The shared base

The file's two constants and five helpers are used across the three groups, so they belong in one abstract base rather than being copied:

- `AssignmentCount` (100) and `RowAssignmentCount` (10).
- `AssertScriptLeavesNoStreams`, `AssertRaisingScriptLeavesNoStreams`, `AssertShapeLeavesNoStreams`, `StreamsLeftBy` - read `StreamCount()` either side of a script. `AssertShapeLeavesNoStreams` and `StreamsLeftBy` are each used by two of the three groups today.
- `AssertForEachSeesBothRows` - used only by the slot group today, but it belongs with the rest; a helper split by current caller is a helper that gets copied the next time.

The base derives from `InProcessTestFixture` and must stay **abstract and without `[TestFixture]`**, so NUnit collects no cases from it.

## Two constraints that are easy to miss

**Keep the class names starting with `A`.** The commands under *Agents run the suite in parts* in the root [AGENTS.md](../../AGENTS.md) partition `DAE.Server.Tests` by the first letters of the class name: one part takes `class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[ABD-N]'` and another takes `class =~ '^…\.[^A-N]'`. A name like `SlotValueOwnershipTest` would silently move these cases from the one part to the other, which still runs them but shifts the balance the six commands were measured for. Names of the shape `AssignmentValueOwnershipSlotTest`, `AssignmentValueOwnershipOperandTest`, `AssignmentValueOwnershipScopeTest` (over `AssignmentValueOwnershipTestBase`) keep the bucket, keep the four files adjacent in a directory listing and stay greppable as one set. Use those unless something better presents itself - and if the names do move a part, say so in the handoff so the counts in `AGENTS.md` can be re-measured.

**The split costs two extra server starts.** `InProcessTestFixture` starts one in-process server per fixture, in `[OneTimeSetUp]`. Three fixtures therefore start three servers where one started one. Measure the before and after wall-clock of the group and put both numbers in the handoff; if the cost is larger than it looks worth, say so there rather than abandoning the split, because the file's size is the problem this ticket exists to solve.

## The summary is the hard part

The sixty-line class summary is the index of one rule, written as a single argument that runs from the original assignment defect through every ticket that has added to it. Splitting it is editorial work, not a cut:

- Each fixture's summary carries the sentences about its own rule, and keeps every ticket slug those sentences cite - those slugs are how a reader finds why a case exists.
- Each summary opens by stating its own rule in one sentence, so a reader landing in one file does not need the other two.
- The `<remarks>` block about `Diagnostics.StreamCount()` and about every raising case asserting on its error applies to all three; put it on the base and let the three fixtures inherit it rather than repeating it.
- Where a case in one file is the limit of a rule in another - `AForEachOverAnOperandLeavesTheCallersValueAlone` and `AVarOperandGivenTheCallersLoopVariableLeavesTheLoopsValueAlone` are the operand half of the loan the slot file's `foreach` cases are about - one cross-reference sentence naming the other fixture is enough. Do not restate the argument in two places.
- Replace the head `NOTE:` about the deferred split with nothing. It has been done; a note saying so is litter. The three new summaries are the record.

## Loose ends to tidy in the same commit

`tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs` line 45 names `AssignmentValueOwnershipTest` in prose as one of "the suite's real ownership guards". Repoint it at whatever the three fixtures end up called.

## Tests

No new test. This ticket moves tests; it does not add behaviour. Build, then run the moved set by name and confirm the same count passes as before the move:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AssignmentValueOwnership"
```

That filter catches all three new fixtures and the base, given the names above. Thirty-six cases pass today (measured on `modernization` at `6bfb30fa`, with `Name=LanguageConstructs` also in the filter for 36 total; the fixture's own share is 35). Count them before the move and after, and put both numbers in the handoff.

## TODO

- Measure and record the file's current line count and the group's current pass count and wall-clock, so the after figures have a before to sit against.
- Add `AssignmentValueOwnershipTestBase` (abstract, no `[TestFixture]`, derives from `InProcessTestFixture`) holding the two constants, the five helpers and the shared `<remarks>`.
- Create the three fixtures and move each group's cases into them unchanged - same names, same bodies, same assertions.
- Split the class summary along the three rules, each opening with its own rule and keeping the ticket slugs its sentences cite; add the one cross-reference sentence where a case is another file's limit.
- Note in the scope fixture's summary that `AForEachOverACursorReleasesTheStackItCopied` is a fourth owner filed there rather than in a file of its own, and why.
- Delete the head `NOTE:` about the deferred split, and delete the now-empty `AssignmentValueOwnershipTest.cs`.
- Repoint the prose citation at `tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs:45`.
- Preserve each file's existing line endings and byte-order-mark state; `AssignmentValueOwnershipTest.cs` carries a UTF-8 byte-order mark today, so the files split out of it should carry one too.
- Build and run the filter above; report the before and after pass counts and wall-clock, and whether the class names changed which suite part the cases land in.
