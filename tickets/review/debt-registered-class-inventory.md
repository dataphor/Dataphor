description: The list of plug-in class names the product accepts is now a tracked file, with a test that rewrites it on demand and fails when it drifts; this reviews that work.
architecture: docs/modernization-plan.md#ws8-documentation
files: tests/DAE.Server.Tests/RegisteredClassInventoryTest.cs, tests/DAE.Server.Tests/LayoutAssemblies.cs, tests/DAE.Server.Tests/EngineResourceTest.cs, tests/goldens/registered-classes.txt, AGENTS.md, docs/contributing/build-and-test.md
----
# A tracked inventory of the classes the product registers

## What landed

`tests/goldens/registered-classes.txt` - 1,521 rows, tab separated, sorted by class name then library, LF, no byte-order mark, six comment lines of header. One row per plug-in class a D4 `class "..."` string can name: the name, the D4 library whose registration adds it, the simple name of the assembly whose `GetClasses()` declares it.

`tests/DAE.Server.Tests/RegisteredClassInventoryTest.cs` - the fixture that generates and keeps it. Two cases, one sweep shared between them (a static `Lazy`), one engine start for the fixture:

- `TheInventoryIsWhatTheRuntimeLayoutRegisters` compares the file with the sweep character for character. `DATAPHOR_UPDATE_REGISTERED_CLASSES=1` writes it instead and then fails the run anyway, the way the three other update variables behave. It also carries the soundness checks the ticket asked for, reported before the file comparison so that a short sweep does not read as a file that needs rewriting: no generation problem, a non-empty inventory, a row from each of the two engine assemblies, and no class name registered twice (case-insensitively, which is how `SettingsList` and `Schema.Objects` compare).
- `TheSystemLibraryRowsAreWhatARunningEngineRegisters` starts a server with no library at all (the base fixture's default), reads `System.RegisteredClasses` through it, and asserts that its rows equal the generated rows whose library is `System`, in both directions - 1,091 of the 1,521 rows. It also reports any engine row against a library other than `System`, since this server carries none.

`tests/DAE.Server.Tests/LayoutAssemblies.cs` - **new shared file**; this is the move the ticket asked about. `EngineResourceTest.LayoutLibraryContext` and its one shared instance moved here, with the remarks that say why reading a layout assembly needs a context of its own. `EngineResourceTest.LayoutLibrary` is now a one-line call into it; `LibraryAssemblyPath` stayed in `EngineResourceTest`, because that is a name-to-path lookup for its own nine-assembly table and the new sweep walks files instead. The load context did change shape in the move: it is now one context per folder, probing its own folder and then the other library folders before falling back to the default context, where the old one returned null for everything. The sweep needs that - `GetClasses()` calls `GetTypes()`, which `AlphoraMSSQLDevice` cannot survive without `Alphora.Dataphor.DAE.Device.SQL` from `Libraries/SQLDevice`, and `System.Internet` not without its own `Newtonsoft.Json`. `EngineResourceTest` only reads manifest resource names and one type, so the widening cannot change its answers; its three cases pass.

`AGENTS.md` "Build and test" and `docs/contributing/build-and-test.md` gained the new variable: "five remaining variables" is now six, and the doc's "three passes" is now four with a table row.

## How to run it

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RegisteredClassInventoryTest"
```

To rewrite the file: `DATAPHOR_UPDATE_REGISTERED_CLASSES=1` with the same command. It writes `tests/goldens/registered-classes.txt` and fails, naming the row count; the diff is the review.

## What to check, and what was measured

- **The reflection route agrees with a running engine.** This is the assertion that makes the rest of the file credible, and it passes: 984 rows from `Alphora.Dataphor.DAE` and 107 from `AlphoraDataphorServer`, 1,091 together, equal in both directions to what a bare engine's `System.RegisteredClasses` holds. Worth confirming that the comparison is really two-sided and not a subset test.
- **The library column's rule.** The System library's two assemblies are taken from `typeof(Engine).Assembly` and `typeof(Server).Assembly` - the same two expressions `Engine.LoadSystemAssemblies` and `Server.LoadSystemAssemblies` register, so the rule is the product's rather than a guess - and every other registering assembly's library is the `Libraries/<folder>` it sits in. The ticket's rule "a `bin/` assembly belongs to `System`" turned out to be wrong and was not implemented: `Alphora.Dataphor.DAE.Connection.PGSQL.dll` is in `bin/` as well, because the PostgreSQL catalog store needs it, and it carries a registration - under that rule its one class would have been attributed to `System`, which no engine would agree with. Instead `bin/` produces no rows and `CheckTheBinFolder` holds the rule to the layout: a registering assembly there must be one of the two engine assemblies or have a copy under `Libraries/`, else the case fails saying so. Measured 2026-12-13: of the 17 registering assemblies, exactly those three are in `bin/`.
- **The filter is the attribute, read from metadata.** `DeclaresARegistration` opens each file with `PEReader`/`MetadataReader` and looks for an assembly-level `DAERegisterAttribute` without loading anything; only the 17 that carry one are loaded. Measured: the layout holds 240 `.dll` files, the same count in Debug and Release. The point of not loading the other 223 is that most are third-party, and resolving their dependency graphs is work the metadata makes unnecessary - but it does mean the attribute is matched by full type name in metadata rather than by type identity. Worth a look.
- **Ticket figures that did not survive measurement.** The ticket said "12 assemblies under `Libraries/` carry a registration and 11 third-party ones beside them do not"; the actual counts are 15 registering assemblies under `Libraries/` and 8 third-party `.dll` files beside them, plus the two engine ones, so 17 in all. The ticket's "34 library folders" is 35. The 1,091 System figure and the `Sample.Shipping` eight were confirmed.
- **Determinism.** Rows sorted with `StringComparer.Ordinal`, newline written as `'\n'` explicitly, file written as UTF-8 with no byte-order mark. The sweep walks files in ordinal path order. `tests/goldens/** text eol=lf` in `.gitattributes` already covers the checkout.
- **Debug and Release agree.** Both configurations were built and the fixture run in each; the same file satisfies both, so nothing registers under `#if DEBUG` today.

## Known gaps, honestly

- **The failure path for a `GetClasses()` that throws is verified by inspection only.** Nothing in the layout throws, and contriving an assembly that does would mean adding a broken library to the tree. What is in place: the load and the invoke are each wrapped, the reason is recorded as a problem rather than swallowed, `TargetInvocationException` is unwrapped, and `Describe` prints up to three distinct `LoaderExceptions` of a `ReflectionTypeLoadException` because that exception says nothing in its own message. The ticket set inspection as the bar for this, with the non-empty and both-engine-assemblies checks as the live guard against a silently short inventory.
- **The 430 library rows are pinned by nothing but the file.** Only the System rows are held against a running engine; a library's `GetClasses()` producing something different under a real server than under this sweep would not be caught. The reason is in the fixture's remarks: registering every library the layout carries needs a database, which is the whole reason the inventory is built from assemblies.
- **The sweep reads `Libraries/` and `bin/` and nothing else.** Those are the layout's only two top-level folders today and the engine's only two load paths; a third folder holding a registering assembly would be missed with no complaint.
- **`LayoutAssemblies` is one of three copies of this shape in the suite, now two in this project.** `tests/UI.Tests/ThirdPartyResourceTest.ShippedAssemblyContext` is the third and cannot be served from here - different test project, and it reads `bin/` too, where probing a folder first would be wrong. Both files point at each other.
- The fixture derives from `InProcessTestFixture`, so the file-comparison case pays for an engine start it does not need. One start per fixture, measured at well under a second of the five-second run; the ticket chose one fixture.

## Tripwires parked

- `tests/DAE.Server.Tests/RegisteredClassInventoryTest.cs`, `NOTE:` above the fixture: the inventory covers the layout the suite runs against, so the test-only libraries (`LibraryLoadingProbe`, `TestFramework.Coverage.Base`, `TestFramework.SQLRecorder`) are in the file although no installed product carries them - a documentation example naming one of their classes would check out here and fail for a customer. Condition: if a page ever names a `TestFramework.*` or `LibraryLoadingProbe.*` class, the consumer needs a shipped-only view of the file.
- `tests/DAE.Server.Tests/LayoutAssemblies.cs`, `NOTE:`: a run holds the layout's own assembly files mapped until the test process exits, so a build running at the same time as a test run could fail to mirror the layout. Carried over from `ThirdPartyResourceTest`, which says the same thing for the same reason; nothing in CI or the ticket runner does both at once.

## Tests

| Test | What it verifies |
|---|---|
| `RegisteredClassInventoryTest.TheInventoryIsWhatTheRuntimeLayoutRegisters` | The tracked file is exactly what the runtime layout's assemblies register, and the generated inventory is sound - non-empty, both engine assemblies present, no class name registered twice, no assembly that failed to load or whose `GetClasses()` threw. |
| `RegisteredClassInventoryTest.TheSystemLibraryRowsAreWhatARunningEngineRegisters` | The System-library rows the reflection sweep produces equal, in both directions, what a bare in-process engine publishes as `System.RegisteredClasses`. |

No other test is owed: the generator is not a behaviour of the product, and the second case is what keeps it honest. Nothing was mocked and no existing expected value was changed.

## Test commands run

Build in both configurations (`dotnet build Dataphor.slnx`, then `-c Release`), both clean. Then, per the project's fix-and-implement rule, one filtered run in each configuration:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RegisteredClassInventoryTest|FullyQualifiedName~EngineResourceTest|FullyQualifiedName~LibraryLoadingTest"
```

11 passed, 0 failed, 10 s. `EngineResourceTest` because this ticket changed it; `LibraryLoadingTest` because it is the fixture that registers library assemblies into a running server's default context, which is the thing a new layout-assembly sweep could perturb. The Release run was the first two filters only - 5 passed. `python tools/docs-size-check/check_size.py`, `python tools/docs-migration-notes/check_notes.py`, `python tools/docs-link-check/check_links.py` and `python tools/path-hygiene-check/check_paths.py` all clean.

No whole test project and no part command, per the project rule; widening is review's call. Review would reasonably add the other fixtures that register libraries against a server - `FrontendDerivationGoldenTest`, `SamplesCorpusTest`, `ReferenceSignatureGoldenTest` - since this ticket introduced a process-wide assembly-loading sweep into the same test assembly.

## No migration note

Nothing an application, a deployment script or a C# extension can read is added or changed: the work is a test fixture, a file under `tests/goldens/`, and two documentation edits. No D4 semantics, no registered class name, no assembly name, no file format, no error code, no contract, no port, no public type or member.
