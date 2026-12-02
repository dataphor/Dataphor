description: The development environment's Help menu item and F1 used to look for a compiled help file no installer has ever put on a machine, so neither worked out of the box. Both now open the documentation the product actually installs, with the project's address on the web as a fallback.
architecture: docs/modernization-plan.md#ws8-documentation
files: src/windows/Dataphoria/Dataphoria.cs, tests/UI.Tests/DataphoriaHelpTargetTest.cs, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv, docs/contributing/running-the-samples.md, docs/modernization-plan/known-defects.md, tickets/backlog/feat-dataphoria-f1-looks-up-the-reference.md, tickets/backlog/bug-help-menu-links-point-at-a-dead-domain.md
----
# The Help menu and F1 open the documentation that exists

## What landed

The development environment's **Help > Documentation** item and F1 now open the documentation the product has, instead of a compiled help file (`..\Documentation\Dataphor.chm`) that no installer in this tree has ever installed and that therefore could only ever report error 124117.

All the behaviour is in `src/windows/Dataphoria/Dataphoria.cs`:

- `DefaultHelpFileName` is `..\docs\README.md`, resolved against `Application.StartupPath` exactly as the old default was, so an installation running from `…\Dataphor 4\bin\` lands on the `docs\README.md` the install image writes beside it. A second constant, `WebDocumentationUrl`, holds `https://github.com/dataphor/Dataphor`, the address the shipped index itself carries.
- Two public static methods make the choice and nothing else: `ResolveHelpTarget` returns the help file when an injected existence predicate says it is there and the web address otherwise, and `UsesKeywordIndex` is true only for a `.chm` that is there. Neither starts anything, so the choice is testable with no file-system setup.
- `OpenDocumentation(helpFileName)` does the opening, in three legs: the resolved file (or the web address, when no file is there); the web address if that throws — the machine with no `.md` association; and otherwise the existing `UnableToOpenHelp` (124117), naming the help file.
- `InvokeHelp(keyword)` keeps `Help.ShowHelp(..., KeywordIndex, keyword)` only where `UsesKeywordIndex` is true, so a site that configured a `.chm` of its own is unchanged, keyword navigation included. Everywhere else F1 drops the keyword — Markdown has no keyword index — and opens the documentation. The six F1 call sites were not touched.

Outside that file: a migration-notes entry on `docs/migration-notes/extensions-user-interface.md` with its `pages.tsv` line; two stale documents corrected (`docs/contributing/running-the-samples.md` step 5 and the K9 row of `docs/modernization-plan/known-defects.md`, both of which recorded the old behaviour and the decision as pending); and `tickets/backlog/feat-dataphoria-f1-looks-up-the-reference.md` filed for the keyword-to-reference-page lookup, which was explicitly out of scope.

The implementation is commit `ticket(implement): ui-dataphoria-help-points-at-the-docs`; the review's own changes are in the review commit for this slug.

## Review findings

### What was checked

- **The implement diff read first**, before the handoff summary, comments and test fixture included.
- **The three legs, by reading** — the only part a test cannot reach without launching a browser or an editor. The catch chain does what the ticket's table says: a missing file and a throwing shell call both reach the web, and the error is reached only when the web address also fails.
- **The installed layout the new default depends on.** `installer/msi/Package.wxs` puts `BINFOLDER` (`bin`) and `DOCSFOLDER` (`docs`) as siblings under `INSTALLFOLDER`, and `installer/msi/Dataphor.Installer.wixproj` fails the build unless the install image contains `docs\README.md` — so `..\docs\README.md` from `bin\` resolves to a file that really is installed. `docs/architecture/on-disk.md` records the same layout and names `README.md` as the index.
- **The web address.** `installer/image/docs-README.md` prints exactly `https://github.com/dataphor/Dataphor`, so the two agree, and a grep for the address over the tree finds those two source sites and nothing else — the "one grep on a repository move" property the implementer wanted does hold.
- **Whether an existing deployment silently keeps the old default.** It does not: `Settings.GetSetting` (`src/engine/Base/BOP/Settings.cs`) returns the default without writing it into the settings list, and nothing calls `SetSetting` for this setting, so only a deployment that deliberately set `HelpFileName` has it persisted — which is the case the migration-notes entry covers.
- **Everything else in the tree that still names the old default.** A grep for `HelpFileName`, `DefaultHelpFileName` and `Dataphor.chm`: the only remaining live claims about the old behaviour were the two documents the implementer corrected and one earlier migration-notes entry, fixed here (below). `src/windows/Frontend.Client.Windows/Session.cs` has a `HelpFileName` of its own, which is the *application's* help and was correctly left alone.
- **Build and tests**, below.

### What was found, and what was done

**Fixed in this pass (minor):**

- **The error named the wrong thing.** `OpenHelpTarget` passed the *chosen target* to error 124117, whose message is "Unable to open help file ({0}). It may have not been installed." On the one machine where the chosen target differs from the help file — no installed documentation *and* no browser — the dialog read "Unable to open help file (https://github.com/dataphor/Dataphor). It may have not been installed.", which describes a web address as an uninstalled file and gives the reader nothing to act on. The error now names the resolved help file in every leg, which is both the actionable name (install the Documentation feature, or fix the setting) and exactly the message the code produced before this ticket — the message `docs/contributing/running-the-samples.md` and the migration record both quote. The inner exception is still the first failure, the one against that file, as the implementer intended.
- **The resolve was duplicated at both call sites.** `Documentation()` and `InvokeHelp`'s else leg each called `OpenHelpTarget(ResolveHelpTarget(name, File.Exists))`. Those collapsed into one private `OpenDocumentation(string helpFileName)` that resolves and then opens; the two call sites pass the name they already have. This also removed the need for a second parameter when the error stopped naming the target.
- **A migration-notes entry that still said the decision was pending.** Entry 29 of `docs/migration-notes/extensions-user-interface.md` — the `UseShellExecute` one — stated in the present tense that the default is `..\Documentation\Dataphor.chm` and that where the Help menu should point "is a product decision held as `feat-ws8-documentation-later`". A reader greps `Dataphor.chm`, hits both entries and meets a contradiction. The stale clause is now past tense and points at the new entry. The implementer left it on the stated ground that editing a landed entry would invalidate its `pages.tsv` key; that is not a blocker — `tools/docs-migration-notes/README.md` says such an edit is *reported* and "the fix is to update the key", and commit `bb303a8e` (a review stage) did exactly that. The key was updated; `check_notes.py` is clean.
- **Two comments naming a method that no longer exists**, in `Dataphoria.cs` and in the fixture's remarks, from the rename above.
- **The two new public methods did not say why they are public.** The repository has no `InternalsVisibleTo` convention and eight other sites say so where a member is public for testability; these now do too.

**Recorded as a tripwire, not a ticket:** `UsesKeywordIndex` accepts only `.chm`, and HTML Help's `.col` collection file also has a keyword index. No `HelpFileName` anywhere in this tree names a `.col`, so this is conditional on a deployment nobody has seen; a `NOTE:` at the method says what to widen if one turns up. (The implementer's handoff raised it as an open question — this is the answer.)

**Filed as a ticket (one):** `tickets/backlog/bug-help-menu-links-point-at-a-dead-domain.md`. Reviewing the help affordances put the Help menu's other web links in view: three Help items (*Alphora Web Site*, *Web Documentation*, *Alphora Discussion Groups*) and two About-box links all open `alphora.com` addresses, and the project has already recorded that `alphora.com` is a dead domain (`docs/contributing/node-type-checklist.md`). So the Help menu now has an item that reaches the real project and, two items below it, an item named *Web Documentation* that reaches a dead page. It is a point defect at one site set with a small product decision attached (what each link becomes, or whether an item goes), which is why it is a `backlog/` `bug-` with `tradeoffs:` rather than a fix here: it is outside this ticket's scope, and nothing open on the board claimed those sites (site-claim grep over the five working stages — the four other hits on `Dataphoria.cs` and `AboutForm.cs` are about resource lookup, internal paths, the smoke test and the F1 lookup feature).

**Considered and left alone, with reasons:**

- **No reciprocal `NOTE:` in `installer/image/docs-README.md`.** The implement ticket asked for a note at each of the two sites naming the other, and the handoff claims both carry one; only `Dataphoria.cs` does. Left as is deliberately: that file is a *shipped user-facing document*, a maintenance comment in it is noise for the reader it is written for, and the purpose — finding both sites on a repository move — is already served, since a grep for the address returns exactly those two files. The handoff's claim was the thing that was wrong here, not the code.
- **The duplicated `TestCase` on `WithNoInstalledDocumentationTheWebIsUsed`.** Both cases exercise the same branch (no file, so the web); they differ only in the path string. Kept: the two strings are the two deployments that reach that branch, which is worth a reader's eye, and the cost is one row.
- **The sentence added to `docs/contributing/running-the-samples.md`.** That file is the record of a hand run, and the implementer flagged that a reviewer might prefer the observation left exactly as observed. Kept: the sentence is explicitly dated and marked as superseding, which is what a reader of a stale run log needs.
- **`Dataphoria.cs` is 2,137 lines** (`wc -l`), up 53 here. Pre-existing size, untouched by this ticket's subject, and not worth splitting on a ticket that changes one region of it.

**Tests: none added, none cut.** The fixture's five cases each pin a distinct branch of the two choosers against a machine state a deployment is really in, which is the characterization test the project's rules ask of a behaviour change on a shipped surface; nothing in it mocks a module the repository owns or restates the implementation. The one defect found in this pass is in the message text of an error dialog reachable only with no documentation installed *and* no browser on the machine — a test for it would have to intercept both `Program.HandleException` and the shell call, which is more machinery than the one string is worth, so it is covered by reading, and by the fact that the message is now the same one the code produced before the ticket.

**Not exercised by hand.** Nobody has pressed the menu item since the change — every leg ends in a shell call or `Help.ShowHelp`, so exercising one opens a browser or an editor on the machine. The implementer said so, and this review did not change that; the legs were read against the ticket's table instead.

## What was run

- `dotnet build Dataphor.slnx` — 0 errors (204 warnings, all pre-existing `WFDEV`/`CS0618` obsolescence warnings in other files).
- `dotnet test tests/UI.Tests/UI.Tests.csproj --no-build --filter "FullyQualifiedName~Dataphoria"` — 33 passed, 0 failed, 2 s. That is the implement stage's targeted set (`DataphoriaHelpTargetTest`, `DataphoriaFormConstructionTest`, `DataphoriaResourceTest`) plus the rest of the `Dataphoria*` fixtures in the same area (`DataphoriaNativeStructTest`, `DataphoriaSyntaxModeTest`) — the ring a regression on that class would show up in. A wider run that also included `HardCodedResourceNameTest` and `DesignerRegistrationTest` was 35 passed, 0 failed. No other test in the suite goes through the help code, and the diff touches nothing the build or test infrastructure shares, so the suite parts were not run; CI runs them on the push.
- `python tools/docs-migration-notes/check_notes.py` — 252 entries on 19 pages, 0 errors (after the rekey; it reported the `changed` and `unkeyed` findings first, as designed).
- `python -m unittest discover -s tools/docs-migration-notes` — 9 tests, OK.
- `python tools/docs-size-check/check_size.py` — 43 files, 0 over the limit.

No pre-existing failures were met, so `tickets/.pre-existing-error.md` was not written.
