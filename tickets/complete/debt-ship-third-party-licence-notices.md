description: The product now installs the third-party licence notice with itself - in the installer, in the client deployment and named in the development environment's about box - and the review of that work is done.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/image/InstallImage.csproj, installer/msi/Files.wxs, installer/msi/Package.wxs, installer/msi/Dataphor.Installer.wixproj, installer/clickonce/Publish-WindowsClient.ps1, installer/clickonce/README.md, src/windows/Dataphoria/AboutForm.cs, src/windows/Dataphoria/AboutForm.Designer.cs, tests/DAE.Server.Tests/InstallerPackageTest.cs, tools/installer-test/Test-Installer.ps1, docs/users-guide/installing-dataphor.md, docs/users-guide/deploying-the-windows-client.md, docs/contributing/release-checklist.md, docs/migration-notes/deployment-and-hosting/installing-and-the-service.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md, CHANGELOG.md, AGENTS.md
----
# Done: the third-party licence notices are shipped

`debt-third-party-notices-file` wrote `THIRD-PARTY-NOTICES.txt` and the check that keeps it current. This ticket installed it, and the .NET runtime's own two notice files, with the product: at the root of the install folder beside `LICENSE`, in the ClickOnce payload of the Windows client, and named by the development environment's about box, which opens it. Nothing about D4, the engine or any wire contract changed.

## What shipped

Implemented in `ticket(implement): debt-ship-third-party-licence-notices`; the review's own changes are listed under *Review findings* below.

| File | What it does |
|---|---|
| `installer/image/InstallImage.csproj` | Copies `THIRD-PARTY-NOTICES.txt` from the repository root beside `LICENSE`, and the two runtime packs' own `THIRD-PARTY-NOTICES.TXT` as `THIRD-PARTY-NOTICES-dotnet-runtime.txt` and `THIRD-PARTY-NOTICES-aspnetcore-runtime.txt`. A `DataphorImageRuntimePack` list of the three expected packs, two checks over it (an unexpected pack, a missing one) and an `Exists()` check per derived notice path |
| `installer/msi/Dataphor.Installer.wixproj` | `DataphorCheckInstallImage` names eight files instead of five |
| `installer/msi/Files.wxs`, `Package.wxs` | A `NoticeFiles` component group at `INSTALLFOLDER` harvesting `THIRD-PARTY-NOTICES*.txt`, referenced from the **Server** feature, which a user cannot deselect |
| `installer/clickonce/Publish-WindowsClient.ps1` | `Copy-LicenceFilesToPayload`, called where the icon is copied, with `Get-PayloadRuntimePack` (reads the payload's own `.deps.json`) and `Get-NuGetPackagesFolder` (asks MSBuild for `NuGetPackageRoot`). Every failure throws naming the path or the pack |
| `src/windows/Dataphoria/AboutForm.cs`, `.Designer.cs` | The third caption and the link below it name the notice file instead of the text editor's vendor; the link opens the file, and is dropped where the file is not installed |
| `tests/DAE.Server.Tests/InstallerPackageTest.cs` | `TheThirdPartyNoticesAreInThePackageAndCannotBeDeselected` |
| `tools/installer-test/Test-Installer.ps1` | The by-hand machine-state run checks the three files in the install folder |
| Documentation | The user's guide (installing, deploying the client), the release checklist, a migration-notes entry with its `pages.tsv` line, the plan's WS9 table, `CHANGELOG.md` and four figures in `AGENTS.md` |

Three design points, each recorded at its site. **How a runtime-pack file is recognised**: three pieces of publish metadata - `NuGetPackageId` non-empty, `PathInPackage` empty, `ReferenceSourceTarget` empty - measured over Dataphoria's own publish of 471 files, where the rule matches 386 and only the three packs'. **Where the packs' notices come from**: `$(NuGetPackageRoot)<id>\<version>\THIRD-PARTY-NOTICES.TXT`, derived rather than spelled and checked with `Exists()`, so the installed notice always describes the installed runtime and 135 KB of somebody else's text stays out of the tree. **The same derivation exists twice**, in MSBuild for the image and in PowerShell for the ClickOnce payload, because the two deployments are built by different machinery; both sites carry a `NOTE:` saying so.

## Review findings

Read as a diff first, then against the handoff. Everything below was fixed in this pass; nothing was filed as a ticket, and the reasons for each thing not filed are given.

### Fixed: a defect in what the ClickOnce payload carries

The payload gained a file with **no extension** (`LICENSE`), and it is the first such file in it. A ClickOnce client fetches payload files one at a time over whatever address the deployment was published to, and the operator's page already says this is the thing that bites: a server that will not serve a file type simply refuses it, and the install fails with a message that does not say which file was refused. Its remedy is a MIME type per extension - which there is no extension to give. So the product's licence is now published into the payload as `LICENSE.txt`, and every payload file again has an extension a server can be told about; `-MapFileExtensions` would also have covered it, but needing that switch in order to serve a licence file is a trap. The install image's and the MSI's `LICENSE` are untouched - this is the ClickOnce payload's own name for the file, and nothing reads it.

Exercised the way the implement stage exercised the rest: the three functions were lifted out of the shipped script with the PowerShell parser and run against a real self-contained `.deps.json` and against the layout's framework-dependent one. Self-contained: `LICENSE.txt` 1,534 bytes, `THIRD-PARTY-NOTICES.txt` 54,125, `THIRD-PARTY-NOTICES-dotnet-runtime.txt` 78,041, `THIRD-PARTY-NOTICES-aspnetcore-runtime.txt` 56,748. Framework-dependent: the first two, with the message the script prints. The file counts and sizes the three documents quote are unchanged by the rename. **What was not measured: the web server.** There is none on this machine, so the claim about an unmapped request rests on this project's own MIME-type guidance and on ClickOnce's `.deploy` mechanism existing for exactly this, not on a measurement - `installer/clickonce/README.md` says that in as many words, beside the note that no publish has been run since.

### Fixed: the new test checked presence, not the obligation

Everything written about this change says the notices are the **Server** feature's *because that is the feature a user cannot deselect* - and the new case read only the `File` table, so it would have passed with the group referenced from `Documentation`, which a user can clear. Strengthened to the claim actually being made: each notice has exactly one `File` row, that row's component is in the `Server` feature through `FeatureComponents`, and `Server` carries `msidbFeatureAttributesUIDisallowAbsent`. Renamed `TheThirdPartyNoticesAreInThePackageAndCannotBeDeselected`. Mutation-checked by pointing the feature constant at `Documentation`: all four assertions fail, each with its own message.

The case was **kept rather than cut**, against the handoff's invitation to cut it, for two reasons the handoff did not weigh. `ThePackageInstallsTheInstallImage` reports Inconclusive when there is no install image on the machine and needs an administrative install when there is, where this reads the package's tables; and a file-for-file tree comparison says nothing about *which feature* installs a file, which is the half that makes the obligation hold. No other test was added, and none was cut: the image copy, the harvest, the feature reference and the documentation are wiring.

### Fixed: three smaller things

- **`AGENTS.md`'s install-image figures were disk usage, not file size.** `235 MB` and `bin/ 219 MB` are what `du` reports (allocated clusters); they disagreed with the same paragraph's "a 231 MB publish per configuration", with the same figure further down the file, and with `installer/msi/Files.wxs`'s "218 MB". Re-measured by file size: 1,596 files and 231 MB (231.2 MiB debug, 230.8 release), `bin/` 480 files and 218 MB. The three notice files are 186 KB together, so the file count is the only figure this ticket moved - which is the point the wrong numbers hid.
- **`tools/installer-test/Test-Installer.ps1` was not touched and should have been.** The by-hand machine-state run checks that the install folder holds `LICENSE`; it now checks the three notices beside it, from an `$InstalledRootFiles` list named after the declaration in `Files.wxs`. That run is the only thing that looks at a real installed tree.
- **`Get-NuGetPackagesFolder` was called inside the per-pack loop**, so a publish started one `dotnet msbuild` evaluation of the client project per runtime pack. Hoisted to one call, after the unknown-pack check so that an unknown pack still throws without paying for it. `-eq $null` flipped to `$null -eq` beside it.

### Checked and found correct

- **The MSI, read directly** (Windows Installer COM over the built debug package): exactly three `THIRD-PARTY-NOTICES*` rows in `File`, one component each, all at `INSTALLFOLDER`, each in the `Server` feature, and `Server.Attributes` is 16. The glob swept nothing else in - the adversarial question the handoff raised about it, answered.
- **The MSBuild image target**: rebuilt in Release, 0 errors, the three files at the root; the runtime-pack rule, the two pack checks, the two derived-path `Exists()` checks and the two renames read correctly.
- **`Microsoft.WindowsDesktop.App.Runtime.win-x64` really carries no notice file** - only a `LICENSE` - on both the 10.0.5 and 10.0.8 packs in the local NuGet folder. The `$null` entry in the script's table and the comment in the image project are right.
- **`THIRD-PARTY-NOTICES.txt` really names the two runtime notice files**, by name, in its opening (lines 15-16). Three places lean on that; they may.
- **The about box looks in the right place.** `PathUtility.GetInstallationDirectory()` is one level above the binaries, which is the image root where the notice is installed, and the user's guide's claim that the about box is on the **Help** menu holds (`LHelpToolStripMenuItem` holds `FAboutToolStripMenuItem`). The caption is 81 characters against the 95 that were there, as the designer comment says.
- **Source hygiene**: no file gained or lost a byte-order mark and every edited file is still CRLF.

### One claim in the handoff is wrong

It says "a `LinkLabel` is not in the caption-width pass's set of types, so nothing else would have reported it clipped". `LinkLabel` derives from `Label`, so it *is* in that set (`ControlConstruction` takes `Label`, `Button`, `CheckBox` and `RadioButton` that are not `AutoSize`): what takes `FLinkLabel2` out of it is the `AutoSize = true` this ticket gave it. So that line is load-bearing for `DataphoriaFormConstructionTest` rather than cosmetic - the same kind of guard the designer comment beside `FLabel3` records for the caption's length. Nothing to change in the code; the reason for the line is just stronger than it was written down as.

### Weighed and deliberately not filed

- **The derivation existing in two languages.** Both sites carry a `NOTE:`; there is no third consumer and no place either build system can read from the other, so a tripwire is its right home and a ticket would be a queue entry for work nobody can do yet.
- **The plan's `installer-clickonce-client` row still quoting 447 files and 61.** Agreed with the implement stage: that is the record of what that work item measured. The current figures are in `AGENTS.md` and the user's guide, and both say they were counted rather than re-published.
- **`docs/architecture/third-party-code.md` not extended.** Its *The notice that ships with the product* paragraph is still true and the page is at 1,449 words of its 1,500 cap (re-measured). Installed-location detail is on the user's guide page, which is where a reader needing it looks; splitting an architecture page to add one sentence is not worth it.
- **`Get-PayloadRuntimePack` would throw unhelpfully on a `runtimepack.` library name with no `/` in it.** The SDK writes that file; defensive code for input that cannot occur costs more than it saves.
- **The about box's notice wiring left inline in the constructor.** The comments there say where the file is and what `Links.Clear` buys, which is what a comment is for, and the path field is `readonly`.
- **A framework-dependent ClickOnce payload ships a notice whose opening names two files not beside it.** Fine as it stands and already stated twice - in the script at the branch that skips them and on the maintainer's page - so it needs nothing new; it is the stated cost of shipping the product's one notice to a deployment that carries less than the product.

### Tripwires

None added. The four the implement stage parked are at their sites, all `NOTE:` comments and none a ticket: the two directions a future SDK could break the runtime-pack rule, `$(NuGetPackageRoot)` being derived, two versions of one pack contributing at once, and the derivation existing in two languages.

## What was run

Build first, then one set, once, per this project's stage rule.

- `dotnet build Dataphor.slnx` - 0 errors.
- `dotnet build installer/image/InstallImage.csproj -c Release` - 0 errors; the three files at the image root.
- `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~InstallerPackageTest|FullyQualifiedName~InstallerServiceRegistrationTest"` - 12 passed. That is every fixture in the installer area.
- `dotnet test tests/UI.Tests --filter "FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~DataphoriaResourceTest|FullyQualifiedName~ControlConstructionTest|FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~ScalingBaselineTest|FullyQualifiedName~HardCodedResourceNameTest"` - 19 passed. One ring wider than the implement stage's two fixtures: the form-construction and scaling checks a change to a dialog's captions would show up in.
- `python tools/notices-check/check_notices.py artifacts/image/release` - 1,002 image files accounted for, 0 findings. `tools/docs-migration-notes/check_notes.py` - 322 entries, 0 errors (the entry's key in `pages.tsv` re-stamped after the edit to it). `tools/docs-size-check/check_size.py` - 0 over the limit. `tools/docs-link-check/check_links.py` - 4,250 links, 0 errors. `tools/path-hygiene-check/check_paths.py` - 0 findings.
- `python -m unittest discover` over `tools/docs-migration-notes` (9) and `tools/notices-check` (20) - all pass.
- Both PowerShell scripts parsed with `[System.Management.Automation.Language.Parser]::ParseFile` - 0 errors - and the publish script's help block renders.
- The licence-copy harness described above, over two real `.deps.json` files.

**The part commands were not run**, for the implement stage's reason and one more: nothing in this ticket or in the review's own edits is build infrastructure inside the solution, `Directory.Build.props`, `Directory.Packages.props`, the coverage runner or the lexer, parser or compiler. The one C# change is inside a WinForms dialog and the one test change inside one fixture. CI runs the whole suite in Debug and Release on the push.

No pre-existing failures surfaced.

## What a later publish still owes

A real ClickOnce publish, which needs the `Microsoft.DotNet.Mage` global tool and a machine to publish to. What it would prove: that the four files reach the application manifest (they are in the folder mage reads, exactly as the icon is), that the version guard reports them, and - now - that a server serves them. `installer/clickonce/README.md` names the two steps to walk and says that none of it has been run since the licence files were added.
