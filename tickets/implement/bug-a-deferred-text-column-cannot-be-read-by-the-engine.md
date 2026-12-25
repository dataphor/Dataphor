description: Reading the text of a large-text column of an existing SQL Server or PostgreSQL table fails with an internal error whenever Dataphor, rather than the database, evaluates the expression.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/InstructionNode.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/AggregateNodes.cs, src/engine/DAE/Runtime.Instructions/ConversionNodes.cs, src/engine/DAE/Runtime.Instructions/SystemNodes.cs, src/engine/DAE/Runtime.Data/DataValue.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs, tests/DAE.Server.Tests/DeviceNilKeyProbe.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# Read a deferred value where an operator is given it

A column tagged `Storage.Deferred` is not fetched with its row. The device puts a handle (`StreamID`) in the row and reads the value when something opens the handle. Adopting a table sets the tag on every `text` column in PostgreSQL and every `text` and `ntext` column in SQL Server.

An operator the engine implements in C# takes its arguments as native .NET values and casts them: `(string)argument1`. Only the operators over `Binary` also accept a handle. So the defect is not particular to `ScalarReadAccessorNode`, which the original report named: `Length`, `SubString`, `+`, `=`, `Upper`, `case` and the rest fail the same way, on any deferred type whose native form is not a byte array. The one place that sees every such argument is the four `InternalExecute(Program)` methods of `InstructionNode.cs`, which evaluate the arguments and call the operator. The fix goes there.

## Measured 2026-12-25

PostgreSQL 16.2 and SQL Server LocalDB. "Prototype" is the change described below, built in a scratch copy; nothing in the tree has been changed.

| Evaluated by the engine | Before | Prototype |
|---|---|---|
| `T.Value`, `Length(T)`, `SubString(T, …)`, `T <> …`, `T = …` over `SQLText` | invalid cast | right |
| `S`, `S + 'x'`, `Upper(S)`, `S = …`, `S in { … }`, `case S when …`, `IfNil(S, …) + '!'` over a deferred `String` | invalid cast | right |
| `N + 1` over a deferred `Integer` | invalid cast | right |
| `Max`, `Min`, `Sum`, grouped `Max`, `add { T.Value W }`, a join on `S` | fails | right |
| `GenericToString(S)` | the handle's number, `141` | the text |
| `update … set { S := S + 'y' }` | fails | right |
| `IsNil(T)`, `Length` of a `Binary` | right | right |

An empty text, a nil and 100,000 non-ASCII characters all come back right, the last equal to what the database gives for the same row. Adopted `text` (both servers) and `ntext` columns were included. Only the table's own select reached PostgreSQL for a loop that asked `IsNil(R.T)` and passed `R.S` to a D4 operator that never reads its parameter, so a value nothing asks for is still not fetched.

## A second defect in the same path

A row read from a device table leaves one stream behind per deferred value until the process ends, whether or not the value is read: a bare `foreach` over three rows with four deferred columns, two of the rows with values, leaves 8. `SQLTable.InternalSelect` (`SQLDevice.cs`, near line 5544) registers a stream, then `row[index] = streamID` stores a *reference* to it (`DataValue.CopyNative`), and nothing releases the original. Each one also holds its statement and key parameters, and the text once it has been read. This is a local fix, so it belongs in this ticket.

Releasing the original straight after the assignment is safe: `ServerStreamManager.Deallocate` hands the provider's stream to the first reference and does not fetch anything. With it in the prototype, every one of 23 shapes measured left 0 streams.

## Design

- **A helper on `DataValue`** (`ReadDeferred` in the prototype) taking the value manager, the operand's declared type, the argument's type and the value. It returns the value untouched unless it is a `StreamID` and the operand's declared type is a scalar type whose `NativeType` is known and is not `byte[]`. Otherwise it reads the value through a `Scalar` built over the handle (`AsNative`), which does not own the stream; a null handle gives null. The type test must be on the *operand's* declared type, so that an operand declared `generic` (`IsNil`, `IfNil`, the list operators) keeps the handle and fetches nothing. `NativeType` was still set for `SQLText` after a server restart.
- **`InstructionNodeBase`** gets the call to it, used by the unary, binary, ternary and general shapes. It runs inside the `try` that cleans up, and `CleanupOperand` must still be given the original handle, because that is the value the call may own. The text read from it needs no release. Test `value is StreamID` first, so an ordinary argument costs one type test.
- **`var` operands are left alone.** The write-back would otherwise replace the caller's handle and leak it. No shipped C# operator takes a scalar by `var`.
- **The general shape passes an array**, and an extension's operator may write a `var` result back into it. The prototype passed a *clone* when it had read something, which would lose such a write. Instead replace in place, and keep the displaced handles aside for the clean-up.
- **`CallNode` opts out** through a virtual: a D4 operator's body passes the handle on, and it is read by whatever in the body needs it.
- **The two write accessors** (`ScalarWriteAccessorNode`, `ValidatingScalarWriteAccessorNode`) never look at their first argument, the old value. Make the virtual take the operand index, so they can decline that one and not fetch a value that is about to be replaced. Not in the prototype.
- **`AggregateCallNode`** puts column values on the stack itself, so it needs the helper too, where the aggregation is a C# class (`Operator.Aggregation.ClassDefinition` is set). A D4 aggregation block reads the handle for itself.
- **`ObjectToStringNode`** (`GenericToString`) has a generic operand but does need the value: read it by the argument's own type.

## Not covered, and why

Record both in a `NOTE:` on the helper.

- A condition that is a bare deferred column (`if R.F` where `F` is a `Boolean` somebody tagged by hand) still fails, because no operator is involved; `if R.F and true` works. Adoption never tags a `Boolean`.
- About 20 operators that return a table, or otherwise evaluate their own arguments, cast `Nodes[n].Execute(program)` directly. Their arguments are names, paths, passwords and D4 or SQL text. An `SQLText` column cannot reach one as a handle, because it has to be converted to `String` first and the conversion reads it; only a `String` column tagged by hand can.

## Reproduction without a database

A parameter can carry a handle, so the engine half needs no device. On `InProcessTestFixture`, over a string held in a stream, five of these six cases failed at HEAD with the reported error (`GenericToString` with the wrong text) and all passed with the prototype; `IsNil` is the control.

```csharp
[TestCase("AValue + 'x'", ExpectedResult = "cafex")]
[TestCase("Length(AValue)", ExpectedResult = 4)]
[TestCase("SubString(AValue, 1, 2)", ExpectedResult = "af")]
[TestCase("AValue = 'cafe'", ExpectedResult = true)]
[TestCase("IsNil(AValue)", ExpectedResult = false)]
[TestCase("GenericToString(AValue)", ExpectedResult = "cafe")]
public object AnOperatorReadsAStringHeldInAStream(string expression)
{
	var streams = (IStreamManager)Process;
	StreamID id = streams.Allocate();
	using (var value = new Scalar(Process.ValueManager, Process.DataTypes.SystemString, id))
		value.AsNative = "cafe";
	int before = StreamCount();
	var parameters = new DataParams { new DataParam("AValue", Process.DataTypes.SystemString, Modifier.Const, id) };
	object result = Process.Evaluate(expression, parameters).AsNative;
	Assert.That(StreamCount(), Is.EqualTo(before));
	return result;
}
```

The device half needs a server. A local PostgreSQL cluster and LocalDB both work on this machine; the gating variables are in `AGENTS.md`. With the prototype, the fixtures `AssignmentValueOwnership*` and `ServerStreamManagerTest` passed with the new cases (52), and so did the tests matching `Aggregate`, `BinaryComparison` or `String` (63 passed, 12 skipped).

## TODO

- Add the helper and call it from the four instruction shapes, with the per-operand virtual, the `CallNode` and write-accessor overrides, and the in-place replacement for the array shape.
- Use it in `AggregateCallNode` and `ObjectToStringNode`.
- Release the registered stream in `SQLTable.InternalSelect` after the row has its reference, in a `finally`.
- Add the no-database cases above, plus one for a C# aggregate if it can be reached without a device.
- Add one live case per SQL device, sharing a probe as `DeviceNilKeyProbe` does: an adopted table with a text column holding long non-ASCII text, an empty text and a nil, comparing the engine's answer with the database's for the same rows, and checking that `StreamCount()` is unchanged after the loop. Use a table name of its own and drop it afterwards.
- Run the targeted tests by name: the new cases, `AssignmentValueOwnership*`, `ServerStreamManagerTest`, the aggregate and binary comparison coverage scripts, and both live device fixtures with a server configured.
- Record the defect in `docs/modernization-plan/known-defects.md` (K83 is the last number used today) and add migration notes: one for applications on a page under `docs/migration-notes/devices-and-connections/` with room for it (`devices-and-connections.md` itself is at 3,775 of 4,000 words), and one for extensions, whose operators now receive the value where they received a `StreamID`. Run `check_notes.py` and `check_size.py`.
- Say in `docs/reference/tags.md`, under `Storage.Deferred`, that the value is read when an expression the engine evaluates needs it, not only when a client asks.
- Update the live fixtures' case counts in `AGENTS.md`.
