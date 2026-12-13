description: There is no file in the repository saying which plug-in class names the product actually accepts, so nothing outside a running server can check a name against the real list; this adds that file and a test that keeps it true.
architecture: docs/modernization-plan.md#ws8-documentation
files: tests/DAE.Server.Tests/EngineResourceTest.cs, tests/DAE.Server.Tests/InProcessTestFixture.cs, tests/DAE.Server.Tests/TestEnvironment.cs, tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs, tests/goldens/registered-classes.txt, src/engine/DAE/Device.Catalog/ClassLoader.cs, src/engine/DAE/Server/DAERegisterAttribute.cs, src/engine/DAE/Register.cs, src/engine/Server/Register.cs
difficulty: medium
----
# A tracked inventory of the classes the product registers

D4 names a plug-in class as a string: `class "System.MemoryDevice"`, `class "MSSQLDevice.MSSQLDevice"`. The engine resolves that string against one list, `ClassLoader.Classes`, and the only thing that ever adds to that list is `ClassLoader.RegisterAssembly`, which calls a static `GetClasses()` method on the type an assembly's `DAERegisterAttribute` names (`src/engine/DAE/Device.Catalog/ClassLoader.cs`:121-146). A running server publishes the result as the system table `System.RegisteredClasses`.

Nothing in the repository records that list. Every check that wants to ask "is this a real class name?" therefore needs a built product and a started engine, which rules out the cheap checks - the documentation workflow is standard-library Python on Ubuntu with no .NET at all, and `build.yml`, which does build, ignores `docs/**` on purpose.

This ticket writes the list down as a tracked file and adds the fixture that keeps it honest. It is the prerequisite for `debt-doc-d4-examples-are-unchecked`, which uses it to check the class names in the documentation's D4 examples; it is also the thing `debt-no-check-that-a-shipped-forms-scripts-still-compile` will want if it ever checks a class name in a form document.

## The file

`tests/goldens/registered-classes.txt`, beside the existing golden trees (`tests/goldens/reference/system-library/operator-inventory.txt` is the nearest relative - a generated inventory of what the catalog holds, compared by a fixture, rewritten by an environment variable).

One row per registered class, tab-separated, sorted by name and then by library:

```
# The classes the runtime layout's assemblies register: the list ClassLoader.Classes holds, which is what a
# D4 `class "..."` string resolves against. Name, the library whose registration adds it, the assembly whose
# GetClasses() declares it.
# Generated. Do not edit by hand - see RegisteredClassInventoryTest and AGENTS.md "Build and test".
Connection.ClearAllPoolsNode	Connection	Alphora.Dataphor.DAE.Connection
Connection.MSSQLConnection	Connection	Alphora.Dataphor.DAE.Connection
...
System.MemoryDevice	System	Alphora.Dataphor.DAE
```

- Lines starting with `#` are comments and blank lines are ignored, the same shape as `installer/image/installed-docs.txt`, so a consumer can skip the header with one rule.
- UTF-8 with no byte-order mark, LF line endings - the convention of the golden trees and of `docs/`, and the thing a Python consumer on Ubuntu reads without thinking about it.
- The **name** column is the only column a checker needs. The other two are for the person reading a failure: they turn "that name is not registered" into "that name is not registered, and the library you would expect it from registers these instead".

## How it is generated

Load every `*.dll` under the runtime layout (`TestEnvironment.LayoutDirectory`, so `bin/` and `Libraries/`), keep the ones carrying `DAERegisterAttribute`, and invoke the `GetClasses()` method on the type that attribute names - exactly what `ClassLoader.GetClassList` does. Collect `SettingsItem.Name` for every item.

**Load each assembly into an `AssemblyLoadContext` of its own, not into the default context.** `tests/DAE.Server.Tests/EngineResourceTest.cs`:159-240 already does this and its remarks say why in full: a library assembly is normally loaded by a running server out of the folder *that server copied for itself*, several fixtures in this project register libraries that way, and `Assembly.LoadFrom` answers with whatever image is already loaded under that identity - so pulling the layout's copy into the default context would shadow those fixtures' copies for whichever fixture ran later, making the suite order-dependent. That fixture's `LayoutLibraryContext` (a context whose `Load` returns null, so every dependency resolves in the default context where the engine assemblies this process runs on already are) and its `LibraryAssemblyPath` helper are the shape to follow. Reuse or move them rather than writing a third copy; if they move, say where in the handoff.

Measured on 2026-12-13 against `artifacts/layout/debug/`: **12 assemblies under `Libraries/` carry a registration** and 11 third-party ones beside them do not, so "try each, keep the ones with the attribute" is the right filter rather than a list of names. Two assemblies in `bin/` carry one, `Alphora.Dataphor.DAE` and `AlphoraDataphorServer`, and they are the System library's.

**The library column** comes from the assembly's place in the layout: a `Libraries/<folder>/` assembly belongs to library `<folder>`, and a `bin/` assembly belongs to `System`. Measured: a running engine with no library loaded reports exactly those two assemblies against library `System`, 984 classes from `Alphora.Dataphor.DAE` and 107 from `AlphoraDataphorServer`, 1,091 together.

## What the fixture asserts

Two things, in one fixture (`RegisteredClassInventoryTest`, or whatever name reads better beside the other fixtures):

**The file equals what the layout registers, character for character.** With `DATAPHOR_UPDATE_REGISTERED_CLASSES=1` the file is written instead of compared, as `ReferenceSignatureGoldenTest`'s `DATAPHOR_UPDATE_REFERENCE_GOLDENS` does; AGENTS.md's "Build and test" section lists these variables and should list this one too. A class added or removed anywhere in the engine or a library then becomes a reviewable diff in a file, which is the whole point - and it is what re-runs the documentation workflow, because that workflow's `paths:` filter will name this file.

**The System-library rows are what a running engine says they are.** Derive from `InProcessTestFixture`, which starts a server with no library at all (`Libraries => []`), read `System.RegisteredClasses`, and assert that its rows equal the generated rows whose assembly is one of the two engine assemblies. This is the assertion that makes the reflection route trustworthy instead of merely plausible: it pins 1,091 of the roughly 1,500 rows against the thing they are a model of. It is cheap - one engine start, no library registration, no library folder to copy.

The other roughly 400 rows cannot be pinned that way, and the honest reason belongs in the fixture's remarks: registering every shipped library against a real engine does not work on a machine without a database. Measured 2026-12-13 - of the 34 library folders in the layout, the 13 with no device of their own (`Connection`, `General`, `Frontend`, `SQLDevice`, `MSSQLDevice`, `PGSQLConnection`, `PGSQLDevice`, `ODBCConnection`, `SimpleDevice`, `Security`, `System.Integration`, `System.Internet`, `System.Platform`) register cleanly, and `Sample.Shipping` and `Sample.Forum` fail during registration because their registration scripts start a device that opens a SQL Server connection (*A network-related or instance-specific error occurred while establishing a connection to SQL Server*). That is the reason this inventory is built from the assemblies and not from a server: the assembly route reaches `Shipping.CoordinateSelector` and the seven other classes `Sample.Shipping` registers, and a server on a bare machine cannot.

## Edge cases & interactions

- **An assembly with the attribute whose `GetClasses()` throws, or whose `GetTypes()` throws `ReflectionTypeLoadException`.** Fail the test naming the assembly and the inner exception; never swallow it into a silently short inventory, because a short inventory makes the dependent documentation check report false defects. Verified by inspection of the generator plus one deliberate check that the row count is non-zero and that both engine assemblies appear.
- **Two assemblies registering the same class name.** The engine would reject the second: `BaseObjects.Validate` raises `DuplicateObjectName` under `USEOBJECTVALIDATE`. The generator sees no such conflict, so it must report one itself rather than writing a duplicate row. There is none today; assert it, so that the day one appears it is this test that says so and not a customer's server failing to start.
- **A library folder holding more than one Alphora assembly, or an assembly whose name does not match its folder.** Both exist: `MSSQLDevice` carries `AlphoraMSSQLDevice.dll`, `TestFramework.Coverage.Base` carries `Alphora.Dataphor.DAE.Diagnostics.dll`, and `Connection`, `LibraryLoadingProbe`, `ODBCConnection`, `PGSQLConnection` and `System.Internet` each hold third-party DLLs beside their own. Searching for the attribute rather than for a name is what handles this; `EngineResourceTest.LibraryAssemblyPath`'s remarks already record the two mismatches.
- **A `Debug` and a `Release` layout disagreeing.** Code under `#if DEBUG` could in principle register a class in one configuration and not the other, and CI runs both. Nothing does today - assert by running the fixture in both, which CI does anyway; if the day comes, the fixture is where the difference has to be declared rather than papered over.
- **Test-only libraries are in the inventory.** `LibraryLoadingProbe`, `TestFramework.Coverage.Base` and `TestFramework.SQLRecorder` register classes and are in the runtime layout but not in an installed product. They belong in the file, because the file's subject is the layout the suite runs against; but a documentation example naming one of them would resolve here and fail for a customer. Park a `NOTE:` at the site saying so, with the condition: if a page ever names a `TestFramework.*` or `LibraryLoadingProbe.*` class, the consumer needs a shipped-only view of this file. Not a ticket.
- **Ordering and line endings have to be deterministic**, or the file churns on every run on a different machine. Sort with an ordinal comparison, not a culture-aware one, and write LF explicitly rather than letting the platform choose.

## Tests

The fixture *is* the test; it is a characterization test of what the product registers, which the project's testing rule asks for. No other test is owed: the generator is not a behaviour of the product, and the second assertion is what keeps the generator honest.

## TODO

- Read `tests/DAE.Server.Tests/EngineResourceTest.cs`:159-240 first - its `LayoutLibraryContext` and `LibraryAssemblyPath` are the load mechanism, and its remarks are the reason it has to be that mechanism.
- Write the generator: every `*.dll` under `TestEnvironment.LayoutDirectory`, filtered by `DAERegisterAttribute`, `GetClasses()` invoked on the named type, rows of (name, library, assembly simple name).
- Write `tests/goldens/registered-classes.txt` and the comparison, with `DATAPHOR_UPDATE_REGISTERED_CLASSES` to rewrite it.
- Add the second assertion: an `InProcessTestFixture` with no libraries, `System.RegisteredClasses` read through it, compared with the two engine assemblies' rows.
- Cover the edge cases above: a registration that throws fails loudly, the inventory is non-empty and holds both engine assemblies, and no class name is registered twice.
- Add `DATAPHOR_UPDATE_REGISTERED_CLASSES` to AGENTS.md's "Build and test" section beside the other update variables.
- Build, then run the new fixture by name with `--filter` and nothing else (the project's fix-and-implement test rule). Name the filter in the handoff.
- No migration note: nothing an application, a deployment script or a C# extension can read is added or changed. Say so in the handoff rather than leaving the reader to check.
