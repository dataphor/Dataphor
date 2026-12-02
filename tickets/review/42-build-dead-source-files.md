description: Fifteen files that sat in the source tree but took no part in the build are deleted, so what is on disk is now what gets compiled, and the places that still described one of them as a working interface are corrected.
architecture: docs/modernization-plan.md#ws1-build-and-workspace
files: src/engine/DAE/Server/Engine.cs, src/protocol/Client/Client.csproj, src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj, docs/reference/call-level-interface.md, docs/contributing/node-type-checklist.md, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
## What landed

Fifteen files are gone — 4,867 lines, no behaviour change — plus seven edited files totalling 17 added and 19 removed lines.

**Twelve `.cs` files that no project compiled**, in exactly the three projects the ticket named:

- `src/engine/DAE/`: `Runtime/DataVar.cs`, `Runtime.Data/{Index,Scan,TableBuffer,TestValues,UnimplementedTableValues}.cs`, `Runtime.Instructions/{GeneratorNodes,TestNodes}.cs`
- `src/client/DAE.Client.Provider/Exception.cs`
- `src/windows/DAE.Client.Controls/`: `SpeedButton.cs`, `Design/GridColumnCollectionEditor.cs`, `Design/GridColumnsSerializer.cs`

**One file a project listed but that contributed nothing:** `src/protocol/Client/Server/ServerFactory.cs`, with its `<Compile>` entry at `src/protocol/Client/Client.csproj:50`.

**Two non-source strays:** `libraries/Frontend/Source/app.config` and `libraries/Frontend/Source/EveryNode.dil`.

**Six documentation and comment corrections**, listed under *What was corrected and why* below.

## Three things in the ticket that turned out to be wrong

Each was checked rather than assumed, and the ticket's prose is the only place the wrong version appears — nothing in the tree repeats it after this change. They matter mostly to whoever reads this ticket next; none of them changed what got deleted.

**Which files would have broken a build under globbing.** The ticket says four, and names `GeneratorNodes.cs`, `SpeedButton.cs` and the two `Design/` files. The real set is three, and it is not that one:

- `GeneratorNodes.cs` — yes. Line 10 is `using System.Runtime.Remoting.Messaging;`, a namespace .NET 10 does not have.
- `SpeedButton.cs` — yes, a genuine `CS0101`. It declared `SpeedButton` in `Alphora.Dataphor.DAE.Client.Controls`, exactly where the compiled `BitmapButton.cs:101` declares it.
- `Scan.cs` — yes, and the ticket did not name it. It declared both `Scan` and `ScanDirection` in `Alphora.Dataphor.DAE.Runtime.Data`, which is where the compiled `RowTreeScan.cs:18,29` declares both.
- The two `Design/` files — **no.** They sat in namespace `Alphora.Dataphor.DAE.Client.Design`, while the compiled types of the same names are in `Alphora.Dataphor.DAE.Client.Controls.Design` (`Design/Editor.cs:38`, `Design/Serializer.cs:14`). Different namespaces, so no `CS0101`. `DBGrid.cs:2784-2785` names the compiled pair fully qualified, so nothing was ever ambiguous. Whether those two would have compiled cleanly is **not verified** — I did not try, since they are gone. The claim came from a comment in `DAE.Client.Controls.csproj`, which this change deletes along with the files, so it is not carried forward.

**The project-file count is 50, not 48.** My audit walks every `.csproj` outside `legacy/`, `artifacts/`, `obj/` and `bin/` (`external/` no longer exists). Three projects had strays; the other 47 matched their folders exactly, and no project listed a file that was missing from disk.

**`EveryNode.dil` was not referenced by nothing.** `docs/contributing/node-type-checklist.md:28` recommended reading it — "the nearest thing to a worked example of these elements' attributes". That was the only live pointer at either non-source stray, and the ticket's `files:` list did not include the page. It is a plain backtick path, not a Markdown link, so the link checker would not have caught it. Corrected (see below).

## What was corrected and why

- **`docs/reference/call-level-interface.md:22`** told a reader to call `ServerFactory.Connect` for a server over the network. Rewritten to the live route: build a `ServerConnection` (`src/client/DAE.Client/ServerConnection.cs`) from a connection alias and take its `Server` property, behind which is a `ClientServer` wrapped in a `LocalServer` that holds the client-side catalog cache. The two worked examples are named (`tests/DAE.Server.Tests/ProtocolClient.cs`, `tests/TestHarness/Program.cs`). The paragraph's point — the same interfaces serve an in-process and a remote server — and its in-process sentence about `src/hosts/Host` are kept.
- **`src/engine/DAE/Server/Engine.cs:78`** carried `<see cref="ServerFactory"/>`. Reworded to say that a caller does not normally construct an `Engine`: it goes through `ServerConnection`, whose `Server` property is a `Server` (the subclass in the server assembly) for an in-process alias and a `LocalServer` for a connection alias. No cref, because the type is gone; XML documentation generation is off here, so nothing warned either way.
- **`AGENTS.md:191`**, the *A file on disk is not necessarily compiled* bullet, keeps the rule and the property and loses the inventory: there are no strays today, but `EnableDefaultItems=false` is still set, so the rule still holds until `build-globbing-cleanup` retires it.
- **`docs/modernization-plan.md:197`** said `TestNodes.cs` is uncompiled and that `build-globbing-cleanup` deletes such strays. Now past tense, naming this ticket.
- **`docs/modernization-plan.md:597`**, the `library-frontend-web-leftovers` row, said `app.config` and `EveryNode.dil` "stay ... and `build-globbing-cleanup` owns strays". Now says they were deleted here.
- **`docs/contributing/node-type-checklist.md:28`** described `EveryNode.dil` in the present tense and recommended reading it. Now past tense, with `git log --all -- libraries/Frontend/Source/EveryNode.dil` as the recovery command. The 19 node types it once helped with are covered by the five probe documents the same paragraph names, and `35.2-ui-windows-client-runs`, the one ticket that would have wanted it, is complete.
- **`src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj`**: the second of the header comment's two bullets named the two `Design/` strays and claimed `CS0101` for them. Dropped with the files, and "Two things ... carry deliberately" became the single-item form. No tombstone paragraph was left in its place: the files are gone and nothing points at them.

## Two `ServerFactory` sites that were deliberately left alone

Both are name collisions, not references, and both are checked:

- **`src/engine/DAE/Server/ServerException.cs:30`** is the error-code enum member `ServerFactory = 106104` ("Unable to add server to server factory"). An error code is a compatibility surface; renaming it is not this ticket's business and would need its own.
- **`src/client/DAE.Client.Provider/Connection.cs:343`** is a commented-out `//DAE.Server.ServerFactory.Disconnect(FServer);`. Dead commented code, out of scope; worth a sweep some day, not here.

## Evidence for the claims the ticket asked to establish

**Nothing outside the deleted set referenced any of the 44 types they declared.** Grepped each type name word-bounded across the whole tree. Every hit resolved to one of four harmless cases, each inspected: a different compiled type of the same name (`Scan`/`ScanDirection` in `RowTreeScan.cs`, `Schema.Index` in `Schema/Device.cs`, `TestException`/`TestUtility`/`TestDataVar` in the compiled `tests/libraries/TestFramework.Coverage.Base/Source/TestNodes.cs`); a reference inside a `/* */` block (`samples/Sample.Shipping/Source/Coordinate.cs`, `src/engine/DAE/Runtime.Instructions/ArithmeticNodes.cs:64-65,99`, and everything the compiled `TestNodes.cs` says about `TableBuffer`, `DataVar`, `SearchPath` and `TableBufferIndex` — verified by computing comment-block state per line, not by eye); an unrelated word (`SearchPath` as a PostgreSQL connection-string keyword, `EveryNodeTypeResolvesToANode` as a test method); or prose naming a different type (`ManifestoCompliance.txt:38` uses `Alphora.Dataphor.IDSelectorNode` as a hypothetical in a design document, not the deleted `...DAE.Runtime.Data.IDSelectorNode`).

**No deleted type could have been published as a D4 class name.** `src/engine/DAE/Register.cs:23` registers from `typeof(DAERegister).Assembly.GetTypes()` — a built assembly — under five base types: `PlanNode`, `Schema.Device`, `Conveyor`, `Schema.DeviceOperator`, `Schema.DeviceScalarType`. 27 of the deleted types *are* `PlanNode` subclasses (`InstructionNode → InstructionNodeBase → PlanNode`, `InstructionNode.cs:38,498`), so the question was real; none was in a compile list, so `GetTypes()` never saw them, and no `.d4`, `.d4l`, `.dfd` or `.dfdx` in the tree names any of the 27. The one near miss is the opposite way round: `tests/libraries/TestFramework.Coverage.Base/Documents/DiagnosticsLogic.d4` registers `TestCatalogNode`, `TestStreamsNode` and nine siblings — but as `Alphora.Dataphor.DAE.Diagnostics.<Name>,Alphora.Dataphor.DAE.Diagnostics`, which is the *compiled* same-named file in that test library, untouched here. The remaining types derive from `DataValue`, `Table`, `Disposable`, `DisposableList`, `System.Exception`, `System.Object` or WinForms design classes, none of them registered.

**`ServerFactory` was never in a shipped 3.x assembly.** `git log --follow` shows commit `7419c8c5` (2009-09-25, "Added ClientXXX implementations...") adding the `/*` at the top and `*/` at the bottom, wrapping everything after the licence header. `git show <tag>:Dataphor/Client/Server/ServerFactory.cs` at all three 3.1 tags — `v3.1` (2018-07-05), `3.1.7200` (2019-10-02) and `3.1.7250` (2019-11-07) — shows the `/*` still on line 6. So no migration note is owed for it either.

**`app.config` was inert.** `Frontend.Server.csproj` has no `None`, `Content` or `app.config` item (only four `EmbeddedResource` items), and `libraries/Frontend/Frontend.d4l` names neither stray. Confirmed empirically as well: the runtime layout's file set is identical before and after — the same 808 files — and holds zero `.config` files, so no `Frontend.Server.dll.config` appeared or disappeared.

**The coverage area map was clean.** None of the fifteen paths appears in `tools/coverage-report/areas.json`; the one near-match, `src/engine/DAE/DAEException.cs`, is a different compiled file. No entry dropped, so no manifest flip. `ShippedMapTest` was run anyway, since a path left behind by a deletion is exactly what it was added to catch, and passes.

**Hygiene.** No file changed its indentation, line endings or byte-order-mark state (`git ls-files --eol` unchanged for all seven edited files: the three `.cs`/`.csproj` stay `i/crlf w/crlf` with their BOM, the four `.md` stay `i/lf w/crlf` with none). `git diff --check` reports trailing whitespace on added lines in the two CRLF-in-index files; that is the carriage return itself and is how this repository's recent `.cs` commits all look (checked eight of them — five report between 5 and 69 such lines).

**No migration note.** A file in no compile list was in no built assembly, so no application, deployment script or custom C# extension could ever have bound to the twelve types the deleted sources declared publicly — the same reasoning `library-frontend-web-leftovers` and `hygiene-remove-dead-compiled-files` recorded for their own sets. `ServerFactory` has its own evidence above. `python tools/docs-migration-notes/check_notes.py` passes (247 entries, 0 errors).

## Tests

**No new test, by design.** Every item is the deletion of something no assembly contained. A test asserting a type is absent would pin the deletion rather than any behaviour, and the audit script below is the thing that actually proves the property. The one behaviour at risk — `SpeedButton` continuing to resolve to the declaration in `BitmapButton.cs` for its six callers, including the `DefaultControlClassName` string at `DBGrid.cs:4777` — is already covered by the UI tests that construct these controls, and they pass.

Ran, all from the repository root:

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests --no-build --filter "Name~ControlConstruction|Name~ControlResource|Name~HardCodedResourceName"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ProviderSchemaTableTest|FullyQualifiedName~ServerConnectionHostSeamTest|FullyQualifiedName~OutOfProcessClientTest|FullyQualifiedName~OutOfProcessProtocolTest|FullyQualifiedName~CoreWcfProtocolTest|FullyQualifiedName~RemoteStreamValueTest|FullyQualifiedName~ConnectionKeepAliveTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=ScanTable|Name=Tables|Name=TableIndexer|Name=Browse|Name=Cursors|Name=Sorts|Name=RowAllocation|Name=ScalarAllocation|Name=StreamAllocation|Name=Explode|Name=SemiTables|Name=TableLibrary"
python tools/docs-link-check/check_links.py docs
python tools/docs-size-check/check_size.py
python tools/docs-migration-notes/check_notes.py
cd tools/coverage-report && python test_coverage_report.py ShippedMapTest
```

Results: build 0 errors. UI controls 6/6. Client, protocol and provider fixtures 33/33 — the set chosen because `AlphoraDataphorClient` is the one assembly whose project file changed and `DAE.Client.Provider` is where `Exception.cs` lived. Engine runtime-data and plan-node coverage scripts 13 passed, 1 skipped: `StreamAllocation`, which is the recorded known-failure under `test-pre-3-1-scripts-policy` ("Object \"Coverage\" not found"), matched as expected and not a regression. Link checker 545 files / 4,006 links / 0 errors. Size checker 42 files / 0 over. Migration-notes checker 0 errors. `ShippedMapTest` OK.

**Release was not built locally.** The change is deletions plus comment text, so the two configurations carry the same risk, and CI builds and tests both on the push.

## How to re-verify the central claim in one command

The audit is a 50-line script that compares every `.cs` file under each project directory with that project's `<Compile Include=...>` paths. Its before-and-after output is in `tickets/.logs/42-build-dead-source-files.audit.log`: twelve strays in three projects before, `total strays: 0` after. It is worth re-running rather than trusting the log — the script is short enough to rewrite, and `build-globbing-cleanup` needs the same answer before it flips `EnableDefaultItems`.

## What a reviewer might want to push on

- **The assembly-unchanged claim for `AlphoraDataphorClient` rests on source evidence, not bytes.** `ServerFactory.cs` had its whole body inside one `/* */`, so the compiler emitted nothing from it — but I did not snapshot the DLL before the change, so there is no byte comparison behind "the assembly is identical". Cheap to settle if wanted: build the assembly at `HEAD` and at `HEAD~`, compare.
- **The `Design/` namespace correction above** is the one finding that could mislead someone later. If `build-globbing-cleanup`'s author re-derives "the `Design/` strays were CS0101" from the plan's design note at `docs/modernization-plan.md:227` or from this ticket's predecessor prose, they will be working from a wrong premise. It changes nothing now, because the files are deleted either way.
- **Whether `EveryNode.dil` should have gone at all.** It was the only document in the tree naming almost every Frontend node type, and `docs/contributing/node-type-checklist.md` valued it. The ticket said delete, the probes that replaced its one job are written and the ticket that used it is complete, so I deleted it and left the recovery command in the page — but it is the one deletion here with any argument against it, and it is one `git checkout` away from coming back.
