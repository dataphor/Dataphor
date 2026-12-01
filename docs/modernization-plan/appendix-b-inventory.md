# Appendix B Inventory

What the baseline survey counted: the size of the tree, the compiler constants to preserve, the wire contracts, the tests, the checked-in bulk and the local toolchain.

Part of the [modernization plan](../modernization-plan.md); *Where we are starting from* there summarises what this established.

Measured on the pre-move layout during the baseline survey (November 2026). Directory names in the measurements are as measured; the [Repository layout](../modernization-plan.md#repository-layout) table maps them to the current tree.

**Size.** 4,452 tracked files; 1,237 C# files, about 400,000 lines; 387 D4 scripts; 88 project files; 1,551 commits from March 2008 to October 2019.

| Project | Lines of C# |
|---|---|
| Dataphor/DAE | 164,000 |
| Dataphor/Dataphoria | 28,600 |
| Dataphor/DAE.Client.Controls | 23,200 |
| Dataphor/Frontend.Client.Windows | 21,200 |
| Dataphor/Server | 18,900 |
| Dataphor/DAE.Client | 15,400 |
| Dataphor/Frontend.Client | 13,100 |
| Libraries/SQLDevice | 10,300 |
| Libraries/Frontend | 9,400 |
| Dataphor/Client | 7,700 |
| Dataphor/Base | 7,300 |

**Non-default compiler constants to preserve.** Engine: `USENATIVE;NATIVEROW;ACCUMULATOR;USEOBJECTVALIDATE;NILPROPOGATION;USEVISIT` (Debug; Release omits `ACCUMULATOR` and `USEVISIT` and adds `DISABLE_PERFORMANCE_COUNTERS`, which no code reads). Decided in `build-core-sdk-convert`: every project builds with the set 3.1 shipped, its legacy Release set (minus `SIGNASSEMBLIES` and `DISABLE_PERFORMANCE_COUNTERS`), in both configurations, with `DEBUG` added in Debug, so that tests run the code paths users ran and `ACCUMULATOR` and `USEVISIT` (engine and SQLDevice, Debug only) are not defined; with the spike, that set gave the same smoke and coverage results as the legacy Debug set. SQLDevice: `USEVISIT` (Debug only, so no longer defined). Frontend server: `USEINCLUDETAG`. Dataphoria: `TRACEFOCUS` (Debug only). `SIGNASSEMBLIES` (Release) becomes unconditional signing (D7). File-level `#define`s are catalogued in [docs/reference/compiler-defines.md](../reference/compiler-defines.md).

**Wire contracts.** `IDataphorService` 88 operations, `INativeCLIService` 11, `IListenerService` 3; 55 data-contract types, mostly in `src/engine/DAE/Contracts`.

**Tests today.** About 125 NUnit tests: 89 script runners (14 ignored), 12 cache tests, the rest cursor, store and client tests. 135 coverage scripts, 23,548 lines.

**Checked-in binaries and bulk.** 133 DLLs (31 MB), 34 executables (15 MB), 18 WiX SDK `.lib` files (39 MB), one 34 MB SQL CE database, 60 MB of BMP images. By directory: `Legacy/` 79 MB, `Utilities/` 63 MB, `Dataphor/` 61 MB, `Documentation/` 31 MB, `Libraries/` 18 MB, `Images/` 11 MB.

**Local toolchain.** .NET SDK 10.0.404 (installed during the survey with `winget install Microsoft.DotNet.SDK.10`; pinned by the root `global.json`) and 8.0.411; no Visual Studio, MSBuild or .NET Framework targeting packs; Node 24 (for tess); Python 3.14.
