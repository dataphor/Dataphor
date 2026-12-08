description: The single oversized test file that records how the engine decides who owns a value has been split into three files, one per rule it covers, with the parts they share in a common base. No test changed; the same thirty-five tests run and pass.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/AssignmentValueOwnershipTestBase.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipSlotTest.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipScopeTest.cs, tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs
difficulty: medium
----
## What landed

`tests/DAE.Server.Tests/AssignmentValueOwnershipTest.cs` (1,857 lines, 35 cases) is deleted and replaced by four files:

| File | Lines | Cases |
| --- | --- | --- |
| `AssignmentValueOwnershipTestBase.cs` | 91 | none - abstract, no `[TestFixture]` |
| `AssignmentValueOwnershipSlotTest.cs` | 402 | 7 |
| `AssignmentValueOwnershipOperandTest.cs` | 1,237 | 21 |
| `AssignmentValueOwnershipScopeTest.cs` | 216 | 7 |

The partition is the one the old class summary already named - a slot, a call's operands, a scope - and the cases are exactly the three lists the implement ticket gave. The base holds the two counts (`AssignmentCount`, `RowAssignmentCount`), the five helpers (`AssertForEachSeesBothRows`, `AssertShapeLeavesNoStreams`, `StreamsLeftBy`, `AssertScriptLeavesNoStreams`, `AssertRaisingScriptLeavesNoStreams`) and the `<remarks>` about `Diagnostics.StreamCount()` and about every raising case asserting on its error.

All four files carry a UTF-8 byte-order mark and CRLF line endings, as the original did.

## The move is mechanically guaranteed, the prose is not

Every member was moved by script and then compared, name by name, against the member of the same name in the deleted file. **42 of 42 members are byte-for-byte identical** apart from two deliberate changes, both in the base:

- the seven members that moved there went from `private` to `protected`, because three fixtures now inherit them and `InProcessTestFixture`'s own members are `protected`;
- `AssertForEachSeesBothRows`'s one-line doc said it "runs one of the loop forms above", and in the base nothing is above it - it now names the slot fixture's foreach cases instead.

Nothing else in any test body, doc comment or assertion differs. So a reviewer can spend all of their attention on the four new class summaries and skip re-reading the 1,900 lines of case bodies.

The three summaries are the only new prose. Each opens by stating its own rule, so a reader landing in one file needs neither of the others, and **all nine ticket slugs the old summary cited are preserved**, each in the summary whose sentences cite it:

- slot fixture: `bug-assigning-a-binary-variable-leaks-its-stream`, `bug-a-loop-variable-stays-borrowed-after-the-loop`
- operand fixture: `bug-an-operator-argument-is-released-by-the-wrong-owner`, `bug-a-var-parameter-written-in-the-body-can-release-a-callers-loop-value`, `bug-ifnil-leaks-the-value-it-copies`, `bug-row-equality-leaks-the-rows-it-compares`, `bug-an-argument-is-orphaned-when-a-later-one-raises`
- scope fixture: `bug-an-error-inside-a-block-leaks-its-binary-values`, `bug-a-cursor-copies-the-stack-and-never-gives-it-back`

The old summary is `git show 789c171b:tests/DAE.Server.Tests/AssignmentValueOwnershipTest.cs` if you want to read the three against it.

Where a case in one file is the limit of another file's rule there is one cross-reference sentence and no restatement: the slot summary points at the operand fixture for `AForEachOverAnOperandLeavesTheCallersValueAlone` and `AVarOperandGivenTheCallersLoopVariableLeavesTheLoopsValueAlone`, which carry the argument; the operand summary points back for the ordinary-assignment half; the scope summary names the other two. The head `NOTE:` asking for this split is gone, as the ticket said.

`AForEachOverACursorReleasesTheStackItCopied` - the fourth owner, a cursor - is in the scope fixture, and that fixture's summary says it is filed there rather than in a file of its own because it is one case about the stack and a fixture of one case would cost a server start to say the same thing.

## Three editorial judgement calls to check

These are the places a reviewer is most likely to disagree with, and the reason each was made:

**Two sentences of the old summary were tightened rather than transplanted, because as written they read as unconditional and contradicted the member doc comments they now sit beside.**

- *The var-operand copy.* The old summary said "such an operand is now copied for the call, so the callee's slot owns what it releases", two lines above `AnOperatorThatAssignsToAVarParameterReleasesTheValueItReplaces`, whose own doc says "a var parameter's slot is an alias of the caller's slot, not a copy". Both are true in their own scope: `InstructionNode.DetermineDataType` sets `ReferencesBorrowedSlot` only when the caller's symbol `IsBorrowed`, and the comment there says CallNode reads it "to copy the value rather than alias a slot whose value belongs to something else"; `CleanupOperand`'s var branch says the callee's slot is an alias. The summary now says "a var operand whose caller's slot is borrowed is now copied for the call". **No code was read any differently - check the sentence, not the behaviour.**
- *The in operand.* The summary's own new sentence about the three `AnOperatorThat…` cases says an in operand "is passed by value, so the slot holds a copy and it is the copy the write releases", which is what `CleanupOperand`'s in branch and its `NOTE:` state and what `AnOperatorThatAssignsToAnInParameterReleasesTheValueItReplaces` asserts.

**`AnOperatorWithAResultThatAssignsToAnInParameterLeavesTheCallersValueAlone` got a one-sentence description written from its body**, because the old summary covered it only inside a file-order range ("the cases from … through …") that the split dissolves. The sentence says what the test does: a function whose body writes one of its in operands, where the caller's variable has to come back unchanged and the copy must not be left behind. Nothing was invented about *why* the case exists; if you know, that is worth adding.

**`using System;` was dropped from the scope fixture only.** The scope cases use neither `String.Format` nor any other `System` type (the slot and operand fixtures use `String.Format`, the base uses neither). The base keeps only `using NUnit.Framework;`.

## What was deliberately not done

- **No `// Not [Parallelizable]:` comment on the three fixtures.** Many server-starting fixtures in this assembly carry one; the fixture being split carried none, and NUnit runs fixtures sequentially unless a fixture opts in, so nothing changed about the hazard. Adding three copies of a comment the original did not have looked like scope creep rather than a fix. If the convention is meant to be universal, that is a separate sweep over every fixture missing it, not this ticket.
- **No change to `AGENTS.md`.** The suite-part counts are unaffected (measured below).
- **No migration note and no architecture text.** The change is confined to test fixtures: nothing an application, a deployment script or a C# extension can see.

## Tripwire parked

A `NOTE:` at the head of `AssignmentValueOwnershipOperandTest.cs`: it is 1,237 lines and 21 cases, the largest of the three and the file a new operand-ownership case lands in. If it passes the roughly 1,500 lines at which the undivided fixture was split, the note names the next partition - the ownership decision at the call site, the two nodes that override `InternalExecute` and so sit outside that machinery (IfNil and row equality), and the error path. Knowledge, not a queued task; no ticket filed.

## Measured

| | before | after |
| --- | --- | --- |
| cases passing | 35 | 35 |
| wall clock, best of runs | 14.0 s (14.0, 15.1) | 12.3 s (12.3, 13.2, 13.7) |
| duration `dotnet test` reports | 0.7 s | 6 s |

Before measured on `modernization` at `789c171b` with the file intact; after on the same machine minutes later. **The two extra server starts cost nothing in wall clock** - the split run is, if anything, inside the noise on the faster side, because `InProcessTestFixture` starts its server with no libraries to copy. The figure that did move is the duration `dotnet test` prints, from 0.7 s to 6 s, with no corresponding change in real time; the mechanism was not chased down, so read the wall clock and not that line. A reviewer re-measuring should take best of two, per the variance caution in `AGENTS.md`.

Suite part unchanged, checked directly rather than reasoned about - all three class names still begin with `A`, so all 35 cases are inside the `[ABD-N]` fixture part:

```
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[ABD-N]' && class =~ 'AssignmentValueOwnership'"
```

35 passed. The abstract base reports no class, so it adds nothing to either part.

## Tests

**No test added and none owed.** This ticket moves tests; it adds no behaviour. The gate is that the same set of names runs and passes, which it does.

Build, then the ticket's own filter:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AssignmentValueOwnership"
```

35 passed, 0 failed. That filter catches all three fixtures and the base. Build is clean - 0 errors, and no warning names any of the four files.

### For review's one-ring-wider run

The diff touches test files only - no engine source, no build or test infrastructure - so no coverage script and no part command is warranted. The neighbouring ring is the other ownership fixtures and the fixture whose prose changed:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AssignmentValueOwnership|FullyQualifiedName~ContainerValueOwnershipTest|FullyQualifiedName~BufferedOperatorColumnOwnershipTest|FullyQualifiedName~OperandOwnershipShapeTest|FullyQualifiedName~StreamBackedRepresentationWriteTest|FullyQualifiedName~CompiledScalarExpressionTest"
```

`CompiledScalarExpressionTest` is in that set only because its class summary's list of ownership guards was repointed at the three new names (`CompiledScalarExpressionTest.cs:45`); nothing executable in it changed.

## One board edit made in passing

`tickets/implement/2-bug-a-cursor-loop-variable-stays-stale-once-written.md` named the deleted `AssignmentValueOwnershipTest.cs` in its `files:` header. It is repointed at `AssignmentValueOwnershipSlotTest.cs`, which is where its body already says its new case belongs ("the slot fixture that `split-the-assignment-ownership-fixture` produces"). Nothing else in that ticket was touched.
