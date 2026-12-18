description: Delete the upgrade scripts that the shipped libraries carry to bring a pre-3.0 copy of themselves up to date. No catalog a 4.0 server builds can ever run them, upgrading an existing catalog in place is not a requirement, and the Security library's set builds a user-group feature the product no longer has.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/Security/Upgrades/, libraries/Frontend/Upgrades/, libraries/Connection/Upgrades/, libraries/SQLDevice/Upgrades/, libraries/System.Internet/Upgrades/, libraries/System.Platform/Upgrades/, samples/Sample.Demo/Upgrades/, libraries/Security/Documents/Security.d4, tests/DAE.Server.Tests/SamplesCorpusTest.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/LibraryUpgrades.d4, docs/architecture/libraries-and-class-loading.md, docs/migrating-to-4.0.md, docs/users-guide/security.md, docs/reference/libraries/System.Platform.md, docs/migration-notes/catalog-and-libraries.md, docs/migration-notes/catalog-and-libraries/upgrading-a-library.md (new), docs/migration-notes.md, docs/README.md
----
## Decision

The plan ticket asked whether the shipped libraries still offer an upgrade path from a 2.0.x copy of themselves. The owner's statement of 2026-12-17 answers it: upgrading an existing server, and especially an existing catalog, is not a requirement for 4.0. A library upgrade script exists only to carry an existing catalog's copy of the library forward, so these scripts serve no required path. **They are deleted, all of them, with a migration note.** This is not a rewrite of the four Group scripts and not a restoration of the Group feature; both were the alternatives, and both would maintain a path the product no longer supports.

## Why every shipped upgrade script is unreachable, not just Security's

An upgrade runs each script whose version is above the catalog's *recorded* version for the library and not above the library's *descriptor* version (`docs/architecture/libraries-and-class-loading.md`, *Upgrading a library*; the lookup is `UpgradeVersionsNode` in `src/engine/Server/Runtime.Instructions/LibraryNodes.cs`, which already tolerates a missing `Upgrades` folder at its `Directory.Exists` check). Registering a library records its descriptor version. Every 4.0 catalog is built by registering libraries from scripts, so it records each shipped library at its descriptor version, and every shipped upgrade script is below that version. Measured 2026-12-18:

| Library | Descriptor version | Upgrade scripts |
|---|---|---|
| `Security` | 3.0.0.0 | 11, `2.0.1` - `2.0.11` |
| `Frontend` | 3.0.0.0 | 16, `2.0.1` - `2.0.15` and `2.1.16` |
| `System.Platform` | 3.0.0.0 | 3, `2.1.1` - `2.1.3` |
| `System.Internet` | 3.0.0.0 | 2, `2.0.1` - `2.0.2` |
| `Connection` | 3.0.0.0 | 1, `2.1.1` |
| `SQLDevice` | 3.0.0.0 | 1, `2.0.1` |
| `Sample.Demo` (in `samples/`) | `*` | 1, `2.0.1` |

35 scripts in seven folders; no other folder under `libraries/`, `samples/` or `tests/libraries/` is named `Upgrades`. So none of them can run on a catalog this release creates, and the only catalogs they could run on are pre-3.0 ones kept in place, which is the route the owner has said is not supported. `Sample.Demo`'s one script cannot succeed even there: it alters a table its registration does not create, which is why `SamplesCorpusTest` records a `NOTE:` against running it.

The upgrade *mechanism* stays. It is how an application ships a new version of its own library (`UpgradeLibrary`, `UpgradeLibraries`, the IDE's library menu), it is covered by the `LibraryUpgrades` coverage script and `LibraryUpgradeRestartTest`, and nothing here touches it. A later 4.x release of a shipped library that needs an upgrade script starts a new folder at its own version.

## What changes

**Delete** every file in the seven `Upgrades/` folders above (the folders go with them; git tracks no empty folder). The runtime layout mirrors its source, so the next build removes them from `artifacts/layout/<config>/Libraries/*/Upgrades/` too, and the install image and installer harvest from the layout, so nothing lists these files by name. No `.d4l` lists them (checked: `Security.d4l` lists no files), so the layout's `.d4l` check is unaffected.

**`libraries/Security/Documents/Security.d4`** - the Group feature's last two traces:
- In `create view AddUser` (around line 85), the constraint line ends `}//,` and the next line is the commented-out `reference AddUser_Group { Group_Name } references Group { Name } ...`. Delete that commented line and the trailing `//,`, leaving the constraint's closing `}` as the last item before the view's closing brace.
- Line 373, `// TODO: Right, GroupRightAssignment, RoleRightAssignment, UserRightAssignment`: remove `GroupRightAssignment, ` and leave the rest. Whether the other three names are still owed is not this ticket's question.
The file is UTF-8 with no byte-order mark and CRLF line endings; keep both. Comment-only edits: registration behaviour does not change.

**Code comments that cite a shipped upgrade script** (comment edits only; no statement, assertion or expected value in a coverage script changes):
- `tests/libraries/TestFramework.Coverage.Scripts/Documents/LibraryUpgrades.d4`, around line 200: "The shipped libraries reach these revisions - Frontend's folder holds Upgrade.2.0.2.d4 and Upgrade.2.0.15.d4 - so this is the product's own case". Reword to say the 3.x `Frontend` library shipped upgrades past revision nine (`2.0.2` through `2.0.15`), deleted in 4.0, so the case is one the product has met rather than a contrived one.
- Same file, around line 328: "The two liberties the one shipped upgrade script takes ... Frontend's Upgrades/Upgrade.2.0.8.d4 opens with ...". Same treatment: past tense, "the 3.x `Frontend` library's `Upgrade.2.0.8.d4`", keeping what the script did, because that is why the section exists.
- `tests/DAE.Server.Tests/SamplesCorpusTest.cs`, the `NOTE:` above `Register` (around line 290): it explains why `Sample.Demo`'s upgrade script is not run and names two work items that have since completed. With no sample carrying an `Upgrades` folder, delete the `NOTE:`.

**Documentation that describes the shipped scripts in the present tense:**
- `docs/architecture/libraries-and-class-loading.md` line 15 (*What an upgrade script may do*): "which `Frontend`'s `Upgrades/Upgrade.2.0.8.d4` does to pull `System.Internet` up with it. It may also discard that transaction and work outside one, which the same script does". Rephrase without citing a shipped file, e.g. "as the 3.x `Frontend` library's last upgrade scripts did"; the sentence ending "`LibraryUpgrades.d4` pins both" stays. Run the size check afterwards (1,500-word cap).
- `docs/migrating-to-4.0.md` line 53: "several shipped libraries' `Upgrades\` folders stop well below the version their descriptors claim". Replace with: the shipped libraries carry no upgrade scripts in 4.0, so `UpgradeLibrary` on a kept 3.x catalog records the new version and changes nothing; registration from the current scripts is the supported route. Add the new migration-notes page to the "Notes pages for this step" list on line 55.
- `docs/users-guide/security.md` line 152: the paragraph says each library's `Upgrades/` scripts stop several revisions below its descriptor and ends "If in-place upgrade from an older version ever has to be supported, the missing upgrade scripts are what would have to be written". Rewrite the middle and end: the shipped libraries carry no upgrade scripts, so an in-place upgrade acquires nothing a registration script added, and in-place upgrade is not supported. This page is installed: keep repository references as code spans, never links (see *Links under `docs/` must resolve* in `AGENTS.md`).
- `docs/reference/libraries/System.Platform.md` line 53: delete the sentence "The upgrade scripts under `Upgrades/` grant the operators they add to the same role, so no operator reaches a different role on the upgrade path."
- Leave alone, deliberately: dated provenance sentences ("Measured 2026-12-01 from the register and upgrade scripts" in `System.Platform.md:55`, `System.Internet.md:43`, `security.md:142`) are records of how a measurement was made and stay true; the Done rows in `docs/modernization-plan.md` (WS7 `library-upgrade-scripts`, `security-operator-rights-review`) are records of what was done; the generic "optionally an `Upgrades/` folder" wording in `libraries-and-class-loading.md:5`, `migrating-to-4.0.md:19`, `command-line-tools.md:366`, `modernization-plan.md:138,223`, `tools/layout/Layout.csproj` and `AGENTS.md` describes the library format, which keeps the folder.

**Migration note.** `docs/migration-notes/catalog-and-libraries.md` is the right page and is at 3,933 words against the 4,000-word cap (`wc -w`, 2026-12-18), so the entry goes on a new child page, `docs/migration-notes/catalog-and-libraries/upgrading-a-library.md`, shaped like its sibling `the-catalog-store.md` (title `# Migration notes: upgrading a library`, a one-paragraph scope - the upgrade scripts a library ships and what `UpgradeLibrary` does with them - the "Part of the migration notes" line, then the table). Link it from the parent page's opening paragraph beside the catalog-store link, from `docs/migration-notes.md` and from `docs/README.md` (both under *Catalog and libraries*, beside the catalog-store line; `--index-coverage` fails if either is missing). The entry, status `done`:
- Change: the shipped libraries (`Security`, `Frontend`, `System.Platform`, `System.Internet`, `Connection`, `SQLDevice`) and the `Sample.Demo` sample no longer carry upgrade scripts; the 35 scripts that took a 2.x copy to 3.0 are deleted. Every one was below its library's descriptor version, so no catalog a 4.0 server builds could run any of them. On a 3.x-or-older catalog kept in place, `UpgradeLibrary`/`UpgradeLibraries` now records the descriptor version without running anything; before, it ran scripts that could not complete (`Security`'s `Upgrade.2.0.5.d4` onward builds a user-group feature, `Group`, `GroupRole`, `GroupDeviceUser`, that the product no longer has). In-place upgrade of an existing catalog is not supported.
- Look for: `UpgradeLibrary`, `UpgradeLibraries`, `Upgrades\Upgrade.2.`, `Group_Name`, `GroupRole`, `GroupDeviceUser`.
- What to do: rebuild the catalog by registering the libraries from scripts, as *Migrating an application to Dataphor 4.0* describes; an application's own `Upgrades` folders are unaffected.
Run `python tools/docs-migration-notes/check_notes.py`.

## Tests

No new test. This deletes scripts that no catalog this release creates can reach, and the engine path an upgrade now takes for these libraries - no `Upgrades` folder, record the descriptor version - is the one every library without the folder (`System.Integration`, the device libraries, every test library) already takes, and is covered by `LibraryUpgrades.d4`. The project's characterization rule asks for a test when behaviour changes for something a 4.0 catalog can do; nothing here does.

## Edge cases & interactions

- **The layout mirrors, so stale copies disappear on build.** After `dotnet build Dataphor.slnx`, confirm no `artifacts/layout/debug/Libraries/*/Upgrades` folder remains (find the folder through `DataphorLayoutDir`). Verified by listing.
- **Parser round-trip corpus and metadata-tag corpus** walk every `.d4` in the tree. Neither fixture's allow-list or per-file record names an upgrade script (grep for `Upgrade.` in `tests/DAE.Server.Tests/*.cs` found none, 2026-12-18), so deleting them removes cases and leaves nothing dangling - but both lists are asserted against the tree in both directions, so run both fixtures to prove it.
- **`AGENTS.md` quotes the parser corpus size** ("711 at the time of writing") and the install image's file count (dated 2026-12-12). The second is dated, so leave it. For the first, read the case count off the fixture run and correct the figure only if it otherwise matches the run before this change; do not guess a subtraction.
- **The Security library still registers** after the `Security.d4` comment edits: run its registration case (below). Its derived forms are unaffected (comments only), so no golden changes; if `FrontendDerivationGoldenTest` shows a difference for a Security surface, something other than a comment changed.
- **The IDE's library *Upgrades...* window** lists a library's upgrade folder; on these libraries it now shows an empty list, which is what it already shows for every library without the folder. By inspection of `src/windows/Dataphoria/ObjectTree/Nodes/LibraryNode.cs` (`UpgradesClicked`) and `UpgradeVersionsNode`'s `Directory.Exists` guard; no run needed.
- **The installer** harvests the image with no per-file list, and `InstallerPackageTest` compares package to image file for file, so both follow the deletion with no edit. By inspection; the install image need not be rebuilt for this ticket.
- **Byte-for-byte hygiene.** Each edited file keeps its own line endings and byte-order-mark state (`LibraryUpgrades.d4`, `SamplesCorpusTest.cs`, `Security.d4`, the doc pages). Deletion and editing are in the same commit here because nothing is moved.
- **No customer data.** The migration note names only shipped library and object names.

## Validation (targeted, per the project's stage rule)

- `dotnet build Dataphor.slnx`
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ParserRoundTripCorpusTest|FullyQualifiedName~MetadataTagNameTest|Name=LibraryUpgrades|FullyQualifiedName~LibraryUpgradeRestartTest"`
- The Security case of `LibraryRegistrationCorpusTest` and the Security surfaces of `FrontendDerivationGoldenTest`, filtered by name (list the fixture's cases with `--list-tests` to find the names; do not run either whole fixture).
- `python tools/docs-link-check/check_links.py` with the options in `.github/workflows/docs.yml`'s *Documentation links* step, `python tools/docs-size-check/check_size.py`, `python tools/docs-migration-notes/check_notes.py`, `python tools/path-hygiene-check/check_paths.py`.

Name the filters in the handoff.

## TODO

- Delete the 35 scripts in the seven `Upgrades/` folders listed above.
- Edit `libraries/Security/Documents/Security.d4`: remove the commented-out `AddUser_Group` reference and its `//,`; drop `GroupRightAssignment, ` from the TODO.
- Reword the two comments in `LibraryUpgrades.d4` to the past tense; delete the `NOTE:` in `SamplesCorpusTest.cs`.
- Update `libraries-and-class-loading.md:15`, `migrating-to-4.0.md:53,55`, `users-guide/security.md:152`, `reference/libraries/System.Platform.md:53`.
- Create `docs/migration-notes/catalog-and-libraries/upgrading-a-library.md` with the entry; link it from the parent page, `docs/migration-notes.md` and `docs/README.md`.
- Build; confirm the layout's `Upgrades` folders are gone; run the targeted tests and the four doc/hygiene checks; re-measure the `AGENTS.md` parser-corpus figure.
- Write the review handoff, naming the filters run.
