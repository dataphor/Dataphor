description: Add a quick check, needing no build, that fails the same push in which someone changes the version of a third-party package the product ships without updating the licence notice that names it. Today only the full installer build notices, after the change has already landed.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: tools/notices-check/check_notices.py, tools/notices-check/test_check_notices.py, tools/notices-check/README.md, .github/workflows/hygiene.yml, Directory.Packages.props, Directory.Build.targets, THIRD-PARTY-NOTICES.txt, AGENTS.md, docs/architecture/third-party-code.md, docs/architecture/third-party-code/shipped-dotnet-runtime.md, docs/contributing/release-checklist.md
difficulty: easy
----

## Why

`THIRD-PARTY-NOTICES.txt` is written by hand, and `tools/notices-check/check_notices.py` keeps it true by comparing it with a built install image. That check runs only in `.github/workflows/installer.yml`, because it needs the image, so a person who changes a package version learns that the notice is stale only when the installer job fails after the commit has landed. `security-instance-key` did exactly that: it raised `System.Security.Cryptography.ProtectedData` from 9.0.21 to 10.0.15 in `Directory.Packages.props` and left the notice naming 9.0.21, and three pushes landed with a failed `Installer` run (runs 50211231071, 50214490812, 50217727430) until `bug-notices-name-the-old-protecteddata-version` corrected the one line.

Two text files a person edits already state most of what ships, so a check of those two files against the notice can fail in the same push, in about a second, with no build.

## What was measured (2026-12-18, at `a2b93a1f`)

| | count |
|---|---|
| `<PackageVersion>` items in `Directory.Packages.props` (one unconditioned `ItemGroup`, every `Version` a literal) | 31 |
| distinct component ids in the notice's component list | 49 |
| ids in both | 23 |
| ids in both whose pinned version the notice does not list | 0 |
| pinned ids absent from the notice: `BenchmarkDotNet`, `Microsoft.NET.Test.Sdk`, `NUnit`, `NUnit3TestAdapter`, the three `WixToolset.*.wixext` and `WixToolset.Dtf.WindowsInstaller` (nothing that ships references them) | 8 |
| ids listed at more than one version: `Newtonsoft.Json` at 13.0.1 and 13.0.4, pinned at 13.0.4 | 1 |

A second pinned source exists that the ticket as filed did not count: `DataphorDotnetVersion` in `Directory.Build.targets` (10.0.16 today) is the release of the three .NET runtime packs every self-contained publish carries, and the notice names all three at that version (`Microsoft.NETCore.App.Runtime.win-x64`, `Microsoft.AspNetCore.App.Runtime.win-x64`, `Microsoft.WindowsDesktop.App.Runtime.win-x64`). Raising it is a release-checklist step, and today the notice falling behind is again seen only by the installer job. Including it takes the check from 23 to 26 of the 49 disclosed components. The other 23 are transitive packages or come from the runtime packs, appear in no file a person edits, and stay the image check's alone.

## Design (decided)

**A second mode of the existing tool, `python tools/notices-check/check_notices.py --pinned`.** It reuses `read_notice` and the marker contract, so the notice's format is parsed in one place. The README is widened to say the tool has two checks: the image check, which remains the authority and is unchanged, and the pinned-version check, an earlier and narrower check over part of the same rule. The rejected alternative, a separate tool, would parse the same format twice for no gain.

**Gated in `.github/workflows/hygiene.yml`,** as a new step after *Tracked-file path hygiene*: `python3 tools/notices-check/check_notices.py --pinned`. That workflow has no path filter, needs no build, and is the one the project considers safe to require. The rejected alternative, `build.yml`, ignores `docs/**` and `tickets/**` (harmless here) but runs for eighteen minutes on Windows before saying anything, which defeats the purpose. `installer.yml` is not changed and does not also run `--pinned`.

**It does not read the layout's shipped-package manifest, even optionally.** Reading it only when present would make the same command check more on a developer's machine than in the hygiene job, where no build has run, and a check whose coverage depends on what happens to be on disk is the kind people misread. The image check already reads the manifest, which is the axis it adds. Record this in the README as a `NOTE:` naming the rejected option, so it is not proposed again.

### The rule

For each pinned package id (each `<PackageVersion Include= Version=>`, plus each of the three runtime-pack ids pinned at `DataphorDotnetVersion`):

- If the notice's component list has **no** entry for that id, say nothing. Not every pinned package ships, and whether one should be disclosed is the image check's question.
- If it has one or more entries, the pinned version must be **among** the versions those entries list. Otherwise it is a finding, reported at the first such entry's line: `THIRD-PARTY-NOTICES.txt:<line>: Directory.Packages.props pins <id> at <version>, and the component list names it only at <versions>; correct the entry, or add one for <version> if both ship` (with `Directory.Build.targets` and `DataphorDotnetVersion` in place of the file name for a runtime pack).

Compare package ids case-insensitively (NuGet ids are). Compare versions after a light NuGet normalisation: drop `+<metadata>`, pad to at least three numeric parts, drop a fourth part that is `0`, compare case-insensitively. Today every pin is already in normalised form, so this only stops a pin written `13.0` producing a false alarm against a notice that says `13.0.0`.

### Reading the two MSBuild files

Standard library only (`xml.etree.ElementTree`), and through `read_text` (UTF-8 with or without a byte-order mark). Paths derive from `repo_root()`: `Directory.Packages.props` and `Directory.Build.targets` at the root, as module constants beside `NOTICE_NAME`. Match element names with any XML namespace stripped, so a file that later gains the old MSBuild `xmlns` still parses.

The check must fail with a finding, never pass silently, when it cannot evaluate what it reads:

- a `PackageVersion` with a `Condition` attribute, or inside an `ItemGroup` that has one;
- a `Version` that is not a plain version: it contains `$(`, `[`, `(`, `,` or `*`;
- a `PackageVersion` with no `Include` or no `Version`;
- no `PackageVersion` items at all (the file has moved or been restructured);
- no `DataphorDotnetVersion` property in `Directory.Build.targets`, more than one, one with a `Condition` on it or its `PropertyGroup`, or one whose value is not a plain version.

Each such finding names the file and says that the pinned-version check has to be extended to evaluate it, rather than suggesting the pin be rewritten.

The runtime-pack ids are a constant tuple in `check_notices.py`, with a comment pointing at the `KnownFrameworkReference` override in `Directory.Build.targets` that makes `DataphorDotnetVersion` the version they ship at.

### Shape of the code

- `check_pinned(notice_path=None, packages_props_path=None, build_targets_path=None)` returns a `Report`, the same object `check()` returns; defaults are the real files. Tests pass fixture paths.
- `main`: `IMAGE` becomes optional (`nargs="?"`). Exactly one of `IMAGE` or `--pinned` is required, and `--packages` is refused with `--pinned`; both are argument errors (exit 2). `--notice` works in both modes. Output in `--pinned` mode: one line per finding, then `<n> pinned packages, <m> named in the component list, <k> finding(s)`. Exit 0 or 1 as today.
- The `Report` counters that belong to the image check stay as they are. Add what the summary line needs rather than reusing a counter under another meaning.

## Edge cases & interactions

- **A pinned package that ships at two versions** (`Newtonsoft.Json`): pinned version among the listed ones → no finding. Test.
- **A pinned package that does not ship** (the eight above): no finding. Test.
- **A pinned version the notice does not list** (the `ProtectedData` incident): a finding naming the id, the pinned version, the listed versions and the notice line. Test. Real-file check: temporarily change line 169 of `Directory.Packages.props` to 9.0.21 by hand, run `--pinned`, see the finding, put the line back. Do not commit that edit.
- **`DataphorDotnetVersion` raised without the notice**: a finding for each of the three packs. Test (one case, the fixture notice listing one runtime pack).
- **Something the check cannot evaluate** (a conditioned pin, a property-reference version, a missing `DataphorDotnetVersion`): a finding, not a silent pass. One test covering the conditioned-pin arm; the other arms by inspection.
- **An id written in different letter case in the props file and the notice**: matched. By inspection.
- **A `VersionOverride` on a project's `PackageReference`** makes the pinned version not what ships. None exists today (`grep -r VersionOverride` over the tree outside `legacy/` finds nothing). The check cannot see it; the image check can. Record it as a `NOTE:` at the `check_pinned` site, not as handled.
- **XML comments in `Directory.Packages.props`** contain the word `PackageVersion` (32 textual occurrences against 31 items). ElementTree skips comments; a regular-expression reader would not. By inspection; that is a reason to use ElementTree.
- **The Ubuntu hygiene job**: standard library, no Windows path assumptions, `python3`. The existing *Tool unit tests* step discovers the new tests with no workflow edit.
- **The image check is not weakened**: `check()` and its tests are unchanged. Run the full `test_check_notices.py` file.

## Tests

In `tools/notices-check/test_check_notices.py`, one new `TestCase` class for the pinned mode, writing a small `Directory.Packages.props`, `Directory.Build.targets` and notice into a temporary folder and calling `check_pinned`. Five cases, one per behaviour named above as tested: pinned version missing from the notice; id listed at two versions with the pin among them; pinned id absent from the notice; `DataphorDotnetVersion` drift; a conditioned pin reported as not evaluable. No test for argument parsing or the summary line.

Run `python -m unittest discover -s tools/notices-check` and `python tools/notices-check/check_notices.py --pinned` against the real tree (expected: `34 pinned packages, 26 named in the component list, 0 findings` - the 31 `PackageVersion` items plus the three runtime packs). No `dotnet` build or test run is needed: nothing under `src/` or `tests/` changes. If you do run the image check (`python tools/notices-check/check_notices.py artifacts/image/release`, after `dotnet build installer/image/InstallImage.csproj -c Release`, about a minute incrementally), it must still pass.

## Documentation

- `tools/notices-check/README.md`: open with both checks; add a section *The pinned-version check* stating the rule, the two sources, what it does not cover (transitive packages, the runtime packs' contents, shipped files, licence texts, `VersionOverride`), the not-evaluable findings, and the `NOTE:` on the rejected manifest input; add its command to *Run it* and its finding to the *When it fails* table.
- `AGENTS.md`, the `notices-check/` entry in the `tools/` row: add that its `--pinned` mode compares the notice with `Directory.Packages.props` and `DataphorDotnetVersion` with no build, and that `hygiene.yml` runs it.
- `docs/architecture/third-party-code.md` line 7: one sentence saying the pinned-version mode fails the hygiene workflow in the same push. Then run `python tools/docs-size-check/check_size.py` (1,500-word cap per page).
- `docs/architecture/third-party-code/shipped-dotnet-runtime.md` and `docs/contributing/release-checklist.md` both say the notices check is quiet while `DataphorDotnetVersion` is pinned. That remains true of noticing that a newer .NET release exists, but raising the property without updating the notice is now caught by the hygiene job. Adjust the sentences that would otherwise read as "nothing checks the notice after a raise"; leave alone the point that nothing notices a newer release. Run the *Documentation links* command from `.github/workflows/docs.yml` afterwards.
- No migration note: nothing an application, deployment script or extension can observe changes.

## TODO

- Add the module constants, the two MSBuild readers, version normalisation and `check_pinned` to `tools/notices-check/check_notices.py`; extend `main` with `--pinned`.
- Add the five-case pinned-mode test class to `tools/notices-check/test_check_notices.py`.
- Add the *Third-party notices name the pinned versions* step to `.github/workflows/hygiene.yml`, with a short comment saying the image check in `installer.yml` stays the authority.
- Update the README, `AGENTS.md`, `docs/architecture/third-party-code.md`, `shipped-dotnet-runtime.md` and `release-checklist.md` as above; run the docs size and link checks.
- Run the unit tests, `--pinned` against the real tree, and the temporary-edit check described under edge cases (then revert that edit).
