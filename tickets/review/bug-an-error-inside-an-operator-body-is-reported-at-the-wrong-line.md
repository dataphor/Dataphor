description: When something fails inside an operator, the error named the wrong line of the file, and after a change of user rights the debugger's breakpoints in that operator stopped at the wrong place. Both now name the place a person would look at; check that they do.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Language/Language.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Schema/Operator.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Debug/DebugLocator.cs, src/engine/DAE/Debug/SourceUtility.cs, src/engine/DAE/Runtime/Program.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorPositions.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/DebugBreakpoints.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorSource.d4, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/ErrorSourceWindowTest.cs, tests/DAE.Server.Tests/RuntimeErrorSourceTest.cs, docs/architecture/how-an-error-is-reported/the-source-text.md, docs/architecture/sessions-processes-plans.md, docs/migration-notes/d4-language/what-an-error-carries.md
repro: verified
----
# The position of an error, and of a breakpoint, inside an operator body

In the 4.0 release cut. The gardener's condition (2026-12-24): the debugger's breakpoints and the error position must both be right afterwards.

## The rule now

A plan node (one step of a compiled statement) keeps its position relative to the text it was compiled from. For a node of an operator body that text is the operator's own declaration, line 1 being the `create operator` line. The operator's locator says where that declaration starts in its document, and `DebugLocator(DebugLocator, int, int)` adds the two. Lines and columns both count from 1.

## What changed

- `LineInfo.RelativeTo(offset)` is the one place the subtraction is done. `PlanNode.SetLineInfo` and `OperatorBlock.SetLineInfo` call it. A position of -1 stays -1, separately for the start and the end.
- `PlanNode.SetStartPosition` is new, and the two fallbacks in `Compiler` (`CompileStatement` and the end of `InternalCompileExpression`) use it instead of storing the parse tree's absolute line. It leaves the end at -1, so an expression spanning several lines is reported where it starts.
- `Plan.PushCreationObject(Schema.Object)` inherits the offset in force instead of pushing zero.
- `Compiler.RecompileOperator` parses the operator's whole `SourceText` instead of its body alone. `Parser.ParseOperatorDeclaration` has no caller now and was left because it is public.
- The `DebugLocator` constructor no longer loses one from every column, and moves the column only on line 1 of the text.
- An error raised inside an operator carries a window of source instead of the whole declaration: the operator's first line, a line of `...` where lines are left out, then the failing line with up to two either side, numbered as the document is (`SourceUtility.CopyDeclarationContext`). `Program.GetSourceContext` takes the error as a second argument and places the window by the position the error reports. It falls back to the whole declaration, unnumbered, where that position is in another document, is not a line of this text, or is exactly the start of the declaration, which is where a node with no line is put.

## Measured, 2026-12-24

With `dataphor d4 run --in-process`, before (a copy of the build at `a7950529`'s engine) and after. All 13 positions in `ErrorPositions` were wrong before and all are right after.

- The breakpoint case fails on the old engine in a way a check of the line alone would miss: the program did stop at the breakpoint's line, but on the next statement (`LTotal` was 8, not 7). The new case therefore checks the value too.
- After a restart, with the operators loaded from the catalog store, four of the positions were run again and came back the same.
- An operator translated into an application transaction, the other route to a recompile, reports 5:3 for a failure at 5:3 (5:2 before), with a window numbered to match.
- The debugger's call stack reported the right line before and after, for a program stopped by break on exception.

## Tests

| Test | What it verifies |
|---|---|
| `ErrorPositions` (new coverage script) | Line and column for each case of the original table, plus a later line of an operator declared part-way along a line, and three operators compiled again after `GrantRightToUser` |
| `DebugBreakpoints` (one case added, none changed) | A breakpoint stops at its own statement after a change of the owner's rights |
| `ErrorSource` (one case added, none changed) | The window is cut at the reported position, not at the statement running when the source is filled in, and its number matches the message |
| `ErrorSourceWindowTest.TheWindowInADeclaration` (5 cases) | The boundaries of the new window, including a line outside the declaration |

`RuntimeErrorSourceTest` changed only in its comments.

Filters run, all passing with exit code 0:

- `Name=DebugBreakpoints|Name=DebugStepping|Name=DebugLibrary`
- `Name=ErrorPositions|Name=ErrorLocations|Name=ErrorSource|Name=OperatorSourceText`
- `Name=AggregateOperators|Name=SecurityLibrary|FullyQualifiedName~ErrorLocationTest|FullyQualifiedName~ErrorSourceWindowTest`
- `FullyQualifiedName~RuntimeErrorSourceTest|FullyQualifiedName~LoadedOperatorSourceTest|FullyQualifiedName~CompileErrorSourceClientTest`
- `Name=ApplicationTransactions|Name=RemoteATOperatorEvaluation|Name=OperatorText|Name=Operators|Name=Security`
- `FullyQualifiedName~.ApplicationTransactionTest|FullyQualifiedName~DebuggerSessionTest|FullyQualifiedName~GrantInOperatorReloadTest`
- `FullyQualifiedName~ParserRoundTripCorpusTest|FullyQualifiedName~MetadataTagNameTest` (19 skipped)
- `tests/UI.Tests`: `FullyQualifiedName~DebuggerPauseWaitTest`

`Dataphor.slnx` builds with no error. The size, link, quoted-source, path and migration-note checks pass.

## Known gaps, for the reviewer

- **A failure inside a view is still not placed.** A view's nodes have no line, so an error in one is reported at the start of the operator that reads the view, or at line 1 of a script. It was so before. Added to `bug-an-error-in-a-table-constraint-is-reported-in-the-wrong-file`, which owns that code.
- **An aggregate operator after a change of rights** still crashes the server; `bug-calling-an-aggregate-operator-after-a-rights-change-ends-the-server` is next and waits on this ticket.
- **The bodies of a scalar type's accessors and selectors** were not measured. They get an `operator:` locator with no line and no kept text, so their positions are lines of the script that created the type, as before.
- **No client was driven by hand.** The development environment was read, not run: it subtracts one from a column it is given and sends -1 for a breakpoint's column, so it should place the caret on the right character now where it was one to the left.
- `docs/architecture/sessions-processes-plans.md` is at 1,495 of its 1,500 words. The next addition has to split it.
