description: Add an automated check that every picture and string packaged inside the third-party libraries the Windows programs ship can actually be read on modern .NET, so the next unreadable one is caught by a build rather than by a program that will not start.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: external/, tests/UI.Tests/, docs/architecture/third-party-code.md
tradeoffs: One of the two libraries this would currently have something to say about is already slated for replacement, so a maintainer could reasonably wait and see whether there is anything left to guard.
----
# A test that reads every resource of every third-party assembly the Windows programs ship

The development environment could not open a window for a month because of data inside a checked-in binary that nothing in a build looks at. A .NET Framework assembly whose `.resx` held a picture keeps that picture in its compiled resources as a BinaryFormatter payload, and .NET 9 and later refuse to deserialize one: reading the entry throws, and the program using it fails at whatever moment it first needs that picture. Two of the five binaries in `external/` are affected. The docking library's failure was reached by the first docked window, which is the first thing the development environment does, so the whole tool was unreachable; the Ascend navigation pane's is reached by the form designer's palette.

Both of those are known and owned (`ui-docking-replace` for the docking library, `ui-editor-and-docking` for Ascend). What is not covered is the class: **nothing fails a build when a binary like this is added, or when one that reads today stops reading after a framework upgrade.** The measurement that found the defect is mechanical — load each assembly, enumerate every resource set, read every entry, see which throw — and it takes well under a second. Written as a test, it would have reported the docking failure the day that binary was referenced instead of the day somebody started the program.

`AGENTS.md` currently carries this as a rule for humans and agents to remember: *mind this before adding a `<Reference>` to any pre-.NET-Core binary, and measure it the way K48 was measured — load the assembly and read every entry of every resource set — rather than trusting a clean build.* A rule nobody can forget is better than a rule everybody is told to remember.

## What it would check

For each third-party assembly the Windows programs carry — the files in `external/`, and the assemblies that arrive as packages, if the same sweep is cheap over them — read every entry of every resource set and compare the set of failures against a recorded table, asserted in both directions: a new failure fails the run, and a recorded failure that now reads fails the run too, so the table drains as the binaries are replaced rather than going stale. Each recorded entry carries the assembly, the entry name, the exception text and the ticket that owns it.

Two details the implementation has to get right, both learned while measuring this by hand:

- **The reader depends on how the assembly was built.** A .NET Framework assembly's resource set is read with `System.Resources.ResourceReader`; an assembly built by a modern SDK stores images through a type converter and its set refuses that reader outright, needing `System.Resources.Extensions.DeserializingResourceReader` instead. Going through `ResourceManager.GetResourceSet` picks the right one. A sweep that used the wrong reader would report "cannot read" for a perfectly good assembly.
- **Not every manifest resource is a resource set.** Some are raw files — the code editor's eighteen resources are all raw, which is why it has nothing to fail. Only the entries ending `.resources` are enumerable.

## Where it belongs

`tests/UI.Tests` is the project that already asks the Windows assemblies what they ship and reads every entry of their resource sets (`ControlResourceTest`, `DataphoriaResourceTest`, `WindowsClientResourceTest`, `FrontendClientResourceTest`), and it already references the development environment and both Frontend client assemblies. Do not invent a project for this. Whether the subject is "the files in `external/`" or "every assembly in the runtime layout's `bin/` that this repository did not build" is the one design question; the second is the stronger guard and needs the layout, which that project can reach but does not today.

## Why it might be declined

The honest argument against: by the time this is written, the docking library is a package and Ascend is on its way out, so the table could be empty and the test could be guarding nothing but the possibility of a future mistake. The counter-argument is that an empty table is exactly what a guard against *the next* such binary looks like, and that the whole cost is one fixture over a measurement that already exists. A maintainer who wants it smaller could scope it to `external/` alone and delete it when that folder empties.
