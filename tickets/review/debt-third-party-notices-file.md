description: Review the new file that lists every component the product installs that this project did not write, and the build check that fails when that list stops matching what is actually shipped.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: THIRD-PARTY-NOTICES.txt (new), tools/notices-check/check_notices.py (new), tools/notices-check/test_check_notices.py (new), tools/notices-check/README.md (new), tools/layout/Layout.csproj, .github/workflows/installer.yml, docs/architecture/third-party-code.md, AGENTS.md
difficulty: medium
----
# Review: the third-party notice, and the check that keeps it true

Nothing a user sees changes. `debt-ship-third-party-licence-notices` is the second half and puts the file into the install image, the MSI, the ClickOnce deployment and Dataphoria's About box.

## What landed

| File | What it is |
|---|---|
| `THIRD-PARTY-NOTICES.txt` (new, 490 lines, 54 KB) | The notice. Plain text, UTF-8 with a byte-order mark, CRLF. An opening, a component list of 55 entries, a shipped-file list of 2, notes on the shipped-file list, and six licence texts in full |
| `tools/notices-check/check_notices.py` (new) | The checker: compares the notice with a built install image on three axes. Standard-library Python 3, no network |
| `tools/notices-check/test_check_notices.py` (new) | 17 cases over a fixture image |
| `tools/notices-check/README.md` (new) | The notice's exact marker lines, the manifest format, what each finding means and what to do about it |
| `tools/layout/Layout.csproj` | Writes the shipped-package manifest at the end of `AssembleDataphorLayout`; `CleanDataphorLayout` deletes it |
| `.github/workflows/installer.yml` | A *Third-party notices* step beside the installed-documentation link check |
| `docs/architecture/third-party-code.md` | An 85-word pointer paragraph. The page is now 1,449 words against the 1,500 cap |
| `AGENTS.md` | One clause in the `tools/` layout row, which enumerates the tool folders |

The notice's six licence texts are MIT, LGPL-2.1-or-later, MS-PL, PostgreSQL (as the PostgreSQL driver's own `LICENSE` states it, not the SPDX template with the Berkeley copyright), a name of this file's own for the SQLite public-domain dedication, and another for the SQL Server client's native-interface terms, which are the one non-open-source component here and are copied verbatim out of the package. Each text was fetched once, by hand, and checked against its expected opening, closing and length before it went in - the LGPL block is 26,561 characters, opens *GNU LESSER GENERAL PUBLIC LICENSE / Version 2.1, February 1999* and ends *That's all there is to it!*.

## Where this departs from the plan, and why

Read these first; each is a judgement a reviewer may want to re-weigh.

**The plan's component counts were low by one, and its "this does not occur" is wrong.** Re-measuring against a freshly built Release image found **six** packages that reach only a library folder, not five: the plan's four `System.*` providers and `Newtonsoft.Json.Bson` 1.0.3, plus **`Newtonsoft.Json` 13.0.1**, which `Newtonsoft.Json.Bson` brings transitively into `tests/libraries/LibraryLoadingProbe` while every other consumer gets the centrally pinned 13.0.4. Both versions ship: 13.0.1 as `Libraries/LibraryLoadingProbe/Newtonsoft.Json.dll` (695,336 bytes) and 13.0.4 in `bin/` and `Libraries/System.Internet/` (723,368). So the plan's edge-case row "today this does not occur" for two versions of one package id is wrong - it occurs now, and the notice carries two entries. The totals: **54 distinct package versions** (45 in the seven programs' publish closure, 6 library-folder-only, 3 .NET runtime packs), **49 MIT**, 5 others.

**The layout manifest carries more than the plan's one-line-per-package shape.** The plan said `<id>/<version>` lines and nothing else. It also carries one `file` line per file the layout places in a library folder - `file <id>/<version>|- <library>\<path>`, 537 of them in a Release build. The plan's file-accounting axis covers `Libraries\` as well as `bin\`, and `<id>/<version>` lines alone cannot own a file in a library folder: there is no `.deps.json` there and a file does not record which package it came from. The alternative was to drop the `Libraries\` half of that axis. Cost: a 30 KB generated file under `artifacts/`, rewritten by every layout build. The owner field comes before the path so a file name with a space still parses, and the checker also holds the manifest to itself (a `file` line whose owner is not in its own `package` lines is a finding).

**The component list is keyed by (component, licence), not by component.** One package may have two lines. This is what gives the editor package's embedded second licence a home: `ICSharpCode.TextEditorEx` 1.4.0 is LGPL-2.1-or-later *and* embeds `ICSharpCode.TextEditor.Resources.SQL-Mode.xshd` from MiniSqlQuery under the Microsoft Public License (confirmed by reading the shipped assembly's bytes). Without this the MS-PL block would be a section no entry uses, which the checker rejects. The package-set comparison is on distinct `<id>/<version>`, so the two arrangements do not interfere; a repeated (component, licence) pair is a finding.

**`SQL.xshd` is the one place the conservative reading was considered and not taken,** and the notice says so in its own notes. Its opening comment follows the same *syntaxdefinition for ...* pattern as the two files that are listed, but names no author, and the definition it would have been copied from does not resemble it (431 lines against 199, different structure, none of its header). This is a disclosure judgement, not code: if a reviewer disagrees, the fix is one shipped-file-list line and removing one `EXCLUDED_FILES` entry.

**The MS-PL copyright column drops the dead link.** The embedded definition's header names `minisqlquery.codeplex.com`, which stopped resolving when CodePlex closed in 2017, so the entry reads `Copyright 2005-2009 Paul Kohler (MiniSqlQuery). All rights reserved.` and the licence text is reproduced instead of linked - which is what the plan asked for.

**The notice's initial content was assembled by a throwaway script** in the agent scratchpad (not tracked, and deliberately not kept): 55 rows read out of the `.nuspec` files plus six fetched licence texts is not hand typing. From here the file is maintained by hand, and the README's *When it fails* table is that procedure, finding by finding.

## How to exercise it

```
dotnet build Dataphor.slnx -c Release
dotnet build installer/image/InstallImage.csproj -c Release
python -m unittest discover -s tools/notices-check
python tools/notices-check/check_notices.py artifacts/image/release
```

The last prints `55 components, 2 shipped files, 6 licence texts, 1002 image files accounted for, 0 findings` and exits 0. The 1,002 is the whole of the image's `bin\` (480) and `Libraries\` (522).

**Then break it deliberately** - these were all walked, and each names what to do:

| Edit | What it reports |
|---|---|
| Delete the `Npgsql/10.0.4` component line | `add a component list entry for Npgsql/10.0.4: D4Runner.deps.json names it, and no entry covers it`, plus `no entry is listed under PostgreSQL` |
| Change `Npgsql/10.0.4` to `10.0.5` | Both arms of the set comparison, one naming the line to remove |
| Add `Ghost.Package/9.9.9` | `remove this component list entry: nothing in the image ships Ghost.Package/9.9.9` |
| Delete the `bin/CS-Mode.xshd` shipped-file line | `artifacts/image/release/bin/CS-Mode.xshd: not accounted for; add it to the 'SHIPPED FILE LIST' block ... or to EXCLUDED_FILES ... with its reason if it is ours` |
| Rename a licence block | the entry that has no block, and the block no entry uses |
| `--packages` at a path that does not exist | `cannot read the layout's shipped-package manifest; build the runtime layout with ...` and **no** silent pass |

Worth checking by hand as well, because it is what the whole piece of work turns on: drop any file into `artifacts/image/release/bin` and confirm it is reported; put a `.dll` into a library folder and confirm the same.

## Tests, each beside what it verifies

`tools/notices-check/test_check_notices.py`, standard `unittest`, one fixture image (one program, one package, one runtime pack, one library folder) that each case mutates in one place.

| Case | What it pins |
|---|---|
| `a_notice_that_matches_the_image_passes` | the fixture, and the four counts the summary line reports |
| `a_package_the_image_ships_and_the_notice_omits_fails` | set comparison, image → notice |
| `a_package_only_the_manifest_names_must_be_declared_too` | **the reason the manifest exists**: no `.deps.json` names a library-folder-only package |
| `a_package_the_notice_declares_and_the_image_does_not_ship_fails` | set comparison, notice → image |
| `one_file_name_in_bin_and_in_a_library_folder_needs_one_entry` | ownership is per component, accounting per path (the real `Newtonsoft.Json.dll` / `Microsoft.Data.SqlClient.SNI.dll` case) |
| `two_versions_of_one_package_are_two_component_entries` | the case the plan said did not occur and that does; both the finding and the pass |
| `a_file_nothing_accounts_for_fails` | the `bin\` half of file accounting |
| `an_excluded_file_passes` | the exclusion list, through the parameter the tests pass |
| `a_library_folder_file_the_manifest_does_not_name_fails` | the `Libraries\` half, a different ownership path |
| `a_licence_identifier_with_no_section_fails` | section axis, entry → block |
| `a_section_no_entry_uses_fails` | section axis, block → entry |
| `an_empty_licence_section_fails` | a licence text that lost its text |
| `a_missing_manifest_fails_rather_than_checking_nothing` | a missing input never reads as "nothing to check", and names the build |
| `an_image_with_no_deps_files_fails` | the same for the image |
| `a_malformed_component_entry_fails` | the three-column split |
| `an_unclosed_block_is_one_finding_and_not_a_hundred` | a half-read block is dropped, not half-believed |
| `the_default_manifest_path_is_derived_from_the_image` | the `artifacts/image/<config>` → `artifacts/layout/<config>-shipped-packages.txt` derivation, which was wrong on the first pass |

No .NET test was added or changed: nothing in the test projects changes here, and the notice is data.

## What was run

- `dotnet build Dataphor.slnx` - 0 errors, 203 warnings (the standing `CA1416`/`WFDEV` set).
- `dotnet build installer/image/InstallImage.csproj -c Release` - 0 errors, after the layout change.
- `python -m unittest discover -s tools/notices-check` - 17 passed. The other four tool suites were run too and all pass (19 + 9 + 9 + 15).
- `dotnet test tests/UI.Tests --no-build --filter "Name~DataphoriaSyntaxMode"` - 2 passed.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "Name~HostProgram"` - 4 passed. These two are the fixtures that read the runtime layout, which is the one tracked file this ticket changes that every build goes through.
- `python tools/docs-size-check/check_size.py` - 56 files, 0 over the limit. `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - 0 errors. `python tools/docs-migration-notes/check_notes.py` - 0 errors. `python tools/path-hygiene-check/check_paths.py` over the eight new and changed files - 0 findings.
- The CI step's two PowerShell commands, run verbatim in PowerShell against the built image - 0 findings.

**Evidence that the layout's content is unchanged**, which is why no wider .NET run was made: the manifest is written *beside* `artifacts/layout/<config>/` and not in it, the Release layout still holds 537 files under `Libraries/` and the same `bin/`, and `find artifacts/layout/release -name "*shipped-packages*"` returns nothing. A reviewer who would rather widen anyway: `tools/layout/Layout.csproj` is build infrastructure that every build goes through, so the six part commands are defensible. CI runs the whole suite on the push either way.

## Known gaps

- **No Debug install image was built,** so the checker has only ever run against a Release one. The Debug layout manifest does exist (`artifacts/layout/debug-shipped-packages.txt`, byte-identical in content to the Release one). The Debug path through `default_packages_path` is covered by a unit test and not by a real run; building a Debug image is about a minute if review wants it.
- **The CI step has never run in CI.** It was run locally as its exact two commands. It depends on the solution build in the same job having written the layout manifest, which that job does.
- **File accounting matches a `bin\` file by name, not by content** - a different build of an assembly dropped in by hand is accounted for. Parked as a `NOTE:` at `ASSET_SECTIONS`, with what to do if that question ever has to be answered.
- **The `Libraries\` half rests on the image copying `Libraries\` from the layout**, which is how there comes to be one definition of what a library folder holds. Parked as a `NOTE:` at `LIBRARIES_FOLDER`.
- **The licence texts have long lines** - 82 over 200 characters, one of 804 - because SPDX serves them with paragraphs unwrapped and a licence text is reproduced verbatim. Parked as a `NOTE:` in the tool README with where to get a wrapped form if one is ever wanted.
- `docs/modernization-plan.md` WS9 has **no work-item row for this yet, deliberately**: `debt-ship-third-party-licence-notices` owns that row for both halves and its own TODO says so. Not a gap to file.
- The notice's opening already names `THIRD-PARTY-NOTICES-dotnet-runtime.txt` and `THIRD-PARTY-NOTICES-aspnetcore-runtime.txt`, which **do not exist until the second ticket lands**. That is deliberate (the second ticket's plan says this file names them), and it is the one forward reference in the file.
- No unit test wiring was added to any workflow: `debt-tool-tests-not-run-by-ci` owns that, its ticket already carries the arm for this fifth tool folder, and the CI step here carries a `NOTE:` saying why only the checker is wired.

## Tripwires parked

- `tools/notices-check/check_notices.py`, at `ASSET_SECTIONS` - `bin\` files are matched by name, not content.
- `tools/notices-check/check_notices.py`, at `LIBRARIES_FOLDER` - the `Libraries\` axis assumes the image copies that folder from the layout.
- `tools/notices-check/README.md` - the licence texts' line lengths, and where a wrapped form would have to come from.
