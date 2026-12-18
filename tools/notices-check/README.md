# notices-check — keeps `THIRD-PARTY-NOTICES.txt` in step with what is built

Two checks of the third-party licence notice at the repository root, in one file, standard library only, no network.

- **The image check** compares the notice with a built install image and fails when the two disagree: a component that ships and is not disclosed, an entry for something that no longer ships, a file in the image that nothing accounts for, a licence identifier with no licence text. It is the authority, and it needs a build.
- **The pinned-version check** (`--pinned`) needs no build: it compares the notice's component list with the versions the repository pins in two hand-edited files, so that a version raised without the notice fails the same push rather than the installer run after it lands. It covers part of the same rule, earlier and more narrowly; see [The pinned-version check](#the-pinned-version-check).

**Why a check rather than a generated notice.** Generating the notice from package metadata cannot work on its own, because the metadata carries licence *names* and not licence *texts*: of the 47 NuGet packages whose files the install image holds, 44 declare only an SPDX licence identifier, one points at a licence file inside the package and two carry nothing but a URL (measured 2026-12-12 over a Release image). So the repository has to hold the texts whatever route is taken. And three of the notice's entries are decisions no metadata supplies — the editor package's embedded second licence, and the two syntax-highlighting definitions the product ships as loose files — so the notice is written by a person. What a hand-written file cannot give itself is currency. That is this.

## Run it

```
python tools/notices-check/check_notices.py artifacts/image/release
python tools/notices-check/check_notices.py artifacts/image/debug
python tools/notices-check/check_notices.py <image> --notice <file> --packages <file>
python tools/notices-check/check_notices.py --pinned          # no build needed
python -m unittest discover -s tools/notices-check          # its tests
```

The image folder is the one `DataphorImageDir` names — `dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -getProperty:DataphorImageDir`, never a spelled path. Build one with `dotnet build installer/image/InstallImage.csproj -c Release`. The *Third-party notices* step of `.github/workflows/installer.yml` runs the check that way on every push. The *Third-party notices name the pinned versions* step of `.github/workflows/hygiene.yml` runs `--pinned` on every push and pull request.

Output is one line per finding, then a summary line (components, shipped files, licence texts, image files accounted for, findings). Exit code 0 when there is no finding, 1 when there is, 2 for bad arguments (an image folder that is not a folder, neither or both of `IMAGE` and `--pinned`, or `--packages` with `--pinned`). With `--pinned` the summary line is pinned packages, how many of them the component list names, and findings.

- `--notice FILE` — the notice to check. The default is `THIRD-PARTY-NOTICES.txt` at the repository root, derived from this script's own path, so the tool runs from any working directory.
- `--packages FILE` — the layout's shipped-package manifest. The default is derived from the image folder: an image at `artifacts/image/<configuration>/` is checked against `artifacts/layout/<configuration>-shipped-packages.txt`, so a Debug image is checked against the Debug manifest. A manifest that is not there is a **finding**, never a silent pass.

`check(image_dir, notice_path, packages_path, excluded_files)` and `check_pinned(notice_path, packages_props_path, build_targets_path)` return a report of the findings, so the tests do not have to parse the output.

## The notice's format

Three kinds of block, each between marker lines that both a person and this tool can find. **These exact lines are the contract**; they are `MARKER`/`END_MARKER` in `check_notices.py` and nothing else in the notice may use that shape.

```
----- COMPONENT LIST -----
<package id>/<version>   <licence>   <copyright>
----- END COMPONENT LIST -----

----- SHIPPED FILE LIST -----
<path inside the installation folder>   <licence>   <copyright>
----- END SHIPPED FILE LIST -----

----- LICENCE TEXT: <licence> -----
<that licence's text, verbatim>
----- END LICENCE TEXT: <licence> -----
```

Both lists have the same three columns, separated by whitespace, the third taking the rest of the line: a copyright holder may contain spaces and a licence identifier may not. A package appears **twice** where two versions of it ship (`Newtonsoft.Json` does, at 13.0.1 and 13.0.4) or where one package carries code under two licences (`ICSharpCode.TextEditorEx` does: it is LGPL-2.1-or-later and embeds one syntax-highlighting definition under the Microsoft Public License). The licence column is not restricted to SPDX identifiers — two of the names in use are the notice's own, for components that declare no identifier at all — and the only rule is that every name used has a licence text block and every block is used.

**On the licence texts' line length.** The SPDX licence list serves each licence with its paragraphs unwrapped, so the notice has 82 lines over 200 characters and one of 804 (measured 2026-12-12). That is deliberate: a licence text is reproduced verbatim, and re-wrapping one is a change to it. Current Windows Notepad word-wraps by default, so this costs nothing today.

NOTE: if a wrapped form is ever wanted, take it from the licence's own canonical publication rather than re-wrapping - the GNU text of LGPL-2.1, for instance, is hard-wrapped at about 72 columns - and re-check the opening and closing lines afterwards.

## What is checked

**The package set.** The union of every `package`- and `runtimepack`-type entry in the image's `bin/*.deps.json` files and every `package` line of the layout manifest must equal the set of `<id>/<version>` values in the component list, in both directions. A runtime pack's `.deps.json` key carries a `runtimepack.` prefix that is not part of the package id, and the tool strips it.

**Why the layout writes a manifest.** Five of those packages reach a library folder and nothing else, so no program's `.deps.json` names them, and a file sitting in a library folder does not record which package it came from: from the image alone the tool can see that `Libraries/ODBCConnection/System.Data.Odbc.dll` is there but not that it is version 10.0.15. `tools/layout/Layout.csproj` knows, because the SDK's publish metadata carries `NuGetPackageId` and `NuGetPackageVersion` on every package file, so it writes what it placed to `artifacts/layout/<configuration>-shipped-packages.txt` — beside the layout folder and not in it, because the layout is mirrored and a file in it that the build did not place is deleted. Two kinds of line, blank lines and `#` comments ignored:

```
package <id>/<version>                  one per distinct package version placed in a library folder
file <id>/<version>|- <path>            one per file placed in a library folder, relative to Libraries\
```

The owner comes before the path so that a file name containing a space still parses; a file the build produced or copied out of the source tree has `-` for its owner.

**File accounting.** Every file in every folder of the image must be owned by something: a `.deps.json` asset (matched by file name, because the image is a flattened self-contained publish), a `file` line of the layout manifest, a line of either of the notice's two lists, or a named exclusion. `docs/` is the one folder not walked — this project's own documentation — and it is a named exclusion (`UNCHECKED_FOLDERS`) rather than `bin/` and `Libraries/` being a named pair, so that a folder the image grows later is covered without this tool being widened by hand. The files at the image's root are not walked and need none of this: `LICENSE` is this project's own licence, and the notices beside it are this file and Microsoft's two for the .NET runtime. `bin/` and `Libraries/` must both exist (`REQUIRED_FOLDERS`): a half-built image is a finding, not a short check that passes.

The shipped file list is checked the other way as well, as the package set is: an entry for a file the image does not carry says to remove it. So is a line repeated in either list.

This is the axis that earns its keep. Measured 2026-12-12, the `.deps.json` files give complete provenance for 454 of the 480 files in `bin/`, and the 26 they do not cover are exactly the seven programs' application hosts, their seven `.deps.json` and seven `.runtimeconfig.json` files — accounted for by rule, from the set of `<program>.deps.json` files found — and the five syntax-highlighting definitions, of which two are in the notice's shipped file list and three are excluded by name. Those two are what this axis would have caught, and the next loose third-party data file somebody adds is what it will catch.

**The licence sections.** Every identifier either list uses has a licence text block, and every block is used by at least one entry. An empty block is a finding too: a licence text that has lost its text is worse than none.

## The pinned-version check

Two hand-edited files state most of the versions that ship: every `<PackageVersion Include=… Version=…>` item in `Directory.Packages.props`, and `DataphorDotnetVersion` in `Directory.Build.targets`, which is the release of the three .NET runtime packs every self-contained publish carries (`Microsoft.NETCore.App.Runtime.win-x64`, `Microsoft.AspNetCore.App.Runtime.win-x64`, `Microsoft.WindowsDesktop.App.Runtime.win-x64`). For each of those pinned ids:

- if the component list has **no** entry for it, nothing is said - not every pinned package ships (the test and benchmark packages and the WiX extensions do not), and whether one should be disclosed is the image check's question;
- if it has one or more, the pinned version must be **among** the versions they list (`Newtonsoft.Json` is listed at two, and passes while it is pinned at either).

Ids compare case-insensitively, as NuGet's do. Versions compare after dropping `+<metadata>`, padding to three parts and dropping a fourth part that is `0`, so `13.0` matches `13.0.0`. On 2026-12-18 it read 34 pinned packages - 31 items and the three runtime packs - of which the component list names 26; the other 23 disclosed components are transitive packages or come from the runtime packs, appear in no file a person edits, and are the image check's alone.

It does not see transitive packages, what the runtime packs contain, shipped files, licence texts, or a `VersionOverride` on a project's `PackageReference` (none exists today); the image check sees all of those. And it never passes over what it cannot evaluate: a `PackageVersion` that is conditioned (by its own `Condition`, an enclosing element's or a `Choose`), an `Import` in `Directory.Packages.props`, whose pins it would not read, a version that is a property reference, range or floating version, a `PackageVersion` with no `Include` or `Version`, no `PackageVersion` items at all, or a `DataphorDotnetVersion` that is missing, defined twice, conditioned or not a plain version, is a finding saying the check has to be extended to evaluate it.

NOTE: it deliberately does not read the layout's shipped-package manifest, even when one is on disk. Reading it only when present would make the same command check more on a developer's machine than in the hygiene job, where nothing has been built, and a check whose coverage depends on what happens to be on disk is easy to misread. The image check already reads the manifest.

## When it fails

Every finding says what to add or remove. The seven shapes, and the answer to each:

| Finding | What to do |
|---|---|
| `add a component list entry for <id>/<version>` | A package was added, removed or bumped. Read its `.nuspec` in the NuGet packages folder for the licence declaration and the copyright line, add the entry, and add a licence text block if the licence is new to the file. **Fetch a new licence text from the SPDX licence list** (`https://raw.githubusercontent.com/spdx/license-list-data/main/text/<identifier>.txt`) or from the component's own repository, and check its opening and closing lines before pasting it in: a truncated or summarised licence text is worse than none |
| `remove this component list entry` | The component no longer ships. Remove the entry, and its licence text block if nothing else uses that licence |
| `remove this shipped file list entry` | The file no longer ships, or it moved. Remove the entry, or correct its path, and its licence text block if nothing else uses that licence |
| `not accounted for` | A file arrived that nothing declares. If it is third-party code, add a shipped file list entry for it. If it is ours, add it to `EXCLUDED_FILES` in `check_notices.py` **with the reason**. Nothing goes in that list to make a real third-party file pass |
| `… pins <id> at <version>, and the component list names it only at …` (`--pinned`) | A version was raised in `Directory.Packages.props` or `DataphorDotnetVersion` and the notice was not. Correct the entry's version - and its copyright line, if the new release's `.nuspec` changed it - or add a second entry if both versions ship. The image check then confirms it against a build |
| `… the pinned-version check has to be extended to evaluate it` (`--pinned`) | A pin is written in a form the check does not read. Extend `check_notices.py` to evaluate it rather than rewriting the pin to suit the check |
| `cannot read the layout's shipped-package manifest` | Build the runtime layout (`dotnet build Dataphor.slnx -c <configuration>`), or point `--packages` at the right one |

**Which .NET runtime ships is decided in the repository, not by the machine that builds.** `DataphorDotnetVersion` in `Directory.Build.targets` names the maintenance release every self-contained publish carries, and the build fails if the .NET build tools resolve any other one — so a finding about one of the three `*.Runtime.win-x64` packs means somebody raised that property and the notice has not caught up. It never means this machine's .NET build tools differ from the next machine's: it used to mean exactly that, which is why this check could only pass on one machine at a time (`bug-shipped-runtime-patch-follows-the-build-machine`). Raising the property without the notice is caught earlier, by `--pinned` in the hygiene workflow. The pin also means nothing here will say when the pinned release has fallen behind the newest published one; raising it is a step of [the release checklist](../../docs/contributing/release-checklist.md).

Where a shipped file's terms are not certain, the notice takes the more demanding reading and says in its own notes what was uncertain: disclosing a component that turns out not to have needed it costs nothing, and leaving one out is the mistake that matters.

`docs/architecture/third-party-code.md` is the architecture page for the third-party code itself. Putting the notice *into* the install image, the MSI, the ClickOnce deployment and Dataphoria's About box is `debt-ship-third-party-licence-notices` and has not landed yet: nothing under `installer/` names this file today, so the check reads the notice from the checkout and not from an image.
