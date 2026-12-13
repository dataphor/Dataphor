description: Asking Dataphor to compare two values it has no way of comparing kills the whole server process instead of reporting an error, and any user who can define an operator can arrange it. Report the error instead, and refuse a table that carries no rule for telling its rows apart before it can get into the catalog at all.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Schema/Device.cs, tests/DAE.Server.Tests/ComparisonRewriteTerminationTest.cs
difficulty: medium
repro: verified
----
Two arms, independent of each other and both small. The first is a live defect with a reproduction measured for this plan; the second is the guard the ticket was originally filed for, and it cannot fire today. A reviewer can weigh them separately.

# Arm A - a comparison the engine cannot make kills the server

## What happens

D4 writes `=` as the operator `iEqual`, and where a type has no `iEqual` the compiler rewrites the comparison in terms of `iCompare`, D4's three-way comparison, spelled `?=`. `Compiler.EmitEqualNode` (`src/engine/DAE/Compiling/Compiler.cs:11663`) does it like this:

```csharp
PlanNode node = EmitCallNode(plan, statement, Instructions.Equal, new PlanNode[]{leftOperand, rightOperand}, false);
if (node == null)
	node = EmitBinaryNode(plan, statement, EmitCallNode(plan, statement, Instructions.Compare, new PlanNode[]{leftOperand, rightOperand}), Instructions.Equal, new ValueNode(plan.DataTypes.SystemInteger, 0));
return node;
```

`EmitBinaryNode` dispatches `Instructions.Equal` straight back to `EmitEqualNode`, so the rewrite re-enters itself with the comparison's result on the left and the literal `0` on the right. That is correct and necessary - the rewritten `=` may itself need rewriting - but nothing stops it going round for ever. When it does, the process dies with a .NET stack overflow, which no `catch` can intercept and which in a server takes every session with it.

Five of the six comparison emitters have this shape, each rewriting into itself through `EmitBinaryNode`:

| Method | Line | Rewrites as |
|---|---|---|
| `EmitEqualNode` | 11663 | `(left ?= right) = 0` |
| `EmitLessNode` | 11683 | `(left ?= right) < 0` |
| `EmitInclusiveLessNode` | 11693 | `(left ?= right) <= 0` |
| `EmitGreaterNode` | 11703 | `(left ?= right) > 0` |
| `EmitInclusiveGreaterNode` | 11713 | `(left ?= right) >= 0` |

`EmitNotEqualNode` (11673) rewrites as `not(left = right)` - one call into `EmitEqualNode` with the same operands, so it is bounded as soon as `EmitEqualNode` is, and needs no guard of its own. `EmitCompareNode` (11723) rewrites `?=` as a conditional over `=` and `<` built with `EmitCallNode`, which never dispatches back into an emitter, so it cannot recurse; measured below.

## The reproduction

Measured 2026-12-13 on `modernization` at `d1f1afe6`, nothing patched, through the in-process engine (`artifacts/layout/debug/bin/dataphor.exe d4 ... --in-process` over a copied `Libraries` folder and a scratch instance directory). Two statements, both of them ordinary D4 a user with the right to create an operator can write:

```
create type T { representation T { Value : Integer } };
create operator iCompare(const AL : T, const AR : Integer) : T
begin
	result := AL;
end;
```

`create type` generates `iEqual(T, T)` and `iCompare(T, T)`, so `T(1) = T(1)` answers `True` as it should. The declared overload is the perverse part: an `iCompare` that returns something other than an integer. With it in place, every one of `T(1) = 1`, `T(1) <> 1`, `T(1) < 1`, `T(1) <= 1`, `T(1) > 1` and `T(1) >= 1` prints `Stack overflow.` and a trace through `Compiler.ResolveOperator` and `Compiler.FindCallNode`, and the process dies. `T(1) ?= 1` does not: it resolves the declared operator and returns a `T`, failing only to render one as text, which is the measurement that `EmitCompareNode` does not recurse.

Without the declared overload the same expressions are refused cleanly - *No signature for operator "iCompare" matches the call signature "(General.T, System.Integer)"* - because the rewrite's `iCompare` call is made with `mustResolve` set and raises. So the hazard is exactly the case where `iCompare` **does** resolve and the rewritten comparison does not.

This is the third trigger recorded for this pair. The first was the keyless base table variable of arm B. The second was a catalog object whose recorded dependencies were incomplete, measured 2026-12-12 and closed at its cause by `bug-a-copied-key-is-enforced-only-by-the-storage`; `tests/DAE.Server.Tests/CopiedKeyEnforcementTest.cs` describes it in its remarks and warns that a regression there kills the test host rather than failing a case. This one needs no keyless table, no corrupt catalog and no restart.

## Why the obvious fix is wrong

The tempting fix is to bound the rewrite at one step: build the rewritten comparison with `EmitCallNode` instead of `EmitBinaryNode`, so that a fallback can never fall back again. For `=` on a well-behaved `iCompare` that returns an integer, that loses nothing - the second turn asks for `iEqual(Integer, Integer)`, and if that is missing the third turn asks for exactly the same thing again, so depth three onwards is always infinite.

It is wrong in general, because an `iCompare` chain need not land on `Integer` in one step. Measured the same day, on the same unpatched engine:

```
create type W { representation W { Value : Integer } };
create type V { representation V { Value : Integer } };
create operator iCompare(const AL : W, const AR : Integer) : V
begin
	result := V(AL.Value - AR);
end;
create operator iCompare(const AL : V, const AR : Integer) : Integer
begin
	result := AL.Value - AR;
end;
```

`W(5) = 5` answers `True`, `W(5) = 6` answers `False`, `W(5) < 6` answers `True` and `W(5) > 6` answers `False`. Each of those compiles through **two** turns of the rewrite - `iEqual(W, Integer)` is missing, `iCompare(W, Integer)` gives a `V`; `iEqual(V, Integer)` is missing, `iCompare(V, Integer)` gives an `Integer`; `iEqual(Integer, Integer)` resolves and the rewrite stops. A one-step bound refuses all four. That is a change to what D4 compiles, which this project does not make without a ticket that says so, and it would be made for no reason: the depth is not what is wrong.

## What to build

What is wrong is the *cycle*. The rewrite's result depends only on the instruction and the two operand types - resolution does not change while one expression is being emitted - so a rewrite that reaches a comparison it is already in the middle of emitting is asking what it has already asked, and will go round for ever. A rewrite that reaches a comparison it has not yet asked about may still terminate, however deep it is. So: refuse on re-entry, not on depth. Every compile that terminates today still terminates, and every one that does not is refused instead of killing the process.

**On `Plan`** (`src/engine/DAE/Compiling/Plan.cs`), beside the other context stacks it keeps - `PushTypeContext`/`PopTypeContext` at line 315 is the shape to copy - a stack of the comparison rewrites in progress:

```csharp
// ComparisonRewriteContext
protected List<string> _comparisonRewrites;

public bool InComparisonRewrite(string key)
public void PushComparisonRewrite(string key)
public void PopComparisonRewrite()
```

The list is created on first use and left null until then: the rewrite is reached only when the direct operator did not resolve, and the hot path - every `=` in every statement, which resolves - must allocate nothing and do no work it does not do today.

**In `Compiler`**, one private static helper, placed immediately before `EmitEqualNode`, that all five emitters route their rewrite through. It takes the already-built comparison node and the zero node, keys the rewrite on the instruction and the signature the two of them make (`SignatureFromArguments` at 12490 builds it and `Schema.Signature.ToString()` renders it, so the key reads `iEqual(General.T, System.Integer)`), and:

- where that key is not already on the plan's stack, pushes it, emits the rewritten comparison through `EmitBinaryNode` exactly as today, and pops it in a `finally`;
- where it is, emits the same call through `EmitCallNode` with `mustResolve` set, which raises the resolution error the compiler already has for an operator it cannot resolve. No new error code: the identical call with `mustResolve` clear returned null one turn up, so this call always raises, and it raises naming the operator and signature that could not be resolved. For the measured reproduction that is *No signature for operator "iEqual" matches the call signature "(General.T, System.Integer)"*. `CheckOperatorResolution` has two exits - a direct `CompilerException`, or messages added to `plan.Messages` and `NonFatalErrors` thrown - and either one ends the recursion.

Each of the five emitters keeps its direct `EmitCallNode` attempt and **keeps building its comparison node exactly as it does now**. Do not unify that part: `EmitEqualNode` and `EmitLessNode` build theirs with `EmitCallNode(..., Instructions.Compare, ...)`, which raises where `iCompare` is missing, while the other three call `EmitCompareNode`, which synthesises one out of `=` and `<` instead. That asymmetry decides what happens to a type with no `?=` of its own, it is older than this ticket, and changing it would change what D4 compiles.

# Arm B - a base table variable with no keys at all

## What it is

Not a key with no columns, which is legal and in use - a SQL device infers one for a table of nothing but pictures, and `bug-a-copied-key-is-enforced-only-by-the-storage` covers it - but an empty key *list*. Such a table variable is of no use: the engine cannot work out a clustering order for it (`Compiler.FindClusteringKey` at 3486 and `FindClusteringOrder` at 3762 both raise `Schema.SchemaException.Codes.KeyRequired`, error 113229, *Unable to determine a clustering order for table variable "{0}" because it has no non-sparse keys defined.*), so every statement that needs an order over it fails, and before arm A some of them took the process down.

Nothing can produce one today, and three separate accidents of history are why:

- `Compiler.CompileCreateTableStatement` refuses one from the column-naming arm of `create table` (`Compiler.cs:4508`, `CompilerException.Codes.KeyRequired`), after `CheckSupported` and the key compilation have run.
- `Compiler.InferKey`, reached through `EnsureKey` (3510) and through the `from` arm's key narrowing, gives every other engine-built table variable a key - which for a table in a device is over the columns the device can compare, and may legitimately have no columns at all.
- `SQLDevice.GetDeviceCatalog` imposes a key on each adopted table that declares no unique index of its own, and `SQLDevice.CreateDeviceTableInServer` (`libraries/SQLDevice/Source/SQLDevice.cs:2080`) refuses the one case where it deliberately imposes none.

The third of those is where the risk is. `bug-an-excluded-column-costs-a-reconciled-table-its-key` made the imposition conditional and added that refusal for its own reasons; the refusal is in the SQL devices, and the invariant underneath it is nowhere.

## What to build

`Device.CreateDeviceTableInServer` (`src/engine/DAE/Schema/Device.cs:1009`) is where a device's reconciliation puts a table of its own database into the server catalog. It is the one insert path on which a table variable's keys come from a foreign schema rather than from the compiler, so it is the one a future change can get wrong. Refuse a table variable with no keys there, before the existing `CheckSupported` call, with `Schema.SchemaException.Codes.KeyRequired` and the table variable's `DisplayName`.

Reuse 113229 rather than adding a code. The condition is a strict subset of what it already reports - a table variable with no keys has no non-sparse keys - and `FindClusteringKey` and `FindClusteringOrder` raise it for this very table variable the moment anything asks for an order, so the guard says at the catalog boundary what the engine would have said a moment later. Nothing new for a translation or for an application's error handling, and on the only path that reaches the guard today the SQL devices' own error 126126 fires first, so the message an administrator sees is unchanged.

`CatalogDeviceSession.CreateTable` (`src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs:2344`) was the considered alternative, and is deliberately left alone. It is the other insert path and has exactly one caller, `CreateTableNode.InternalExecute` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:327`), which is reached only from the compiler - including on a catalog load, whose stored definitions take the column-naming arm and so pass the refusal at 4508. A guard there would duplicate three upstream guarantees at the seam every `create table` in every catalog load passes through, and the only effect it could have is to refuse something at server start.

# Edge cases & interactions

- **The hot path.** Every `=`, `<` and `<=` in every statement reaches these emitters and resolves on the direct call. The guard must add nothing there: the stack is touched only inside the `if (node == null)` arm, and the list is not allocated until a rewrite actually happens. *Verified by inspection of the diff* - if the push is outside the `if`, it is wrong.
- **Sibling rewrites in one expression.** `W(5) = 5 and W(6) = 6` makes two independent rewrites in one emit; neither may see the other's key. Push and pop around each rewrite, not around the whole emit. *Verified by a test assertion.*
- **Unwinding.** The rewrite's inner emit raises on any resolution failure, so the pop must be in a `finally`, as the plan's other context stacks are. A leaked key would refuse a later, unrelated comparison in the same plan. *Verified by inspection and by the refusal case, which runs six expressions on one session after the first has raised.*
- **A terminating chain of any depth.** Depth three is measured above and must keep working. Depth four and beyond follows by the same argument and needs no test of its own. *Verified by a test.*
- **`?=` itself.** `EmitCompareNode` is not in the list and must not be given a key; `T(1) ?= 1` is measured above as resolving. *Verified by inspection.*
- **`<>`.** `EmitNotEqualNode` adds one frame on top of `EmitEqualNode` with the same operands and needs no key. *Verified by the refusal case, which includes `<>`.*
- **A loading context.** The original second trigger compiled a stored definition against dependencies that were not loaded. The guard reads nothing context-dependent, so it behaves there as it does anywhere. That trigger cannot be reproduced any more - its cause is fixed - so this is *verified by inspection*.
- **Concurrency.** The stack lives on `Plan`, which is per-compilation; nothing is shared between sessions, and the shared `OperatorResolutionCache` is untouched. *Verified by inspection.*
- **Arm B on a device that is not a SQL device.** `Device.GetDeviceCatalog` returns an empty catalog, so only `SQLDevice` and what derives from it adopts anything today, and those already refuse with their own error first. The base guard is for what comes next. *Verified by inspection.*
- **Arm B and `CheckSupported`.** The guard goes before it, not inside it: `Compiler.CompileCreateTableStatement` calls `CheckSupported` with a base table variable whose keys have deliberately not been compiled yet, so a guard inside it would refuse every `create table ... in <device>`. The reasoning is already written out on the `SQLDevice` override. *Verified by inspection, and by the device coverage scripts.*

# Tests

One new fixture, `tests/DAE.Server.Tests/ComparisonRewriteTerminationTest.cs`, on `TestServerInstance` - `CopiedKeyEnforcementTest.cs` is the fixture to copy the shape and the remarks style from, including the `[TestFixture]` with no `[Parallelizable]` (it starts a server) and the warning that a run of the fixture that reports nothing at all is the failure: before this change the cases kill the test host rather than failing.

- **`AComparisonThatRewritesIntoItselfIsRefused`** - the reproduction. Creates `T` and the `iCompare(T, Integer) : T` overload above, then asserts that each of `=`, `<>`, `<`, `<=`, `>` and `>=` against `1` raises, with the message naming the operator that could not be resolved. One case, six expressions: one behaviour.
- **`ARewriteChainThatTerminatesStillCompiles`** - the `W`/`V` pair above, asserting `W(5) = 5`, `W(5) = 6`, `W(5) < 6` and `W(5) > 6` give the four answers measured above, and that `W(5) = 5 and W(6) = 6` compiles. This is the case that pins the specification the design turns on - the guard detects re-entry, not depth - and it is the case a one-step bound fails.

Nothing for arm B. There is no way to put a base table variable with no keys in front of it: every path that could is one of the three that prevent it, and `CreateDeviceTableInServer` is `protected`, so a test could only reach the guard by subclassing a device to call it, which tests the guard against itself. The adopt-path refusal a user can actually meet is already covered, by the `LivePGSQLDeviceTest` case `bug-an-excluded-column-costs-a-reconciled-table-its-key` added. Say so in the handoff rather than adding a test that asserts the `if`.

# Documentation

**No migration-notes entry, for either arm, deliberately.** The test the rule asks is whether an application, a deployment script or a custom C# extension could notice. Arm A changes only compiles that never returned: a rewrite that re-enters itself cannot terminate, so there is no result anyone could have depended on, and the measured depth-three chain is what the design exists to keep working. Arm B only refuses a table variable that raises 113229 at the first statement needing an order over it, and that no path produces - the one reader who could in principle have noticed is a custom device subclass that overrides `GetDeviceCatalog` and returns keyless table variables, and such a deployment could never have used them. If the implementation turns out to change the result of any comparison that compiles today, that is an entry on `docs/migration-notes/d4-language.md` (3,395 of its 4,000 words as of 2026-12-13, room for one) and the ticket owes it - but it should not, and a diff that needs one is a diff that got the design wrong.

**No architecture text.** The invariant has one code site and belongs in the helper's remarks. The page that would otherwise own it, `docs/architecture/sessions-processes-plans.md`, is at 1,491 of its 1,500 words, so adding text there means splitting the page, which this ticket has no reason to do.

Both arms want their reasoning at the site, in the house style of the methods around them: the helper's remarks carry why re-entry and not depth, with the two measurements; `Device.CreateDeviceTableInServer`'s carry why the guard is there and why it is not in `CheckSupported`, pointing at the fuller account already on the `SQLDevice` override rather than repeating it.

# TODO

- [ ] Read `Compiler.EmitEqualNode` through `EmitCompareNode` (11658-11758) and `Plan`'s context stacks (`PushTypeContext`, 315) before changing anything; preserve each file's tabs, CRLF and byte-order-mark state.
- [ ] Add `_comparisonRewrites`, `InComparisonRewrite`, `PushComparisonRewrite` and `PopComparisonRewrite` to `Plan`, lazily allocated, with the underflow assertion the neighbouring pops carry.
- [ ] Add the private static rewrite helper to `Compiler`, with remarks carrying the two measurements and the re-entry-not-depth argument.
- [ ] Route `EmitEqualNode`, `EmitLessNode`, `EmitInclusiveLessNode`, `EmitGreaterNode` and `EmitInclusiveGreaterNode` through it, leaving each one's direct attempt and comparison-node construction exactly as they are.
- [ ] Add the keyless refusal to `Device.CreateDeviceTableInServer`, before `CheckSupported`, with `Schema.SchemaException.Codes.KeyRequired` and `DisplayName`, and its remarks.
- [ ] Write `ComparisonRewriteTerminationTest` with the two cases.
- [ ] `dotnet build Dataphor.slnx` - no new warnings, and no `WFDEV*`/`SYSLIB*` suppression.
- [ ] Targeted tests only, in the foreground, no redirection: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ComparisonRewriteTerminationTest|FullyQualifiedName~CopiedKeyEnforcementTest|Name=Operators|Name=Types|Name=Types.CompoundEquality|Name=Conversions|Name=ImplicitConversions|Name=BinaryComparison|Name=_3VLProofs|Name=Devices"`. Name the filter in the handoff. Review widens it; do not run the part commands here.
- [ ] Confirm by hand, through the in-process engine, that the reproduction now reports an error instead of dying - the fixture cannot show you the before state, because the before state kills the test host.
- [ ] Handoff: say which arm each measurement covers, that arm B has no test and why, and leave the reviewer the one question worth re-deriving - whether the key really is a function of the instruction and the two operand types alone, which is what makes re-entry equivalent to non-termination.
