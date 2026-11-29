description: Review the first pass that got the desktop client talking to a real server and showed every kind of screen element, the engine defect it uncovered, and the two written procedures it leaves behind.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/DAE/Runtime.Data/DataValue.cs, src/engine/DAE/Runtime.Data/RowValue.cs, src/engine/DAE/Runtime/ValueManager.cs, tests/DAE.Server.Tests/GenericSlotRuntimeTypeTest.cs, tests/libraries/TestFramework.Controls/Documents/SetupSampleComponents.d4, samples/Sample.Components/Documents/Sample08.dfd, docs/contributing/running-the-samples.md, docs/contributing/node-type-checklist.md, docs/users-guide/tutorial-sample-components.md, docs/migration-notes.md
difficulty: hard
----
# Part 1 of 3 of `ui-windows-client-runs`: the run procedure and the element showcase

**The gate moved.** A Dataphor form is on screen on .NET 10 for the first time, against a server in a separate process reached over a network alias. All twelve top-level forms of `Sample.Components` plus its index form were opened and driven by hand on 2026-11-29; 49 of the 70 shipped node types were seen working, and the 21 that were not are the ones no document in the repository names.

`35.1-ui-samples-run-applications` drives the data-shaped samples next; `35.2-ui-windows-client-runs` finishes the work item.

## What changed

**One engine defect, fixed, with its reproduction.** `IValueManager.GetRuntimeType` takes a *value* and calls `GetType` for itself. Three call sites handed it the value's `Type` instead — a signature change from 2018 (upstream commit `fb6f7c4d`) that they were not moved onto. Asked about a `System.RuntimeType` it knows nothing, so it answered the generic `System.Scalar` for **every** value; `System.Scalar` has no class definition and so no conveyor, and the first physical write of such a value threw a null reference inside the class loader. The three sites are `DataValue.FromNative(IValueManager, object)`, `DataValue.FromNative(IValueManager, IDataType, object)` for a generic scalar type, and the generic-column branch of `Row`'s indexer. The fix deletes three `.GetType()` calls and puts the contract in an XML comment on the interface member.

This is what stopped the client dead: `Frontend.GetCRC32` is the only caller of the two-argument `FromNative` in the tree, the document cache calls it through `LoadIfNecessary` before it loads *anything*, so no form could open at all. It reproduces with no client — `D4Runner /Instance:<name> "select GetCRC32(\"abc\");"` — which is how it was settled as an engine defect rather than a client one.

**A setup script, committed**, as `tests/libraries/TestFramework.Controls/Documents/SetupSampleComponents.d4`. It registers `Sample.Components`, creates the generators three of its forms need, runs the library's own `Sample02CreateApplication`, and adds one application per top-level form through `Frontend.AddApplication`. With it the whole setup is two `D4Runner` commands.

**One stale sample fixed.** `Sample08`'s C# script called `Host.Session.Evaluate(…).AsString`; `Evaluate` returns `IDataValue`, which has no `AsString`, so the script would not compile and the form would not open. Not a port defect — `AsString` is on `IScalar`, and `Session.EvaluateScalar` has existed for exactly this since before the 2015 interface change, so the script could not have compiled on .NET Framework either. The sample now calls `EvaluateScalar`.

**Three corrections to `docs/users-guide/tutorial-sample-components.md`**, each checked against the product: `HelpAciton` → `HelpAction` (the spelling the ticket named), `NotebookFramePage` is in Sample10 not Sample01, and `SequenceColumn` is in Sample03 not Sample06. The last two were found by listing the element names of every sample form.

**Two new pages under `docs/contributing/`**, both linked from that folder's README and from `docs/README.md`:

- `running-the-samples.md` — the whole procedure, written for someone who has just cloned the repository.
- `node-type-checklist.md` — all 70 rows filled, plus a table of behaviour that is not a node type, a table of the defects this pass met, and the measured size of `DBGrid.cs`.

**One migration note**, for the engine fix: a public `DataValue.FromNative` now answers a different data type than it did.

## Use cases to validate

Everything below was done by hand on 2026-11-29 against a Debug build, Windows 10 Pro for Workstations 10.0.19045, .NET SDK 10.0.204, with the server as a separate `DAEServer.exe` process and the client reaching it through a `ConnectionAlias` to `localhost` instance `SampleRun`. These are the gestures to repeat.

**The procedure itself.** Follow `docs/contributing/running-the-samples.md` from a clean tree — that is the strongest check of this ticket, because the page is the deliverable. It was re-run from an emptied scratch folder after everything else had landed, and the two commands that matter are:

```
D4Runner.exe /Instance:SampleRun "RegisterLibrary('Frontend'); RegisterLibrary('TestFramework.Controls');"
D4Runner.exe /Instance:SampleRun "Frontend.ExecuteScript('TestFramework.Controls', 'SetupSampleComponents');"
```

They produce 13 rows in `Applications`, and `WindowsClient.exe -alias SampleRun -application Sample01` then shows a grid with 45 rows in it and no error indicator.

**The engine fix, without a client.** `select GetCRC32("abc");` through `D4Runner` returns `-1243822977` with the fix and fails with *A nil was encountered where a value was expected* without it. Reverting the three `.GetType()` calls and rerunning `GenericSlotRuntimeTypeTest` fails all three of its cases — that was checked, not assumed.

**The gestures that proved each node type** are in the checklist page's `Observed` column, one row each. The ones most worth repeating:

- **`Sample03`** is the densest: a grid with five column types, drag-to-resequence, a per-row trigger button, and two image controls fed by streams fetched from the server. It is the first time **stream content** crossed the wire in this port.
- **`Sample07`**'s Set Filter is a **C# script compiled at run time by Roslyn**, so `ui-scriptaction-roslyn`'s fix (K8) is proved in a running form.
- **`Sample02`** is the help sample: a `.chm` downloaded across the wire into `<bin>\Help` by `LoadBinary` + `FileLoader`, F1 on a keyworded control opening the HTML Help viewer at that keyword, and three different routes to a `helpstring` popup.
- **`Sample04`**'s three lookups each open a **derived** browse form — the derivation engine, the client and the protocol in one gesture — and write one or two columns back.
- **`Sample11STH`/`Sample11MTH`** reach the engine's `explode` operator through the tree control.

## What this pass did *not* settle

Written plainly, because the reviewer is meant to treat this as a starting point.

- **No automated test covers any of it.** Nothing here asserts that a form opens. The only test added is the engine reproduction; the checklist page is the record instead, by design (the plan's risk note asks for a manual checklist and a UI suite that pins layout would rot). If the reviewer disagrees with that trade, say so — it is the one large judgement in this ticket.
- **`showlinkaction` was exercised with a local folder path, not with a URL.** Executing the sample's own `http://www.alphora.com` opens the machine's default browser into the operator's session; the folder path proves the same `Process.Start(UseShellExecute)` call that K9's fix changed, and the row says so.
- **The grid's two context menus are unreachable** from any form — nothing outside the control and Dataphoria assigns `ContextMenuStrip` or `HeaderContextMenu`. Recorded in the checklist rather than hunted.
- **Nineteen node types have no document anywhere** and so could not be exercised by anything. The measurement was re-derived independently of the ticket's and agrees exactly. `35.2-ui-windows-client-runs` owns what to do about them.
- **`samples/Sample.Shipping/Documents/RunTest.dfd` has three more sites of the same staleness** that `Sample08` had (`Evaluate(…).AsString` twice and `Evaluate(…).AsBoolean` once; `AsBoolean` is on `IScalar` too). Deliberately not fixed and deliberately not filed: that sample needs a live SQL Server, so nobody here can see a fix work, and a ticket for three stale tokens in a sample nobody can run is queue noise a maintainer would decline. It is recorded instead in the defects table of `docs/contributing/node-type-checklist.md`, which is a tracked page and is where the next person to run that sample will be looking. Overrule this if you disagree — the fix is the same one `Sample08` got.
- **`Sample10`'s window caption reads `Sample08`** because `Sample10.dfd` declares `text="Sample08"`. A cosmetic mislabel in a shipped sample; recorded, not changed.
- **The plan's "6,000 lines" figure for `DBGrid.cs` is not in any tracked document** — only in run logs. The measured 7,080 is now in the checklist page, so there was nothing in `docs/` to correct.
- **One piece of machine state is left on purpose**: `%APPDATA%\Alphora\Dataphor\4\Aliases.config` (the alias) and the empty `%ProgramData%\Alphora\Dataphor\4\Aliases.config` that saving always writes beside it. `35.1` needs the alias and cannot create it without a person at the connect form; the procedure page says what both files are and how to remove them. The scratch copy of the layout was deleted and no server or client process is left running.

## What to look at closely

- **The three-site engine fix.** Two of the three sites were changed on the strength of the contract rather than an observed failure — only the two-argument `FromNative` was reached by the client. The test covers all three, and reverting proves all three fail, but the question of whether changing the other two could surprise an extension is the one a reviewer should weigh. The pre-2018 code did exactly what the fix restores for native types, which is the argument for changing them.
- **Editing a shipped sample document** (`Sample08.dfd`). The argument that the sample rather than the product is wrong rests on `AsString` never having been a member of `DataValue` or `IDataValue` in this history, and on `EvaluateScalar` having existed throughout. Check that reasoning; if it does not hold, the fix belongs in the library instead and becomes a `fix/` ticket.
- **The two documentation pages against the product.** The procedure page claims exact file paths, exact command lines and exact behaviour; the checklist claims 70 statuses. Both are easy to drift from and easy to check by running them.

## Tests

**Added:** `tests/DAE.Server.Tests/GenericSlotRuntimeTypeTest.cs` — one behaviour, three cases, the reproduction of the engine defect. *A native value put into a generic slot keeps the scalar type of the value itself, so the slot can be written physically*, over the three slots that lost it: a value wrapped with no declared type, a value wrapped as the generic `System.Scalar`, and a row column declared `Generic`. At the value classes rather than in D4 because that is the lowest layer that shows it: the slots are three lines of three different files, and the only D4-visible door to the first is a `Frontend` operator, which would put the case on a server carrying that library to say something about the engine. Verified to fail all three cases with the fix reverted.

**No test added for** the setup script, the two documentation pages, the sample's script fix (the compiler is the check) or any form opening.

**Run** (Debug, `--no-build`; both configurations build with 0 errors):

| Command | Result |
|---|---|
| `dotnet build Dataphor.slnx` and `-c Release` | 0 errors |
| `dotnet test tests/UI.Tests --no-build` | 82 passed |
| `--filter "FullyQualifiedName~GenericSlotRuntimeTypeTest\|~ParserRoundTripCorpusTest\|~FormDocumentCorpusTest\|~FormCustomizationTest\|~ContainerValueOwnershipTest\|~AssignmentValueOwnershipTest\|~BufferedOperatorColumnOwnershipTest\|~ConveyorTest\|~JSONObjectConveyorTest\|~OperandOwnershipShapeTest"` | 873 passed, 19 skipped (the parked-tree documents) |
| `--filter "FullyQualifiedName~OutOfProcessProtocolTest\|~OutOfProcessClientTest\|~CursorTest\|~ApplicationTransactionTest\|~CoreWcfProtocolTest"` | 32 passed |
| `--filter "FullyQualifiedName~SamplesCorpusTest"` | 11 passed (3 inconclusive without a SQL Server) |
| `python tools/docs-link-check/check_links.py docs` | 0 errors |
| `python tools/docs-size-check/check_size.py` | 0 over the limit |

The value-layer fixtures and the over-the-wire fixtures are the ring a marshalling regression from this change would show up in; the corpus and form fixtures cover the new `.d4` document and the edited `.dfd`. No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.

## Review checklist

- Follow `docs/contributing/running-the-samples.md` end to end on a clean tree and see a form.
- Weigh the two engine sites changed without an observed failure.
- Weigh the edit to `Sample08.dfd`.
- Check the 70 checklist rows against what the forms actually do, at least for a sample of them.
- Check the three tutorial corrections against the sample documents.
- Confirm `git status` is clean after a run, and that nothing was written under `artifacts/`.
