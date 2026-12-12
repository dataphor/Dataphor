description: A file listing every component the product installs that this project did not write, with each licence's text in full, and a build check that fails when that list stops matching what is actually shipped.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: THIRD-PARTY-NOTICES.txt, tools/notices-check/check_notices.py, tools/notices-check/test_check_notices.py, tools/notices-check/README.md, tools/layout/Layout.csproj, .github/workflows/installer.yml, docs/architecture/third-party-code.md, AGENTS.md
----
# Complete: the third-party notice, and the check that keeps it true

Nothing a user sees changes yet. `THIRD-PARTY-NOTICES.txt` exists at the repository root and continuous integration holds it to what is built; putting it *into* the install image, the MSI, the ClickOnce deployment and Dataphoria's About box is `debt-ship-third-party-licence-notices`, the second half.

## What landed

| File | What it is |
|---|---|
| `THIRD-PARTY-NOTICES.txt` (new, 490 lines, 54 KB) | The notice. Plain text, UTF-8 with a byte-order mark, CRLF. An opening, a component list of 55 entries over 54 distinct package versions, a shipped-file list of 2, notes on that list, and six licence texts in full |
| `tools/notices-check/check_notices.py` (new) | The checker: compares the notice with a built install image on three axes. Standard-library Python 3, no network |
| `tools/notices-check/test_check_notices.py` (new) | 20 cases over a fixture image |
| `tools/notices-check/README.md` (new) | The notice's exact marker lines, the manifest format, what each finding means and what to do about it |
| `tools/layout/Layout.csproj` | Writes the shipped-package manifest at the end of `AssembleDataphorLayout`; `CleanDataphorLayout` deletes it |
| `.github/workflows/installer.yml` | A *Third-party notices* step beside the installed-documentation link check |
| `docs/architecture/third-party-code.md` | An 85-word pointer paragraph; the page is 1,449 words against the 1,500 cap |
| `AGENTS.md` | One clause in the `tools/` layout row, which enumerates the tool folders |

The three axes: the **package set** (every package and .NET runtime pack the image ships has a component list entry, and every entry ships), **file accounting** (every file in every folder of the image but `docs\` is owned by something — a `.deps.json` asset, the layout's shipped-package manifest, a line of either of the notice's two lists, or a named exclusion — and every file either list names is there), and the **licence sections** (every identifier the lists use has a licence text block, and every block is used).

The six licence texts are MIT, LGPL-2.1-or-later, MS-PL, PostgreSQL (as the PostgreSQL driver's own `LICENSE` states it), and two names of this file's own: `SQLite-public-domain` for SQLite's dedication and `MS-SQLClient-SNI` for the SQL Server client's native-interface terms, which are the one non-open-source component here.

Where the implementation departed from the plan — the plan's component counts were one low, its "two versions of one package does not occur" edge-case row is wrong (`Newtonsoft.Json` ships at both 13.0.1 and 13.0.4), the manifest carries per-file lines and not only `<id>/<version>`, the component list is keyed by (component, licence) so one package can have two lines, and `SQL.xshd` is the one place the conservative disclosure reading was considered and not taken — is recorded in the implement-stage ticket `ticket(implement): debt-third-party-notices-file` and in `tools/notices-check/README.md`. Review re-weighed each and let all five stand; the evidence is under *What was verified* below.

## Review findings

The implement-stage diff was read first, then exercised: each axis was broken deliberately against the real Release image and the result compared with what the ticket claimed. Three real holes turned up, all in the one direction the implementation had not closed, and all fixed here.

### Fixed in this pass

**A shipped-file-list entry for a file the image does not carry passed silently.** The package set is compared in both directions — "add an entry for this" and "remove this entry, nothing ships it" — and the shipped file list only had the first. Probed by adding `bin/Gone-Mode.xshd  LGPL-2.1-or-later  nobody` to a copy of the notice and running the checker against the real image: 0 findings. A file that stops shipping would have left the notice claiming it still does, for as long as nobody re-read the file by hand — which is the exact failure the tool exists to prevent. Fixed in `check_file_accounting`; the question is asked of the image on disk rather than of the walked file list, so that a disclosure for a file outside the walked folders is not mistaken for a stale one. Now reports `remove this shipped file list entry: the image has no bin/Gone-Mode.xshd`.

**A line repeated in the shipped file list passed silently.** `read_notice` detected a repeated (component, licence) pair in the component list only. The same loop over both lists catches it, and the shared key is still what lets one package or one file appear twice under two different licences on purpose.

**A folder the image grows later was never walked.** `CHECKED_FOLDERS = ("bin", "Libraries")` was an allowlist, so third-party code arriving in any other folder of the image was undisclosed *and* silent: copying one of the shipped assemblies to `artifacts/image/release/plugins/Mystery.Vendor.dll` and running the checker gave 0 findings. The default for a disclosure check has to be the other way round. Replaced with `REQUIRED_FOLDERS` (`bin` and `Libraries` must exist — a half-built image stays a finding rather than a short check that passes) plus `UNCHECKED_FOLDERS = ("docs",)`, and the walk now covers every other folder, named or not. The same probe now reports the file. Files at the image's root stay unwalked and need no exclusion, which is also what keeps `debt-ship-third-party-licence-notices` from having to amend this list when it puts three notice files there.

**A test named for a property it did not check, and that is false.** `test_an_unclosed_block_is_one_finding_and_not_a_hundred` asserted only that the first finding mentions the unclosed block; the case actually produces ten findings, because an unreadable component list cascades into every shipped package being undeclared. The cascade is honest — the behaviour is right and the name was wrong. Renamed to `test_an_unclosed_block_is_dropped_and_not_half_believed` and made to assert the contract that matters: the first finding says what to repair, the list is reported missing, and **no** finding says "remove this" — which is what a half-read list would have produced.

**One statement in the tool README was not true.** Its last sentence said `installer/image/InstallImage.csproj` "is what puts the notice into the install image"; nothing under `installer/` names the file today, and that work is the next ticket's. Reworded to say so. The file-accounting section was rewritten for the change above, the `When it fails` table gained the `remove this shipped file list entry` row, and its count went from four shapes to five.

### Checked, and found sound

- **The licence column, against the authoritative metadata.** All 55 component entries resolve to a real `.nuspec` in the package cache, and every one of the 51 entries whose package declares an SPDX expression matches the notice's licence exactly. The four that do not match are precisely the documented judgement calls: `ICSharpCode.TextEditorEx`'s MS-PL second entry, `Microsoft.Data.SqlClient.SNI.runtime` (declares a licence file), and the two SQLite packages (declare a URL only). This is the part of the notice no check can verify, so it was verified by hand here.
- **The one non-open-source component.** The `MS-SQLClient-SNI` block is a line-for-line verbatim match — 42 lines — for `LICENSE.txt` inside `microsoft.data.sqlclient.sni.runtime/7.1.2`, under a preamble that says what it is and points at its distribution clause.
- **The MS-PL disclosure.** The shipped `ICSharpCode.TextEditorEx.dll` really does carry `SQL-Mode.xshd`, `MiniSqlQuery`, `Paul Kohler`, `Microsoft Public License` and `Ms-PL` in its bytes, so the second entry and the MS-PL block are earned.
- **The five syntax-highlighting definitions**, which is what the shipped-file list and `EXCLUDED_FILES` turn on. `CS-Mode.xshd` and `Text-Mode.xshd` carry exactly the attribution strings the notice quotes; `SQL.xshd` is 431 lines, says `syntaxdefinition for SQL 2003` and names no author; `D4-Mode.xshd` and `Result-Mode.xshd` carry no attribution at all. The disclosure reading is as the notice describes it.
- **The LGPL block**: 26,561 characters and closing `That's all there is to it!`, reproducing the implement ticket's figure exactly.
- **The notice's own arithmetic**: 55 entries, 54 distinct package versions, 2 shipped files, 6 licence texts, 49 MIT, 3 runtime packs, and `ICSharpCode.TextEditorEx/1.4.0` the single id listed twice.
- **Whether the manifest being a superset of the image can over-disclose.** The Release layout holds 537 files under `Libraries\` and the image 522; every one of the 15 differences is a `.pdb` of this project's own assemblies, so no package the manifest names is absent from the image. The image does carry the test libraries, so `Newtonsoft.Json/13.0.1` under `Libraries\LibraryLoadingProbe\` genuinely ships and its entry is right.
- **The manifest's own failure mode.** A library-folder item arriving without `NuGetPackageId` would emit `package /`, which fails loudly on the package-set axis rather than passing quietly; no such line exists today (9 package lines, 537 file lines, every owner either named or `-`).
- **`CleanDataphorLayout`** was reviewed by reading and deliberately not run: a Clean deletes the shared runtime layout that other work on this machine depends on.

### The gap the implement stage flagged, closed

The Debug path had only ever been covered by a unit test. The Debug install image was built and the checker run against it with the manifest path derived, not spelled: `55 components, 2 shipped files, 6 licence texts, 1002 image files accounted for, 0 findings`, identical to Release. Both configurations are now exercised for real.

### No tickets filed, and no new tripwires

Nothing survived that needed a ticket: each of the three defects was a one-site fix inside the tool this ticket introduced, so filing instead of fixing would only have delayed them. Nothing conditional turned up that the implementer had not already parked — the three `NOTE:` tripwires stand where they are (`ASSET_SECTIONS`, that `bin\` files are matched by name and not content; `LIBRARIES_FOLDER`, that the `Libraries\` axis assumes the image copies that folder from the layout; and the README's note on the licence texts' line lengths and where a wrapped form would have to come from). No accepted-tradeoff `NOTE:` at any site I touched, so nothing was re-filed over a decision already made.

**No migration note, and the reason**: nothing an application, a deployment script or a custom C# extension can observe changes. The notice is in no shipped artefact yet — that is `debt-ship-third-party-licence-notices` — and the manifest is build output written *beside* `artifacts/layout/<configuration>\`, not into it, so a script that copies a layout folder sees exactly what it saw before.

**No .NET test added or changed**: no C# changed, and the notice is data.

## What was run

- `dotnet build Dataphor.slnx` — 0 errors, 203 warnings (the standing `CA1416`/`WFDEV` set).
- `dotnet build installer/image/InstallImage.csproj -c Debug` — 0 errors; the configuration the implement stage had not built.
- `python -m unittest discover -s tools/notices-check` — 20 passed (17 inherited, 3 added, 1 rewritten).
- `python tools/notices-check/check_notices.py artifacts/image/release` and `… artifacts/image/debug` — `1002 image files accounted for, 0 findings`, exit 0, both.
- The deliberate breakages: a stale shipped-file entry, a repeated one, a file in a new top-level folder, a stray file in `bin\` and in a library folder — each reported with the line or path to change, and the image clean again afterwards.
- The *Third-party notices* CI step's two PowerShell commands, run verbatim in PowerShell against the built image — 0 findings.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~EngineResourceTest|FullyQualifiedName~HostProgramTest|FullyQualifiedName~SamplesCorpusTest"` — 18 passed. These are the engine fixtures that read the runtime layout, which is the one tracked file this ticket changes that every build goes through.
- `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~DataphoriaSyntaxModeTest"` — 2 passed (the fixture over the five `.xshd` definitions).
- The other five tool suites — 19 + 9 + 9 + 15 + 15, all pass.
- `python tools/docs-size-check/check_size.py` — 56 files, 0 over the limit. `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` — 0 errors. `python tools/docs-migration-notes/check_notes.py` — 0 errors. `python tools/path-hygiene-check/check_paths.py` — 4,043 files, 0 findings.

The part commands were not run, and the reason is the implementer's, re-checked: `tools/layout/Layout.csproj` is build infrastructure, but its change writes one file *beside* the layout rather than in it, the Release layout still holds 537 files under `Libraries\` and the Debug and Release manifests are identical in content. The ring above is the fixtures a layout regression would show up in. CI runs the whole suite on the push.

One widening of my own went nowhere and is recorded so nobody repeats it: `InstallerPackageTest` was pulled into the ring and failed, comparing a ten-day-old local Debug MSI against the Debug image rebuilt today. That fixture is documented as belonging to the one CI job that builds the package and the image together; it was excluded again rather than reported, because the failure is a stale local artefact and not code at HEAD.
