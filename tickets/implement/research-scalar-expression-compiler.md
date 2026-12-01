description: Build a switched-off prototype that turns small arithmetic and comparison expressions in a query plan into compiled .NET code, and prove by running the existing test scripts that it gives exactly the same answers as today.
prereq: research-catalog-load-profile
architecture: docs/modernization-plan.md#ws14-research-compiled-catalog-and-precompilation
difficulty: hard
files: src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Runtime.Instructions/InstructionNode.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/ArithmeticNodes.cs, src/engine/DAE/Runtime.Instructions/ComparisonNodes.cs, src/engine/DAE/Runtime.Instructions/BooleanNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Compiling/Visitors/PlanNodeVisitor.cs, src/engine/DAE/Compiling/Visitors/DetermineAccessPathVisitor.cs, tests/DAE.Server.Tests/CoverageScripts.cs, tests/DAE.Server.Tests/CoverageManifest.cs
----
## What this is

The second of the three WS14 research tickets, and the one that writes code. It builds the prototype; `research-expression-compilation-spike` measures it and recommends what to do with it.

**This is a prototype, not a feature.** It is switched off by default, nothing in the product turns it on, and one of the three outcomes the final recommendation may choose is to revert it in a single commit. Write it so that is easy: one new file, one new visitor, one switch, and no change to any file format, catalog column, wire contract or public type.

### Why there is anything to compile

The engine executes a query by walking a tree of `PlanNode` objects and calling `Execute` on each. `PlanNode.Execute` (`src/engine/DAE/Runtime.Instructions/PlanNode.cs:680`) is a lot of work for one arithmetic operation: a breakability check that may yield to the debugger, an abort check, a virtual `InternalBeforeExecute`, a device-support check, a virtual dispatch to `InternalExecute`, and a `try`/`catch` that classifies and relocates any exception. A restriction predicate such as `X > 10 and Y <> Z` is five or six nodes, and every row of the scan pays all of that per node. The scale is already on record: `docs/perf-baseline.md` has the `Timing` coverage script, a ten-million-iteration counting loop, at about 17.8 seconds in Debug — roughly 1.8 microseconds for the handful of nodes one iteration walks.

WS14's judgement is that compiling such a subtree into one delegate is "the likeliest win" of the three ideas, and that it is independent of how the catalog is stored. This ticket builds enough of it to measure.

There is nothing to switch back on. The IL-emission path was removed before the 2008 open-source import; what is left is a session flag `ShouldEmitIL` that nothing reads, one commented-out `Optimize`/`OptimizeNode` pair at `src/engine/DAE/Compiling/Compiler.cs:782`, and one commented-out `EmitInstructionIL` body in `ArithmeticNodes.cs`. Read them for the shape the original had; do not try to revive them.

## The design

### The node

One new file, `src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs`, holding an `internal` class `CompiledScalarNode : PlanNode`. `internal`, deliberately: everything that builds or runs it (`Compiler`, the visitors, the instruction nodes) is in the same `DAE` assembly, so the prototype adds no public type that a custom C# extension could build against, and therefore needs no migration-notes entry. Keep it internal; if something outside the assembly turns out to need it, that is a finding for the report, not a reason to widen the type.

It holds a compiled `ExecuteDelegate` — the delegate type already declared, and used by nothing, at `PlanNode.cs:63` — and it keeps **the original subtree as its own `Nodes[0]`**. That is what makes the rest of the engine behave as before: `EmitStatement`, `Description`, the plan-XML writers, `BindingTraversal` and `BindToProcess` all walk through to the real nodes. `InternalExecute` ignores the child and calls the delegate.

### Where it is built

A fifth visitor, run from `Compiler.OptimizeNode` (`src/engine/DAE/Compiling/Compiler.cs:736`) **after** `DetermineAccessPathVisitor`. That position is the whole point: by then `DetermineDeviceVisitor` has decided which subtrees a device will execute, so the visitor can leave those alone. Running earlier would compile predicates that the SQL Server device was about to translate into SQL, which would be both slower and wrong.

`OptimizeNode` is already timed into `PlanStatistics.OptimizeTime` (`Compiler.cs:699`), so the delegate-compilation cost lands in an existing statistic with no new instrumentation — that is the number the next ticket needs for "what does this cost at prepare time".

`PlanNodeVisitor` has no node-replacing form in this build (`USEVISIT` is off, so `BindingTraversal` ignores a visitor's return value), so the visitor rewrites **a parent's `Nodes[i]`** in `PostOrderVisit` when child *i* is an eligible subtree root. Replace only the largest eligible subtree under each parent, and mark the wrapper so a later pass cannot wrap it again.

### What is eligible — a closed set of sixteen

Three leaves: `ValueNode`, `StackReferenceNode`, `StackColumnReferenceNode` (all in `ImperativeNodes.cs`).

Six integer comparisons from `ComparisonNodes.cs`: `IntegerEqualNode`, `IntegerNotEqualNode`, `IntegerLessNode`, `IntegerGreaterNode`, `IntegerInclusiveLessNode`, `IntegerInclusiveGreaterNode`.

Four integer arithmetic nodes from `ArithmeticNodes.cs`: `IntegerNegateNode`, `IntegerAdditionNode`, `IntegerSubtractionNode`, `IntegerMultiplicationNode`.

Three boolean nodes from `BooleanNodes.cs`: `BooleanNotNode`, `BooleanAndNode`, `BooleanOrNode`.

Anything else ends the subtree. **The set does not grow inside this ticket** — sixteen is enough to compile a realistic restriction predicate and an `extend` column expression, which is all the measurement needs, and every type added is another body to mirror exactly and another way to be subtly wrong.

Division, `div` and `mod` are left out on purpose, and the report should say so: they are the nodes that raise on a nil-free argument (divide by zero), and an error raised inside a compiled subtree gets a coarser locator (see below). Integer and Boolean only, also on purpose: their runtime values are boxed `long` and `bool` that own nothing, which keeps the prototype out of the value-ownership rules that `docs/architecture/value-lifetime.md` and `docs/architecture/operand-ownership.md` set out.

Three further conditions on every node in a candidate subtree, checked by the visitor:

- `DeviceSupported` is false. A subtree a device will execute is not ours.
- `IsBreakable` is false. A breakable node is a debugger stepping point, and `Execute` yields to the debugger at it; compiling one away would silently remove a breakpoint. Instruction nodes are not breakable by default (`InstructionNodeBase`'s constructor says why), but check rather than assume.
- The node has no `CleanupNodes` and no overridden `InternalBeforeExecute`. Neither applies to the sixteen; the check is what keeps that true if the set is ever widened.

### Mirror the bodies; do not reimplement the semantics

The expression tree must reproduce each node's `InternalExecute` **exactly**, with a comment at each site naming the node class it mirrors. Three things are easy to get wrong and must not be:

- **Nil is `null`, and it propagates.** Every one of the sixteen checks its arguments for `null` and returns `null` (the `NILPROPOGATION` define, on). A compiled form that lets a null reach an unboxing cast throws instead of returning nil.
- **`and` and `or` do not short-circuit.** `BooleanAndNode` and `BooleanOrNode` are `BinaryInstructionNode`s, so both arguments are evaluated before dispatch, and the result comes from `BooleanUtility.And`/`Or`, which implement three-valued logic. Call those same helpers; do not emit `AndAlso`/`OrElse`, which would both skip an evaluation and get nil wrong.
- **A stack read may copy.** `StackReferenceNode.InternalExecute` returns `program.Stack[Location]` when `ByReference` is set and `DataValue.CopyValue(program.ValueManager, program.Stack[Location])` when it is not. Emit the same call, not the bare slot read.

One honest optimization is available and worth taking, because it is a finding in itself: `StackColumnReferenceNode.InternalExecute` resolves its column by **name, on every execution** — `row.DataType.Columns.IndexOf(_resolvingIdentifier)`, because the `USECOLUMNLOCATIONBINDING` branch is compiled out. A compiled subtree can hoist that lookup out of the per-row path. Do it, and record in the handoff that part of any measured gain is this hoist rather than the dispatch saving, so the next ticket can separate the two.

### The switch

A single `internal static bool` on the prototype's own class, initialized once from the environment variable `DATAPHOR_COMPILE_SCALAR_EXPRESSIONS` and settable in-process so one benchmark run can measure both arms. Default off. An environment variable is this project's existing idiom for a switch that exists for measurement (`DATAPHOR_TEST_LOGGING`, `DATAPHOR_PERF_BASELINE`, `DATAPHOR_UPDATE_PERF_BASELINE`).

**Do not give `ShouldEmitIL` a meaning.** It is inert today but it is a compatibility surface in four places — a column of the `Sessions` table in `src/engine/DAE/Schema/SystemCatalog.d4:1448`, `SessionInfo`, `NativeSessionInfo`, and the update path in `ServerCatalogDeviceSession.cs:2680` — so a session that sets it gets no behaviour change now and must keep getting none. Whether the prototype ever earns a real setting is the owner's call, in the decision ticket the next ticket files.

Also expose a count of how many subtrees a plan compiled, readable in-process. Without it neither the equivalence fixture nor the benchmark can tell "the compiled path is correct" from "the compiled path never ran".

## Edge cases & interactions

- **A device-supported subtree must never be compiled.** This is the one failure that would change results rather than just timings, because a predicate the SQL Server device was going to translate would instead be evaluated row by row. *Verified by:* the visitor's position after `DetermineAccessPathVisitor`, the `DeviceSupported` check, and the `NodeOptimization` coverage script, whose `CheckSupported(...)` assertions are exactly this contract — run it with the switch on.
- **An error inside a compiled subtree gets a coarser locator.** `Execute`'s `catch` sets the locator from the node it is on, so today a failure inside a child reports the child's position; with the subtree compiled it reports the subtree root's. This is a real behaviour change, it is why division is excluded, and it is a **cost of the approach that the report must state** rather than a defect to paper over. *Verified by:* the `Exceptions` and `ReproContextError` coverage scripts with the switch on — they must still pass; if one depends on the finer locator, say so in the handoff and leave the script alone, because a coverage script's assertion is the record of correct behaviour and is never edited to make a run pass.
- **Nil, at every arity.** A nil argument to each of the sixteen must give what the interpreter gives. *Verified by:* the `NilLibrary` and `_3VLProofs` coverage scripts with the switch on.
- **The debugger.** A compiled subtree must contain no stepping point and must not change where execution stops. *Verified by:* the `IsBreakable` condition, and the `DebugStepping`, `DebugBreakpoints` and `DebugLibrary` coverage scripts with the switch on. `DebugStepping` has a known intermittency on CI (`bug-debugstepping-fails-intermittently-in-ci`): a failure there is that defect unless the switch-off run also fails, so run both arms before reporting anything.
- **Plan caching.** A cached plan is reused across sessions (`src/engine/DAE/Server/PlanCache.cs`), so a plan compiled with the switch on stays compiled while the switch is off, and the reverse. For the prototype that is acceptable and must be *documented*, not fixed: the switch is read at prepare time, so a process that flips it mid-run can serve a mixture. The benchmark must therefore flip the switch **before** the plans it measures are prepared, and the equivalence fixture gets a server per script, which it already does. *Verified by inspection,* and by the compiled-subtree count the fixture asserts.
- **Application transactions.** `OptimizeNode` runs `PrepareJoinApplicationTransactionVisitor` before the access-path pass; the new visitor runs after both and must not disturb what they built. *Verified by:* the `ApplicationTransactions` and `RemoteATOperatorEvaluation` coverage scripts with the switch on.
- **`plan.IsEngine`.** `OptimizeNode`'s whole body is gated on `!plan.IsEngine`, so engine-internal plans compile nothing. That is the right behaviour and the ticket inherits it; say so in the handoff so the next ticket does not read a missing measurement as a bug. *Verified by inspection.*
- **The plan the development environment draws.** With the switch on, the plan XML the query analyzer reads has one extra node per compiled subtree. Default off means no user sees it; the prototype must not change the XML with the switch off. *Verified by inspection* that the node is only ever inserted on the switched-on path.
- **Value ownership.** The subtree returns a boxed `long` or `bool`, which owns nothing, and the stack read keeps its `CopyValue`. Nothing in the sixteen allocates a value whose ownership transfers. *Verified by:* the `ScalarAllocation` and `RowAllocation` coverage scripts with the switch on, which are the suite's existing guards on ownership.
- **`System.Linq.Expressions` on .NET 10.** `Expression.Lambda(...).Compile()` is JIT-backed and supported; it is not IL emission through `System.Reflection.Emit` and needs no dynamic assembly. Do not add a `Compile(preferInterpretation: true)` fallback — there is no AOT target here. *Verified by:* the build and the fixture running.
- **Compile cost at prepare time.** Compiling a delegate per subtree costs microseconds to milliseconds and is paid on every prepare that misses the plan cache. It lands in `OptimizeTime`; the next ticket reports it. *Verified by:* that statistic, not by a claim here.

## Tests

One new NUnit fixture, in `tests/DAE.Server.Tests`: **the compiled path answers the way the interpreter does.** This is the characterization test the project's rule asks for, at the lowest layer that shows the behaviour — a D4 script through the in-process engine, not a client or UI test — and it is the only reason to believe the prototype at all.

It runs a named subset of the coverage corpus with the switch on, on a server of its own per script, reusing the template-and-copy machinery of `CoverageScripts` (`tests/DAE.Server.Tests/CoverageScripts.cs`) rather than a second copy of it. The subset, each script for a reason named above: `IntegerLibrary`, `BooleanLibrary`, `NilLibrary`, `_3VLProofs`, `Conditionals`, `Operators`, `Tables`, `Views`, `ScanTable`, `NodeOptimization`, `ScalarAllocation`, `RowAllocation`, `Exceptions`, `ApplicationTransactions`. Each must pass exactly as its `CoverageManifest` entry says it must with the switch off.

**It must also assert that something was compiled** — a positive compiled-subtree count over the run. A fixture that passes because the switch did nothing is worse than no fixture.

No other new test. Nothing here is wiring, a getter, or a registration, and no module this repository owns is mocked to make a test possible.

Run, for the handoff: `dotnet build Dataphor.slnx`, then the new fixture by name, then `dotnet test tests/DAE.Server.Tests --filter "Name=NodeOptimization|Name=Exceptions|Name=ScalarAllocation|Name=DebugStepping" --logger "console;verbosity=normal"` for the same scripts with the switch **off**, which is the control arm. Name the filters in the handoff, and say which scripts you ran in both arms.

## TODO

- Read `PlanNode.Execute` and `InstructionNodeBase`'s four arity subclasses first; the per-node cost this ticket attacks is all in those two files.
- Add `CompiledScalarNode`, internal, holding the compiled `ExecuteDelegate` and the original subtree as `Nodes[0]`.
- Add the delegate compiler for the sixteen node types, each site commented with the node class it mirrors.
- Hoist `StackColumnReferenceNode`'s per-execution column-name lookup, and note in the handoff that it is part of any gain.
- Add the visitor and run it from `OptimizeNode` after `DetermineAccessPathVisitor`, with the three eligibility conditions and the no-double-wrap mark.
- Add the switch and the compiled-subtree count.
- Add the equivalence fixture over the fourteen named coverage scripts, asserting a positive compiled count.
- Run both arms. Report, in the handoff: the filters used, the compiled-subtree counts, anything the compiled arm changed, and whether any excluded node type turned out to be needed to compile a realistic predicate at all.
- Append to `docs/architecture/sessions-processes-plans.md` only if something there is now wrong; that page is at 1,491 of its 1,500-word cap, so a paragraph means splitting the page, and a prototype behind a default-off switch probably does not earn one. If you add text anywhere under `docs/architecture/`, run `python tools/docs-size-check/check_size.py`.
- No migration-notes entry, and check that claim before handing off: the type is internal, the switch is an environment variable, no file format, catalog column, wire contract, error code or public member changes, and with the switch off nothing behaves differently. If any of that stops being true, the entry is owed in the same commit.
