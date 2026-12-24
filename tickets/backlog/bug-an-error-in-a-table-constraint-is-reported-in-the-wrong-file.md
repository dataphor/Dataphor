description: When the rule attached to a table fails with an error of its own, the error points into whichever script or operator was changing the table, at a line number that belongs to the file the table was created in.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Schema/Constraint.cs, src/engine/DAE/Runtime/Program.cs, src/engine/DAE/Compiling/Compiler.cs
repro: verified
severity: wrong-result
likelihood: unusual
tradeoffs: The message is right and the error above it names the constraint and its table, so a person can already find the rule; fixing the position means recording where each constraint was written, which the catalog does not store today.
----
## What happens

A constraint on a table is an expression with a position in the script that created the table. When evaluating it raises an error, as opposed to the constraint simply being false, the error takes its *line* from that script and its *file* from whatever is running at the time.

Measured 2026-12-24 at `523b0f46`. A table is created with a constraint whose expression, `ToByte(V) >= ToByte(0)`, is on line 6. An operator declared on line 9 of the same file inserts a row with `V` = 300, on line 11:

> ` The value (300) is outside the range of System.Byte values (file:...@14:2)`

14 is 9 + 6 - 1: the operator's declaration line plus the constraint's line. The same insert from an operator declared on line 13 reports 18. An insert made directly by the script that created the table reports line 6, which is right. The error above it, *Exceptions occurred while attempting to validate row constraint "PSmall" defined on table "General.PTable"*, carries the line of the insert and is right in every case.

## Where it comes from

`Program.GetLocation` pairs the failing node's line with the locator of the innermost stack window that has one. An operator call pushes a window carrying the operator's locator. Evaluating a constraint pushes none, so its nodes are placed against the caller's text. The site is the constraint validation in `src/engine/DAE/Schema/Constraint.cs` (`RowConstraint`, about line 480), which executes the node with no locator of its own; the constraint also needs somewhere to keep that locator.

Column defaults and other expressions stored with a table may behave the same way. That is not measured.

## What is expected

The error names the document the constraint was written in and its line there. Where that is not known, it gives no line rather than a line of another file.

## A second case: a view

An error inside a view has no line at all, because a view is compiled from an expression the engine wrote back out rather than from the text its author typed. `Program.GetLocation` then reports the start of whatever text is running. Measured 2026-12-24, after the operator-body fix: `create view PV PT add { ToByte(V) B }` over a row with `V` = 300, read on line 27 by an operator declared on line 22, is reported at 22:1, the `create operator` line. The same view read directly by a script is reported at 1:1 whichever line reads it. It was the same line before that fix.

The nearest useful answer without storing the view's own position is the line of the statement or expression that reads the view: leave the error unplaced where the failing node has no line, so that the first enclosing node that has one places it.

## Related

`bug-an-error-inside-an-operator-body-is-reported-at-the-wrong-line` corrects positions inside operator bodies and does not change this one. A trial of that fix gave the same line, 14, for the case above. It also makes an error show the operator's lines around the reported position, so for this case those lines will not contain the failure.
