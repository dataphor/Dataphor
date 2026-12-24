description: When an expression inside an operator fails, the error says it happened on a line that is past the end of the file it points at, so following the error leads nowhere.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Runtime/Program.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/DebugBreakpoints.d4
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: It is only the position in an error message, the message itself has always been right, and the fix moves the line number of every expression in every operator body at once - which the debugger's breakpoints, the development environment's error navigation and three coverage scripts are all calibrated against today - so a maintainer may well prefer a known-wrong number to a change that broad.
----
**Gardener, 2026-12-24:** In the 4.0 release cut. The debugger's breakpoints and the error position must both be right afterwards; check the coverage scripts the ticket names.

# The line an error inside an operator body is reported at overshoots

## What happens

Errors carry a source position - a file or document, a line and a column - and that is how a person finds the statement that failed. For an error raised by an *expression* inside an operator body the line is wrong, and wrong by a predictable amount: it is the line the operator was declared on, plus the line the expression is on, minus one. The further down the file the operator is declared, the further past the failing line - usually past the end of the file - the error points.

## Verified reproduction

Measured 2026-12-07 against `edf9804a` plus the change of `bug-a-runtime-error-inside-a-row-or-table-comparison-loses-its-message`, which the figures do not depend on, with `dataphor d4 run --in-process` over a copy of the runtime layout's `Libraries` folder.

A seventeen-line file. Eleven comment lines, then:

```d4
create operator PProbe2()		// line 12
begin
	var LByte := ToByte(300);	// line 14: the conversion that fails
end;

PProbe2();
```

> ` The value (300) is outside the range of System.Byte values (file:...t6.d4@25:14)`

Line 25 of a seventeen-line file. The right answer is 14. 25 is 12 + 14 - 1. The catalog agrees that the operator's declaration is on line 12 (`select Operators where OperatorName like '%PProbe2' over { Line }` returns 12), so the two are being added where only one of them belongs.

Moving the same operator to the top of the file makes the error right again - declared on line 1, failing on line 3, reported at line 3 - which is why this has gone unnoticed: every case where the declaration is the first line of its source text reports correctly, and so does every error raised outside an operator body.

## Where it comes from

Static reading, not measured in isolation. A plan node's position is set through `PlanNode.SetLineInfo` (`src/engine/DAE/Runtime.Instructions/PlanNode.cs:446`), which subtracts `Plan.CompilingOffset` - the position the operator's declaration starts at - so that a node in an operator body carries a position *relative to that declaration*. At run time the position is put back together with the operator's own locator, which carries the declaration's absolute line (`Program.GetLocation`), and the two halves meet.

Two places fill in a node's position without that subtraction, using the raw setters instead of `SetLineInfo`:

| Site | What it fills in |
|---|---|
| `Compiler.CompileStatement`, `src/engine/DAE/Compiling/Compiler.cs:1051` | a statement node that nothing else gave a position to |
| `Compiler.CompileExpression`, same file, line 11325 | an expression node that nothing else gave a position to |

Each is a fallback for a node whose position nothing else set, and most expression nodes are in that case - the compiler calls `SetLineInfo` explicitly for about fifty node kinds, almost all of them statements. So an expression node carries an absolute line, the locator carries the declaration's line, and the sum overshoots by one less than the declaration's line.

The statement half of the pair looks like the same defect, but statement nodes mostly get their position from an explicit `SetLineInfo` call before the fallback is reached, and `DebugBreakpoints` (a coverage script that sets a breakpoint by line inside an operator and asserts the debugger stops there) passes today - which it could not if statement positions inside an operator body were absolute. Whether any statement node reaches the fallback is unmeasured.

## Why this is not a one-line change

Changing those two fallbacks to `SetLineInfo` moves the reported line of every expression in every operator body in the product at once. Three things read those numbers and would have to be checked against the change rather than assumed:

- the debugger addresses a breakpoint by locator, line and position, and compares it against exactly these numbers for every breakable plan node (`Debugger.ShouldBreak`);
- the development environment navigates to an error's position when a script fails;
- the coverage scripts `DebugBreakpoints`, `DebugStepping` and `DebugLibrary` assert lines inside operators they create.

A fourth reader landed with `feat-errors-carry-the-source-they-came-from`, which attaches the source an error came from to the error. For an error inside an operator body it attaches the operator's whole declaration rather than the lines around the failure, precisely because of this defect: a node that went through `SetLineInfo` carries a line relative to the declaration, which would index the declaration's text directly, and a node that got its line from one of the two fallback sites carries an absolute one, so no single offset is right for every node kind. Fixing this makes that case windowable like every other, and the `NOTE:` at that call site says so.

There is also a question the fix has to answer rather than assume: whether the compiler should instead stop *adding* the declaration's line into the operator's locator, which is the other end of the same sum. The two are not equivalent - the locator's line is what tells the debugger where an operator's text begins in its document - so this wants deciding with the debugger's own use of it in view rather than from the error message alone.

## What a reader sees today

The message is right; only the position is wrong. So an error is still diagnosable by reading it, and a tool that follows the position lands in the wrong place or nowhere. What there is no case of is a *wrong* position that looks plausible: the overshoot is almost always past the end of the source, which reads as obviously broken rather than as misleading.

## Not the same as

`bug-a-runtime-error-inside-a-row-or-table-comparison-loses-its-message` (landed) lost the whole error, not its position, and at a different site - `Program.GetLocation` dereferencing a stack window with no locator. This was met while measuring that one and is independent of it: its coverage script `ErrorLocations` deliberately asserts that two errors on one line of an operator body are reported *at the same place as each other* rather than at a stated line, so it stays correct either way and does not have to be revisited when this is fixed.
