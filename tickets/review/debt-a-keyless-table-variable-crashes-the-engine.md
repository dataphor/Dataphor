description: Asking Dataphor to compare two values it has no way of comparing used to kill the whole server process instead of reporting an error, and any user who can define an operator could arrange it. It now reports the error, and a table that carries no rule for telling its rows apart is refused before it can reach the catalog.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Schema/Device.cs, tests/DAE.Server.Tests/ComparisonRewriteTerminationTest.cs
difficulty: medium
----
Both arms of the plan ticket are implemented as specified, with no deviation from its design. The two arms are independent and can be reviewed separately.

# What changed

**Arm A - the comparison rewrite now refuses re-entry.**

- `Plan` (`src/engine/DAE/Compiling/Plan.cs`, after the `TypeContext` block at ~315) gained `_comparisonRewrites`, `InComparisonRewrite`, `PushComparisonRewrite` and `PopComparisonRewrite`. The list is allocated on first push and stays null until then, so the hot path allocates nothing. `PopComparisonRewrite` carries the same `Error.AssertFail` underflow assertion as `PopTypeContext` beside it.
- `Compiler.EmitComparisonRewrite` (`src/engine/DAE/Compiling/Compiler.cs:11658`, immediately before `EmitEqualNode`) is the new private static helper. It keys the rewrite on the instruction concatenated with `SignatureFromArguments(new PlanNode[]{comparisonNode, zeroNode}).ToString()` - so the key reads `iEqual(General.T, System.Integer)` - and either emits through `EmitBinaryNode` with the key pushed and popped in a `finally`, or, where the key is already on the stack, emits the same call through `EmitCallNode` with `mustResolve` set, which raises. Its remarks carry both measurements and the re-entry-not-depth argument.
- `EmitEqualNode`, `EmitLessNode`, `EmitInclusiveLessNode`, `EmitGreaterNode` and `EmitInclusiveGreaterNode` each changed by exactly one token: `EmitBinaryNode(plan, statement, ` became `EmitComparisonRewrite(plan, statement, `. Each one's direct attempt and comparison-node construction are untouched, including the asymmetry between the two that build their comparison with `EmitCallNode(..., Instructions.Compare, ...)` and the three that call `EmitCompareNode`. `EmitNotEqualNode` and `EmitCompareNode` are unchanged and carry no key.

**Arm B - a base table variable with no keys is refused at the device adopt path.** `Device.CreateDeviceTableInServer` (`src/engine/DAE/Schema/Device.cs:1009`) raises `SchemaException.Codes.KeyRequired` (113229) with the table variable's `DisplayName` where `tableVar.Keys.Count == 0`. The guard is the first thing in the method - before the `Plan` is constructed and so before `CheckSupported`, which is what the plan ticket asked for - and its remarks say why it is there, why 113229 is reused, and why it is not inside `CheckSupported`, pointing at the fuller account on the `SQLDevice` override rather than repeating it.

No migration-notes entry and no architecture text, both deliberate and both argued in the plan ticket. The condition the entry would have depended on - that the implementation changes the result of some comparison that compiles today - did not occur; see the measurements below.

# Tests

One new fixture, `tests/DAE.Server.Tests/ComparisonRewriteTerminationTest.cs`, on `TestServerInstance`, shaped on `CopiedKeyEnforcementTest` (no `[Parallelizable]`, and the same warning in its remarks that a run reporting nothing at all is the failure rather than the absence of one).

| Case | What it verifies |
|---|---|
| `AComparisonThatRewritesIntoItselfIsRefused` | The reproduction. With `iCompare(RewriteLoop, Integer) : RewriteLoop` declared, each of `=`, `<>`, `<`, `<=`, `>` and `>=` against `1` raises, naming the operator whose resolution ended the recursion and the signature `(General.RewriteLoop, System.Integer)`. Six expressions, one behaviour: each reaches the same re-entry, and the six run on one session after the first has raised, so a key leaked on the unwinding path would show up here. |
| `ARewriteChainThatTerminatesStillCompiles` | The specification the design turns on - re-entry, not depth. `iCompare(RewriteStep, Integer) : RewriteLast` and `iCompare(RewriteLast, Integer) : Integer` make every comparison compile through two turns; the case asserts `= 5` is True, `= 6` is False, `< 6` is True and `> 6` is False, and that `RewriteStep(5) = 5 and RewriteStep(6) = 6` compiles - two independent rewrites in one emit, neither seeing the other's key. This is the case a one-step bound would fail. |

**Arm B has no test, by design, and that is the one gap worth knowing about.** There is no way to put a base table variable with no keys in front of the guard: all three paths that could are the ones that prevent it (`Compiler.CompileCreateTableStatement` refuses one at 4508, `Compiler.InferKey` gives every engine-built table variable a key, and `SQLDevice.GetDeviceCatalog` imposes one), and `CreateDeviceTableInServer` is `protected`, so a test could only reach it by subclassing a device to call it, which tests the guard against itself. The adopt-path refusal a user can actually meet is already covered by the `LivePGSQLDeviceTest` case that `bug-an-excluded-column-costs-a-reconciled-table-its-key` added. The guard here is for what comes next, not for anything reachable now.

# What was measured by hand, and what was not

All of it through the in-process engine (`artifacts/layout/debug/bin/dataphor.exe d4 eval --in-process` over a copied `Libraries` folder and a scratch instance directory), on this working tree, 2026-12-13. The fixture cannot show the before state, because the before state kills the test host.

- **The reproduction now reports an error instead of dying.** `T(1) = 1` and `T(1) <> 1` give *No signature for operator "iEqual" matches the call signature "(General.T, System.Integer)"*; `T(1) < 1`, `<= 1`, `> 1` and `>= 1` give *Unable to resolve operator reference "iLess" / "iInclusiveLess" / "iGreater" / "iInclusiveGreater" with signature "(General.T, System.Integer)"*. The process survives all six. `T(1) ?= 1` still resolves the declared operator and fails only to render a `T` as text, so `EmitCompareNode` is still not recursing.
- **The depth-three chain still answers.** `W(5) = 5` True, `W(5) = 6` False, `W(5) < 6` True, `W(5) > 6` False, and also `W(5) <> 6` True, `W(5) <= 6` True, `W(5) >= 6` False and `W(5) = 5 and W(6) = 6` True. The last four are beyond what the plan ticket measured; the fixture asserts five of the eight.
- **The hot path is unchanged.** `1 < 2`, `1 <= 2`, `2 > 1`, `2 >= 1`, `1 = 1`, `1 <> 2`, `'a' < 'b'`, `'a' <= 'b'`, `T(1) = T(1)` and `T(1) < T(2)` all answer as before - the last two through the rewrite that `create type` generates, which is the ordinary one-turn case.
- **Not re-measured:** the crash itself. The plan ticket measured it on `modernization` at `d1f1afe6` on 2026-12-13 with nothing patched; this stage measured only the after state, so a reviewer wanting the before state has to take that measurement or re-take it in a HEAD worktree.

**One finding along the way, worth a reviewer's eye but not a defect.** The six refusals do not all carry the same error code: `=` and `<>` report `CompilerException.Codes.NoMatch` (105257) while the other four report `OperatorNotFound` (105149). That difference is the compiler's own and predates this change - writing the same call out by hand gives exactly the same two errors (`iEqual(T(1), 1)` → 105257, `iLess(T(1), 1)` → 105149, measured) - and the guard introduces no error of its own either way. The fixture's helper asserts only what both carry, the operator name and the call signature, and says why. I did not chase why operator-name resolution differs between those two names; nothing in this change depends on it.

# The one thing worth re-deriving

Whether the rewrite's key really is a function of the instruction and the two operand types alone - that is what makes re-entry equivalent to non-termination, and the whole design rests on it. The argument: operator resolution does not change while one expression is being emitted, so the comparison a rewrite produces is determined by the instruction and the operand types; the sequence of keys down a rewrite chain is therefore determined by its first key, and because the catalog holds finitely many types, a non-terminating chain must repeat a key. If resolution can in fact differ between two turns on the same key - a loading context, an application transaction's operator map, a session operator shadowing a catalog one - then re-entry would be the wrong test. Nothing found suggests it can, and the resolution cache is keyed the same way, but a second reading is worth more here than anywhere else in the diff.

# Build and tests run

- `dotnet build Dataphor.slnx` - 0 errors. The three `CA2200` warnings in `Compiler.cs` are at lines 6367, 6433 and 13435, all pre-existing and nowhere near the diff; `Plan.cs` and `Device.cs` produce none. No `WFDEV*`/`SYSLIB*` suppression.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ComparisonRewriteTerminationTest|FullyQualifiedName~CopiedKeyEnforcementTest|Name=Operators|Name=Types|Name=Types.CompoundEquality|Name=Conversions|Name=ImplicitConversions|Name=BinaryComparison|Name=_3VLProofs|Name=Devices"` - 16 passed, 0 failed, 38 s. That is the filter the plan ticket named: the new fixture, the fixture whose remarks describe the same non-termination, the coverage scripts for comparison, type and conversion behaviour, and `Devices` for arm B.
- No pre-existing failures surfaced, so `tickets/.pre-existing-error.md` was not written.
- Review widens this: the engine areas the diff touches are comparison and operator resolution, which every script goes through at the emitter level but not at the parser or lexer level, so the part commands are probably not warranted - the judgment is review's.
