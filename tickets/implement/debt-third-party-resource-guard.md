description: Add a test that reads every picture and every string packaged inside the third-party libraries this product ships, so that the next one that cannot be read on a modern .NET is caught by a test run rather than by a program that will not start.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/ThirdPartyResourceTest.cs, tests/UI.Tests/UI.Tests.csproj, tests/TestFixtures/TestFixtureEnvironment.cs, tests/DAE.Server.Tests/EngineResourceTest.cs, tests/DAE.Server.Tests/HostProgramTest.cs, docs/architecture/third-party-code.md, docs/architecture/third-party-code/resource-guard.md, docs/README.md, AGENTS.md
difficulty: medium
----
# A test that reads every resource of every third-party assembly this product ships

## Why

The development environment could not open a window for a month because of data inside a checked-in binary that nothing in a build looked at. A .NET Framework assembly whose `.resx` held a picture keeps that picture in its compiled resources as a BinaryFormatter payload, and .NET 9 and later refuse to deserialize one: reading the entry throws `NotSupportedException`, *BinaryFormatter serialization and deserialization are disabled within this application*, and the program using it fails at whatever moment it first needs that picture. Two of the five binaries the tree used to carry were affected; both are gone now, replaced by packages, and `docs/architecture/third-party-code.md` holds the measurement that found them.

What is still not covered is the class: **nothing fails a build or a test run when a binary like that is added, or when one that reads today stops reading after a framework upgrade.** The measurement is mechanical - load each assembly, enumerate every resource set, read every entry, see which throw - and the whole sweep over everything this product ships takes about half a second. `AGENTS.md` carries it as a rule for people to remember ("mind this before adding a `<Reference>` to any pre-.NET-Core binary, and measure it the way K48 was measured"). A rule nobody can forget is better than a rule everybody is told to remember.

## What was settled in planning, and what was measured

The `plan/` ticket left one design question open - whether the subject is "the files in `external/`" or "every assembly the runtime layout ships that this repository did not build" - and that question is now closed in favour of the second, because `external/` is empty and the directory is gone (`37.5-ui-editor-and-docking`), so the first has no subject at all. The anchor moved with it, from the Windows-client workstream to WS3: the subject is no longer only the Windows programs' binaries but everything the product ships, including the database drivers in the library folders, and the deliverable is a suite addition.

Everything below was measured by hand on 2026-12-12 with a throwaway console program over `artifacts/layout/debug` and `artifacts/layout/release` (both gave identical figures), on .NET 10. **These numbers are what the implementation should reproduce**; they are not asserted as such in the fixture (see *What not to pin*).

| | Debug and Release |
|---|---|
| Project assets named by the seven `bin/*.deps.json` files | 26 |
| Layout shipped-package manifest | 537 `file` lines, 528 of them ours (`-`), 9 from packages |
| Files under `bin/` and `Libraries/`, ours | 41 |
| **Third-party managed assemblies** | **192** (46 directly in `bin/`, 130 satellite resource assemblies in culture folders, 8 under `bin/runtimes/<rid>/`, 8 in library folders) |
| Native files skipped | 8 |
| Resource sets read | 176 |
| Entries read | 101,324 |
| Raw (non-set) manifest resources skipped | 71 |
| **Failures** | **0** |
| Time | about 400-500 ms for the sweep, about 100 ms for the classification |

## How the fixture decides what this repository did not build

By exclusion, which is the safe direction: **everything managed is swept unless there is positive evidence that we built it.** A third-party assembly wrongly classified as ours is the hole this guard exists to close; one of ours wrongly swept costs a few milliseconds and nothing else, so no assertion is needed against that direction.

The evidence is in two places, both already written by the build and both already read by other checks:

- **`bin/*.deps.json`** - each `libraries` entry carries a `type`, and the `runtime` and `runtimeTargets` assets of a `project` entry are ours. `HostProgramTest` in `tests/DAE.Server.Tests` already walks these files and compares assets by file name; read it before writing the parse. Do **not** treat a `reference`-type entry as evidence of either kind: the 19 of them in this layout are the repository's own assemblies arriving through the `SkipGetTargetFrameworkProperties` references in `tools/layout/Layout.csproj`, every one of which is also named as a `project` asset somewhere (measured: 0 names appear only as `reference`), and the same entry shape is what a loose third-party `<Reference>` would produce - so a file that is only ever a `reference` asset must be swept, not trusted.
- **`artifacts/layout/<configuration>-shipped-packages.txt`** - the layout writes one `file <id>/<version>|- <path>` line per file it places in a library folder, and the `-` owner means the build produced or copied it rather than a package. This is the only record of a library folder's provenance; `tools/notices-check/README.md` has the format. A manifest that cannot be read is a **test failure** with a build-the-layout message, never a silent pass - the same rule the notices check follows.

Managed and native are told apart with `System.Reflection.PortableExecutable.PEReader.HasMetadata` (`System.Reflection.Metadata` is in the shared framework; it needs no package). **Catch `BadImageFormatException` around it and treat the file as native**: the layout carries the Linux (ELF) and macOS (Mach-O) builds of `SQLite.Interop.dll` under `bin/runtimes/`, which are not PE files at all, and `HasMetadata` throws on them rather than answering false.

## How the fixture loads and reads

**One `AssemblyLoadContext` per folder, probing that folder.** `EngineResourceTest.LayoutLibraryContext` in `tests/DAE.Server.Tests` is the precedent and its remarks give the reason: loading the layout's copy into the default context would shadow, for every fixture that runs afterwards, whatever copy the test process already has under the same identity. The delta here is that `Load` must look for `<name>.dll` in the subject's own folder first and only then return null: measured, a context that resolves nothing fails `Microsoft.CodeAnalysis.CSharp`'s and `Microsoft.CodeAnalysis.VisualBasic`'s sets with `FileNotFoundException` for `Microsoft.CodeAnalysis`, because reading a set can need the subject's siblings. Returning null for everything else is what keeps Windows Forms, WPF and System.Drawing types coming from the default context, where the types a picture deserializes into already live.

**Read through `ResourceManager.GetResourceSet`, never a `ResourceReader` directly.** This is the trap the plan ticket recorded: a .NET Framework assembly's set is read by `System.Resources.ResourceReader`, while an SDK-built assembly's set names `System.Resources.Extensions.DeserializingResourceReader` and refuses the plain reader, so a sweep with the wrong reader reports a failure that is not there. `ResourceManager` picks the reader each format needs. Use `GetResourceSet(CultureInfo.InvariantCulture, true, true)` and touch `entry.Value` for every entry, as `DataphoriaResourceTest` already does - enumerating a set is what deserializes the values, and a lazy reader would otherwise leave the payload untouched.

**Only manifest resources whose name ends `.resources` are sets**; strip that suffix for the `ResourceManager` base name. The other 71 are raw files (the code editor's syntax definitions and such), whose bytes are readable by definition - there is no deserialization to fail, so they are not swept.

**Satellite assemblies are ordinary subjects.** A satellite's own manifest carries the culture in the name (`Microsoft.CodeAnalysis.CSharp.CSharpResources.cs.resources`), so loading the satellite and stripping `.resources` reads it with no special case and no parent lookup; measured, all 130 of them read this way.

## What to record, and what not to pin

**Record the failures, in a table asserted in both directions**: a failure that is not in the table fails the run, and a table row whose entry now reads fails the run too, so the table drains as binaries are replaced rather than going stale. The table is **empty today**. Give it a documented row shape of assembly file name, resource set base name, entry name, exception type and the ticket that owns it, keyed on the file name rather than the full path so that the several copies of one assembly under `bin/runtimes/<rid>/` produce one row; and in the comment above it, point at the measurement table in `docs/architecture/third-party-code.md` as the worked example of what a row would have said when the docking library and the Ascend navigation pane were still here.

**What not to pin: entry counts.** The existing resource fixtures pin a count per set because those resources are ours and a quietly emptied set is a defect. These are not ours: the 101,324 entries are mostly package string tables, and every package bump would move them. Pinning them buys nothing and turns the fixture into a chore.

**What to pin instead, so the case cannot pass while checking nothing** (the risk being a classification change that quietly puts everything in the "ours" bucket, which no failure would report): four assemblies that must be among the subjects and must each yield at least one resource set with at least one entry. Three from `bin/` and one from a library folder, so both halves of the classification are anchored. Measured 2026-12-12: `WeifenLuo.WinFormsUI.Docking.dll` (1 set, 80 entries), `WeifenLuo.WinFormsUI.Docking.ThemeVS2005.dll` (2 sets, 45 entries, 24 of them pictures), `ICSharpCode.TextEditorEx.dll` (4 sets, 15 entries) and `System.Data.Odbc.dll` under `Libraries/ODBCConnection/` (1 set, 103 entries). Assert the last one's path is under the layout's `Libraries` folder. These four are the ones a maintainer drains deliberately when a component goes, exactly as the failure table drains.

## Where it belongs

`tests/UI.Tests/ThirdPartyResourceTest.cs`, namespace `Alphora.Dataphor.UI.Tests`, plain `[TestFixture]` - no `[Apartment(ApartmentState.STA)]`, because nothing here creates a control and the four existing resource fixtures already deserialize `ImageListStreamer` values without one. That project is the right home for three reasons: it is the one test project that is `net10.0-windows` with `UseWindowsForms` and `UseWPF`, so the types a picture deserializes into are loadable; it already holds the four fixtures that read every entry of an assembly's resource sets (`ControlResourceTest`, `DataphoriaResourceTest`, `WindowsClientResourceTest`, `FrontendClientResourceTest`); and it already references `tests/TestFixtures`, whose `TestFixtureEnvironment` is how a fixture finds the layout (`DataphoriaSyntaxModeTest` is the precedent for reading it). **`UI.Tests.csproj` needs no change**: `System.Text.Json` and `System.Reflection.Metadata` are both in the shared framework, so the fixture adds no package and no reference - read the project file to confirm it, rather than editing it.

Add one property to `TestFixtureEnvironment`, beside `BinDirectory` and `LibrariesDirectory`, for the shipped-package manifest, so that nothing else spells the pattern. `LayoutDirectory` comes from `$(DataphorLayoutDir)` through `[MSBuild]::NormalizeDirectory`, so it **ends with a separator** and the leaf name has to be trimmed off before the suffix is appended:

```csharp
/// <summary>The manifest the layout writes beside itself, naming the package each file it placed in a library folder came from.</summary>
public static string ShippedPackagesManifestPath
{
    get
    {
        string layout = Path.TrimEndingDirectorySeparator(Path.GetFullPath(LayoutDirectory));
        return Path.Combine(Path.GetDirectoryName(layout), Path.GetFileName(layout) + "-shipped-packages.txt");
    }
}
```

The install image needs no sweep of its own: it is a self-contained flattened publish of the same assemblies with no satellite assemblies and no `runtimes/<rid>/` subtrees, so its third-party set is a subset of the layout's.

## Documentation

`docs/architecture/third-party-code.md` is the page that owns the subject and it is at **1,449 of its 1,500-word cap** (measured 2026-12-12), so the guard gets a sub-page, `docs/architecture/third-party-code/resource-guard.md`, in the shape `docs/architecture/devices/postgresql-device.md` uses: a title, then one line saying it is part of the architecture and naming the parent page. The parent gets a short bold lead-in linking it, and the clause that currently reads "which is the trap `debt-third-party-resource-guard` records" is rewritten to point at the fixture - so the parent's word count barely moves. Re-measure with `python tools/docs-size-check/check_size.py` after editing. Add the sub-page to `docs/README.md`, indented under the parent's entry, as the PostgreSQL device page is.

Two edits in `AGENTS.md`: the passage about `tests/UI.Tests` gains a sentence naming the new fixture and what it sweeps, and the K48 passage ("Mind this before adding a `<Reference>` to any pre-.NET-Core binary, and measure it the way K48 was measured") is rewritten to say that a test run measures it now, naming the fixture and what to do when it fails.

**No migration note and no notices change.** Nothing here is something an application, a deployment script or a custom C# extension could notice: `TestFixtureEnvironment` is in a test-only assembly that is never packaged or shipped, and no package is added, so `THIRD-PARTY-NOTICES.txt` and the notices check are untouched.

## Edge cases & interactions

How each is handled, and how it is verified. Most are settled by the design above rather than by a test of their own - a sweep that reports zero failures today is a guard for the future, and a test per branch of it would cost more than it is worth.

- **The runtime layout was not built.** `TestFixtureEnvironment.LayoutDirectory` already throws with the command to run. Touch it once before the walk, as `EngineResourceTest` does, so a run fails with that reason rather than with hundreds of missing-file reports. *By inspection.*
- **The shipped-package manifest is missing or unreadable.** Fail the case with a message naming the file and the build command. Never fall through to "then everything in a library folder is third-party", which would pass while sweeping our own assemblies. *By inspection; the manifest's absence is not worth a case of its own.*
- **A `.dll` that is not a PE file.** The Linux and macOS `SQLite.Interop.dll`. `PEReader` throws `BadImageFormatException`; treat it as native. *Covered by the sweep itself - without the catch the fixture throws on today's layout.*
- **A native PE file.** `Microsoft.Data.SqlClient.SNI.dll` and the Windows `SQLite.Interop.dll`, 8 files in all. `HasMetadata` is false; skip. *Covered by the sweep.*
- **An assembly that cannot be loaded at all.** Report it as a failure of the case, not as a skipped subject: a shipped assembly the runtime refuses to load is at least as bad as one whose resources it refuses to read. *By inspection.*
- **`GetResourceSet` answering null.** Report, do not skip silently. Measured: happens for nothing in today's layout. *By inspection.*
- **The same assembly shipped several times** - `bin/`, `bin/runtimes/win-x64/`, a library folder. Each copy is swept (they can differ), and failures are keyed by file name so one bad assembly is one row to drain. *By inspection.*
- **A resource read that needs a sibling assembly.** Measured on `Microsoft.CodeAnalysis.CSharp`; the folder-probing `Load` is the fix, and today's layout fails without it. *Covered by the sweep.*
- **A framework assembly sitting in the layout.** Several out-of-band package assemblies (`System.ServiceModel.*`, `System.Configuration.ConfigurationManager`, `System.Security.Cryptography.Pkcs`) have shared-framework-looking names; the folder-probing context loads them from the layout, which is what the shipped programs do, so that is correct rather than a hazard. Worth one comment at the site. *By inspection.*
- **A loose `<Reference>` returning.** Such a file is named by no `project` asset, so the sweep takes it by default - the hole closes by construction rather than by anyone remembering. *By inspection of the classification rule; this is the case the whole ticket exists for.*
- **One of ours swept as third-party.** Harmless, so no assertion guards it. Say so in the comment, so a later reader does not add one.
- **The case passing while checking nothing.** The four anchor assemblies above. *Asserted.*
- **Both configurations.** CI builds and tests Debug and Release, and the fixture follows whichever layout its own build recorded. Measured identical in both.
- **Cost.** About half a second, into a project whose whole resource-fixture set currently runs in 832 ms. No idle-timeout risk.

## TODO

- Read `tests/DAE.Server.Tests/HostProgramTest.cs` (the dependency-file walk and its `NamedFiles` helper) and `tests/DAE.Server.Tests/EngineResourceTest.cs` (`LayoutLibraryContext` and its remarks) before writing anything; this fixture is the third user of both ideas and should read like them.
- Add `ShippedPackagesManifestPath` to `tests/TestFixtures/TestFixtureEnvironment.cs`, beside `BinDirectory`.
- Write `tests/UI.Tests/ThirdPartyResourceTest.cs`: the classification (project assets from `bin/*.deps.json`, ours-by-`-` from the shipped-package manifest), the walk over `bin/` and `Libraries/` for `*.dll` and `*.exe`, the managed/native split, the per-folder load context, the sweep through `ResourceManager`, the empty failure table asserted both ways, and the four anchors.
- Comment it at the density of the fixtures named above: why exclusion rather than a list, why `ResourceManager` rather than a reader, why no entry counts, what a failure-table row means and how to drain one.
- Write `docs/architecture/third-party-code/resource-guard.md`; add the lead-in and rewrite the `debt-third-party-resource-guard` clause in `docs/architecture/third-party-code.md`; add the `docs/README.md` entry. Run `python tools/docs-size-check/check_size.py`.
- Update the two `AGENTS.md` passages (the `tests/UI.Tests` description and the K48 `<Reference>` rule).
- `dotnet build Dataphor.slnx`, then `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~ResourceTest"` - the new fixture plus the five existing resource fixtures, which is the targeted set for this change (the existing 20 cases took 832 ms, measured 2026-12-12). If `TestFixtureEnvironment` is edited, add `--filter "FullyQualifiedName~DataphoriaSyntaxModeTest"` as well, the other `tests/UI.Tests` fixture that reads the layout through it. Name the filters in the handoff.
- In the handoff, give the sweep's own figures from your run (assemblies, sets, entries, failures, time) so review can compare them with the table above, and say whether the failure table is still empty.
