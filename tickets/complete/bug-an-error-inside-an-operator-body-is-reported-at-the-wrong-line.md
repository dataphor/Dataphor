description: When something fails inside an operator, the error named the wrong line of the file, and after a change of user rights the debugger's breakpoints in that operator stopped at the wrong place. Both now name the place a person would look at.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Language/Language.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Schema/Operator.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/DAEException.cs, src/engine/DAE/Debug/DebugLocator.cs, src/engine/DAE/Debug/SourceUtility.cs, src/engine/DAE/Runtime/Program.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorPositions.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/DebugBreakpoints.d4, tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorSource.d4, tests/DAE.Server.Tests/ErrorLocationTest.cs, tests/DAE.Server.Tests/ErrorSourceWindowTest.cs, docs/migration-notes/d4-language/what-an-error-carries.md
repro: verified
----
# The position of an error, and of a breakpoint, inside an operator body

## The rule

A plan node (one step of a compiled statement) keeps its position relative to the text it was compiled from. For a node of an operator body that text is the operator's own declaration, line 1 being the `create operator` line. `LineInfo.RelativeTo` does the subtraction when the node is given its position, and the constructor `DebugLocator(DebugLocator, int, int)` adds back where the text starts in its document. Lines and columns count from 1, and the column moves only on the text's first line.

## What was done

- Every node of an operator body gets its position through that subtraction, including the two fallbacks in `Compiler` that stored the line of the whole script and so had the declaration's line counted twice.
- An operator compiled again after a change of its owner's rights is parsed from its whole declaration, so its lines, and the breakpoints on them, no longer come out short.
- No column is one too small any more.
- An error raised inside an operator carries the operator's first line and the lines round the failure, numbered as the document is, instead of the whole declaration.
- From the review: positions are also right in a script that starts part-way along a line of its document (below).

The tests are the coverage scripts `ErrorPositions`, `DebugBreakpoints` and `ErrorSource`, and the fixtures `ErrorSourceWindowTest` and `ErrorLocationTest`. The migration note is in `docs/migration-notes/d4-language/what-an-error-carries.md`.

## Review findings

**Checked.** The diff of `ticket(implement): bug-an-error-inside-an-operator-body-is-reported-at-the-wrong-line`; every caller of `PushCreationObject`, `SetLineInfo`, `CompilingOffset`, `SetLocator` and the `DebugLocator` constructors; every place that sets a node's line directly; the readers of a line or column in the debugger, the development environment and the command-line tools; the loaded-from-catalog and application-transaction routes to a recompile; line endings and byte-order marks of the edited files; the architecture pages and the migration note.

**Found and fixed here (minor).** The development environment runs a selection with a locator naming where the selection starts, which can be part-way along a line. Two columns were wrong there, both reproduced first with a script starting at line 10, column 5:

- A run-time error on the first line of an operator declared on the selection's first line was reported at 10:57 instead of 10:61. `Compiler.ProcessSourceContext` dropped the selection's column when it built the operator's locator. Both versions of it, ordinary and aggregate, now use the shared constructor.
- A compile error on a later line of the selection was reported at 11:13 instead of 11:9. `LocatedExceptionExtensions.SetLocator` added the selection's column on every line. It uses the same constructor now. An error that has no line stays without one, where it used to be given a line computed from -1.

`ErrorLocationTest.AnErrorInAScriptThatStartsPartWayAlongALine` has four cases, of which these two failed before the fix. The migration note covers both.

**Simplified.** Two callers in `Compiler` copied the current offset by hand to pass to `PushCreationObject`; the one-argument form does that since this ticket, so they use it.

**Checked and not a defect.** `Debugger.GetCallStack` has its own copy of the rule that reports a failed node at its end, without the guard `Program.GetLocation` has for a node that has no end. With break on exception, eleven kinds of failing statement (insert, update, delete, raise, if, while, both forms of case, foreach, an assignment in try, a variable declaration) each reported the same position from both. No node a program can stop at was found without an end, so it is left as it is, and no comment was added.

**Major findings: none**, so no new ticket. The gaps the implement stage listed are already owned: a failure inside a view by `bug-an-error-in-a-table-constraint-is-reported-in-the-wrong-file`, and the aggregate operator crash by `bug-calling-an-aggregate-operator-after-a-rights-change-ends-the-server`.

**Tripwires: none.** Nothing found was conditional on a later change.

**Not checked.** The development environment was read, not driven by hand. The bodies of a scalar type's accessors and selectors were not measured by either stage. `Parser.ParseOperatorDeclaration` still has no caller and stays because it is public.

**Tests cut: none.** Each added case covers a different route to a wrong position or a boundary of the new window.

## What was run

`Dataphor.slnx` builds with no error. Position bookkeeping is in the path of every compiled script, so the whole suite was run once in its parts instead of a filtered set, up to four at a time, with the second coverage part cut in two at `S`. Every part exited 0 with no failure: 2,321 passed. The 176 skipped are the cases that need a database server or a data source, and those the coverage manifest or a corpus fixture records as not passing, among them the scripts under `legacy/`. The documentation size, link, quoted-source and migration-note checks pass. The path check found no path; its one finding was that it could not read the review ticket this one replaces, which is still tracked until the commit.
