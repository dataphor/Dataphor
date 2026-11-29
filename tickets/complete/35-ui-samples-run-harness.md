description: A Dataphor form runs on the new .NET for the first time, driven by hand against a server in another process, with the engine defect that blocked every form fixed and two written procedures left behind so anyone can repeat it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/DAE/Runtime.Data/DataValue.cs, src/engine/DAE/Runtime.Data/RowValue.cs, src/engine/DAE/Runtime/ValueManager.cs, tests/DAE.Server.Tests/GenericSlotRuntimeTypeTest.cs, tests/libraries/TestFramework.Controls/Documents/SetupSampleComponents.d4, samples/Sample.Components/Documents/Sample08.dfd, samples/Sample.Shipping/Documents/RunTest.dfd, docs/contributing/running-the-samples.md, docs/contributing/node-type-checklist.md, docs/users-guide/tutorial-sample-components.md, docs/migration-notes.md
----
# Done: the first Dataphor form on screen on .NET 10, and the procedure for repeating it

Part 1 of 3 of work item `ui-windows-client-runs` in WS6. All twelve top-level forms of `Sample.Components` plus its index form were opened and driven by hand on 2026-11-29, against a `DAEServer.exe` in a separate process reached through a network connection alias. 50 of the 70 shipped node types were seen on screen; the rest are the ones nothing in the tree can load. `35.1-ui-samples-run-applications` drives the data-shaped samples next and `35.2-ui-windows-client-runs` finishes the work item.

The implement stage is commit `ticket(implement): ui-samples-run-harness`. Review re-derived both of its measurements independently, verified every exact command, path and count the two new pages claim, closed the one defect implement had deliberately left open, and corrected one measurement that had missed a file. What changed is under *Review findings*.

## What landed

- **One engine defect, fixed, with its reproduction.** `IValueManager.GetRuntimeType` takes a *value* and calls `GetType` for itself. Three call sites handed it the value's `Type` instead — a signature change from 2018 (upstream commit `fb6f7c4d`) they were never moved onto. Asked about a `System.RuntimeType` it knows nothing, so it answered the generic `System.Scalar` for **every** value; `System.Scalar` has no class definition and so no conveyor, and the first physical write of such a value threw a null reference inside the class loader. The three sites are `DataValue.FromNative(IValueManager, object)`, `DataValue.FromNative(IValueManager, IDataType, object)` for a generic scalar type, and the generic-column branch of the `Row` indexer. The fix deletes three `.GetType()` calls and puts the contract in an XML comment on the interface member.
- **That is what stopped the client dead.** `Frontend.GetCRC32` is the only caller in the tree of the one-argument `FromNative`, and the client's document cache calls it through `LoadIfNecessary` before it loads *anything*, so no form could open at all. It reproduces with no client — `D4Runner /Instance:<name> "select GetCRC32(\"abc\");"` — which is how it was settled as an engine defect rather than a client one.
- **A setup script, committed**, as `tests/libraries/TestFramework.Controls/Documents/SetupSampleComponents.d4`. It registers `Sample.Components`, creates the generators three of its forms need, runs the library's own `Sample02CreateApplication`, and adds one application per top-level form through `Frontend.AddApplication`. With it the whole setup is two `D4Runner` commands producing 13 rows in `Applications`.
- **Two stale samples fixed.** `Sample08`'s C# script called `Host.Session.Evaluate(…).AsString`; `Evaluate` returns `IDataValue`, which has no `AsString`. `AsString` is on `IScalar`, and `Session.EvaluateScalar` has existed for exactly this since before the 2015 interface change, so the script could not have compiled on .NET Framework either — the sample was wrong, not the product. Implement fixed `Sample08`; review fixed the three further sites of the same staleness in `samples/Sample.Shipping/Documents/RunTest.dfd`.
- **Three corrections to `docs/users-guide/tutorial-sample-components.md`**, each checked against the product: `HelpAciton` → `HelpAction`, `NotebookFramePage` is in Sample10 not Sample01, and `SequenceColumn` is in Sample03 not Sample06.
- **Two new pages under `docs/contributing/`**, both linked from that folder's README and from `docs/README.md`: `running-the-samples.md`, the whole procedure written for someone who has just cloned the repository; and `node-type-checklist.md`, all 70 rows filled, plus a table of behaviour that is not a node type, a table of the defects this pass met, and the measured size of `DBGrid.cs` (7,080 lines — the plan's "6,000" exists only in run logs, so there was nothing in `docs/` to correct).
- **One migration note**, for the engine fix: a public `DataValue.FromNative` now answers a different data type than it did.
- **No automated test that a form opens**, by design: the plan's risk note asks for a manual checklist, and a UI suite that pinned layout would rot. `39-test-ui-smoke` owns the one automated smoke test.

## Review findings

### What was checked

The implement diff was read before the handoff summary. Beyond that:

- **The engine fix traced end to end** — `ValueManager.GetRuntimeType`, `Catalog.GetRuntimeType(Type)` and `NativeTypeToScalarType` read together, and every caller of both `FromNative` overloads enumerated.
- **Both measurements re-derived independently** of the ticket's: 70 node-type entries (26 client-neutral, 44 Windows), 76 form documents, 416 goldens, 21 node types named by nothing, 23 appearing in the goldens. Every number and the whole 23-item list agree exactly.
- **Every exact claim in the two new pages** against the product: the `DATAPHOR_INSTANCE_DIRECTORY` variable, `DAEServer -n`, the `D4Runner` switches `/Instance:` `/Host:` `/Port:` `/File:` and its `Admin`/empty-password default, `WindowsClient -alias`/`-application`, the `DataphorLayoutDir` MSBuild property, the two console lines the server prints, the four-parameter signature of `Frontend.AddApplication`, `EnsureGenerators` being a system operator, and that the layout's library glob carries `tests/libraries/TestFramework.Controls` and its `Documents\` folder into `Libraries\` with no manifest edit.
- **The three tutorial corrections** against the sample documents, and then the *whole* 49-row list the same way: every other row agrees, and `CustomFilter` is the one entry that names a notebook page rather than a node type.
- **`DBGrid.cs` at 7,080 lines**, and that no tracked document carries the plan's 6,000.
- **Source hygiene** on every new and edited file: tabs, CRLF and byte-order-mark state each match the neighbours.
- **Build and tests** — see *Tests* below.

### Found and fixed in this pass

- **`samples/Sample.Shipping/Documents/RunTest.dfd` had three live instances of the `Sample08` defect** (two `Evaluate(…).AsString`, one `Evaluate(…).AsBoolean`) which implement deliberately left and recorded instead, on the grounds that the sample needs a live SQL Server so no one here can watch a fix work. Overruled: those scriptactions cannot compile the moment anyone opens that form, which makes this a latent defect rather than a conditional concern, and the fix is the same three tokens on an argument already established — `AsString` and `AsBoolean` are both on `IScalar` and neither is on `IDataValue`, both verified by reading the two interfaces. Fixed; the checklist's defect row now says the fix has not been seen running and why.
- **The unreachable-node-type measurement had missed a file.** `libraries/Frontend/Source/EveryNode.dil` is a form document in the `.dfd` format — an `<interface>` root — naming almost every node type, two of them (`conditionalaction`, `dataconditionalaction`) among the 19 the page records as reachable by nothing. The count of 19 is still right, because `dil` is not one of the document types that `Register.d4` of `Frontend` registers and the file sits in a library's `Source\` folder, which the runtime layout excludes — so nothing can load it. But the page stated its method as "`.dfd` or `.dfdx`" without saying why that is the whole set, and `35.2-ui-windows-client-runs`, which owns these node types, would want to know a worked example of their attributes already exists. The measurement paragraph and the two rows now say so, and a paragraph was appended to `35.2`.
- **The procedure page did not say the setup is once per instance.** Both `D4Runner` commands register libraries and insert rows, so a second run fails on what the first did (`RegisterLibrary` first of all) — exactly the confusion the page exists to prevent for a reader starting over after a part-way failure. One paragraph added to step 5, with how to start clean.
- **One more cosmetic sample mislabel recorded**, for consistency with the `Sample10` caption row that implement already kept: the index form's own component list in `Samples.dfd` misspells `ShowLinkAcion` and `SetNextRequestAcion`. Not changed — same reason as the caption. The tutorial's matching entries are spelt correctly.

Two statements in the handoff prose were wrong and are corrected here rather than anywhere tracked, because no document carried them: the overload the client reached is the **one**-argument `FromNative`, not the two-argument one (`GetCRC32Node` is its only caller in the tree); and the checklist's table marks **50** rows seen on screen, not 49 — the 49 counts `forminterface` out, which the table marks "works".

### Weighed and left as it is

- **The two engine sites changed without an observed failure.** The argument is stronger than the handoff claimed: `GetRuntimeType(someType)` could only ever answer `SystemScalar`, because `Catalog.GetRuntimeType` has no entry for `RuntimeType` and `NativeTypeToScalarType` falls through to `SystemScalar` for it. So the old code at all three sites was a provable constant, not a value an extension could have depended on for anything. The change also removes a null-reference path: the two-argument generic branch used to throw on a null value and now answers `System.Scalar` for it.
- **The `(Schema.ScalarType)` cast at two of the three sites** can now throw `InvalidCastException` where it used to return garbage, if a caller hands a non-scalar `IDataValue` to a slot documented as taking a native value. No note added: four pre-existing sites in the same file already call `GetRuntimeType(value)` with the same shape and no note, the only caller of the one-argument overload guards with `as IDataValue` first, and the `IDataValue` branch of the `Row` indexer runs before its generic branch.
- **The edit to `Sample08.dfd`.** Verified as described: `IDataValue` carries no `AsString`, `IScalar` does, and `Session.EvaluateScalar` returns a `Scalar`.
- **The four-line comment at `DataValue.cs:369`** restates the interface remark it points at, and the two sibling sites carry nothing. Left alone: it says a why rather than narrating a statement, and it is the comment a future editor meets when tempted to put `.GetType()` back.
- **No architecture page owes text.** `docs/architecture/value-lifetime.md` is the only page that names `DataValue.FromNative`, and it is about ownership, not type resolution; no page in that set owns generic-slot typing. The interface remark and the migration note are the right homes.
- **No automated test that a form opens.** The trade is accepted and already owned by `39-test-ui-smoke`.
- **The machine state left on purpose** (the user-level and machine-level `Aliases.config` files, which `35.1` needs) and the two cosmetic sample mislabels.

### Tickets filed, and tripwires

**None of either, and that is deliberate.** Every finding above was either fixed in this pass or is a decision already recorded at its site or in the checklist page — nothing was conditional-but-not-yet-work, and nothing needed a code site changed that this pass could not change. The work the pass could not do is already on the board as `35.1-ui-samples-run-applications` and `35.2-ui-windows-client-runs`.

## Tests

**Kept as implement wrote it:** `tests/DAE.Server.Tests/GenericSlotRuntimeTypeTest.cs` — one behaviour, three cases, the reproduction of the engine defect. *A native value put into a generic slot keeps the scalar type of the value itself, so the slot can be written physically*, over the three slots that lost it. At the value classes because that is the lowest layer that shows it: the slots are three lines of three different files, and the only D4-visible door to the first is a `Frontend` operator, which would put the case on a server carrying that library to say something about the engine. Reverting the fix was not re-run; it does not need to be, because `Catalog.GetRuntimeType(typeof(RuntimeType))` is provably null and the fallback provably answers `System.Scalar`, so the first assertion fails by value and the second by the null reference it was written for.

**Nothing added and nothing cut.** The review found no defect needing a new reproduction and no contract left unverified: the Shipping sample fix is three tokens in a run-time C# script in a sample that needs a database server, and a test for it would have to mock the session to exist at all.

**Run** (Debug, `--no-build`):

| Command | Result |
|---|---|
| `dotnet build Dataphor.slnx` | 0 errors |
| `dotnet test tests/UI.Tests --no-build` | 82 passed |
| `tests/DAE.Server.Tests --filter "~GenericSlotRuntimeTypeTest|~ParserRoundTripCorpusTest|~FormDocumentCorpusTest|~FormCustomizationTest|~ContainerValueOwnershipTest|~AssignmentValueOwnershipTest|~BufferedOperatorColumnOwnershipTest|~ConveyorTest|~JSONObjectConveyorTest|~OperandOwnershipShapeTest|~SamplesCorpusTest"` | 884 passed, 19 skipped (the parked-tree documents) |
| `tests/DAE.Server.Tests --filter "~OutOfProcessProtocolTest|~OutOfProcessClientTest|~CursorTest|~ApplicationTransactionTest|~CoreWcfProtocolTest|~FrontendClientTypesTest|~FrontendDerivationGoldenTest|~StreamTest"` | 39 passed |
| `tests/DAE.Server.Tests --filter "~CoverageScripts&(~ListLibrary|~SpecificAssignment|~Conversions|~ImplicitConversions|~Domains|~Explode|~Internet|~DynamicEvaluation)"` | 7 passed, 3 skipped |
| the corpus and samples fixtures again, after the review's own edits | 786 passed, 19 skipped |
| `python tools/docs-link-check/check_links.py docs` | 0 errors |
| `python tools/docs-size-check/check_size.py` | 0 over the limit |

The value-layer and over-the-wire fixtures are the ring a marshalling regression from the engine change would show up in; the corpus and form fixtures cover the new `.d4` document and both edited `.dfd` documents; the coverage scripts are the D4-level ones that move generic and converted values. The three skipped coverage scripts are the `Domains`-family known failures that `test-pre-3-1-scripts-policy` already tracks. No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.

## For the next reader

The one thing to carry forward: **everything here was verified by a person at a keyboard, and the two pages are the record.** Follow `docs/contributing/running-the-samples.md` from a clean tree before trusting any row of the checklist, and when a row turns out to be wrong, fix the row rather than working around it — there is no reference runtime, and these two pages are all the port has in place of one.
