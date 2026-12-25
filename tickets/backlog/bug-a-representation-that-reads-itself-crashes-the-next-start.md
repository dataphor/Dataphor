description: If a type has an alternative form whose code for changing a value also reads the value through that same form, the server process crashes the next time it starts and cannot be started again on that catalog.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs
repro: verified
severity: corruption
likelihood: unusual
tradeoffs: Such a definition is unusual, because the code for changing a one-property form normally uses only the new value, and none is known in an application.
----
# A representation that reads itself crashes the next start

## Reproduction

Measured 2026-12-25 at `fd973f82` with `dataphor d4 run --in-process`, using a second process for the restart:

```
create type Tmp like Integer
{
	representation Neg { N : Integer read -value.Value write Tmp(-value.N) } selector Tmp(-N)
};
```

The statement succeeds. The next process on that catalog dies with a .NET stack overflow before it answers anything. No `catch` can intercept that, so a hosted server stops too. Adding the representation with `alter type` does the same. With `write Tmp(-N)`, which does not read `value.N`, the server starts and the representation works.

## Cause

The write accessor of property `N` reads `value.N`, so the compiler records that the property depends on its own representation. The dependency rows of the failing catalog show it: `N` depends on `Neg`. The stack repeats `ServerCatalogDeviceSession.ComputeLoadOrder` and `ComputeLoadOrderForDependencies`: loading `Neg` first works out what its properties depend on, which is `Neg` again, and nothing marks it as already being worked on.

`Compiler.CompilePropertyAccessors` already removes a property's dependency on its own type, with the comment "to prevent recursion", and does not remove the one on its own representation. That is the likely site. It was read from the code and the rows, not confirmed by a change.

## Expected

The type loads after a restart and the representation works. `ComputeLoadOrder` has no guard against any cycle in the recorded dependencies, so consider whether it should refuse one with an error that names the object, instead of ending the process.
