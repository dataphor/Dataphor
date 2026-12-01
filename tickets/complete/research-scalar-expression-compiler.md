description: Built and reviewed a switched-off prototype that turns small arithmetic and comparison expressions in a query plan into compiled .NET code, and fixed the one real defect the review found: it was also compiling expressions that a back-end database was going to run itself.
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
files: src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs, src/engine/DAE/Compiling/Visitors/CompileScalarExpressionVisitor.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/DAE.csproj, tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs, tests/DAE.Server.Tests/CoverageScripts.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, docs/precompilation-research.md
----
## What landed

A prototype, switched off by default, that replaces an eligible scalar expression subtree in a query plan with one plan node holding a delegate compiled from `System.Linq.Expressions` (`ticket(implement): research-scalar-expression-compiler`). Nothing in the product turns it on; one of the outcomes `research-expression-compilation-spike` may choose is to revert it, so it is two new files, one gated call and two project-file lines.

| File | What |
|---|---|
| `src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs` | New, `internal sealed`. The wrapper node, the switch, the compiled-subtree count, the eligibility table and the expression-tree emitter. |
| `src/engine/DAE/Compiling/Visitors/CompileScalarExpressionVisitor.cs` | New, `internal`. The fifth visitor. |
| `src/engine/DAE/Compiling/Compiler.cs` | One gated `BindingTraversal` call after `DetermineAccessPathVisitor`, inside the existing `!plan.IsEngine` block. Nothing else. |
| `tests/DAE.Server.Tests/CompiledScalarExpressionTest.cs` | New. The equivalence fixture: 15 cases, about 41 s. |
| `tests/DAE.Server.Tests/CoverageScripts.cs` | Minimal refactor so the new fixture reuses the template-and-copy machinery instead of copying it: `BuildTemplateInstance`, `Execute` and `RunScript` are now static and take the template. No behaviour change. |
| `docs/precompilation-research.md` | Added in review: one paragraph in the introduction recording that the prototype exists, that it is off unless `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS` is set, and that reverting it is one of the recommendation's options. |

The wrapper keeps the original subtree as its `Nodes[0]`, so statement emission, the plan-XML writers, `BindingTraversal` and `BindToProcess` all reach the real nodes; `InternalExecute` ignores the child and calls the delegate.

## What it compiles, measured

Debug, in-process, one slow development laptop. Measured by the implement stage on 2026-12-01 and **re-measured unchanged after the review's fix**, which is itself a result: the corpus holds no eligible expression under a node a device executes, which is why the implement stage's own runs could not have caught the defect below.

| Script | Subtrees compiled |
|---|---|
| `ScanTable` | 520 |
| `ApplicationTransactions` | 92 |
| `NodeOptimization` | 27 |
| `_3VLProofs` | 22 |
| `IntegerLibrary` | 19 |
| `BooleanLibrary` | 5 |
| `Operators` | 4 |
| `Tables` | 4 |
| `Views` | 1 |
| `Conditionals`, `Exceptions`, `NilLibrary` | 0 |
| **total** | **694** |
| the nil case | 17 with the switch on, 0 with it off |
| the device-support case | 0 under a device-supported restriction, 1 for the same shape the engine restricts itself |

**Is the set of sixteen enough?** For a realistic restriction predicate, yes — `ScanTable`'s 520 is the evidence. But it is narrow in practice, and the zeros say why: a cast, a conversion, a string or decimal comparison, an `IsNil`, an `if` expression and `div`, `mod` or `/` all end a subtree. `Conditionals` is entirely `if`/`case` over strings. If anyone ever decides to ship this, the first things to widen are the conversion nodes — so that a cast does not end a subtree — and the `Long`, `Decimal` and `String` comparison families.

## Review findings

**Read first, then the handoff.** The implement diff (`ticket(implement): research-scalar-expression-compiler`) was read against the four files the emitter mirrors — `ImperativeNodes.cs`, `ComparisonNodes.cs`, `ArithmeticNodes.cs`, `BooleanNodes.cs` — and against `PlanNode.cs`, `InstructionNode.cs`, `RestrictNode.cs`, `DetermineDeviceVisitor.cs`, `Device.cs`, `MemoryDevice.cs`, `CatalogDevice.cs`, `ServerCatalogDevice.cs`, `Plan.cs` and `Program.cs`.

### One defect, fixed here, with its reproduction

**The condition of a device-supported restriction was being compiled.** `DeviceSupported` is set **per node**: a `RestrictNode` the catalog device or an SQL device will execute is marked, but its own condition subtree is not, so `IsCompilable`'s per-node `DeviceSupported` check did not stop the visitor from replacing it. Two consequences, and the handoff's reading of the second ("slower, not wrong") is wrong:

- The compilation is pure waste. The device executes that whole subtree, so the plan nodes under it are never executed; the delegate is built at prepare time and never called.
- Worse, the device's own translation type-tests those children — `restrictNode.Nodes[1] is InstructionNodeBase` in `ServerCatalogDevice.TranslateRestrictNode`, and the two sargability sites in `RestrictNode` — and a wrapper is not one. The handoff assumed re-translation can only happen at compile time. It cannot: `Program.EnsurePrepared` re-prepares a device node at **execution** time whenever its `DeviceNode` is null, which is exactly what `DetermineDeviceVisitor` does to the subnodes of a device-supported node (`ClearDeviceSubNodes`, to save memory on large applications). On that path the translation reports the node unsupported, `Device.Prepare` leaves `DeviceNode` null, and `EnsurePrepared` **ignores the unsupported result** — leaving the node to be executed by the device with a null device plan.

Fixed in `CompileScalarExpressionVisitor`: the depth counter that already skips everything below a wrapper now also skips everything below a device-supported node, with the reasoning at the site. `IsCompilable`'s per-node check is kept as the half that holds if `TryCompile` is ever called from elsewhere, and its comment now says so rather than repeating the rationale.

Reproduced, at the lowest layer that shows it: `select Objects where ID > 0` — `System.Objects` is a catalog store table, so the catalog device translates that restriction into SQL — compiles **1** subtree without the fix and **0** with it, while the same shape over a table the engine restricts itself compiles 1 either way. That pair is the new test case; the engine-side arm is what stops the device-side zero from being vacuous. Confirmed by building without the guard, watching the case fail, and restoring it.

Nothing in the corpus covers this. `NodeOptimization` is the one script that asserts device support and it asserts it only for orderings, which hold no scalar expression under them at all; every device-supported restriction in the corpus compares strings, which the set excludes. That is why the measured counts do not move.

### One claim corrected, no case owed

**The locator coarsening is not observable with the current sixteen, and excluding division buys no locator back.** The handoff left this as its open gap and asked whether a case is owed. Read against `PlanNode.Execute`'s exception handler: the only error any of the sixteen can raise is an overflow from the three checked arithmetic nodes, and an `OverflowException` is an `ArithmeticException`, which that handler turns into a `DataphorException` of `User` severity carrying the framework message and **no locator at all**; every enclosing frame then passes a `User`-severity `DataphorException` through untouched. So the reported location is the same in both arms — there is nothing to assert. A divide by zero is an `ArithmeticException` too, so the stated reason for excluding division, `div` and `mod` does not hold either; they are simply the narrowest thing to widen first.

The coarsening is real as a cost of the *approach*: `Program.GetLocation` reads the **caught** node's `Line` and `LinePos`, and with a wrapper in the way that node is the wrapper. It becomes observable the moment the set widens to a node that raises a `RuntimeException`, a `CompilerException` or a `NullReferenceException`, which are the three branches of that handler that call `GetLocation`. Both the class remarks and the eligibility-set remark now say this, and say that widening the set owes a differential case on an error's reported line. No ticket: the condition is a widening that has not happened and may never.

This also settles the handoff's worry about `Exceptions` and `ReproContextError` carrying no subtree count. They were never going to show the coarsening, so the missing count costs nothing here. `DebugStepping`, `DebugBreakpoints`, `DebugLibrary` and `RemoteATOperatorEvaluation` pass with the switch on, which is the claim that matters for those four — no stepping point removed, and the application-transaction path still works.

### Tests: two cut, one added, the fixture's own prose corrected

- **Cut `ScalarAllocation` and `RowAllocation`.** Both are four-line files holding only comments. Running them with the prototype on asserted nothing, compiled nothing, and cost a server start each. The handoff conceded they are not the ownership guards the ticket called them. The suite's real guards are C# fixtures, which cannot be driven from this fixture because the switch is process-wide; they were run with the switch set instead (65 cases, below) and the fixture's remarks now say so and name them.
- **Added `NothingUnderADeviceSupportedNodeIsCompiled`** — the reproduction of the defect above. One case, one server, four short scripts on it.
- **Corrected the fixture's remarks.** They claimed `Conditionals` is one of "the operators the prototype compiles" and that `NilLibrary` covers nil; both compile 0. The paragraph now separates the scripts that are evidence about the compiled path from the three kept for the weaker claim that a switched-on prepare does not break a script built almost entirely of excluded nodes.
- **Kept `SomethingWasCompiled`.** It looks like a test of the test, and it is: it is the one guard that stops the twelve script cases from passing vacuously, and it starts no server.
- Nothing else added. No wiring, getter or registration is tested and no module this repository owns is mocked.

### Checked and found sound

- **The emitter against the four files it mirrors.** All thirteen operations and three leaves match, including the details that are easy to get wrong: `IntegerNegateNode` is unchecked where the other three arithmetic nodes are `checked`, and `Expression.Negate`/`AddChecked` match; the Boolean nodes call `BooleanUtility` rather than `AndAlso`/`OrElse`, which would both skip an evaluation D4 does not skip and get nil wrong; and the `OrElse` in the binary nil test short-circuits only the *test*, after both arguments have been evaluated in order, which is what `BinaryInstructionNode` does.
- **`PreOrderVisit` and the depth counter.** Post-order genuinely cannot work, for the reason given. The counter is balanced because `PlanNode.BindingTraversal` calls both hooks for the same node and nothing in the pass changes a node's type or its `DeviceSupported`.
- **The missing parameterless constructor.** `PlanNode.Clone()` has no live top-level caller anywhere in `src/`, `libraries/` or `tests/` — the five `.Clone()` sites on plan nodes are all inside an `InternalClone` override, reachable only from `Clone()` itself. So `Activator.CreateInstance` cannot reach this type. The implementer's claim holds.
- **Value ownership.** A compiled subtree skips the `CleanupOperand` call the arity subclasses make per operand, and the set is safe only because of what its values are: `DataValue.DisposeValue` and `CopyValue` both fall through to a no-op on a boxed `int` or `bool`, and no operand of the sixteen is declared `var`, whose cleanup is a write-back to the caller's slot. Neither fact is checked in code, because an operator's signature belongs to the registered operator rather than to the node class. A `NOTE:` at the eligibility site now says what a widening has to check — `Operator.Signature`'s modifiers, and the cleanup itself for any type whose values are not boxed primitives.
- **The `InternalBeforeExecute` reflection.** `Type.GetMethod` with `NonPublic` does return a protected declaration inherited from a base class, so a type whose *base* overrode the hook is excluded too. Conservative in the right direction.
- **Reading `ValueNode.Value`, `Location` and `ByReference` per execution rather than capturing them** (the handoff's fourth question): right, and not only for cost. The leaves' `Location` is re-resolved by `StackReferenceNode.InternalBindingTraversal` during *this very pass* — the traversal descends through the wrapper into the subtree it kept, inside the parent's symbol scope — so capturing at emit time would capture a value from before that resolution. It is also the concrete reason keeping `Nodes[0]` is load-bearing rather than merely tidy. No change.
- **No `BindingTraversal` runs after the compile pass.** The only call sites are the five passes in `Compiler.OptimizeNode` and the recursive helpers inside the node classes.
- **The wrapper and the subtree root both push the same type context** during a later traversal (`PlanNode.BindingTraversal` pushes when `_dataType != null`). Balanced, nested, and `_typeStack.Peek()` is unchanged, so harmless.
- **`plan.IsEngine` plans compile nothing**, inherited from `OptimizeNode`'s existing gate. The next ticket should not read a missing measurement there as a bug.
- **A cached plan keeps whichever arm prepared it**, because the switch is read at prepare time. Documented, not fixed; a benchmark must flip the switch before the plans it measures are prepared.
- **`ShouldEmitIL` is still inert**, which is the point: it is a compatibility surface in four places and a session that sets it must keep getting no behaviour change.
- One cosmetic inaccuracy in the handoff, not worth a code change: the wrapper's plan-XML `Category` is `Unknown` (`PlanNode`'s default is that literal), not "the `PlanNode` default category" reading as something nicer, and the subtree root it stands in for reported `Instruction`. Visible only in plan XML, only with the switch on.

### Tripwires parked

- **`NOTE:` at `ColumnBindingCache`** — the hoisted column-index memo holds one entry matched by reference, so it pays only where the row type arriving at a site is the same instance row after row. It is for a scan (`Schema.TableType.RowType` caches its row type), but a site fed rows whose type is built per row would miss every time and cost an allocation on top of the lookup it was meant to remove, making the compiled arm *slower* there. The hit rate is unmeasured. `research-expression-compilation-spike` must measure it before attributing any gain to the hoist.
- **`NOTE:` on the class, accepted-tradeoff form** — `docs/architecture/sessions-processes-plans.md` says execution is interpretation with no IL generation. Left as it is: that page describes the shipped engine, `System.Linq.Expressions` emits IL only with this switch on, nothing in the product sets it, and the page is 9 words under its 1,500-word cap (re-measured), so a sentence there would mean splitting a page for text the next ticket may delete. `docs/precompilation-research.md` now carries the pointer instead, which is the page that owns the subject. Revisit condition stated: if the prototype is ever on by default.
- The implement stage's `NOTE:` on `Enabled` (a switched-off process still pays this class's static initialization once at its first prepare) stands as written.

### Not filed

No tickets. The one defect was local and is fixed with its reproduction; the locator question resolved into a corrected claim rather than work; everything else is either sound or a tripwire whose condition has not tripped. No finding served a current-release anchor that this pass could not close, and none named a class-level invariant beyond the device-support guard, which is now in the code.

No accepted-tradeoff `NOTE:` at any site this pass touched had a revisit condition that has tripped.

## What was run

`dotnet build Dataphor.slnx` — 0 errors, and no warning in any file this ticket touches. Then, each in the foreground:

| Arm | Filter | Result |
|---|---|---|
| prototype on, inside the fixture | `--filter "FullyQualifiedName~CompiledScalarExpressionTest"` | 15 cases: 14 passed, 1 skipped (`Exceptions`, the recorded known failure, reported as Skipped the way `CoverageScripts` reports one). 41 s |
| off (control) | `--filter "Name=NodeOptimization\|Name=Exceptions\|Name=ScalarAllocation\|Name=RowAllocation\|Name=DebugStepping\|Name=Conditionals\|Name=NilLibrary"` | 11 cases: 9 passed, 2 skipped. 32 s |
| on, via `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS=1` | `--filter "Name=DebugStepping\|Name=DebugBreakpoints\|Name=DebugLibrary\|Name=ReproContextError\|Name=RemoteATOperatorEvaluation"` | 5/5 passed. 17 s |
| on, via the same variable | `--filter "FullyQualifiedName~OwnershipTest\|FullyQualifiedName~ApplicationTransactionTest\|FullyQualifiedName~PreparedPlanRecompileTest\|FullyQualifiedName~CursorTest\|FullyQualifiedName~TableAssignmentEvaluationTest\|FullyQualifiedName~StreamBackedRepresentationWriteTest\|FullyQualifiedName~OperandOwnershipShapeTest"` | 66/66 passed. 27 s |
| off, the second coverage part | `-- "NUnit.Where=test =~ '…CoverageScripts\.(Script\.)?(?!Script$)[^A-Ra-r]'"` | 61 cases: 52 passed, 9 skipped. 3 m 09 s |

About 5 minutes and 40 seconds of test time in all, inside the review stage's budget. The ownership run is there because `ScalarAllocation` and `RowAllocation` assert nothing: `AssignmentValueOwnershipTest`, `ContainerValueOwnershipTest`, `BufferedOperatorColumnOwnershipTest`, `OperandOwnershipShapeTest` and `StreamBackedRepresentationWriteTest` are the suite's real guards, and they pass with the prototype on. The last arm is the ring the review added: it is the half of the coverage corpus the new fixture never touches, and it is the broad check on the refactored shared harness — `ServerLink` is in it, which is the one branch of `CoverageScripts.Execute` (the linked second server) that no other filter here reaches. The five-part run was not needed: the compile pass is behind `if (CompiledScalarNode.Enabled)`, so with the default every plan takes the same path it took before but for one boolean read, and CI runs the whole suite on the push.

No pre-existing failure surfaced, and `tickets/.pre-existing-error.md` was not written. `DebugStepping` passed in both arms, so there was no sighting of its known CI intermittency.

## Documentation gates

- `python tools/docs-migration-notes/check_notes.py` — 243 entries on 18 pages, 0 errors. **No migration note is owed**, re-verified: both new types are `internal`, `Compiler.OptimizeNode` keeps its signature, and nothing touches a file format, catalog column, wire contract, error code, assembly name, D4 class name, operator signature or default port. With the switch off nothing behaves differently.
- `python tools/docs-size-check/check_size.py` — 42 files, 0 over the limit. No `docs/architecture/` page was edited; `docs/precompilation-research.md` is not in a gated set.
- `python tools/docs-link-check/check_links.py` — 543 files, 3,970 links, 0 errors.

## For `research-expression-compilation-spike`

Four things this stage hands over beyond the numbers above.

- **Separate the hoist from the dispatch saving, and measure the memo's hit rate while doing it.** The ticket already asks for the first; the `NOTE:` at `ColumnBindingCache` says why the second belongs with it. `Columns.IndexOf(string)` takes `lock (this)` on the column list *and* allocates a `List<string>` for its ambiguity report, per row, so the hoist removes a lock and an allocation as well as a name match — but only where the memo hits.
- **The prototype is unreachable from outside the `DAE` assembly without reflection.** That is the implement ticket's own instruction — keep the node internal, treat an outside need as a finding — and it holds: the fixture reads `Enabled` and `CompiledSubtreeCount` through a guarded reflection accessor, and the benchmark will have to do the same or run in-process with `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS` set. Worth saying plainly in the report, because it bears on what shipping this would cost.
- **The report's cost list should say that nothing under a device-supported node is compiled**, and that this is a correctness condition rather than a tuning choice — it is the one thing this review had to fix, and it is the seam where a second evaluation path collides with device translation. A reader weighing "a second evaluation path that every future change has to keep correct" should see a worked example of that cost.
- **The locator cost is a cost of widening, not of the prototype as it stands** — state it that way rather than as a present behaviour change, with the handler reading above as the reason.

## Cost to the suite

The fixture adds about 41 s to the `C` fixture part of the agent split in the root `AGENTS.md` ("Agents run the suite in parts", part 3), which was last measured at about 4 minutes. That stays inside the ~6-minute threshold at which that document says to split a part, and its next cut is already chosen — but it is a real addition and worth noting if part 3 is measured again.
