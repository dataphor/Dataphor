description: Run the sample applications end to end in the ported Windows client against a real server, fix what breaks, and leave behind a checklist of every kind of screen element so the next person can repeat the pass.
prereq: ui-windows-client-port
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/, src/windows/WindowsClient/, src/windows/DAE.Client.Controls/, src/client/Frontend.Client/, samples/Sample.Components/, samples/Sample.Rental/, samples/Sample.ScriptAction/, docs/users-guide/tutorial-sample-components.md, docs/users-guide/tutorial-movie-rental.md, docs/modernization-plan.md
difficulty: hard
----
# Make the samples work end to end in the Windows client

Work item `ui-windows-client-runs` of WS6, and the first half of **gate G3** ("samples run end to end in the .NET 10 Windows client; Dataphoria opens, edits and executes"). The previous items make the client build, start and turn every form document into a node tree. This one activates those trees against a live server and finds out what the port missed: painting, data binding, lookups, images, the grid's own column model, the WPF scheduler hosted inside a Windows Forms form, the embedded browser, webcam capture, script actions, and everything else that only shows up when a form is on screen with rows in it.

Expect this item to be mostly defect work, and expect it to be the item that justifies the plan's risk note that "the WinForms port hides a long tail behind the first wave of errors". It is also the item that produces the artefact the plan asks for: a manual checklist of every node type.

## What to run against what

A server started from the runtime layout, not from a test fixture: `host-generic-host` made `artifacts/layout/<debug|release>/bin/DAEServer.exe` a runnable console host, and the layout already assembles every shipped, sample and test library under `Libraries/`. Starting that, registering the sample libraries and connecting the client to it over the network is the configuration a real deployment has, and it is the one that proves the gate. Copy the layout's `Libraries/` folder and point the server at the copy, the way `AGENTS.md` says tests and local runs do, so the pass does not rewrite the build's own `.d4l` files.

The samples with forms, counted 2026-11-28: `Sample.Components` (27 forms), `Sample.Shipping` (12), `Sample.Rental` (5), `Sample.Forms` (3), `Sample.Forum` (2), and one each in `Sample.Demo`, `Sample.DetailAdd` and `Sample.ScriptAction`. Four of them create a SQL Server device (`Sample.Demo`, `Sample.Forum`, `Sample.Pubs`, `Sample.Shipping`) and so need a live SQL Server; the rest do not. `SamplesCorpusTest` in `tests/DAE.Server.Tests` already registers every sample library server-side and records which need a database server, so it says what will and will not register before a single form is opened.

**Two walkthroughs already exist and should be the backbone of the pass**: `docs/users-guide/tutorial-sample-components.md` for `Sample.Components`, which is the element showcase, and `docs/users-guide/tutorial-movie-rental.md` for `Sample.Rental`. Following them is both the end-to-end test and a check that the documentation still describes the product; where the client's behaviour and the tutorial disagree, one of them is wrong and the item says which.

## The node-type checklist

The shipped node-type table (`libraries/Frontend/Documents/Windows.NodeTypes.dnt`) registers 69 element and action types over two namespaces, and `ui-frontend-client-port` and `ui-windows-client-port` leave a test asserting that every one of them resolves to a class and that every repository form deserializes. What neither can show is that a node *works on screen*. The checklist is the record of that: one row per node type, which form it was seen in, and what was observed. The planner should settle where it lives — a page under `docs/` is the only place it will be found again, and WS9's release checklist will want to reference it — and should treat "no sample names this node type" as a finding in its own right, because a node type nothing exercises is one the next port will break silently.

## What the planner should already assume

Measured 2026-11-28, so that the planning pass does not re-open them:

- **The three checked-in third-party user-interface binaries, on .NET 10.** `external/ICSharpCode.TextEditor.dll` works (control constructs, parents onto a shown form, creates its handle; the highlighting manager initialises). `external/WeifenLuo.WinFormsUI.Docking.dll` works (dock panel constructs and fills a shown form). `external/Ascend.Windows.Forms.dll` is **broken**: `NavigationPane`'s constructor throws `System.NotSupportedException: BinaryFormatter serialization and deserialization are disabled within this application` — it deserializes a resource of its own at construction. Only Dataphoria uses Ascend, so it does not block this item; `ui-editor-and-docking` owns it.
- **Binary-serialized resources are not a problem.** Ten entries in the whole tree, every one an `ImageList` image stream, read correctly on .NET 10 (four of them loaded in the measurement).
- **Script actions.** `ui-scriptaction-roslyn` replaces the removed run-time compiler and leaves the end-to-end check here: `samples/Sample.ScriptAction/Documents/BCLAccess.dfd` has a button that compiles and runs a C# fragment using a compile unit, a nested class and a framework type outside the client's own reference closure, and sets the form's title from the result. That one form is the end-to-end proof, and it must be in the pass.
- **Three features the plan says to port as-is and test by hand once**: the WPF scheduler hosted in Windows Forms (`Sample.Components` or the hand-driven program in `tests/Frontend.Client.WPF.Tests`), webcam capture through `avicap32` (`Forms/ImageCaptureForm.cs`, reached from an image aspect), and the embedded `WebBrowser` control (`StaticElement.cs`). Each needs a machine with the hardware or the component; say what was and was not exercised.
- **High-DPI stays unaware.** Differences in appearance between this client and the .NET Framework one at a non-default scaling are expected and are not this item's to fix; the plan makes improving it separate work, and `feat-windows-client-dpi-awareness` in `backlog/` holds it.

## How to treat what it finds

The project's rule applies and the planner should restate it in the implement tickets: a defect with a local, obvious fix is fixed in the ticket that meets it, with its reproduction test at the lowest layer that shows it (a control-construction or form-deserialization case in the Windows user-interface test project, a D4 script through the engine harness where the fault is server-side); a defect whose fix changes a design or a compatibility surface becomes its own ticket. Given how much of this item is unknown until the client is on screen, the planner should expect to cut it into more than one implement ticket — a first pass that gets the two tutorials working, and a second for whatever long tail the first turns up — rather than one ticket that cannot be finished in a single agent run.

## Edge cases the implement tickets must carry

- **The connection the client makes.** Both alias types matter: a connection alias to the out-of-process server (the deployment shape), and an in-process alias both embedded and not. The non-embedded one is the path `ui-client-layering` put behind `DataphorServiceHostFactory.BuildCall` and `ui-windows-client-port` registered, and it is the one that starts a full server with network endpoints inside the client's process — exercise it, because nothing has since the seam was built.
- **Two engines in one process.** An in-process alias puts a client's catalog cache beside a server in one process, which is the situation `bug-object-id-counter-is-process-wide` and `bug-client-catalog-rebuild-reuses-object-ids` were found in. Open a form over an embedded alias, not just a remote one.
- **Application transactions, lookups and detail forms.** `Sample.DetailAdd` and `Sample.Rental` exist for exactly these; a form that posts through an application transaction crosses the client, the protocol and the engine in one action, and it is where a port's mistakes land.
- **A form left open while the server goes away**, and a server whose session times out while a form is open: the client's error display is the only thing between that and a silent hang, and `port-abandoned-session-cleanup` and `port-connection-keepalive` settled the server's half.
- **Images, streams and overflow values.** `protocol-corewcf-host` recorded that no test yet shows stream *content* crossing the wire, and that "a cursor update carrying an overflow value is the production path that flushes". A form with an image aspect bound to a column is that path. This item is where that gap closes, and it should say so explicitly.
- **The grid.** `DBGrid.cs` is 6,000 lines with its own painting, column model, drag handling and header context menu; it is the control most likely to need a second pass here after `ui-controls-port` has made it construct.
