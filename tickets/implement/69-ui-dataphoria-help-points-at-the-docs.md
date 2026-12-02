description: The development environment's Help menu offers to open the product's documentation and cannot, because it looks for a compiled help file that no installer has ever put on the machine - and pressing F1 anywhere in it is dead for the same reason. Point both at the documentation the product actually has.
architecture: docs/modernization-plan.md#ws8-documentation
files: src/windows/Dataphoria/Dataphoria.cs, tests/UI.Tests/, docs/migration-notes/extensions-user-interface.md
difficulty: easy
----
# The Help menu and F1 point at the documentation that exists

## What is wrong

The development environment has a **Documentation** item on its Help menu. It opens whatever file the `HelpFileName` setting names, and that setting's default is `..\Documentation\Dataphor.chm` - a compiled help file that no installer in this tree has ever installed. So the item has only ever been able to report *unable to open help* (error 124117) on a machine that did not configure a help file of its own, which is every machine. The underlying call was additionally broken on .NET 10, for an unrelated reason that `ui-dataphoria-known-defects` fixed: `UseShellExecute` defaulted to true on .NET Framework and is false on .NET, so starting anything that is not an executable threw. That fix is in, and the item now opens a help file correctly **when a deployment has configured one**. What it still has no answer for is the out-of-the-box case.

The same setting feeds a second, larger surface that the original note did not mention. `Dataphoria.InvokeHelp(keyword)` calls `Help.ShowHelp` against the same file with `HelpNavigator.KeywordIndex`, and it is what F1 reaches from six places: the main window, the Dataphor Explorer, the analyzer, the form designer, and the text editor - where it passes the selected text or the word under the cursor, which is the "look this operator up" gesture. All of it has been dead for the same reason and for as long.

**The product's documentation is now the Markdown under `docs/`, which is not a compiled help file.** That is why the fix was held: it is a small product decision, not a port fix, and it belongs with whoever writes the user-facing documentation. `src/windows/Dataphoria/Dataphoria.cs`'s `Documentation()` carries a `NOTE:` saying exactly that, naming this ticket's parent plan ticket.

## The decision

Settled here, with this plan ticket, as the parent ticket said it would be. The option chosen is **point it at the shipped documentation, with the web address as a fallback**, over the two alternatives:

- *Remove the item.* Rejected: the installer deliberately ships `docs\` beside `bin\` as the Documentation feature - 586 files - and removing the menu item would leave the one affordance that points at it with nothing behind it. Discoverability of installed documentation is the whole reason the feature exists.
- *Point it only at the web.* Rejected as the primary: the local copy is what an installation has, works with no network, and is the copy that matches the installed version. The web address is right as a fallback, not as the first choice.

**The target is the installed documentation index.** `HelpFileName`'s default becomes `..\docs\README.md`, which resolves against `Application.StartupPath` exactly as the old default did: in an installation that is `%ProgramFiles%\Alphora\Dataphor 4\bin\`, so the default lands on `%ProgramFiles%\Alphora\Dataphor 4\docs\README.md` - the index the install image writes from `installer/image/docs-README.md`, naming the three guides, the glossary and the bibliography. `docs/architecture/on-disk.md` records that layout.

**Three legs, tried in this order,** because the first can fail for two different and ordinary reasons:

1. **The resolved `HelpFileName`, if that file exists** - shell-opened, as `OpenWithShell` already does. This is the installed case, and it is also the unchanged behaviour for a site that set `HelpFileName` to a help file of its own.
2. **Otherwise, or if leg 1 throws, the project's documentation address on the web.** Two ordinary cases need this and nothing else serves them: a build tree, where `bin` has no `docs` folder beside it and never will, because the runtime layout holds only `bin\` and `Libraries\`; and an installation where the Documentation feature was deselected. Leg 1 can also throw on a machine with no `.md` file association, where shell execution fails rather than opening anything - so this is a `catch`, not only an existence test.
3. **Otherwise the existing `UnableToOpenHelp` error**, naming the file, as today. A machine with no browser at all is where this belongs, and it should stay reachable rather than being replaced by a silent no-op.

Use the same address the shipped index carries - `installer/image/docs-README.md` prints it once, for a reader who wants the source - and put a `NOTE:` at each of the two sites naming the other, so that a move of the repository is one grep rather than a surprise.

**F1 uses the same three legs, with one exception that keeps a configured site working.** `InvokeHelp(keyword)` keeps `Help.ShowHelp` with the keyword **only where the resolved help file exists and is a compiled help file** - that is the one case where keyword-index navigation means anything, and a site that configured its own `.chm` has it working today and must keep it. Everywhere else, drop the keyword and take the three legs above. Markdown has no keyword index, so there is nothing to navigate to; what F1 can honestly do is open the documentation.

**Keyword-aware lookup is not in scope.** Mapping the text editor's selected word onto `docs/reference/system-library/operators/<name>.md` would be a genuinely good feature - the keyword is already passed and the pages already exist - but it is a feature, not this fix. File it as `feat-dataphoria-f1-looks-up-the-reference` in `tickets/backlog/`, citing the six call sites and the keywords each passes, and do not build it here.

## Compatibility

`HelpFileName` is a setting an installation may have set, and `Dataphoria.DefaultHelpFileName` is a `public const string`. Both are reachable by a deployment, so this change owes a migration-notes entry in the same commit, on `docs/migration-notes/extensions-user-interface.md` - the page for the development environment's public surface. The entry needs:

- that the default changed from `..\Documentation\Dataphor.chm` to `..\docs\README.md`, and that nothing is lost by it because the old default named a file no installer installed;
- that a `HelpFileName` set to a site's own help file is still honoured, keyword navigation included;
- `Look for`: `HelpFileName`, `DefaultHelpFileName`, `Dataphor.chm`;
- `What to do`: nothing, unless the setting was pointed at a file that is not there - in which case remove the setting and the installed documentation is used.

Nothing else here is a compatibility surface: no D4 semantics, no registered class name, no file format, no contract shape. The error code 124117 keeps its meaning and its message.

## Edge cases & interactions

| Case | How it is handled, and how that is checked |
|---|---|
| Installed machine, `.md` associated with an editor | Leg 1 opens the index. The test below pins that leg 1 is chosen |
| Installed machine, no `.md` association | Shell execution throws; leg 2 opens the web address. This is why leg 2 is reached from a `catch` and not only from a missing file |
| Build tree, or Documentation feature deselected | No `docs` folder beside `bin`; leg 2. Pinned by the test |
| A site that set `HelpFileName` to its own `.chm` | Leg 1, unchanged; and F1 keeps `Help.ShowHelp` with the keyword. Pinned by the test |
| A site whose `HelpFileName` names a file that is gone | Leg 2 - the web, rather than today's error box. Deliberate, and the migration-notes entry says so |
| No browser on the machine | Leg 3, the existing `UnableToOpenHelp` naming the file |
| An absolute `HelpFileName` | `Path.Combine(Application.StartupPath, setting)` returns the absolute path unchanged; nothing to do, but do not break it by building the path differently |
| The Frontend client's own help | **Out of scope, and do not touch it.** `src/windows/Frontend.Client.Windows/Session.cs` has a `HelpFileName` of its own and a `LoadHelpDocument` that downloads a help file from the server. That is the *application's* help, supplied by the application, reached from a form node's help keyword - a different mechanism and a compatibility surface. This ticket changes the development environment only |
| The `NOTE:` at the site | `Documentation()`'s current `NOTE:` says the decision is held against the plan ticket. Replace it - do not leave a comment pointing at a decision that has been made. The replacement says what the three legs are for, and names `installer/image/docs-README.md` as the other place the web address appears |

## The test

One fixture in `tests/UI.Tests/` (the project already references Dataphoria and holds four `Dataphoria*` tests). It pins **which target is chosen**, for the five input cases in the table above - never launching a process and never opening a window.

That means the choice has to be reachable without side effects, so extract it: a method that takes the resolved help file name and returns the target to open, with `Documentation()` and `InvokeHelp` both going through it. Either shape is fine - a method that probes the file system, which the test drives with real temporary files, or one that takes an existence predicate, which needs none; prefer the second if it reads as well, because it keeps the test free of file-system setup. Keep the shell call and the `Help.ShowHelp` call out of the extracted method so that nothing in the test can start a process.

This is the characterization test the project's testing rule asks for: the behaviour of a shipped surface changes here, and the five cases are the behaviour. Do not test the menu wiring, the constant's value, or that `OpenWithShell` sets `UseShellExecute` - a type or the compiler already covers those.

## Tests to run

Build first (`dotnet build Dataphor.slnx`), then the targeted set: the new fixture by name, and the existing `Dataphoria*` fixtures in `tests/UI.Tests` that construct the main window (`DataphoriaFormConstructionTest`, `DataphoriaResourceTest`), since the change is on that class. Use `--filter` and name the filters used in the handoff. Nothing else in the suite goes through this code.

## TODO

- Read `src/windows/Dataphoria/Dataphoria.cs` around `Documentation()`, `OpenWithShell`, `DefaultHelpFileName`, `GetHelpFileName`, `InvokeHelp` and `OnHelpRequested`, and the six `InvokeHelp` call sites named above.
- Extract the target choice into one testable method implementing the three legs; route `Documentation()` through it.
- Change `DefaultHelpFileName` to `..\docs\README.md`, and add the documentation address as one constant beside it, with the `NOTE:` naming `installer/image/docs-README.md`.
- Route `InvokeHelp(keyword)` through the same method, keeping `Help.ShowHelp` with the keyword only where the resolved file exists and is a compiled help file.
- Replace the `NOTE:` in `Documentation()` - the decision it defers to has been made.
- Add the fixture in `tests/UI.Tests/` covering the five cases.
- Add the migration-notes entry to `docs/migration-notes/extensions-user-interface.md` and run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- File `feat-dataphoria-f1-looks-up-the-reference` in `tickets/backlog/` for the keyword-to-reference-page lookup, with `tradeoffs:`, citing the six call sites and what each passes.
- Build, then run the targeted tests; name the filters in the handoff.
