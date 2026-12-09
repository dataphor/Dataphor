description: A form, editor or database driver that a customer extends in their own code can fail to start, because several places in the product look for their own built-in pictures and setup scripts in whichever assembly the object's class happens to come from rather than the one the files are really in.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/TextEditor/D4Editor.cs, src/windows/Dataphoria/AboutForm.cs, src/windows/ConfigurationUtility/ApplicationForm.cs, src/windows/ConfigurationUtility/ConfigForm.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, src/engine/Server/Device.Catalog/ServerCatalogDevice.cs, src/engine/DAE/Device.Catalog/CatalogStore.cs, tests/UI.Tests/RetiredDomainTest.cs, tests/UI.Tests/NodeTypes.cs, docs/migration-notes/extensions-user-interface.md, docs/migration-notes/devices-and-connections.md, docs/migration-notes/extensions-catalog.md
repro: verified
----
# A built-in picture or script looked up against the wrong assembly

## The one thing that is wrong

Several classes carry files inside their own assembly - a warning icon, a toolbar bitmap, the SQL and D4 scripts that seed a catalog - and read them back at run time with `GetManifestResourceStream`. That call has to be made on an assembly, and these places name it as `GetType().Assembly`: *the assembly of this object's run-time class*. That is the right answer only while nobody derives from the class. Derive from it in another assembly, as a customer extension does, and the lookup goes to **that** assembly, which does not carry the file; the call answers null and the next statement - a `Bitmap` or `Icon` constructor, a `StreamReader` - throws. The error names the reader, not the missing file, so it reads as a broken picture rather than a wrong assembly.

**The rule to hold:** name the assembly through a class known to live in it - `typeof(SomeClassInThisAssembly).Assembly` - not through the object's run-time class. `Strings` in the control library is the example to copy, and `DBFile.InitializeImages` and `BaseForm.EmbedErrors` are the two sites already fixed this way, each with a comment at the site saying why.

This is not a .NET 10 regression: it behaves identically on .NET Framework.

## Reproduced, 2026-12-09

Debug build of `Dataphor.slnx`, then a throwaway console program in the scratchpad that declares subclasses of the shipped classes **in its own assembly** - which is the whole of what a customer extension does differently - and runs the product's own expression. Output, trimmed:

```
ConfigForm (the shipped class): constructed, no fault
DerivedConfigForm (subclass in another assembly): System.ArgumentNullException: Value cannot be null. (Parameter 'stream')
MSSQLDevice.RegisterSystemObjectMaps [SystemCatalog.d4]: GetType().Assembly (Probe) -> null | typeof(MSSQLDevice).Assembly (AlphoraMSSQLDevice) -> 123525 bytes
MSSQLDevice.EnsureOperators    [SystemCatalog.sql]: GetType().Assembly (Probe) -> null | typeof(MSSQLDevice).Assembly (AlphoraMSSQLDevice) -> 25151 bytes
PostgreSQLDevice.RegisterSystemObjectMaps [SystemCatalog.d4]: GetType().Assembly (Probe) -> null | typeof(PostgreSQLDevice).Assembly (AlphoraPGSQLDevice) -> 106089 bytes
PostgreSQLDevice.EnsureOperators    [SystemCatalog.sql]: GetType().Assembly (Probe) -> null | typeof(PostgreSQLDevice).Assembly (AlphoraPGSQLDevice) -> 19280 bytes
Dataphoria.LoadBitmap  [...Images.Customize.bmp]: GetType().Assembly (Probe) -> null | typeof(Dataphoria).Assembly (Dataphoria) -> 248 bytes
D4Editor.InitializeStatusBar [...Images.Rider.gif]: GetType().Assembly (Probe) -> null | typeof(Dataphoria).Assembly (Dataphoria) -> 9420 bytes
ApplicationForm.SetImages [...Images.Running.ico]: GetType().Assembly (Probe) -> null | typeof(ConfigForm).Assembly (DAEConfigUtil) -> 1406 bytes

version of the assembly of the run-time class:
  DerivedMSSQLDevice   -> 1.0.0.0   (Probe)
  MSSQLDevice's own    -> 4.0.0.0   (AlphoraMSSQLDevice)
```

The first two lines are the whole product path, reached: the shipped dialog constructs, and a subclass of it declared elsewhere throws inside its own constructor. The rest evaluate the exact expression at each remaining site against a run-time class declared in another assembly, which is what the product's line computes - the three Windows Forms ones by type rather than by constructing the object, because constructing those creates a notification icon, a five-second timer or a whole development environment. The last pair is the version arm below. The probe is deleted; nothing in the repository depends on it.

Also confirmed while the sites were open: both device assemblies embed their two scripts under exactly the unqualified names the code asks for (`SystemCatalog.d4`, `SystemCatalog.sql`), so the base classes themselves are fine - the fault is only in the subclass case.

## The sites

Eight to change. Each reads a file, or reports a version, that exists in one assembly only.

| File | What it reads | Who can reach it |
|---|---|---|
| `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs` (2 sites) | `SystemCatalog.d4`, `SystemCatalog.sql` - the scripts that register the device's type and operator maps and create its server-side operators | **The most exposed of the set.** A device is instantiated from a D4 class name, so deriving from a shipped device in a customer assembly and registering that is a supported thing to do |
| `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs` (2 sites) | the same two, its own copies | as above |
| `src/windows/Dataphoria/TextEditor/D4Editor.cs` | the status bar's `Rider.gif` | A real extension point: the catalog's `Designers` table stores `"<type>,<assembly>"` strings that `Dataphoria.OpenDesigner` hands to `Type.GetType`, so a customer can register a designer class of their own that derives from this one (`tests/UI.Tests/DesignerRegistrationTest` documents the contract) |
| `src/windows/Dataphoria/Dataphoria.cs` | three toolbar bitmaps through the private `LoadBitmap` | Only a subclass of the development environment itself - unlikely, but the class is public and non-sealed |
| `src/windows/ConfigurationUtility/ApplicationForm.cs` (2 sites) | the tray icon and the window's status bitmap | Nothing: `DAEConfigUtil` is an executable nobody references. Fixed for the rule's sake, not for a reachable fault |
| `src/windows/ConfigurationUtility/ConfigForm.cs` | the dialog's window icon | as above - and it is what the reproduction above used as its probe |

Two more are the same mistake about a **version** rather than a file, and both are one line:

| File | What it reports |
|---|---|
| `src/engine/Server/Device.Catalog/ServerCatalogDevice.cs` | the `Version` column of the `System.ServerSettings` table. `Engine.CreateCatalogDevice` is virtual and `Server` overrides it, so a `Server` subclass in another assembly can return a derived catalog device - and the server would then report that extension's assembly version as the product's. Reachable, and wrong rather than fatal |
| `src/windows/Dataphoria/AboutForm.cs` | the version in the about box |

## The one site that must not be changed

`src/engine/DAE/Device.Catalog/CatalogStore.cs:147` reads `Alphora.Dataphor.DAE.SystemStoreCatalog.sql` from `_store.GetType().Assembly` - the run-time class of the catalog **store** object it was handed - and that is correct: each of the three stores (SQLite, SQL Server, PostgreSQL) embeds its own copy of that file, and a store is *expected* to bring one. `StoreContractTests.cs:188` already asserts exactly that, per store, which is the evidence. So the rule is about intent, not spelling: asking the run-time class is right when every derived class brings its own copy of the file, and wrong when the file lives in one assembly only.

`src/client/Frontend.Client/ScriptAction.cs:385` (`node.GetType().Assembly`) is the second deliberate one: it collects the assemblies a script's own nodes came from, where the run-time class is the entire point.

## The test

**One new fixture, which is the guard the ladder asks for rather than a case per site.** Most of these sites cannot be reached by a test at all - the two devices need a live SQL Server *and* a registered derived device, the tray program creates a notification icon and writes under `%ProgramData%`, and the development environment is a whole program - so a case per site would cover the two cheapest sites and leave the exposed ones bare. What covers all of them, and anything added later, is a source assertion: **under `src` and `libraries`, the only occurrences of `GetType().Assembly` are the recorded ones where the run-time class is deliberately the answer.**

`tests/UI.Tests/RetiredDomainTest.cs` is the shape and the precedent to copy almost line for line: it already reads the checked-in C# under exactly those two roots through `TestRepository.CheckedInSources` and asserts the set of matches is equivalent to a recorded list of allowed occurrences. The new fixture belongs beside it in `tests/UI.Tests` for the same reason that one does - that is where the repository's source-reading helper lives - even though most of what it reads is not user-interface code. Say so in its remarks.

Details that matter:

- The pattern must not match `GetType().AssemblyQualifiedName`, which is a different thing and appears three times in `Compiling/Compiler.cs` - anchor it, e.g. `GetType\(\)\.Assembly(?![A-Za-z])`.
- Skip lines that start with `//`, as `HardCodedResourceNameTest` does: the comments at `DBFile.cs:325` and `BaseForm.cs:494` quote the wrong spelling while explaining it, and would otherwise fail the pass.
- After this ticket the allowlist has exactly two entries: `CatalogStore.cs` and `ScriptAction.cs`. Each entry carries the one-line reason, because the reason is the whole value of the list - a future reader adding a third has to write down why the run-time class is what they mean.
- The failure message has to teach the rule, not just report a count: name the file and line and say to use `typeof(<a class in this assembly>).Assembly`, or to add the site to the list with its reason.

No new behavioural case. The reproduction above is recorded in this ticket and the guard makes the wrong spelling fail a test run, which a behavioural case on the one constructible site would not do for the seven others.

**Rejected alternative, so review need not re-derive it:** giving each assembly a `static class ThisAssembly` (or routing every resource read through one helper) would make the mistake harder to write, but it is a diff through five assemblies with no behaviour change, and a helper still takes whichever type it is handed. The guard buys the same enforcement for one new file.

## Migration notes

The rule is that a change a custom C# extension could notice gets an entry in the same commit. **An entry for each class whose subclass starts working, and no entry for the ones nobody can extend** - say which got none and why in the handoff. Recommended filing, following the two entries already in the tree:

- `docs/migration-notes/extensions-user-interface.md` - already holds the `DBFile` and `BaseForm` entries this is the rest of; the `D4Editor` and `Dataphoria` sites go here, as does the about box's version if it is worth one.
- `docs/migration-notes/devices-and-connections.md` - the two devices. That page already records facts in the form "which a custom C# extension deriving from it would see", so it is the right page rather than `extensions-engine.md`.
- `docs/migration-notes/extensions-catalog.md` - `ServerCatalogDevice`, whose subject (the catalog device and its session) that page owns.
- **No entry** for the two configuration-utility forms: `DAEConfigUtil` is an executable, nothing references it, and no extension can derive from its dialogs.

Each entry needs its `Look for` cell naming the literal strings an application would contain - the class name, the member name, and `GetType().Assembly`, as the two existing entries do. Then `python tools/docs-migration-notes/check_notes.py`, and `python tools/docs-size-check/check_size.py` for the 4,000-word page cap.

## Not the same subject

`backlog/debt-uncovered-assembly-resource-names` is about whether the *names* of the packaged files are recorded anywhere, and says in its own body that this ticket is a different thing: the lookup's target, not the file's name. Do not fold either into the other.

## Note on the ticket this replaces

The `fix/` ticket said most of the named projects were not converted yet and invited a converter to fix their sites in passing. That is stale: `Dataphoria`, `DAE.Service.ConfigurationUtility`, `DAEDeviceMSSQL` and `DAEDevicePGSQL` are all in `Dataphor.slnx` and all build. There is no conversion left to wait for, which is why this is one ticket for the whole set.

## TODO

- Change the six file-lookup sites to name their own assembly through a class in it: `MSSQLDevice.cs` (2), `PostgreSQLDevice.cs` (2), `D4Editor.cs`, `Dataphoria.cs`, `ApplicationForm.cs` (2), `ConfigForm.cs`. One short comment at each, in the manner of the one at `DBFile.InitializeImages` - say that the file lives in this assembly only, not merely what the line now says.
- Change the two version lookups: `ServerCatalogDevice.PopulateServerSettings` and `AboutForm`.
- Leave `CatalogStore.cs:147` as it is and add a comment there saying why the run-time class is correct for it - each store embeds its own copy - and pointing at `StoreContractTests`.
- Mind the source hygiene: the two device files are space-indented, the `src/windows` and `src/engine` files are tab-indented, and several carry a byte-order mark. Preserve each file's indentation, line endings and byte-order-mark state.
- Add the guard fixture to `tests/UI.Tests`, modelled on `RetiredDomainTest`, with the two-entry allowlist and the teaching failure message described above.
- Add the migration-note entries, then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: the new fixture, and the existing `tests/UI.Tests` fixtures that cover the changed files - `--filter` on `HardCodedResourceNameTest`, `DataphoriaResourceTest`, `ConfigurationUtilityStartupTest`, `DataphoriaFormConstructionTest`, `RetiredDomainTest`. For the devices, the live passes that actually run `RegisterSystemObjectMaps`: `LiveDeviceTest` and `LivePGSQLDeviceTest` in `tests/DAE.Server.Tests`, with `DATAPHOR_TEST_MSSQL` and `DATAPHOR_TEST_PGSQL` set (the root `AGENTS.md` has the connection strings; SQL Server Express LocalDB and a local PostgreSQL are both reachable on this machine). Name the filters used in the handoff.
