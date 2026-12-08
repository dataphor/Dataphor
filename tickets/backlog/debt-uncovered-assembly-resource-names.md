description: Decide whether to record the names of the pictures, message tables and scripts packaged inside the eight shipped assemblies that no test currently records, so that renaming one of them fails a test run instead of showing up as a blank message or a program that will not start.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/EngineResourceTest.cs, tests/UI.Tests/ControlResourceTest.cs, src/client/DAE.Client/, src/client/DAE.Client.Provider/, src/hosts/Host/, src/engine/Store.MSSQL/, src/engine/Store.PGSQL/, libraries/PGSQLDevice/, src/windows/Frontend.Client.WPF/, src/windows/ConfigurationUtility/
tradeoffs: Deriving each assembly's expected names from its pre-port project file in history is careful, one-at-a-time reading for eight assemblies, and a maintainer may reasonably judge that the renames it guards against are rare enough to live with - the five fixtures that already do this cover the assemblies whose resources a user meets most.
----
# The assemblies whose packaged file names nothing records

## What this is about

Several assemblies in this product carry files inside themselves - error message tables, pictures, and the SQL and D4 scripts that set a database up - and the code that reads one back names it as a string. Nothing in a build checks that the name still matches: a read that misses answers "nothing" rather than failing, so the first sign of a renamed file is a blank error message, a missing picture, or a program that stops at the moment it first needs the file.

Five test fixtures record those names today, one assembly at a time, and a sixth kind of file in two of them. Four are in `tests/UI.Tests` (`ControlResourceTest`, `DataphoriaResourceTest`, `FrontendClientResourceTest`, `WindowsClientResourceTest`) and cover the four Windows assemblies; `tests/DAE.Server.Tests/EngineResourceTest.cs`, added by `test-engine-resource-names`, covers seventeen engine, server and D4 library assemblies.

**Eight assemblies this repository builds carry such files and are in none of those fixtures.** Measured 2026-12-01, by reading the packaged file names off every assembly in the runtime layout (`artifacts/layout/<config>/bin` and `.../Libraries`) and subtracting the assemblies those five fixtures name:

| Assembly | Files it carries | What they are |
|---|---|---|
| `Alphora.Dataphor.DAE.Client` | 2 | the data-access client's two message tables |
| `Alphora.Dataphor.DAE.Client.Provider` | 1 | the ADO.NET provider's message table |
| `Alphora.Dataphor.DAE.Host` | 1 | the host library's message table |
| `Alphora.Dataphor.DAE.MSSQL` | 1 | the SQL that creates a SQL Server catalog store |
| `Alphora.Dataphor.DAE.PGSQL` | 1 | the SQL that creates a PostgreSQL catalog store |
| `AlphoraPGSQLDevice` | 2 | the PostgreSQL device's two setup scripts |
| `Alphora.Dataphor.Frontend.Client.WPF` | 2 | the WPF control library's compiled resources |
| `DAEConfigUtil` | 12 | the service configuration utility's four dialogs and eight pictures |

The two catalog-store entries are worth singling out: both carry their SQL under exactly the name the SQLite store carries its own under, and all three are read the same way. The SQLite one is recorded by the new fixture; its two siblings are not. The configuration utility is the largest gap by count, and its pictures are the kind whose absence stops a window from opening at all.

One step of that entry is already paid for (noted in review of `bug-config-utility-needs-elevation`, 2026-12-08): `tests/UI.Tests` now references the configuration utility's project, so a fixture there can load `DAEConfigUtil` and read its packaged file names. `HardCodedResourceNameTest` already does, for the six picture names its source spells out.

## Why this was left out of `test-engine-resource-names`

That ticket ported a table of names that already existed, carried by a throwaway harness and derived during the conversion from the legacy naming rules. It did not widen it, and that is the whole reason these eight are not in it.

**Corrected in review (2026-12-01).** The ticket originally said there was no record of what these files were called before the port, and that a table built now could therefore only be a snapshot of today's build. That is wrong. The project files as they stood before the port are in history - the last .NET Framework state of the tree is commit `02013156`, and each project file there carries its `RootNamespace` and lists its packaged files explicitly, with the `DependentUpon` metadata the legacy naming rules read. That is the same input the ported table was computed from, so the legacy names for these assemblies can be derived exactly the same way, and the result is a compatibility claim and not a snapshot. Seven of the eight have such a file; the eighth, `Alphora.Dataphor.DAE.Host`, is an assembly this port created and so has no earlier state to compare with - its one file is new, and today's build is the only record there can be.

Spot-checked while correcting this, as evidence that the comparison is not empty: the legacy data-access client packaged five files and today's packages two. The three that went are small pictures for the design-time components that `ui-client-layering` removed; the files are gone from the tree and nothing refers to them, so this is a deliberate removal and not a defect. But it is the kind of difference the comparison surfaces, and nobody had looked.

So the work is a reading job, and the question for a maintainer is whether it is worth doing for eight assemblies at once or at all. If yes, the shape is settled: the same fixture shape as the five that exist, with each table saying which pre-port project file its names were derived from, and `Alphora.Dataphor.DAE.Host`'s kept visibly apart as taken from the build of a given date.

## What it is not

Two open tickets are about resources and are **different subjects**; do not fold this into either.

- `debt-third-party-resource-guard` asks whether the pictures and strings inside **third-party** binaries can still be *read* at all on modern .NET - a question about the reader, not about names, and about assemblies this repository did not build.
- `bug-resource-lookup-breaks-a-subclass-in-another-assembly` is about code that reads a file from **whichever assembly a class happens to live in**, which breaks for a customer's subclass. That is the lookup's target, not the file's name.

## Use cases and expectations

- A developer renames a `.resx` or moves a `.cs` file in one of the eight, and the test run says which assembly's file list changed and how, rather than a user meeting a blank message months later.
- Someone turns `EmbeddedResourceUseDependentUponConvention` back on, or removes it from `Directory.Build.props`, and every affected assembly is named at once. (The existing fixtures already catch this for twenty-one assemblies, so this is a widening, not a new capability.)
- The table drains or grows with the build: adding a message table to one of the eight is a one-line diff in the test, which is the point - the change becomes visible to a reviewer.
