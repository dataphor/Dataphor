description: Replace the fifteen-year-old installer with a new one that installs, upgrades and uninstalls cleanly, leaves an older Dataphor installation and all customer data alone, and is built by the ordinary build instead of a copy of an old tool kept in the repository.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/msi/Dataphor.Installer.wixproj, installer/msi/Package.wxs, installer/msi/Files.wxs, installer/image/InstallImage.csproj, installer/image/docs-README.md, Directory.Packages.props, .github/workflows/installer.yml, .github/workflows/build.yml, tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, docs/migration-notes/deployment-and-hosting.md, docs/architecture/on-disk.md, docs/architecture/third-party-code.md, docs/modernization-plan.md, docs/modernization-plan/known-defects.md, AGENTS.md
----
# The MSI — implemented

One per-machine x64 MSI, built from the install image by `dotnet build` and nothing else. `Setup/` (WiX 3.5, 13 files) and `Utilities/Wix/` (60 MB, 180 files) are deleted — 193 tracked files gone — and the three branding files moved out of `Setup/` with `git mv` and no edits.

```
dotnet build installer/msi/Dataphor.Installer.wixproj -c Release    # -> artifacts/installer/release/Dataphor.msi
```

That one command is enough from a clean checkout: the project builds `installer/image/InstallImage.csproj` first, which builds the runtime layout and publishes the seven programs into the image.

## What is where

- **`installer/msi/Dataphor.Installer.wixproj`** — `Sdk="WixToolset.Sdk/5.0.2"`, `OutputType=Package`, `InstallerPlatform=x64`, output under `artifacts/installer/<debug|release>/`. Four targets: the preprocessor variables (set in a target, because `DataphorImageDir` lives in `Directory.Build.targets`, which MSBuild imports after the project body), the generated licence RTF, the image build, and the image completeness check. One ICE suppression, `ICE61`, with its reason at the property.
- **`installer/msi/Package.wxs`** — the package, the upgrade rules, the directory tree, the feature tree, the Add/Remove Programs properties, the `WixUI_FeatureTree` dialog set and the three branding variables.
- **`installer/msi/Files.wxs`** — three `<Files>` harvests (one per folder of the image), the licence file, the `HKLM` install-folder value, and the four Start-menu shortcut components.
- **`installer/image/docs-README.md`** (new) — an index written for the installed documentation set, installed as `docs/README.md`; `InstallImage.csproj` copies it. The repository's own `docs/README.md` indexes every document here, most of which the image does not carry.
- **`Directory.Packages.props`** — the three `WixToolset.*.wixext` versions at 5.0.2, with the Q11 evidence and date. Only `WixToolset.UI.wixext` is referenced; `Util` and `Firewall` are declared ready for `installer-service-and-firewall`.
- **`.github/workflows/installer.yml`** (new) — builds the solution and the MSI in Release with the run number as the build number, checks the installed documentation's links, uploads the MSI.
- **`tools/docs-link-check/check_links.py`** — a defect met along the way, fixed with its reproduction (below).

## The toolset: WiX 5.0.2, confirmed

Q11 asked for the newest WiX major without the Open Source Maintenance Fee. **That is 5**, and the newest 5.x is **5.0.2** (published 2024-10-05). Confirmed 2026-12-01 from WiX's own pages rather than inferred: the fee page states it "was first introduced in WiX v6"; the v7 repository README states "use of the WiX Toolset requires an Open Source Maintenance Fee … if you use this project to generate revenue, the Maintenance Fee is required"; the 5.0.2 package page carries no fee wording at all and `LICENSE.TXT` at tag `v5.0.2` is the Microsoft Reciprocal License and nothing more. WiX 6.0.0 arrived 2025-04-07, with the fee. So nothing had to be routed to `blocked/`.

It works under the .NET 10 SDK with no Visual Studio: both configurations build, the full ICE suite runs, and `msiexec /a` extracts correctly, all measured below.

## Measured, with the commands

Everything here is a figure a reviewer can reproduce. The MSI tables were read with the `WindowsInstaller.Installer` COM object (`OpenDatabase` → `OpenView`); note that `Value`, `Key` and `Name` are reserved words in MSI SQL, so `SELECT * FROM Registry` is the query that works.

| Check | Result |
|---|---|
| `dotnet build installer/msi/Dataphor.Installer.wixproj -c Release` | **0 warnings, 0 errors**, about 2 m with the image up to date. MSI **81,515,992 bytes** |
| the same, `-c Debug` | 0 errors, MSI **81,638,872 bytes**. Builds so that the installer can be tested without a Release build; not what ships |
| two independent builds (`obj/` and the MSI deleted between them), `Component` table compared | **1,595 rows, 0 differences** in `ComponentId`, while `ProductCode` changed as it should (`{45403C18-…}` → `{49010CD0-…}`). This is the K16 complaint the whole harvest exists to answer |
| `msiexec /a <msi> /qn TARGETDIR=<folder>`, **unelevated** | exit **0**, 8 s. Extracted tree vs `artifacts/image/release`: **1,590 files, 0 path differences, 0 size differences, 0 SHA-256 differences, 0 `.pdb` files**. Repeated into a path containing spaces: exit 0, 1,590 files, 0 differences |
| `Upgrade` table | two rows, both `VersionMin = 4.0.0.0`. Attributes 769 (`MigrateFeatures` + `IncludeMinimum` + `IncludeMaximum`) and 2 (`OnlyDetect`). 3.1's 3.1.5779 is below the range, so `FindRelatedProducts` cannot match it |
| `Property` rows | `UpgradeCode {B08DF609-D4F8-48CF-9620-A7F65D080EAB}`, `ProductVersion 4.0.0.0`, `ALLUSERS 1`, `ARPPRODUCTICON Dataphor.ico`, `ARPURLINFOABOUT https://github.com/dataphor/Dataphor`, `WIXUI_INSTALLDIR INSTALLFOLDER`. No `ARPNOMODIFY` |
| Summary information | Template **`x64;1033`**, `InstallerVersion` 500, word count 2 (source compressed) |
| `Directory` table | **no `CommonAppDataFolder`**, no `AppData`, no `Personal` — nothing in this package writes under `%ProgramData%` |
| `File` table | **1,590 rows**; **0** named `DAEService.InstallLog`, `DAEService.InstallState` or `InstallUtil.InstallLog` |
| `FeatureComponents` | 1,595 rows, **0 components in more than one feature**. Server 1,007, Documentation 586, Dataphoria 1, Windows Client 1 |
| `Registry` table | 5 rows: `HKLM\Software\Alphora\Dataphor\4` `InstallFolder` = `[INSTALLFOLDER]`, and four `HKCU\Software\Alphora\Dataphor\4\Shortcuts` key paths. Nothing under `Software\Microsoft` |
| `InstallExecuteSequence` | `InstallValidate` 1400, **`RemoveExistingProducts` 1401**, `MigrateFeatureStates` 1200, `FindRelatedProducts` 25, **`LaunchConditions` 26** (after it, in both sequences) |
| `Media` | two cabinets, both embedded (`#cab1.cab`, `#cab2.cab`) — `MediaTemplate` splits at its own size limit and `EmbedCab` keeps both inside the MSI, so a release is one file |
| the image-completeness guard, exercised | `dotnet msbuild … -t:DataphorCheckInstallImage -p:DataphorImageDir=…\image\nothing-here\` fails with the intended message; the same target against the real image exits 0 |
| `dotnet build Dataphor.slnx` | clean, **36 s**, 3 pre-existing warnings. The installer is in no solution, so it cannot have slowed it |
| `dotnet build installer/image/InstallImage.csproj -c Release` | 1,590 files (was 1,589; the new `docs/README.md` is the one added) |

## Three places the implementation differs from the ticket, and why

**1. The shortcuts are not inside the component that holds their target executable — the ICE suite refuses that.** The ticket asked for each shortcut inside its executable's component *and* for a build with zero ICE suppressions. Those two cannot both hold, measured with a probe package: a non-advertised Start-menu shortcut in a component whose key path is a file fails **ICE43** ("should use a registry key under HKCU as its KeyPath, not a file") and **ICE57** ("has both per-user and per-machine data with a per-machine KeyPath"), and `Scope="perMachine"` does **not** satisfy them — it already sets `ALLUSERS=1` (proved: a second `<Property Id="ALLUSERS" Value="1" />` fails with `WIX0091` duplicate). An `HKLM` key path in such a component fails **ICE38** as well.

So the shape is the one the suite requires, which is also what the ticket's own feature table describes ("the three program features carry their shortcuts and nothing else"): four components in the Start-menu folder, each with a key path under `HKCU\Software\Alphora\Dataphor\4\Shortcuts`, one of them carrying the `RemoveFolder` (**ICE64**), and targets written as `[BINFOLDER]Dataphoria.exe` rather than `[#Dataphoria.exe]` because a file reference across components raises **ICE69**. The menu folder's directory id is `DataphorProgramsFolder`, not all-capitals, because **ICE90** refuses a public (overridable) directory id for a shortcut's directory; `BINFOLDER` and `DOCSFOLDER` stay all-capitals, since they appear in formatted strings where a public property is available in every context. Every one of those five constraints is named at the site in `Files.wxs`. The whole `bin\` is therefore the Server feature's with no exclusions, which is what the ticket wanted for the harvest anyway, and deselecting Dataphoria removes its shortcut and leaves the program reachable from the install folder. **This is the one design point most worth a second opinion.**

**2. The CI job is a workflow of its own, `.github/workflows/installer.yml`, not a job in `build.yml`.** `build.yml` sets `paths-ignore: docs/**` and carries a comment forbidding exactly this: "a docs job must not be added to this workflow: this filter would skip it for exactly the changes it checks." The installed-documentation link check is such a job — the dead links it catches are the ones a *documentation* change introduces — so in `build.yml` the guard this ticket exists to switch on would have run only on commits that change code, which is the direction it is least likely to come from. The new workflow ignores `tickets/**` and nothing else. `build.yml`'s comment now points at it, and the plan's continuous-integration bullet says which workflow is which.

**3. `ICE61` is suppressed** — the one suppression, which the ticket permits with a reason at the site. It fires because `IncludeMaximum="yes"` at the current version is deliberate: while `DataphorBuildNumber` is 0 every local build is `4.0.0.0` and each build gets a fresh `ProductCode`, so without the equal version in the range, installing one 4.0.0.0 MSI over another leaves **two** Dataphor entries in Add/Remove Programs pointing at one folder. WiX's own `MajorUpgrade/@AllowSameVersionUpgrades` needs the same suppression. The revisit condition is at the property: when every build carries a distinct version, `IncludeMaximum` and this suppression both go.

Smaller choices the ticket left open:

- **Server is the root feature with `AllowAbsent="no"`, and the other three are nested under it.** Everything needs the assemblies and the .NET runtime in `bin\`, which are Server's, so a Dataphoria-without-Server selection would install a program that cannot start; nesting says that where a user sees it, and it also guarantees the `RemoveFolder` component is always installed.
- **The Documentation feature got an index page** (the first of the ticket's two options), at `installer/image/docs-README.md`. The alternative — a comment saying the folder listing is the index on purpose — was rejected because the listing a reader meets is three guide folders, two loose pages and an `images/` folder.
- **The licence RTF is generated**, not tracked: `WriteLinesToFile` over the escaped text of `LICENSE`, into `artifacts/obj/Dataphor.Installer/<config>/license.rtf`. Semicolons need `%3B` or the body splits across lines (the current `LICENSE` has one, on line 22). 29 lines out, 1,711 bytes, checked by eye against `LICENSE`.
- **Component GUIDs are all automatic.** WiX 5 derives a stable identity even for a component whose key path is a registry value (measured on a probe), so no GUID is written out anywhere — better than the two fixed GUIDs the ticket expected.
- **The ten dead documentation links** were resolved by citing the repository documents at absolute `https://github.com/dataphor/Dataphor/blob/master/…` URLs, keeping the link text. **Caveat worth a look:** those files are on `modernization`, not yet on `master`, so the URLs resolve only once this branch merges. The alternative — shipping `docs/architecture/`, the plan's appendix B, `AGENTS.md` and the migration notes — contradicts the criterion the image's own project file states, and each of those pages carries its own links out of the set.

## How to validate it

The quick pass, from a checkout:

```
dotnet build installer/msi/Dataphor.Installer.wixproj -c Release
dotnet build installer/msi/Dataphor.Installer.wixproj -c Debug
python tools/docs-link-check/check_links.py (the image's docs folder)
python -m unittest discover -s tools/docs-link-check
python -m unittest discover -s tools/docs-migration-notes
python tools/docs-size-check/check_size.py
python tools/docs-migration-notes/check_notes.py
python tools/docs-link-check/check_links.py docs
```

Worth re-doing rather than reading back:

- **The determinism check**, since it is the point of the harvest: build, dump `Component`, delete `installer/msi/obj` and the MSI, build again, dump again, diff.
- **The administrative install**, which is the only end-to-end check available without elevation: `msiexec /a <msi> /qn TARGETDIR=<a short path>` and compare with `artifacts/image/release` by hash. **Use a target path under about 160 characters**: the extraction fails with "Error 1304. Error writing to file" past the 260-character limit, which is how the path-length headroom in the `NOTE:` at the harvest was measured.
- **The ICE conclusions**, if the shortcut shape is in doubt: a five-element probe package reproduces each code in a few seconds, which is how they were established.

## Known gaps the reviewer should treat as gaps

- **Nothing has been installed for real.** No elevated install, upgrade, repair, modify, uninstall or downgrade was run — that is `installer-test`, two work items away, and it is the right owner. So these are reasoned-about rather than observed: the dialog flow and whether `ui:WixUI/@InstallDirectory` really puts an install-folder page into `WixUI_FeatureTree` (the property is in the MSI; the page was not seen); the three bitmaps and the generated licence rendering; the four shortcuts resolving their `[BINFOLDER]…` targets at run time; `msiexec /fa`; adding and removing a feature; the downgrade launch condition's message; the `FilesInUse` dialogs with Dataphoria running; and the 3.1-side-by-side case, which is argued from the `Upgrade` table rather than from two installations on one machine.
- **The administrative install proves files only.** It writes no registry value, creates no shortcut and shows no dialog, so the registry and shortcut tables are read evidence, not run evidence.
- **The two bitmaps are 3.1's, at 500×63 and 501×314 against WixUI's nominal 493×58 and 493×312.** The dialog scales them, so this is a 1.4 % stretch nobody has looked at on screen. Recorded where the variables are set.
- **The sample and test-framework libraries are installed**, because `Libraries\` is harvested whole, as 3.1 shipped them. If that is wrong for a customer it is a feature of its own over the same harvest, noted at the site.
- **`installer.yml` has never run.** Its two risks are the `dotnet msbuild … -getProperty:DataphorImageDir` step (verified locally, prints one clean line) and `python` being on `PATH` on `windows-latest` (assumed, as `docs.yml` assumes `python3` on Ubuntu).

## A defect met along the way, fixed here

**`tools/docs-link-check/check_links.py` silently dropped links after a code span ending in a backslash.** It excluded every backslash-escaped backtick from its list of code-span delimiters, including ones that *close* a span — but backslash escapes do not work inside a code span, so the backtick after the trailing backslash in `` `C:\bin\` `` is its closer. Treating it as escaped left the span open, and the span then ran on to the next backtick and swallowed whatever lay between, **a link included** — and a swallowed link is neither checked nor reported, which is the one failure this tool must not have.

It was pre-existing, not introduced here: **four real links in `docs/migration-notes/catalog-and-libraries.md` were going unchecked at HEAD** (they all resolve, so nothing was broken — they were simply not being looked at). Writing a Windows path in a table in `docs/architecture/on-disk.md` changed the parity and hid a fifth. The fix applies the escape test to a span's opener only. The repository's link count went 3,974 → **3,979 links, 0 errors**.

**Tests added** — two cases, in `tools/docs-link-check/test_check_links.py`, `CodeSpanTest`:

| Test | What it pins |
|---|---|
| `test_a_code_span_ending_in_a_backslash_does_not_swallow_the_next_link` | the reproduction: a link after `` `C:\bin\` `` is extracted |
| `test_an_escaped_backtick_does_not_open_a_code_span` | the behaviour the fix must not lose: `` \` `` is a literal backtick and still opens nothing |

**No new .NET test, deliberately.** Every assertion in the table above is a one-off fact about a file this ticket creates, and `installer-test` is the work item that turns the durable ones into a fixture plus a scripted install; the ticket says not to duplicate them. Nothing in the .NET suite covers the installer, and nothing in it referenced `Setup/` or `Utilities/` (checked by grep over `tests/`: only three comments mention an installer, none a path).

## Tests run

- `dotnet build Dataphor.slnx` — clean, 36 s, 3 pre-existing warnings.
- Part 1 of the five part commands, `dotnet test Dataphor.slnx --no-build -- "NUnit.Where=class !~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.' || class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[^A-N]'"` — **DAE.Server.Tests 848 passed, 0 failed, 35 skipped** (5 m 32 s). Run because `Directory.Packages.props` is on this project's cross-cutting list, even though the three entries it adds are referenced by no project in the solution.
- `dotnet test tests/Common.Tests --no-build` — 18 passed. `dotnet test tests/UI.Tests --no-build` — 216 passed, 42 s.
- The three documentation checkers and all three of their test suites: link check 16 tests, migration notes 9, size check 9 — all pass; `check_links.py docs` 0 errors over 3,979 links, `check_notes.py` 0 errors over 244 entries, `check_size.py` 42 files 0 over.
- No pre-existing failure to report, so `tickets/.pre-existing-error.md` was not written.

## What the three waiting backlog tickets can now audit

- **`debt-ws12-hygiene-later`** — the six vendored third-party assembly names (`ICSharpCode.TextEditor.dll`, `Ascend.dll`, `Ascend.Resources.dll`, `Ascend.Windows.Forms.dll`, `WeifenLuo.WinFormsUI.Docking.dll`, the old `Npgsql.dll`) were in `Setup/Files.wxs` and `Setup/Files.wxs.bak`, both deleted. A grep over the tree finds those names only in prose that correctly describes them as deleted (`AGENTS.md`, `Directory.Packages.props`, `docs/architecture/third-party-code.md`). **No tracked file list names a file that does not exist.** That item looks finishable.
- **`debt-ship-third-party-licence-notices`** — the WiX copy under `Utilities/` is gone, and `docs/architecture/third-party-code.md` is corrected: the toolset is a package now (`WixToolset.Sdk` 5.0.2, MS-RL) and a build tool, so nothing of it is in a shipped product. The rest of that item (a notice that reaches a user) is untouched.
- **`debt-guard-internal-paths-in-tracked-files`** — its one needed exemption was `Utilities/Wix/3.5/`, whose targets files carried generic absolute example paths. The directory is gone, so **the check it proposes now needs no exemption at all**; the plan's `hygiene-scrub-inherited-identifiers` row is corrected to say so.

Nothing of `Setup/` was kept but the three branding files (`Dataphor.ico`, `dataphor-top.bmp`, `Dataphor-SideImage.bmp`), moved unchanged. Both directories are removed from disk, `Utilities/` included.

## Documentation updated in the same change

`docs/architecture/on-disk.md` (the installed tree, the registry value, and `docs\`/`LICENSE` rows), `docs/migration-notes/deployment-and-hosting.md` (one new entry with `Look for` = `` `Program Files (x86)\Dataphor`, `Dataphor\Dataphor`, `Alphora Dataphor` ``, plus its `pages.tsv` line and the record's entry count), `docs/architecture/third-party-code.md`, `docs/modernization-plan.md` (the work-item row marked Done, Q11 settled, the two layout rows, the pre-move-paths note, the `Utilities/Wix` size row closed, the CI bullet, the image's file counts, and two sentences elsewhere that the deletion made untrue), `docs/modernization-plan/known-defects.md` (K16 closed item by item, and K9's citation of the deleted `Setup/Files.wxs` replaced), `docs/contributing/build-and-test.md` (the installer is built from the layout now, not "will be"), and `AGENTS.md` (the two layout rows become one `installer/` row, a new **The installer** paragraph, the image's file counts, and the out-of-solution `.csproj` count corrected from three to **two** now that `Setup/Dataphor.Build` — the last legacy-format project in the tree — is gone).
