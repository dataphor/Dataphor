description: Add one automated check that starts the development environment, connects it to a server and runs a script, so that the build fails if the tool the product's own developers use stops working. The matching check for the desktop client already exists; this is the half that could not be written because the development environment does not yet build on the new .NET.
prereq: ui-dataphoria-port
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/WindowsClientSmokeTest.cs, tests/UI.Tests/WindowsClientProcess.cs, tests/UI.Tests/UI.Tests.csproj, src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/Program.cs, docs/modernization-plan.md, AGENTS.md
difficulty: medium
tradeoffs: One more test that needs a real desktop and a real window, in the part of the suite that is slowest to diagnose when it breaks - and the development environment is a developer tool, so a defect in it costs a developer an hour rather than costing a customer anything.
----
**Gardener, 2026-12-24:** In the 4.0 release cut: nothing automated starts the development environment today. One case, as scoped.

# The Dataphoria half of the user-interface smoke test

The test plan's layer L6 is worded *"Windows client starts, opens a derived browse and an edit form on a sample library, saves a row; **Dataphoria starts, executes a script**"*. `test-ui-smoke` built the first half and could not build the second: `src/windows/Dataphoria` is still a legacy project, is not in `Dataphor.slnx`, and does not compile on .NET 10 (the plan's work item for that is `ui-dataphoria-port`). This ticket is the second half, once there is a program to start.

**Done when** one case in `tests/UI.Tests` starts the development environment as a separate program against a server of the test's own, gets a D4 statement with a known result executed, and asserts that the result reached the result pane — and fails loudly, with an artefact a person can read, when it does not.

## What exists to build on

`tests/UI.Tests/WindowsClientProcess.cs` is the shipped desktop client started and driven the same way, and most of it is not about the client:

- Starting a program out of a copy of the runtime layout's `bin`, with its temporary folder, its instance folder and its alias folder all under one run directory, so that a run writes nothing to `%ProgramData%`, `%APPDATA%` or the build's output.
- A private alias list — one `Aliases.config` in a folder the child process is pointed at with `DATAPHOR_ALIAS_DIRECTORY`. The development environment resolves its aliases through the same `AliasManager`, so the same override reaches it.
- Bounded waits for a window and for a control, a kill in teardown on every path, and a failure message carrying the exception dialog's own text, the automation tree and a screenshot.
- The measured facts about driving this product's windows from outside: invoke and value patterns work, synthetic mouse clicks did not on at least one machine, a form opened from another form is an *owned* window that automation puts under its owner, and `DBGrid` exposes no cell at all.

So the work is likely to be a second fixture beside `WindowsClientSmokeTest` over the same helper, with whatever the helper needs generalized out of it rather than copied.

## What has to be established first

**How the development environment is pointed at a server without a person.** The desktop client takes `-alias` and `-application` and goes straight to a form. `Dataphoria.cs` calls `ServerConnectForm.Execute(configuration)` unconditionally, so it probably has no equivalent — in which case the connect form is driven through automation, with a one-alias private configuration so that there is exactly one thing to select. **Do not add a command line to the product for the test's convenience**; if a command line is wanted it is a product decision and belongs in its own ticket with its own reasoning.

**What the result pane holds, and whether automation can read it.** The script editor is `ICSharpCode.TextEditor`, a third-party control that `ui-editor-and-docking` is expected to replace; the result pane may be a grid, in which case it may expose nothing to automation, exactly as `DBGrid` does not. If the pane cannot be read, assert the result some other way and say so — through the error list being empty and the statement's effect visible over a second session, for instance — rather than asserting something weaker and calling it the same case.

## Scope

One case, or two at the most. The breadth of the development environment belongs to `ui-dataphoria-designers` and to the by-hand record in `docs/contributing/node-type-checklist.md`; this is an alarm, and an alarm that grows into a suite of brittle cases about where the panes are is worse than none. In particular: nothing that pins a window's layout, a pane's position or a docking arrangement.

**Execute the script the way a user does.** Noted by `ui-dataphoria-port`'s review: the defect that pass found was that the shell had stopped hosting its documents as MDI children, and the only symptom was that the editor's *Script* menu, its Execute button and its Ctrl+E shortcut were all absent — the editor itself opened and worked. So reaching Execute through the merged menu or tool strip is not an incidental way to drive this case, it is the half of it that has already caught a real regression once; calling an execute method on the editor directly would have passed throughout.

## Interactions

- **The first test part's wall clock.** `AGENTS.md` partitions the suite by test-class name and anything outside the `Alphora.Dataphor.DAE.Server.Tests` namespace lands in the first part, so this case's cost is added there. `test-ui-smoke` measured its own two cases at about 14 s together; measure this one and say what the part costs afterwards.
- **Continuous integration needs a desktop.** The plan says L6 runs on the interactive session. If the case cannot create a window on the runner it must report a skip with the reason rather than fail — but not quietly skip, because a smoke test nobody runs is worse than none.

## Also uncovered, found while reviewing `security-admin-default` (2026-12-17)

The development environment's **first run** - the path that creates this machine's only instance and now asks for the administrator password to put on it - has no automated coverage at all, and a defect in it was found and fixed by hand in that review: the question was asked once, and an attempt that ended before the server started (the connect form cancelled) lost the answer, so the next attempt created the catalog with no password. Reproducing that needs the program driven, which is what this ticket builds the harness for. **A candidate second case once the helper exists, not a third**: start the program against empty instance and alias folders, answer the question, cancel the connect form, connect again, and assert that the question comes back and that a login as `Admin` with the password then succeeds. If that does not fit inside this ticket's "one case, or two at the most", say so and leave it - the by-hand record is in the review notes of `security-admin-default`.
