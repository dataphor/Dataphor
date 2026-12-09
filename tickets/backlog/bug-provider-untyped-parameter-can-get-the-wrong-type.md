description: The shortest way to add a query parameter in .NET code - give it a name and a value - can still hand the database engine a parameter of a type the programmer did not mean, and the query then fails with a message about operators that never mentions the parameter. Two ordinary values do it: a fractional number, and the number zero written as a literal.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/DAE.Client.Provider/Command.cs, tests/DAE.Server.Tests/ProviderCommandTest.cs
repro: static
severity: edge-case
likelihood: unusual
tradeoffs: This route produced a `System.String` for every value until `bug-provider-command-connection-lifetime` landed, so no shipped application can be relying on what it does now - but equally nobody is using it yet, and both arms below change a public ADO.NET surface (one adds an overload that silently re-binds an existing call, the other converts or refuses a value a caller supplied), so a maintainer may reasonably wait for a consumer that actually passes a fractional or zero parameter.
----
# The provider's untyped parameter route can still produce a parameter the caller did not mean

`bug-provider-command-connection-lifetime` made `DAEParameters.Add(name, value)` - and the `DAEParameter(string, object)` constructor behind it - infer the Dataphor type of the value instead of declaring everything a `System.String`. Eleven CLR types are inferred, which are the ones the provider's own reader hands back. Two ordinary values still come out as a parameter of a type the caller did not ask for, and in both the failure is the same one the inference was added to remove: the compiler reports that it cannot resolve an operator for the types in the comparison, with nothing in the message about the parameter.

The two have different sites and different candidate fixes, so they are arms rather than one change.

## Arm one - a fractional number infers nothing, and the type a caller declares is not applied to the value

`TryInferDAEDbType` (`src/client/DAE.Client.Provider/Command.cs`) maps no floating-point type, so `Add("AValue", 1.5)` - a `double`, which is what a C# fractional literal is - keeps the `String` default and reaches the engine as text. The map is deliberately the reader's `GetNativeType` read backwards, and the reader never hands back a `double`, so the omission is consistent with how the map was built; what it means in practice is that the single most natural way to write a fractional parameter still fails.

Mapping `double` and `float` onto `Decimal` is not enough on its own, because nothing converts the value either. `DAEParameter.Prepare` builds the engine's `DataParam` from the declared type and the value exactly as given:

```csharp
runtimeParam = new DataParam(ParameterName, DataTypeFromDAEDbType(_type, (DAEConnection)command.Connection), Modifier(Direction), _value);
```

A `System.Decimal` Dataphor value is a CLR `decimal` natively, so a boxed `double` handed over as one is a mismatch the engine is not expecting. The explicitly typed route has the same gap today and from the other direction: `DAEDbTypeFromDbType` already maps `DbType.Double` and `DbType.Single` onto `DAEDbType.Decimal`, so a caller who writes `parameter.DbType = DbType.Double; parameter.Value = 1.5;` gets a `Decimal` parameter carrying a `double`, with no conversion anywhere between there and the engine.

So the decision this arm needs is about the seam, not about the map: should the provider convert a value to the native representation of its declared type on the way out (and if so, does `Value` keep reporting what the caller set?), or refuse the mismatch with a `ProviderException` that names the parameter? Either answer then makes mapping `double` and `float` safe.

**Not verified against a running engine.** What is established: the inference map omits `double` and `float` (read, and pinned by `ProviderCommandTest.TheInferredDataphorTypeOfEachValueType`, which asserts a `double` keeps the `String` default), and `Prepare` passes `_value` through untouched. What would confirm the second half is one case in `ProviderCommandTest` that gives a `Decimal` column a parameter typed `DbType.Double` with a `double` value and records what comes back.

## Arm two - `Add(name, 0)` is read as a type, not a value

`DAEParameterCollection` offers both `Add(string, DAEDbType)` and `Add(string, object)`. C# converts the literal `0` to an enumeration implicitly, and an enumeration is a better conversion target than `object`, so `Add("AID", 0)` binds to the *type* overload. `DAEDbType.Raw` is the enumeration's first member, so the call quietly adds a parameter declared binary with no value at all, where the caller plainly meant the value zero. `Add("AID", 2)` and `Add("AID", someIntVariable)` both bind to the value overload, so only a literal (or constant) zero is affected - which makes it the kind of defect that survives a careless test.

Verified as a C# question rather than against the provider: a standalone program with the same two signatures prints `enum:Raw` for `Add("x", 0)` and `object:Int32` for `Add("x", 2)` and for a non-constant `int`.

The fix that keeps every existing call compiling is an `Add(string, int)` overload (an exact match beats the enumeration conversion) that forwards to the value route. It is additive, but it does change what an existing `Add(name, 0)` call means - from a binary-typed parameter with no value to the integer zero - which is why this is a ticket rather than something to slip in: that is a migration note, even though the old meaning cannot have been what anybody wanted.

## Why it is here rather than in `fix/`

Nothing in this repository passes a parameter to this provider at all - the one shipped consumer, Dataphoria's three *Export* commands in the script editor, runs the user's script text with no parameters - so neither arm is reachable from the product. Both are reachable by any application written against the provider, which is what the provider is for.
