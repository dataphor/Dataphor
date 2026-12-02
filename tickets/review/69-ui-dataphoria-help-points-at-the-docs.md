description: The development environment's Help menu item and F1 used to look for a compiled help file no installer has ever put on a machine, so neither worked out of the box. Both now open the documentation the product actually installs, with the project's address on the web as a fallback.
architecture: docs/modernization-plan.md#ws8-documentation
files: src/windows/Dataphoria/Dataphoria.cs, tests/UI.Tests/DataphoriaHelpTargetTest.cs, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv, docs/contributing/running-the-samples.md, docs/modernization-plan/known-defects.md, tickets/backlog/feat-dataphoria-f1-looks-up-the-reference.md
difficulty: easy
----
# Review: the Help menu and F1 open the documentation that exists

## What was built

All of it is in `src/windows/Dataphoria/Dataphoria.cs`, in the `Help` region and at `Documentation()`.

- `DefaultHelpFileName` is now `..\docs\README.md` (was `..\Documentation\Dataphor.chm`). It resolves against `Application.StartupPath` exactly as before, so an installation running from `…\Dataphor 4\bin\` lands on the `docs\README.md` the install image writes beside it.
- A second constant, `WebDocumentationUrl`, holds `https://github.com/dataphor/Dataphor` - the same address `installer/image/docs-README.md` prints. Each site carries a `NOTE:` naming the other, so a repository move is one grep.
- Two public static methods make the choice, and nothing else: `ResolveHelpTarget(helpFileName, fileExists)` returns the help file when the predicate says it is there and the web address otherwise; `UsesKeywordIndex(helpFileName, fileExists)` is true only for a `.chm` that is there. Both take the existence test rather than calling `File.Exists` themselves, so the choice can be exercised with no file-system setup, and neither starts anything.
- `OpenHelpTarget(target)` (private) does the opening: shell-execute the target; if that throws and the target was not already the web address, shell-execute the web address; if that throws too, the existing `UnableToOpenHelp` (124117) naming the target that was chosen. That is the ticket's three legs, with leg 2 reachable from the catch as well as from a missing file - which is the machine with no `.md` association.
- `Documentation()` is now one line through those two, and its `NOTE:` was replaced: the old one deferred the decision to the parent plan ticket, the new one says what the three legs are for.
- `InvokeHelp(keyword)` keeps `Help.ShowHelp(..., HelpNavigator.KeywordIndex, keyword)` **only** when `UsesKeywordIndex` is true - a site that configured its own `.chm` is unchanged, keyword navigation included. Everywhere else it drops the keyword and takes the same two legs. The six call sites were not touched; they still pass their keywords.

Outside that file: a migration-notes entry on `docs/migration-notes/extensions-user-interface.md` with its `pages.tsv` line, the backlog ticket the ticket asked for, and two stale documents corrected (below).

## What to check

**The three legs, by reading.** The only thing the test cannot reach is the shell call, so the catch chain in `OpenHelpTarget` is worth reading against the ticket's table: a `catch` that falls through to the web, a `catch` inside it that swallows and falls through to the error, and an error that names the *chosen* target and reports the *first* exception rather than the browser's. If you think the error should name the web address when the browser is what failed, say so - the choice here was that a reader wants to know what the environment tried to open.

**That no test can start a process.** `ResolveHelpTarget` and `UsesKeywordIndex` take a predicate; the fixture passes an in-memory set. Nothing in `tests/UI.Tests/DataphoriaHelpTargetTest.cs` touches the file system, the shell or `Help`.

**The migration-notes entry** says the default changed, that nothing is lost by it, that a configured `.chm` is still honoured with its keyword index, and that a `HelpFileName` naming a file that is gone now reaches the web instead of the error box. `Look for` is `HelpFileName`, `DefaultHelpFileName`, `Dataphor.chm`.

## Tests

One fixture added, `tests/UI.Tests/DataphoriaHelpTargetTest.cs`, five cases over the two chooser methods:

| Test | What it pins |
|---|---|
| `TheInstalledIndexIsPreferred` | an installation with the documentation installed opens the installed index, and does not use the keyword index (Markdown has none) |
| `WithNoInstalledDocumentationTheWebIsUsed` (two cases: a build-tree path, an installed path whose file is absent) | a build tree, and an installation with the Documentation feature deselected, both get the web address rather than the error |
| `AConfiguredCompiledHelpFileKeepsKeywordNavigation` | a site's own `.chm` that is there is the target **and** keeps keyword navigation |
| `AConfiguredHelpFileThatIsGoneFallsBackToTheWeb` | a configured file that is missing gets the web, with no keyword navigation |

No test for the menu wiring, the constants' values, or `OpenWithShell`'s flag, per the ticket.

## What I ran

- `dotnet build Dataphor.slnx` - 0 errors. (Two build failures on the way, both fixed: `File` is ambiguous inside `Dataphoria` because `Frontend.Client.Windows` also has a `File` type, so the three `File.Exists` arguments are written `System.IO.File.Exists`; and `Dataphoria` in the test's namespace resolves to the namespace, not the class, so the fixture aliases it as `DataphoriaWindow`.)
- `dotnet test tests/UI.Tests/UI.Tests.csproj --no-build --filter "FullyQualifiedName~DataphoriaHelpTargetTest|FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~DataphoriaResourceTest"` - 17 passed, 0 failed, 2 s.
- `python tools/docs-migration-notes/check_notes.py` - 252 entries on 19 pages, 0 errors. (It first reported the new entry `unkeyed`; the `pages.tsv` line fixes that.)
- `python tools/docs-size-check/check_size.py` - 43 files, 0 over the limit.

## Known gaps, and things a reviewer may disagree with

- **No run of the actual program.** Every leg here ends in a shell call or a `Help.ShowHelp`, and exercising one means opening a browser or an editor on the machine. The chooser is tested and the legs are read; nobody has pressed the menu item since the change. A reviewer with a build tree in front of them can confirm leg 2 in one click, and that is the leg a build tree takes.
- **`UsesKeywordIndex` tests for the `.chm` extension**, case-insensitively. HTML Help also has `.col` collection files; this does not accept one. No `HelpFileName` in this tree names a `.col`, and the ticket said compiled help file without enumerating the extensions - if you think `.col` belongs, it is one `||`.
- **The web address is the repository, not a documentation site.** It is the address the shipped index carries, which is what the ticket specified, and there is no documentation web site to point at. A reader who takes leg 2 lands on the repository and has to find `docs/` in it - honest, and better than the error box, but not as good as the installed index.
- **Two stale documents corrected, both describing behaviour this change replaced.** `docs/contributing/running-the-samples.md` step 5 recorded a hand-run observation of the Documentation item raising the exception dialog; a sentence now says that observation predates this ticket and what a build-tree run gets instead. `docs/modernization-plan/known-defects.md`'s K9 row said the decision was *held* as `feat-ws8-documentation-later`; it now says it was settled here and what the default is. Neither is a behaviour change, and a reviewer may prefer the run log left exactly as observed - it is one sentence to drop.
- **The earlier migration-notes entry on the same page** (the `UseShellExecute` one, line 29) still says pointing the Help menu somewhere useful is a product decision held as `feat-ws8-documentation-later`. It was left alone deliberately: editing a landed entry's text would invalidate its `pages.tsv` key, and the new entry below it supersedes it. Say so if you would rather it were reworded and rekeyed.
- **`feat-dataphoria-f1-looks-up-the-reference` filed in `tickets/backlog/`** for the keyword-to-reference-page lookup, with the six call sites and the keyword each passes in a table, and `tradeoffs:`. The site-claim grep over the five working stages found nothing already claiming `Dataphoria.cs`'s help code.
