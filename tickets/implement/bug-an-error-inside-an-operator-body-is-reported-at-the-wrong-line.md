description: When something fails inside an operator, the error names the wrong line of the file, and after a change of user rights the debugger's breakpoints in that operator stop working too. Make both name the place a person would look at.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Schema/Operator.cs, src/engine/DAE/Language/Language.cs, src/engine/DAE/Debug/DebugLocator.cs, src/engine/DAE/Debug/SourceUtility.cs, src/engine/DAE/Runtime/Program.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/DebugBreakpoints.d4, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/RuntimeErrorSourceTest.cs, docs/architecture/how-an-error-is-reported/the-source-text.md, docs/architecture/sessions-processes-plans.md, docs/migration-notes/d4-language/what-an-error-carries.md
repro: verified
----
# The position of an error, and of a breakpoint, inside an operator body

In the 4.0 release cut. The gardener's condition (2026-12-24): the debugger's breakpoints and the error position must both be right afterwards.

## The rule to establish

A plan node carries the position of its *start* **relative to the text it was compiled from**. For a node of an operator body that text is the operator's own declaration, line 1 being the `create operator` line. The operator's locator carries where that declaration starts in its document. `DebugLocator(DebugLocator, int, int)` adds the two. `Plan.CompilingOffset` is what turns a script line into a relative one, so every place that gives a node a position has to go through it.

The other end of the sum stays as it is: the locator keeps the declaration's line. The debugger addresses breakpoints with it, the catalog publishes it as `Operators.Line`, and it is stored in the `DAE.Locator` tag.

## What is wrong: five causes, each measured

Measured 2026-12-24 at `523b0f46` with `dataphor d4 run --in-process`, before and after a trial fix in a copy of the tree. The `ToByte(300)` that fails is on the line in the first column.

| Case | Right | Today | Trial fix |
|---|---|---|---|
| plain expression in a body | 7:15 | 11:14 | 7:15 |
| expression inside `add { ... }` in a body | 12:9 | 20:8 | 12:9 |
| expression spanning three lines | 33:15 | 63:14 | 33:15 |
| operator written on one line | 38:47 | 75:46 | 38:47 |
| aggregation block of an aggregate operator | 46:15 | 84:14 | 46:15 |
| operator called by another operator | 55:22 | 107:21 | 55:22 |
| operator recompiled after `GrantRightToUser` | 65:15 | 63:14 | 65:15 |
| operator declared part-way along a line | 3:53 | 5:62 | 3:53 |
| script with no operator, expression spanning lines | 3:14 | 3:13 | 3:14 |

With the trial fix the same positions came back after a restart, when the operators are loaded from the catalog store.

1. **The two fallbacks store an absolute line.** `Compiler.CompileStatement` (about line 1065) and the end of `InternalCompileExpression` (about line 11668) assign `result.Line` and `result.LinePos` straight from the parse tree.
2. **A nested creation object loses the offset.** `Plan.PushCreationObject(Schema.Object)` pushes a zero offset. `ExtendNode` pushes one for every `add` column, so fixing the fallbacks alone would leave those expressions wrong. Two callers already pass `new LineInfo(plan.CompilingOffset)` by hand for this reason.
3. **A recompiled operator is relative to the wrong text.** `Compiler.RecompileOperator` parses `BodyText` on its own, so every line, statements included, is short by the lines between `create operator` and `begin`. It runs when the rights or roles of the operator's owner change (`ServerCatalogDeviceSession.MarkUserOperatorsForRecompile`) and for application-transaction operators. **This is the debugger half:** after `GrantRightToUser('System.CreateTable', 'Admin')` a breakpoint that was hit before is never hit.
4. **Every run-time column is one too small**, inside an operator or not. The `DebugLocator` constructor subtracts one from a 1-based column and never puts it back. Compile errors are 1-based, and the development environment treats both as 1-based.
5. **The first-line column adjustment tests the wrong line.** `PlanNode.SetLineInfo` and `OperatorBlock.SetLineInfo` compare the node's line with `CompilingOffset.Line`, which is one less than the declaration's line. The `DebugLocator` constructor compares the locator's absolute line with the node's relative one, where it should ask whether the relative line is 1.

## Shape of the fix

This is the trial fix, which built and passed the tests listed below.

- `LineInfo.RelativeTo(LineInfo offset)` in `Language.cs`: one place for the arithmetic. Subtract `offset.Line`; subtract `offset.LinePos` only where the line is `offset.Line + 1`; leave a line of -1 at -1, for the start and the end separately; a null offset changes nothing. `PlanNode.SetLineInfo` and `OperatorBlock.SetLineInfo` both become calls to it.
- `PlanNode.SetStartPosition(Plan, LineInfo)`, used by the two fallbacks: the same, but it leaves the end position at -1. **Do not call `SetLineInfo` from the fallbacks.** `Program.GetLocation(node, true)` reports a node's *end* line where it has one, so an expression spanning lines would start being reported at its last line, in scripts with no operator as well.
- `Plan.PushCreationObject(Schema.Object)` inherits the current offset: `new LineInfo(CompilingOffset)`, which is zero where there is none. The text being compiled does not change because an object is pushed. A view is safe: it is expanded from an emitted expression, whose nodes have no line and stay at -1.
- `RecompileOperator` parses `SourceText` whole as a `CreateOperatorStatement`, takes the signature and `Block.Block` from it, and keeps the emitted-statement branch for an operator with no text. No offset arithmetic is needed. Leave `Parser.ParseOperatorDeclaration` in place although nothing calls it then; it is public.
- The `DebugLocator` constructor: a locator line below 1 passes the node's position through unchanged; a node with no line gives the locator's own start; otherwise the line is `locator.Line + line - 1`, and the column is moved by `locator.LinePos - 1` only for line 1.

## The source text an error carries

`Program.GetSourceContext` attaches the operator's whole declaration, and the `NOTE:` there says to show the lines around the failure once positions are consistent. Do that now, with three constraints found by trying it:

- **Keep the declaration's first line above the window.** A window alone fails the third case of the coverage script `ErrorSource` and `RuntimeErrorSourceTest`, which both look for the `create operator` line, and it is useful: the locator names the document, not the operator. The trial printed the header line, a line of `...`, then the window, or the window alone where it already reaches line 1. Both tests then passed unedited.
- **Number the lines as the document does** (the operator locator's line plus the index), so that they agree with the position in the message.
- **Cut the window at the position the error reports, not at the node being executed.** For an error inside a cursor the context is filled by an enclosing frame, whose node is on a later line: the trial showed lines 4-8 for an error reported on line 3. Where the error's locator is the operator's, take its line less the operator locator's line. Where they differ, or the line falls outside the text, show the whole declaration as today. The trial did **not** do this part, so it needs checking.

## Not this ticket

- `bug-calling-an-aggregate-operator-after-a-rights-change-ends-the-server` (depends on this one): recompiling an aggregate operator crashes, so its positions cannot be checked here.
- `bug-an-error-in-a-table-constraint-is-reported-in-the-wrong-file` (backlog): a constraint's nodes run under the locator of whatever is executing. This change leaves its line as it was.

## What was run against the trial fix

`Name=` DebugBreakpoints, DebugStepping, DebugLibrary, ErrorLocations, ErrorSource, OperatorSourceText, AggregateOperators, SecurityLibrary, and `FullyQualifiedName~` ErrorLocationTest, RuntimeErrorSourceTest, ErrorSourceWindowTest, LoadedOperatorSourceTest, CompileErrorSourceClientTest. The only two failures were the header-line ones above, and both passed once the header was kept. The debugger's call stack reported the right line for both frames before and after.

## TODO

- Make the five changes under *Shape of the fix*.
- Window the operator source as described, and replace the `NOTE:` in `Program.GetSourceContext`, the remarks on `SourceUtility.CopySource`, and the remarks in `RuntimeErrorSourceTest` that name this ticket.
- Add a coverage script `ErrorPositions` with a manifest entry, asserting line **and** column for the cases in the table. Compute them from `Operators.Line` as `DebugBreakpoints` does, with the same `SetUseImplicitTransactions(false);` preamble. Include the recompiled operator.
- Add a case to `DebugBreakpoints`: the breakpoint is still hit after a `GrantRightToUser` to the operator's owner. Do not change its existing assertions.
- Update `the-source-text.md` (the operator bullet) and the locator paragraph of `sessions-processes-plans.md`, then run `python tools/docs-size-check/check_size.py`.
- Migration notes, in `d4-language/what-an-error-carries.md`: amend the row saying an operator error carries the whole declaration, and add one for the corrected lines and columns. It has to say that the `LinePos` reported by `Debug.GetProcesses` and `Debug.GetCallStack` is one higher, so a script passing an explicit column to `Debug.ToggleBreakpoint` must add one; -1 is unaffected, and is all the development environment sends. Run `python tools/docs-migration-notes/check_notes.py`.
- Build `Dataphor.slnx`, run the filters above plus `Name=ErrorPositions`, and name them in the handoff.
