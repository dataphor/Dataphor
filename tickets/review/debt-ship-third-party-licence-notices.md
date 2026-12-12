description: The product now installs the third-party licence notice with itself - in the installer, in the client deployment and named in the development environment's about box - so review what was built and how it was checked.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/image/InstallImage.csproj, installer/msi/Files.wxs, installer/msi/Package.wxs, installer/msi/Dataphor.Installer.wixproj, installer/clickonce/Publish-WindowsClient.ps1, installer/clickonce/README.md, src/windows/Dataphoria/AboutForm.cs, src/windows/Dataphoria/AboutForm.Designer.cs, tests/DAE.Server.Tests/InstallerPackageTest.cs, docs/users-guide/installing-dataphor.md, docs/users-guide/deploying-the-windows-client.md, docs/contributing/release-checklist.md, docs/migration-notes/deployment-and-hosting/installing-and-the-service.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md, CHANGELOG.md, AGENTS.md
difficulty: medium
----
# Review: the third-party licence notices are shipped

`debt-third-party-notices-file` wrote `THIRD-PARTY-NOTICES.txt` and the check that keeps it current. This ticket put it, and the .NET runtime's own two notice files, into the install image, the MSI and the ClickOnce payload, and made Dataphoria's about box name the file and open it. Nothing about D4, the engine or any wire contract changed.

## What was built

| File | What changed |
|---|---|
| `installer/image/InstallImage.csproj` | Copies `THIRD-PARTY-NOTICES.txt` from the repository root beside `LICENSE`, and the two runtime packs' own `THIRD-PARTY-NOTICES.TXT` as `THIRD-PARTY-NOTICES-dotnet-runtime.txt` and `THIRD-PARTY-NOTICES-aspnetcore-runtime.txt`. A new `DataphorImageRuntimePack` list of the three expected packs, two checks over it (an unexpected pack, a missing one) and an `Exists()` check per derived notice path |
| `installer/msi/Dataphor.Installer.wixproj` | `DataphorCheckInstallImage` now names eight files instead of five |
| `installer/msi/Files.wxs` | A `NoticeFiles` component group at `INSTALLFOLDER`, harvesting `THIRD-PARTY-NOTICES*.txt`. **WiX 5's `<Files>` took the file glob**, so the fallback the plan allowed for - three explicit components - was not needed |
| `installer/msi/Package.wxs` | `ComponentGroupRef Id="NoticeFiles"` in the **Server** feature, beside `ComponentRef Id="LicenseFile"` |
| `tests/DAE.Server.Tests/InstallerPackageTest.cs` | `NoticeFileNames` and one case, `TheThirdPartyNoticesAreInThePackage` |
| `installer/clickonce/Publish-WindowsClient.ps1` | `Copy-LicenceFilesToPayload`, called where the icon is copied, with `Get-PayloadRuntimePack` (reads the payload's own `.deps.json`) and `Get-NuGetPackagesFolder` (asks MSBuild for `NuGetPackageRoot`). A `$RuntimePackNotices` table of the three packs; every failure throws with the path or the pack name |
| `installer/clickonce/README.md` | Two items in the list (what the payload now carries; the `NOTE:` about the derivation existing in two languages), the deployment shape, the payload figures, and a paragraph under *What was verified by hand* saying this change was not published |
| `src/windows/Dataphoria/AboutForm.cs`, `.Designer.cs` | `FLabel3` and `FLinkLabel2` repointed at the notice file; the link is dropped where the file is not installed |
| Documentation | The user's guide (installing, deploying the client), the release checklist, a migration-notes entry with its `pages.tsv` line, the plan's WS9 table, `CHANGELOG.md`, and four figures in `AGENTS.md` |

Three design points worth a reviewer's attention, all three recorded at their site:

**How a runtime-pack file is recognised.** The image has to know which packs contributed, and the SDK has no "this is a runtime pack" flag. The rule used is three pieces of publish metadata: `NuGetPackageId` non-empty, `PathInPackage` empty, `ReferenceSourceTarget` empty. Measured over Dataphoria's own publish (471 files): it matches 386 files and only the three packs'. The first attempt used two of the three and **failed the build naming twelve project assemblies** - which is the evidence that the guard fails loudly rather than quietly, in both directions; the `NOTE:` at the site says what happens if a future SDK changes either metadatum.

**Where the packs' notices come from.** `$(NuGetPackageRoot)<id>\<version>\THIRD-PARTY-NOTICES.TXT`, derived rather than spelled, with an `Exists()` check whose message names the path. Taken from the pack the publish used rather than checked into the repository, so the installed notice always describes the installed runtime (and 135 KB of somebody else's text stays out of the tree).

**The same derivation exists twice**, in MSBuild for the image and in PowerShell for the ClickOnce payload, because the two deployments are built by different machinery. Both sites carry a `NOTE:` saying so and what to do if a third consumer appears.

## Use cases to check

| Case | What should happen | How it was checked here |
|---|---|---|
| Install from the MSI | Three notice files at the root of the install folder, beside `LICENSE` | `InstallerPackageTest.ThePackageInstallsTheInstallImage` extracts the package and compares it with the image file for file; `TheThirdPartyNoticesAreInThePackage` reads the `File` table |
| An install with every optional feature deselected | The files are still there - they are the Server feature's, which cannot be deselected | By which feature the component group is referenced from (`Package.wxs`) |
| A fourth runtime pack, or one of the three gone | The image build fails naming the pack | The unexpected-pack message was seen for real (the twelve project assemblies above). The missing-pack message was **not** seen in the image build - a pack cannot be removed to try it - but its twin in the ClickOnce script was, against an edited `.deps.json` |
| A runtime pack stops carrying a notice file | The image build fails naming the path it looked at | Seen: the derived file name was temporarily changed to one that does not exist, the build failed with the full path, and the change was reverted and the image rebuilt |
| The about box where the file is installed | The caption names the file; the link opens it | Measured by constructing the real `AboutForm` out of the build with a notice file one level above the program folder: `Links.Count` 1, `_thirdPartyNoticesPath` the file |
| The about box where it is not (a developer running from the layout) | A plain sentence and no link, and no exception | Same probe with the file removed: `Links.Count` 0, the path field null. Also the ordinary case under `DataphoriaFormConstructionTest`, which constructs this form from the test host, where no such file exists |
| The about box caption is too long for its label | `DataphoriaFormConstructionTest`'s empty narrower-than-their-text list fails | It passes. The new text is 81 characters against the 95 that were there, and the probe measured the drawn text at 64 dots in a 79-dot box at this machine's scaling |
| A ClickOnce publish, self-contained | Four files in the payload: `LICENSE` and the three notices | The script's own functions, lifted out by parsing it, run against the real image's `WindowsClient.deps.json`: all four copied, byte sizes matching the packs' files |
| A ClickOnce publish, `-FrameworkDependent` | Two files, and no runtime notices - that payload installs no runtime | Same harness against the layout's `.deps.json`, which has no `runtimepack` entry: two files, with the message the script prints |
| A ClickOnce payload with no `.deps.json`, an unknown pack, or an expected pack gone | Throws, naming the path or the pack | All three seen |
| A ClickOnce publish of an already-published version | Refused, naming the new files; `-Force` is the override | **Not run** - see the gaps below. This is correct behaviour, documented rather than worked around |
| Upgrade, repair, uninstall | New components in an existing feature; nothing under `%ProgramData%` | Unchanged by this ticket; `InstallerPackageTest` already pins both |

## Tests

| Test | What it verifies |
|---|---|
| `tests/DAE.Server.Tests/InstallerPackageTest.TheThirdPartyNoticesAreInThePackage` (new) | The three notice files are in the built package's `File` table. Mutation-checked: a fourth, invented name makes it fail with the message it should |

Nothing else. The image copy, the harvest, the feature reference and the documentation are wiring, which this project's rule does not test; `DataphoriaFormConstructionTest`'s existing empty caption list is what covers the about-box text, and it was left alone deliberately.

**Be sceptical of the new case, and feel free to cut it.** `ThePackageInstallsTheInstallImage` already compares the extracted package with the image file for file, so it would also catch a missing notice. The new case is strictly cheaper (it reads the `File` table; no administrative install) and does not need an image on the machine, and it names a licence obligation rather than leaving it inside a file-count comparison - but it is close to a second test of one behaviour, and the implement-stage judgement was that the obligation earns the name. The ticket asked for it in these words: *it is the only place anything checks that a file reached the package*, which is not quite true, and that is worth saying plainly.

## What was run

- `dotnet build Dataphor.slnx` - 0 errors.
- `dotnet build installer/image/InstallImage.csproj -c Debug` and `-c Release` - 0 errors; the three files are at the root of both images.
- `dotnet build installer/msi/Dataphor.Installer.wixproj -c Debug` - 0 errors, 0 WiX or ICE warnings, the MSI built from the final tree.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~InstallerPackageTest|FullyQualifiedName~InstallerServiceRegistrationTest"` - 12 passed.
- `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~DataphoriaResourceTest"` - 12 passed.
- `python tools/notices-check/check_notices.py artifacts/image/debug` and `… artifacts/image/release` - `1002 image files accounted for, 0 findings`, both. The root files are deliberately unwalked by that tool, which `debt-third-party-notices-file`'s review arranged so that this ticket would not have to amend its exclusion list.
- `python tools/docs-migration-notes/check_notes.py` - 322 entries, 0 errors (321 before). `python tools/docs-size-check/check_size.py` - 0 over the limit. `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - 4,250 links, 0 errors. `python tools/path-hygiene-check/check_paths.py` - 0 findings. `python -m unittest discover -s tools/notices-check` - 20 passed; `… -s tools/docs-migration-notes` - 9 passed.
- The publish script parsed with `[System.Management.Automation.Language.Parser]::ParseFile` - 0 errors - and its help block renders.

Targeted tests only, per the project's stage rule. **The part commands were not run.** The argument for running them is that `InstallImage.csproj` and the installer are build infrastructure; the argument against, which the implement stage took, is that neither is in `Dataphor.slnx`, neither is read by any test project but `InstallerPackageTest`, and nothing in `Directory.Build.props`, `Directory.Packages.props`, the layout or the coverage runner changed - the one C# change is inside one WinForms dialog. The ring above is the fixtures a regression would show in. Review's call whether to widen; CI runs the whole suite on the push.

## Gaps and things to weigh

**The ClickOnce publish was not run.** It needs the `Microsoft.DotNet.Mage` global tool and a real publish, and the existing work item records that it is walked by hand. Instead of reading the change only, the three new functions were lifted out of the shipped script with the PowerShell parser and run against real `.deps.json` files - five branches, listed in the table above. What a publish would still prove: that the four files reach the application manifest (they are in the folder mage reads, exactly as the icon is), and that the version guard reports them. `installer/clickonce/README.md` now says this under *What was verified by hand, and what was not*, and names the two steps to walk at the next publish.

**The ClickOnce payload figures are arithmetic, not a measurement.** 447 → 451 files and 214.4 → 214.6 MiB self-contained, 61 → 63 and 34.5 MiB framework-dependent: the file counts are exact (four files, two files) and the sizes are the sum of the four files' measured lengths. All three places that quote them - the script's header, `AGENTS.md` and the user's guide - say they were counted rather than re-published. The plan's `installer-clickonce-client` row still quotes 447/61 and was **left alone**, on the view that it is the record of what that work item measured; a reviewer who reads it as a current fact instead should change it.

**`AGENTS.md` was edited although the ticket did not list it**, in four places: the install image's contents sentence, its measurement, the enumeration of what `InstallerPackageTest` checks, and the ClickOnce payload figures. The measurement was re-measured rather than adjusted, and it had already drifted before this ticket: 1,591 files → 1,596 (three of which are this ticket's), `Libraries/` 524 → 522 and `docs/` 586 → 590, from work that landed since 2026-12-01.

**`docs/architecture/third-party-code.md` was not extended.** Its *The notice that ships with the product* paragraph is still true, and the page is at 1,449 words against the 1,500 cap - one sentence of installed-location detail would leave nothing. That detail went to the user's guide, which is where a reader needing it looks. If review wants it on the architecture page, the page needs splitting first.

**Tripwires parked at their sites**, each a `NOTE:` and none a ticket:

- `installer/image/InstallImage.csproj`, at the runtime-pack rule: what happens if a future SDK sets `PathInPackage` on runtime-pack assets, or stops setting it on ordinary package assets. Both directions fail the build loudly; the note says which check reports which.
- `installer/image/InstallImage.csproj`, above the `Exists()` checks: `$(NuGetPackageRoot)` is where the three packs are today and the path is derived, so it is checked rather than assumed.
- `installer/image/InstallImage.csproj`, at the two notices properties: two versions of one pack contributing at once makes the property a pair of paths, which `Exists()` refuses - the error then names both.
- `installer/clickonce/Publish-WindowsClient.ps1` and `installer/clickonce/README.md`: the runtime-pack derivation now exists in two languages; if a third consumer needs it, move the rule rather than writing it again.

**Two things checked and found already true**, so nothing was done about them: the Windows client has no about box (so documentation and the file in the payload are the pointer for a client user - re-checked across `src/windows/WindowsClient` and `src/windows/Frontend.Client.Windows`), and `DataphoriaResourceTest` still pins `AboutForm.resx` at its three entries, because the new caption went into the designer file and not the resource file.

**One observation about the about box's geometry, unchanged by this ticket.** `FLabel3`'s box (32 design dots at y=246) and `FLinkLabel2` (y=272) overlap by six design dots, as they did before: the caption wraps to two lines, whose drawn height ends exactly where the link label begins. Measured at this machine's scaling: the caption is drawn 64 dots high in a 79-dot box and the link label sits at the next dot. `FLinkLabel2` was given `AutoSize` for the reason `FLinkLabel1` above it already carries one - the file name is 23 characters against the 19 of the vendor address it replaced, and the fixed 136 design dots were measured for that one. A `LinkLabel` is not in the caption-width pass's set of types, so nothing else would have reported it clipped.

## Where to be adversarial

- The WiX file glob. `<Files Include="$(ImageDir)THIRD-PARTY-NOTICES*.txt" />` works and the package has the three files, but it is the one piece of this that relies on a harvest pattern behaving as expected; check what it would do with a fourth such file, and that it has not swept anything else in.
- Whether the Server feature is the right home. The argument is that a notice an install can leave out is not a notice; the cost is that the files are installed even by somebody who wanted only the client's shortcut, which is also true of every file in `bin\`.
- The about box's wording. It is 81 characters and has to stay inside two lines of a fixed caption; a reviewer who wants it to say more has to find the room, and `AboutForm.resx` is not available (`DataphoriaResourceTest` pins it at three entries).
- The claim in the user's guide that one component is copyleft and asks more of a redistributor than a notice. It is the text editor control, LGPL-2.1-or-later, as `THIRD-PARTY-NOTICES.txt` records; the guide points a redistributor at that file rather than advising them, which is deliberate.
