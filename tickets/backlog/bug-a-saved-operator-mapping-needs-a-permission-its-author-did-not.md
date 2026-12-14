description: A storage device's operator mapping can be created by someone who may change the device but may not install .NET code of their own. Dataphor writes that mapping down in a form that names a .NET class, so loading it back later demands a permission its author never needed and the mapping fails to come back.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Schema/Device.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceOperatorMapDefaultClassTest.cs
repro: static
severity: wrong-result
likelihood: unusual
tradeoffs: Nothing in the product reaches this - every operator mapping a shipped library creates is owned by an administrator, who has the permission anyway - so a maintainer may reasonably say the fix is paying to change what the catalog writes down for a case no deployment has, and that the asymmetry is better left recorded than acted on.
----
## What is wrong

A storage device maps a D4 operator onto something its back-end database understands. The mapping may name the .NET class that does the translation, or leave it out and take the device's own default - which is how every SQL device library's own mappings are written, with a translation-string setting and no class clause. Naming a class requires the right `System.HostImplementation`; taking the device's default deliberately does not, because the default is the engine's choice rather than the author's.

Dataphor remembers each catalog object as the D4 statement that creates it, and brings the object back by running that statement again. The statement it writes down for an operator mapping **always names the class**, including the one the device defaulted. So the stored form of a mapping written without a class clause is a statement that names a class - and running it again asks for `System.HostImplementation`, which the author did not have to have. A mapping whose owner lacks that right therefore cannot be loaded back: the load is refused rather than the mapping coming back.

That reaches a deployment in two places - whenever the engine loads the mapping on first use after a restart, and whenever a catalog is rebuilt from the scripts the catalog stored - and both run the statement as the mapping's **owner**, not as the administrator doing the restart or the rebuild. An administrator-owned mapping is unaffected, which is every mapping the shipped libraries create and why nothing in the product meets this today. It needs a deployment that grants a non-administrative account a device's `Alter` right and no more, which is the exact account the engine already takes care not to demand the right from while the mapping is being created.

**Read from the code, not reproduced against a server.** What would confirm it: a second account holding a device's `Alter` right and not `System.HostImplementation`, creating an operator mapping with no class clause, then a server restart (or a lazy load of that mapping) that has to run the stored statement as that account.

## The other half of a device's maps already does this correctly

A device maps data types as well as operators, and the type half carries exactly the mechanism the operator half is missing. `Schema.DeviceScalarType` records, in `IsDefaultClassDefinition`, that the class it holds came from the device rather than from the author, and its emitted create definition leaves the class clause out when that is set - so the stored statement reads as the author wrote it and the default is derived again on each load. `Schema.DeviceOperator` has no such flag, and `DeviceOperator.EmitCreateDefinition` writes the class unconditionally.

So there is one site, and the shape of its fix is already in the file beside it:

- a flag on `Schema.DeviceOperator` saying the class came from the device,
- set where the compiler takes the device's default (`Compiler.CompileDeviceOperatorMap`, which since `ticket(implement): bug-the-compiler-writes-into-the-statement-at-two-more-sites` keeps that default in a local and no longer writes it into the statement),
- read by `DeviceOperator.EmitCreateDefinition`, so the emitted definition omits the class clause when it is set.

The settings the default is derived *from* are already part of what the emitted statement carries, so a statement with the clause left out still produces the same mapping.

## What a decision has to weigh

**It changes what the catalog writes down for a device operator mapping.** A mapping stored before the change keeps its class clause and nothing rewrites stored scripts, so a catalog rebuilt from stored scripts and one rebuilt from a library's own sources would differ in that clause for such a mapping - the same kind of difference the migration notes already record for a view's tags and for a table rule's deprecated setting. It also means a device whose default ever changed would give a reloaded mapping the new default rather than the one it was created with, which is what the type half of a device's maps already does.

**There is a second, broader arm at the same site, and the ticket should settle whether it is in scope.** A mapping the engine *generates* for a data type's accessors (`Compiler.CompileImplicitDeviceOperator`) is stored the same way and is never asked for any right while it is being made, so its stored statement demands `System.HostImplementation` of the data type's owner on load for the same reason. The flag above does not cover it, because such a mapping's class is not the device's operator default; `IsGenerated`, which those mappings already carry, is the obvious key, and whether the generated mappings should be stored as statements at all is the question behind it.

## What would confirm the fix

A test at the lowest layer that shows it: an operator mapping created with no class clause, and the statement the catalog stores for it, asserted to carry no class clause. `DeviceOperatorMapDefaultClassTest` is the fixture that already stands up a SQL device with no database server and creates exactly such a mapping, so the case belongs beside the one there. The right-refusal itself needs a second account and is the more expensive half; the stored statement is the behaviour, and asserting it is enough.
