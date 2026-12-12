description: Install the third-party licence notice with the product, in the installer and in the client deployment, and tell the user where it is - today the product installs other people's code and nothing it leaves on the machine says so.
prereq: debt-third-party-notices-file
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: installer/image/InstallImage.csproj, installer/msi/Files.wxs, installer/msi/Package.wxs, installer/msi/Dataphor.Installer.wixproj, installer/clickonce/Publish-WindowsClient.ps1, src/windows/Dataphoria/AboutForm.cs, src/windows/Dataphoria/AboutForm.Designer.cs, docs/users-guide/installing-dataphor.md, docs/users-guide/deploying-the-windows-client.md, docs/contributing/release-checklist.md, docs/migration-notes/deployment-and-hosting/installing-and-the-service.md, docs/modernization-plan.md, CHANGELOG.md, tests/DAE.Server.Tests/InstallerPackageTest.cs
difficulty: medium
----
# Ship the third-party licence notices with the product

The second half of the work. `debt-third-party-notices-file` writes `THIRD-PARTY-NOTICES.txt` at the repository root and the check that keeps it in step with what is built. This ticket puts it, and the .NET runtime's own two notice files, into everything the product installs, and makes the product tell a user where they are.

The obligation this answers: most of the licences the product's components come under require their notice to accompany a binary distribution, and the code editor is copyleft, which asks for more than a notice. The people most exposed by its absence are Dataphor's own users - they redistribute what this project hands them, and a notice file is the cheapest way to let them do that correctly.

## What is installed, and where it comes from

Three files at the root of the install folder, beside `LICENSE`:

| File | Source |
|---|---|
| `THIRD-PARTY-NOTICES.txt` | Copied from the repository root, exactly as `LICENSE` is |
| `THIRD-PARTY-NOTICES-dotnet-runtime.txt` | `THIRD-PARTY-NOTICES.TXT` from the `Microsoft.NETCore.App.Runtime.win-x64` runtime pack the publish used |
| `THIRD-PARTY-NOTICES-aspnetcore-runtime.txt` | `THIRD-PARTY-NOTICES.TXT` from the `Microsoft.AspNetCore.App.Runtime.win-x64` runtime pack |

**Why the .NET runtime's notices are copied from the pack rather than checked in.** The product is published self-contained, so it installs the .NET runtime itself, and that runtime contains third-party code under other licences - the notices are 78 KB and 57 KB respectively (measured 2026-12-12 on the 10.0.8 packs). Checking copies into this repository would put 135 KB of somebody else's text in the tree with nothing keeping it current, which is exactly the drift the whole piece of work is about. Taking them from the pack the publish actually used means the installed notice always describes the installed runtime.

`Microsoft.WindowsDesktop.App.Runtime.win-x64` is the third pack and ships no notices file of its own, only a `LICENSE` (checked 2026-12-12 on 10.0.8). That is not an omission to work around: its own third-party content is covered by the base runtime's file.

**Three files rather than one.** The original ticket asked for a single file, and concatenating the three at image-build time would give that. It is not worth it: MSBuild would have to carry 135 KB of arbitrary text through a property, where `$`, `%`, `@` and `;` all have meaning - the installer project's own comment about generating the licence RTF records having to handle semicolons in a 2 KB file, which is evidence enough that a 135 KB one is a poor idea. So three files with matching names, and `THIRD-PARTY-NOTICES.txt` names the other two in its opening.

## The installer

**`installer/image/InstallImage.csproj`.** Add `THIRD-PARTY-NOTICES.txt` beside the existing `LICENSE` item in `_DataphorComputeImage` - one item, the same shape. Then add the two runtime-pack files. The publish items the image already holds carry what is needed: `_DataphorImageProgramFile` has `NuGetPackageId` (the framework ranking beside it already reads it) and `NuGetPackageVersion`, so the pack folder is `$(NuGetPackageRoot)<id lowercased>\<version>\`.

Two guards, because this is the same class of silent omission the project already guards elsewhere:

- The set of runtime packs contributing files must be exactly the three expected ones. A fourth pack, or a missing one, fails the build with a message saying what to do - otherwise its notices would simply not ship and nothing would say so.
- Each expected notices file must exist at the derived path. `$(NuGetPackageRoot)` is the right source today (the three packs restore into the NuGet packages folder; they are not under `dotnet\packs`, checked 2026-12-12), but it is a derived path and a future SDK could resolve packs elsewhere, so an `Exists()` check with a message naming the path is the difference between a clear build failure and a product that quietly ships without the notice.

**`installer/msi/Dataphor.Installer.wixproj`.** `DataphorCheckInstallImage` already refuses an incomplete image by naming five files it must hold. Add the three notices files to that list.

**`installer/msi/Files.wxs`.** A `ComponentGroup` under `INSTALLFOLDER` harvesting `THIRD-PARTY-NOTICES*.txt`, referenced from the **Server** feature in `Package.wxs` beside `ComponentRef Id="LicenseFile"`. Server is the right feature: it cannot be deselected, and a notice that an install can leave out is not a notice. If WiX 5's `<Files>` element will not take a file glob at the image root, three explicit `<Component>`/`<File>` pairs in the shape of the existing `LicenseFile` component are the fallback - the build check above is what makes either safe.

## The client deployment

`installer/clickonce/Publish-WindowsClient.ps1` publishes the Windows client self-contained and `dotnet-mage` builds the application manifest by reading the payload folder, so a file put in the staging payload is in the deployment with no list to edit. Copy `LICENSE` and the three notices files into `$stagingPayloadPath` at the point the script already copies the application icon there, before the manifests are generated.

The client's own closure is a subset of the product's, so the notice covers more than this payload contains. That is deliberate and harmless - it tells a reader about components the deployment does not carry, which is better than leaving out one it does. Say so in one line in `installer/clickonce/README.md`.

The script derives the two runtime-pack notices the same way the image does, from its own publish: read the `runtimepack.*` entries of the payload's `WindowsClient.deps.json` for the pack ids and versions, then read the packs from the NuGet packages folder, and **throw with a clear message if a file is not found** rather than publishing a deployment without it. Put a `NOTE:` at both sites saying that the same derivation now exists in two languages, and that if a third consumer ever needs it the rule should move to one place.

**This changes a published version's payload.** The script's version guard compares the payload against what is already published for that version and refuses a changed payload under a published version number. So the first publish after this lands needs a new version number, or `-Force`. That belongs in the README and in the operator's page.

## Telling the user

**Dataphoria's About box** already carries a line about third-party code, and it is now wrong: `FLabel3` says *The text editor control is from the SharpDevelop IDE. Used under license. For more information:* over a link label pointing at `www.icsharpcode.net`, and the editor has not been that binary since the control became the `ICSharpCode.TextEditorEx` package. Reuse both controls rather than adding any: give the label a sentence saying that the product includes components from other authors and that their licences are in `THIRD-PARTY-NOTICES.txt` in the installation folder, and make the link open that file. `OpenLink` in `AboutForm.cs` already shell-executes, which opens a `.txt` in whatever the machine associates with it.

The file sits one level above the program folder, which is what `PathUtility.GetInstallationDirectory()` returns (the install image's own comment explains that shape). When it is not there - a developer running from the runtime layout, which has no notices file - the link must not throw: show the sentence with the file name and no link.

**Keep the replacement text no longer than what is there.** `FLabel3` is 304 by 32 design dots and the form's geometry is hand-tuned for high resolution (the comment at the top of `AboutForm.cs` records the one piece the scale pass does not reach). A caption too narrow for its own text is already an asserted-empty list in `DataphoriaFormConstructionTest`, so an over-long sentence fails that test rather than shipping clipped - which is the verification, at no new test cost. Do not move the text into `AboutForm.resx`: `DataphoriaResourceTest` pins that set at 3 entries.

The **Windows client has no About box** - checked across `src/windows/WindowsClient` and `src/windows/Frontend.Client.Windows`. For client users the pointer is the documentation, below, and the file in the deployment folder.

## Documentation

- `docs/users-guide/installing-dataphor.md`: the *What it installs* table says "three folders under it, and the licence beside them" - add the notices to that sentence and a row for them, plus two or three sentences saying what the file is for and that a redistributor needs it. This is a shipped page (`users-guide/` is in `installer/image/installed-docs.txt`), so **every link it adds must resolve inside the installed set** - the installer workflow's link check is what enforces that.
- `docs/users-guide/deploying-the-windows-client.md`: the payload now carries the licence and the notices, and the first publish after this change needs a new version or `-Force`.
- `docs/contributing/release-checklist.md`: one line, where it already names the other checks, to confirm the notices check passed for the build being released.
- `docs/migration-notes/deployment-and-hosting/installing-and-the-service.md`: an entry for the new installed files and the changed ClickOnce payload. There is no literal string an application would contain, so the `Look for` cell takes the `nothing literal - <how to tell instead>` form. Run `python tools/docs-migration-notes/check_notes.py` afterwards, and `python tools/docs-size-check/check_size.py` (that page is capped at 4,000 words).
- `docs/modernization-plan.md`, WS9: a work-item row for this work, in the shape the rows beside it use, naming both ticket slugs and what was actually done. The section ends with *Every work item is done* - make that sentence true again, and do not claim the gate moved: nothing here changes where G4 stands.
- `CHANGELOG.md`: one line under **Added** in the `4.0.0-preview` section, beside the installer and ClickOnce bullets already there, linking the migration-notes page rather than explaining the change - the rule at the top of that file.

## Edge cases & interactions

| Case | How it is handled, and how that is verified |
|---|---|
| A fourth runtime pack, or one of the three gone | The image build fails naming the pack. By inspection of the guard; a real fourth pack cannot be produced to test against |
| A runtime pack stops carrying a notices file, or moves | The `Exists()` guard fails with the path it looked at. By inspection |
| The notices file is missing from the image | `DataphorCheckInstallImage` fails before WiX runs, the same guard that already covers `LICENSE` |
| The notices file is in the image and not in the package | `InstallerPackageTest` fails - the assertion added below reads the built MSI's `File` table |
| An install that deselects every optional feature | The files are in the Server feature, which cannot be deselected. Verified by which feature the component group is referenced from |
| Uninstall | Windows Installer removes a harvested component's file like any other; nothing special, and nothing under `%ProgramData%` is touched. The existing test already pins that the package has no `CommonAppDataFolder` row |
| Upgrade from an earlier 4.0 build | New components in an existing feature; the package's remove-then-install upgrade replaces the whole folder. Nothing to do |
| A 3.x installation on the machine | Untouched - different install folder, and the upgrade range still starts at 4.0.0.0. No change here |
| The About-box link clicked where the file is absent | No link, a plain sentence. Must not throw - a developer running Dataphoria from the layout is the ordinary case for this |
| The About-box sentence too long for its label | `DataphoriaFormConstructionTest`'s empty `_captionsNarrowerThanTheirText` list fails. Run that fixture |
| A ClickOnce publish of a version already published | The script's version guard reports the new files as differing and refuses. Correct behaviour; documented rather than worked around |
| ClickOnce run on a machine with no NuGet packages folder for the packs | The script throws with the path. By inspection; the publish itself could not have produced a self-contained payload without them |
| The installed path is long | The three files are at the install root, far shorter than the 95-character deepest path `Files.wxs` records. No effect |

## Tests

- `tests/DAE.Server.Tests/InstallerPackageTest.cs`: extend the package's file-table reading with an assertion that the three notices files are in it. That fixture already reads the `File` table by long name, so this is one more case in an existing suite, and it is the only place anything checks that a file reached the package.
- `tests/UI.Tests/DataphoriaFormConstructionTest.cs`: **no change** - its existing empty caption list is what covers the About-box text, which is the point of that list.
- Nothing else. The image copy, the harvest, the feature reference and the documentation edits are wiring, and the project's rule is explicit that wiring does not get tests.

## TODO

**Phase 1 - the image**

- Copy `THIRD-PARTY-NOTICES.txt` into the image beside `LICENSE`.
- Copy the two runtime-pack notices, with the pack-set guard and the per-file `Exists()` guard.
- Build the image and confirm the three files are at its root: `dotnet build installer/image/InstallImage.csproj -c Debug`.

**Phase 2 - the package**

- Extend `DataphorCheckInstallImage` to require the three files.
- Add the component group in `Files.wxs` and reference it from the Server feature in `Package.wxs`.
- Add the assertion to `InstallerPackageTest`.

**Phase 3 - the client deployment**

- Copy `LICENSE` and the three notices into the ClickOnce staging payload, deriving the pack notices from the payload's own `.deps.json`, and throw if one is missing.
- Update `installer/clickonce/README.md`: the payload now carries them, the notice is a superset of the client's closure, the version-guard consequence, and the `NOTE:` about the duplicated derivation.
- **The deployment itself is not run here.** It needs the `Microsoft.DotNet.Mage` global tool and a publish, and the existing work item records that there is no automated test for it and that it is walked by hand. Read the change against the script and say in the handoff that the publish was not exercised.

**Phase 4 - the About box**

- Replace `FLabel3`'s text and repoint `FLinkLabel2` at the installed file, with the absent-file path handled.

**Phase 5 - documentation**

- The six documents listed above, in this commit.

**Phase 6 - check it**

- `dotnet build Dataphor.slnx`.
- `dotnet build installer/msi/Dataphor.Installer.wixproj -c Debug` - this builds the image and the MSI and is the slowest step; run it in the foreground with no redirection so the runner sees its output.
- `dotnet test tests/DAE.Server.Tests --filter InstallerPackageTest` - the fixture reports Inconclusive with no package built, so it only means anything after the step above.
- `dotnet test tests/UI.Tests --filter DataphoriaFormConstructionTest`.
- `python tools/notices-check/check_notices.py` against the built image, `python tools/docs-migration-notes/check_notes.py`, `python tools/docs-size-check/check_size.py`, and `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt`.
- Name every filter you used in the handoff. Targeted tests only at this stage - no whole test project and no part command.
