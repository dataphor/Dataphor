description: Write down, in one file, every component the product installs that this project did not write, and the terms each one comes under - and add a check that fails when that list stops matching what is actually being shipped.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: THIRD-PARTY-NOTICES.txt (new), tools/notices-check/ (new), tools/layout/Layout.csproj, .github/workflows/installer.yml, docs/architecture/third-party-code.md, Directory.Packages.props
difficulty: medium
----
# The third-party notice, and the check that keeps it true

This is the first half of shipping third-party licence notices with the product. It produces the notice and the guard that keeps it current. The second half, `debt-ship-third-party-licence-notices`, puts the file into the install image, the MSI, the ClickOnce deployment and the product's About box, and tells users where to find it. Nothing a user sees changes in this ticket.

## Why a written file rather than a generated one, and why a check

The planning pass settled the question the original ticket left open. Generation at build time cannot work on its own, because **package metadata carries licence names, not licence texts**. Measured 2026-12-12 over 48 of the 50 NuGet packages whose files the install image holds: 45 declare only an SPDX licence identifier (`<license type="expression">`), 1 points at a licence file inside the package, and 2 carry nothing but a URL. (The two not sampled are `System.Diagnostics.EventLog` and `System.Diagnostics.PerformanceCounter`; read their declarations too rather than assuming them.) So the repository has to hold the licence texts whatever route is taken, and once it does, the only thing a generator adds is assembling a file from a component table - while the table itself needs a human decision per component that no metadata supplies (see *Three things package metadata does not say* below).

What generation would have given is **currency**: a file that cannot silently fall behind what ships. That is what a check gives instead, and a check gives it to a file a person can read and reason about. So: the notice is written by hand, and a checker refuses a build whose shipped components disagree with it.

## The file

`THIRD-PARTY-NOTICES.txt` at the repository root, beside `LICENSE`. Plain text, not Markdown: it is installed next to the product and opened by a user, and `.txt` is what Windows opens on a double-click. (`LICENSE` has no extension because that name is a convention of its own; this file has no such convention to honour.)

Three kinds of block, each delimited so that both a person and the checker can find them. The exact marker lines are the contract between this file and the checker - pick them in the implementation and record them in `tools/notices-check/README.md`; this shape is the requirement:

- **A component list.** One line per NuGet package the product installs: `<package id>/<version>`, then whitespace, then the licence identifier, then whitespace, then the copyright holder. The licence identifier never contains a space, so a parser splits each line into three parts. One package per line; no line continuations.
- **A shipped-file list.** The same three columns for components that arrive as a file rather than as a package - today the two syntax-highlighting definitions described below. Separate from the component list so that the package comparison is a clean set comparison.
- **One section per licence**, named by the identifier the lists use, holding that licence's text verbatim.

Before the blocks, a short plain-language opening: what the file is, that the product's own licence is in `LICENSE` beside it, and that the two `.NET` runtime notice files shipped beside it (added by the second ticket) cover third-party code inside the .NET runtime itself.

## What the product actually installs

Measured 2026-12-12 against the built install image at `artifacts/image/release`, by reading the `libraries` section of each of the seven programs' `.deps.json` files and the files in the library folders. **Re-derive these numbers rather than trusting them** - that image was built before the `Microsoft.Bcl.Cryptography` version force landed, so it holds 10.0.2 where a fresh image holds 10.0.16, and other versions move with `Directory.Packages.props`.

| Where it comes from | How many | Notes |
|---|---|---|
| Packages in the seven programs' publish closure | 45 | `bin\`; the `.deps.json` files name each one with its resolved version |
| Packages that reach only a library folder | 5 | `System.Data.Odbc`, `System.Data.OleDb`, `System.Diagnostics.EventLog`, `System.Diagnostics.PerformanceCounter` (all 10.0.15), `Newtonsoft.Json.Bson` 1.0.3 |
| .NET runtime packs | 3 | `Microsoft.NETCore.App.Runtime.win-x64`, `Microsoft.AspNetCore.App.Runtime.win-x64`, `Microsoft.WindowsDesktop.App.Runtime.win-x64`, all 10.0.8 - the self-contained publish |
| Files rather than packages | 2 | `bin\CS-Mode.xshd` and `bin\Text-Mode.xshd`, below |

Of the 53 packages and packs, **48 are MIT** - counting the two unsampled ones above, so confirm those. The other five are the interesting ones:

| Component | Licence | What the notice has to carry |
|---|---|---|
| `ICSharpCode.TextEditorEx` 1.4.0 | LGPL-2.1-or-later | The full LGPL 2.1 text. Copyright line from the package: *Copyright © Stef Heyenrath, SharpDevelop, Qwertie and MysticBoy 2014-2022* |
| `Npgsql` 10.0.4 | PostgreSQL licence | Npgsql's own copyright under that licence, **not** the SPDX `PostgreSQL.txt` template, which carries the Berkeley copyright. Take the text from Npgsql's own `LICENSE` (`https://raw.githubusercontent.com/npgsql/npgsql/main/LICENSE`) |
| `System.Data.SQLite.Core` 1.0.119 and `Stub.System.Data.SQLite.Core.NetStandard` 1.0.119 | public domain | No SPDX expression at all, only a link to `https://www.sqlite.org/copyright.html`. Quote that page's dedication paragraph |
| `Microsoft.Data.SqlClient.SNI.runtime` 7.1.2 | Microsoft software licence terms | **Not MIT.** The package declares `<license type="file">LICENSE.txt</license>` and that file is proprietary terms with a distribution-requirements clause. Copy it verbatim from the package in the NuGet cache |

So six licence texts in all: MIT, LGPL-2.1-or-later, the PostgreSQL licence as Npgsql states it, Microsoft Public License, the SQLite dedication, and the SQL Client SNI terms.

**Where to get each text.** None of LGPL-2.1, the PostgreSQL licence, the Microsoft Public License or the SQLite dedication exists anywhere on this machine - checked 2026-12-12 across the whole NuGet cache. So: the SPDX licence list (`https://raw.githubusercontent.com/spdx/license-list-data/main/text/<identifier>.txt`) for the SPDX ones, Npgsql's repository for its own, `https://www.sqlite.org/copyright.html` for SQLite, and the `LICENSE.txt` inside `microsoft.data.sqlclient.sni.runtime/7.1.2/` in the NuGet cache for the last. **Check each text after fetching it** - LGPL-2.1-or-later is about 27,000 characters, opens *GNU LESSER GENERAL PUBLIC LICENSE / Version 2.1, February 1999* and ends *That's all there is to it!*; a truncated or summarised licence text is worse than none. MIT's text needs each holder's own copyright line, which the component list's third column supplies, so the MIT section is the permission notice with a line saying that the copyright lines are in the list.

## Three things package metadata does not say

Each of these is a reason the file is written rather than generated, and each needs an entry a metadata-driven tool would have missed.

**A package can hold a second licence.** `ICSharpCode.TextEditorEx` 1.4.0 declares LGPL-2.1-or-later and **embeds** a syntax-highlighting definition taken from MiniSqlQuery under the Microsoft Public License. Confirmed 2026-12-12 by reading the shipped assembly's bytes: the embedded resource `ICSharpCode.TextEditor.Resources.SQL-Mode.xshd` opens *Copyright 2005-2009 Paul Kohler (http://pksoftware.net/MiniSqlQuery/). All rights reserved. This source code is made available under the terms of the Microsoft Public License (Ms-PL)*. The product never reads that definition, but it is inside an assembly the product installs, so the notice travels with it. (The URL in that header, `minisqlquery.codeplex.com`, is dead - CodePlex closed in 2017 - so the notice carries the Microsoft Public License text rather than the link.)

**Two of the five syntax-highlighting definitions the product ships as loose files are derived from the editor's own.** `bin\CS-Mode.xshd` opens *syntaxdefinition for C# 2000 by Mike Krueger* followed by *Modified by Alphora 2004*, and `bin\Text-Mode.xshd` opens *default syntaxdefinition 2000 by Mike Krueger* - Mike Krueger being the author of the SharpDevelop editor this control comes from. Compared 2026-12-12 against the definition the current package embeds: Dataphor's C# file is recognisably the same document, diverging by about 200 lines once whitespace is normalised. These are modified copies of a copyleft work, shipped as editable data files, which is a stronger obligation than the unmodified assembly beside them: the notice has to say they are there, where they came from, and that they were modified. Put them in the shipped-file list under the same LGPL-2.1-or-later section as the editor.

Measured at the same time so that the implementer does not have to re-open the question: the other three (`D4-Mode.xshd`, `Result-Mode.xshd`, `SQL.xshd`) carry no attribution and are not the package's. `SQL.xshd` in particular is **not** the MiniSqlQuery one - 431 lines against the embedded file's 199, a different structure, and none of its header. Treat all three as this project's own.

**Disclosing more than is strictly required is safe; disclosing less is not.** Where the licence of a shipped file is uncertain, the conservative entry goes in, and a note in the file says what was uncertain and why the conservative reading was taken. That is a disclosure decision with no effect on code or on any compatibility surface, so it does not need an owner's ruling - and if the owner disagrees later, it is two lines of a text file.

## The check

`tools/notices-check/check_notices.py` - standard-library Python 3, the shape every checker under `tools/` already has (`tools/docs-size-check/`, `tools/docs-link-check/`, `tools/path-hygiene-check/`: a `README.md`, the script, and a `test_*.py` beside it). It takes the path of a built install image as an argument, like `tools/docs-link-check/check_links.py` does, and reports what to add or remove rather than just that something is wrong.

It compares the notice against reality on three axes:

- **The package set.** The union of every `package`-type and `runtimepack`-type entry in `<image>\bin\*.deps.json`, together with the layout's package manifest (below), must equal the component list exactly - in both directions, so a component that stops shipping is reported as well as one that starts.
- **Every file is accounted for.** Every file in `<image>\bin` and `<image>\Libraries` must be owned by something: a `.deps.json` entry, a line of one of the two lists, or one of a small, explicitly named set of exclusions. Measured 2026-12-12, the `.deps.json` files give complete per-file provenance for 454 of the 480 files in `bin\`, and the 26 they do not cover are exactly the seven programs' application hosts, their seven `.deps.json` and seven `.runtimeconfig.json` files, and the five syntax-highlighting definitions - of which two are now listed and three are excluded by name, with the reason beside each. This is the axis that earns its keep: it is what would have caught those two `.xshd` files, and it is what catches the next loose third-party data file somebody adds.
- **The licence sections.** Every identifier either list uses has a section, and every section is used by at least one entry.

**Why the layout writes a package manifest.** The five packages that reach only a library folder have no `.deps.json` naming them, and a file in a library folder does not record which package it came from - so from the image alone the checker can see that `Libraries\ODBCConnection\System.Data.Odbc.dll` is there but not that it is version 10.0.15. `tools/layout/Layout.csproj` already knows: it computes `_DataphorLibraryPackage` items carrying `NuGetPackageId`, and the SDK's publish items carry `NuGetPackageVersion` beside it (verified 2026-12-12 with `dotnet msbuild -getItem:ResolvedFileToPublish` on `libraries/PGSQLConnection/Source/DAE.Connection.PGSQL.csproj`: `NuGetPackageId` `Npgsql`, `NuGetPackageVersion` `10.0.4`). So have that project write one line per package whose files it places - `<id>/<version>` - and the checker reads it.

**Write it beside the layout folder, not inside it.** `Layout.csproj` mirrors the layout: it deletes any file there that the build did not put there. A manifest inside `$(DataphorLayoutDir)` would be deleted on the next build unless it were added to the computed item list, and it would then appear in the image's layout-superset comparison as well. One file at `artifacts\layout\<configuration>-shipped-packages.txt` avoids both, and `CleanDataphorLayout` deletes it.

## Edge cases & interactions

| Case | How it is handled, and how that is verified |
|---|---|
| A package is added, removed or bumped in `Directory.Packages.props` | The package-set comparison fails and names the line to change. Verified by a unit test over a fixture, not by a real version bump |
| A package reaches a library folder only, so no `.deps.json` names it | Covered by the layout manifest. A unit test covers a manifest line with no component entry and the reverse |
| The layout manifest is missing (the checker run against an image whose layout was cleaned) | The checker fails with a message naming the build that produces it. **Not** a silent pass - a missing input must never read as "nothing to check" |
| A new loose data file lands in `bin\` | The file-accounting axis reports it as unowned. This is the case the two `.xshd` files prove is real |
| A file in both a library folder and `bin\` (`Newtonsoft.Json.dll`, `Microsoft.Data.SqlClient.SNI.dll` both appear twice) | One component entry covers every copy; file accounting is per path but ownership is per component. A fixture with a duplicated file name covers it |
| Two versions of one package id in the union | Two component lines, one per version. A fixture covers it; today this does not occur, and `Directory.Packages.props` gives one version per id, but the layout and the publish resolve independently |
| A component with no SPDX identifier (the two SQLite packages, the SNI runtime) | The licence identifier column is this file's own vocabulary, not SPDX's - so these get names the file defines and documents. The checker only requires that an identifier has a section |
| The notice is edited and the component set is not | Nothing to detect: the lists *are* the data. There is no second copy to drift from, which is the reason the component list lives in the notice rather than in a separate table |
| CI is offline, or a licence URL dies | Nothing at build or check time fetches anything. The texts are in the file; the fetching happens once, here, by a person or an agent |
| `debt-tool-tests-not-run-by-ci` | That ticket makes CI discover every `tools/*/test_*.py` rather than naming them, so **do not wire this tool's unit tests into a workflow by hand** - that is its work, and a hand-written step would collide with it. Only the checker itself gets a CI step here. An arm has been added to that ticket noting the fifth tool folder |

## Tests

- `tools/notices-check/test_check_notices.py`, standard `unittest`, one case per behaviour: a notice that matches a fixture image passes; a package present and undeclared fails; a package declared and absent fails; an unowned file fails; an excluded file passes; a licence identifier with no section fails; a section no entry uses fails; a missing layout manifest fails. This is new logic with real branching and it is the guard everything else here rests on, so it is pinned.
- Nothing else. The notice itself is data, the layout manifest is one `WriteLinesToFile`, and the CI step is a workflow line - the project's rule is explicit that wiring and generated-by-the-compiler facts do not get tests.

## Documentation

- `tools/notices-check/README.md`: what the checker checks, the exact marker lines the notice uses, how to run it against a built image, and what to do when it fails.
- `docs/architecture/third-party-code.md`: a short pointer paragraph - that the notice exists, where it is, and that a check keeps it in step - and nothing more. **That page is at 1,364 words against a 1,500-word cap (measured 2026-12-12), so keep the addition under 100 words and run `python tools/docs-size-check/check_size.py` afterwards.** If it does not fit, put the paragraph in the tool's README and leave one sentence on the architecture page; splitting that page is not this ticket's work.
- No migration note. Nothing an application, a deployment script or a custom extension can notice changes here - the second ticket is the one that adds an installed file, and it carries the note.

## TODO

**Phase 1 - the data**

- Build the install image in Release if one is not current (`dotnet build installer/image/InstallImage.csproj -c Release`) and derive the shipped component set from it: the `libraries` sections of `<image>\bin\*.deps.json`, plus the library folders' third-party files. Record the counts you measure in the notice's opening, with the date.
- For each component, read its `.nuspec` in the NuGet cache for the licence declaration and the copyright line. The cache path is beside the file the publish resolved, so `NuGetPackageId` plus `NuGetPackageVersion` locates it.
- Fetch the six licence texts from the sources named above and check each one against its expected opening, closing and rough length before pasting it in.
- Settle the three metadata gaps: the Microsoft Public License file inside the editor package, and the two derived syntax-highlighting definitions.

**Phase 2 - the file**

- Write `THIRD-PARTY-NOTICES.txt` at the repository root: opening, component list, shipped-file list, one section per licence. Plain text, and keep it readable - a person triaging a redistribution question is the audience.

**Phase 3 - the manifest and the checker**

- Add the package manifest to `tools/layout/Layout.csproj`, written beside the layout folder, deleted by `CleanDataphorLayout`.
- Write `tools/notices-check/check_notices.py`, `test_check_notices.py` and `README.md`.
- Add a step to `.github/workflows/installer.yml` beside the installed-documentation link check, which already resolves the image folder with `dotnet msbuild ... -getProperty:DataphorImageDir` and already has Python available.

**Phase 4 - check it**

- `dotnet build Dataphor.slnx` (the `Layout.csproj` change touches every build).
- `python -m unittest discover -s tools/notices-check`.
- Run the checker against the built Release image and confirm it passes; then make a deliberate wrong edit to the notice and confirm it fails with a message that says what to do.
- `python tools/docs-size-check/check_size.py`.
- Targeted .NET tests only: nothing in the test projects changes here, so there is no fixture to name. Say so in the handoff rather than running a wider set.
