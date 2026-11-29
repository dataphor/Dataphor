# Node type checklist

One row per entry of the shipped node-type table `libraries/Frontend/Documents/Windows.NodeTypes.dnt`, in that file's own order: 70 entries, 26 in the client-neutral namespace and 44 in the Windows one. A node type is what a form document's element name resolves to, so this table is the record of which parts of the user interface have actually been seen working on .NET 10, and which have not.

It is a *manual* checklist on purpose. The plan's risk note asks for one, because a user-interface suite that pins layout and appearance rots faster than it protects; what a person saw on screen, written down with the date, keeps its value.

Follow [Running the samples](running-the-samples.md) to reproduce any row.

## What each pass ran against

| Pass | Date | Build | Windows | How the client reached the server |
|---|---|---|---|---|
| `35-ui-samples-run-harness` — `Sample.Components` | 2026-11-29 | Debug, .NET SDK 10.0.204 | Windows 10 Pro for Workstations 10.0.19045 | A network connection alias to `localhost`, instance `SampleRun`, through the listener — the server was a separate `DAEServer.exe` process, not in process |
| `35.1-ui-samples-run-applications` — `Sample.Rental`, `Sample.DetailAdd`, `Sample.Forms` | 2026-11-29 | Debug, .NET SDK 10.0.204 | Windows 10 Pro for Workstations 10.0.19045 | The same |

## Status vocabulary

- **works** — seen on screen behaving as the sample or the documentation describes.
- **works, with notes** — on screen, with a difference worth recording in the row.
- **defect** — with the slug of the ticket that owns it, or the commit that fixed it in place.
- **no document** — nothing in the repository names this node type, so nothing exercised it.
- **not exercisable here** — needs hardware or a component this machine has not got.

## Two measurements, taken 2026-11-29

**Of the 70 entries, 21 are named by no `.dfd` or `.dfdx` document anywhere in the repository and appear in no derived-form golden under `tests/goldens/frontend/`.** Measured by walking every form document in the tree (76 of them) and every golden, collecting element names, and subtracting. Two of the 21 are not gaps: every form *is* a `forminterface` (the client constructs it and hands it to the deserializer, so the root element name is never resolved), and `session` resolves to a class that is no node at all, which `ui-windows-client-assembly` recorded as a pre-existing exception. **That leaves 19 node types that nothing in this repository can put on screen** — the finding the work item asked for. `35.2-ui-windows-client-runs` owns what to do about them. `dfd` and `dfdx` are the only form-document types the `Frontend` library registers (`DocumentTypes` in its `Register.d4`), which is why the walk stops there - but one further file in the tree is written in the same format and worth knowing about: `libraries/Frontend/Source/EveryNode.dil` is an `<interface>` document naming almost every node type, including two of the 21 (`conditionalaction` and `dataconditionalaction`). Nothing can load it - `dil` is not a registered document type, and the file sits in a library's `Source\` folder, which the runtime layout excludes - so it puts nothing on screen and does not change the count. It is the nearest thing to a ready-made form for the node types below, and `35.2-ui-windows-client-runs` should start from it.

**Twenty-three of the 70 appear in the derived-form goldens**, so opening one derived browse form and one derived edit form fills a good part of this table in two gestures: `checkbox`, `checkboxcolumn`, `column`, `datetimebox`, `exposed`, `fulllookup`, `grid`, `group`, `menu`, `notebook`, `notebookframepage`, `numerictextbox`, `quicklookup`, `row`, `search`, `searchcolumn`, `showformaction`, `source`, `sourceaction`, `staticimage`, `textbox`, `textcolumn` and `trigger`.

## The table

The client-neutral namespace, `Alphora.Dataphor.Frontend.Client`:

| Node type | Seen in | Status | Observed |
|---|---|---|---|
| `module` | — | no document | Named by no form document and no golden. |
| `source` | Sample01, Sample03, Sample04, Sample07, Rental, DetailAdd | works | A session table built by the source's `beginscript` reaches a grid; `Sample07` carries 262 rows. On persistent data: a derived browse's source, a detail source linked to a master, and a one-row source over `select TableDee add { … }` holding a form's filter values. |
| `sourceaction` | Sample08 | works | First / Previous / Next / Last Row move the grid's current row. |
| `datascriptaction` | Sample08, Rental | works | "Remove countries in selected Continent" ran its D4 and the row count fell from 262 to 209. In the rental application two of these call D4 operators the library creates: Return Video ran `ReturnVideo(…)`, and Add Balance as Sale Item ran `PayFees(…)` inside the sale's application transaction. |
| `dataargument` | Sample08, Rental | works | The removal script took the selected continent from the form's source; the two rental scripts above took the video id, and the sale id with the account id and balance, from theirs. |
| `userstateargument` | — | no document | Named by no form document and no golden. |
| `setpropertyaction` | Sample01, Sample06, Sample07 | works | Wrote the find value into a `findaction`, the next-request label, and a trigger's bound action. |
| `blockaction` | Sample01, Sample07 | works | Ran its children in order: set the property, then find. |
| `dataconditionalaction` | — | no document | Named by no golden and by no document the server can load; only by `EveryNode.dil`, which it cannot (see above). |
| `conditionalaction` | — | no document | Named by no golden and by no document the server can load; only by `EveryNode.dil`, which it cannot (see above). |
| `formaction` | Sample06 | works | "Close This Form" closed the form and the chained next request opened. |
| `findaction` | Sample01 | works | Typing `Tahoe` and pressing Execute scrolled the grid to Tahoe and selected it. |
| `setnextrequestaction` | Sample06 | works | Closing the form then opened `SampleSix Form B`. |
| `clearnextrequestaction` | Sample06 | works | After setting a next request and then clearing it, closing the form ended the session with no further form. |
| `callaction` | Sample07 | works | The filter trigger called the shared refresh action by name. |
| `helpaction` | Sample02 | works | From a trigger, a menu item and a toolbar button: each showed its `helpstring` in an HTML Help popup (`hh_popup`). |
| `executemoduleaction` | — | no document | Named by no form document and no golden. |
| `showformaction` | Sample06, Sample11MTH, Rental, DetailAdd | works | Opened a second form of the sample, and a *derived* edit form over the tree's row. On real data: the rental main form's six, every derived browse's Add, Edit, Delete and View, an Add on a *detail* source link (Add Rental…), and — in `Sample.DetailAdd` — one whose `mode` a customization changed to Query, which turns a browse into an accept-or-reject dialog. |
| `lookupaction` | Sample04 | works | Opened the derived state browse and wrote the chosen `ID` into the form. |
| `scriptaction` | Sample03, Sample07, Sample08, Rental, DetailAdd | works | **This is the C# path**: `Sample07`'s filter is a C# script compiled at run time by the Roslyn `ScriptCompiler`, so K8's fix is proved in a running form, not only in a unit test. Four more in the applications: the rental main form's clock, the movie-actor browse's Set Filter and Clear Filter pair (which also swaps the trigger's own action), the sale form's row-change script that shows and hides the balance row, and `Sample.DetailAdd`'s accepted-form script that inserts through the source. |
| `timer` | Sample10, Rental | works | The flight-time display advanced 5 seconds over 5 seconds of wall clock; the rental main form's clock shows the current date and time and ticks every second. |
| `datasourcedefault` | — | no document | Named by no form document and no golden. |
| `datavaluedefault` | — | no document | Named by no form document and no golden. |
| `dataparamdefault` | — | no document | Named by no form document and no golden. |
| `setargumentsfromparamsaction` | — | no document | Named by no form document and no golden. |
| `setargumentsfromformmainsourceaction` | — | no document | Named by no form document and no golden. |

The Windows namespace, `Alphora.Dataphor.Frontend.Client.Windows`:

| Node type | Seen in | Status | Observed |
|---|---|---|---|
| `forminterface` | every form | works | The client constructs it and hands it to the deserializer, so the element name is never resolved from this table; the node itself is what every window in this page is. |
| `session` | — | not a node | The registered class is the session, not a node class. A pre-existing exception recorded by `ui-windows-client-assembly`; it is listed here so the row count matches the shipped table. |
| `showlinkaction` | Sample05 | works, with notes | Exercised with a **local folder path** rather than a URL: the action started Explorer on the folder, which proves `Process.Start` with `UseShellExecute` (defect K9's fix) at run time. Not exercised with its shipped `http://www.alphora.com`, because that opens the machine's default browser into the operator's own session. |
| `exposed` | Sample02, derived edit form, every rental form | works | The toolbar's Reject on a derived edit form closed it. Every derived form in the three applications carries its Accept and Reject, or its Close, as exposed toolbar items; all three were used throughout this pass. |
| `menu` | Sample02, every derived form | works | The Help menu drops down with both items and their images; clicking one ran its action. Derived forms carry Form, Details, View and Navigation menus, and an embedded detail adds one of its own named after the detail. |
| `trigger` | Sample01, Sample02, Sample06 | works | Buttons execute their bound action. Accelerators are allocated first-come, so Sample02's Help trigger underlines `l`, not `H` — `H` is already the Help menu's. Not a defect; see `AcceleratorManager` in `src/windows/Frontend.Client.Windows/Form.cs`. |
| `group` | every sample | works | Titled boxes with their accelerators. |
| `column` | every sample | works | — |
| `row` | every sample | works | — |
| `statictext` | Sample03, Sample08, Rental | works | Wrapped multi-line text; updated when a script set its `Text`. The rental main form's clock is one, rewritten every second by a timer's script. |
| `staticimage` | Sample03, derived delete form | works | The sample's car photograph drew from a `.png` in the library. A derived Delete form draws the Frontend library's warning image beside "Press Accept to delete the following row". |
| `htmlbox` | Sample05 | works, with notes | Constructs and hosts the framework's `WebBrowser` control, which is the retired Internet Explorer control. The sample's `http://www.alphora.com` is a dead domain, so the box shows Internet Explorer's "Navigation to the webpage was canceled" page. That is the domain and the control's state, not a port defect; `InternalUpdateURL` already swallows a throwing `Navigate`. |
| `text` | Sample08, Sample10 | works | A data-bound label: "The Continent of Asia has 54 Countries", recomputed as the row moved. |
| `image` | Sample03 | works | A `Graphic` column drawn from the row. **This is the first time stream *content* crossed the wire in this port**: over a network alias a stream-backed value is marshalled as a stream identifier, and the client fetched the bytes through its own stream manager. Moving between rows refetched and redrew. The sample's images are 1–3 KB; a large value is `35.2-ui-windows-client-runs`' business. |
| `textbox` | Sample01, Sample02, Sample07, every derived edit form | works | Typing, and multi-line display. On persistent data: typing a movie name, a customer address and a filter value, and the read-only text box a lookup writes its description column into. |
| `checkbox` | Sample09 | works | — |
| `choice` | Sample09 | works | Switching Triangle to Circle rebuilt the group and recomputed the results. |
| `datetimebox` | Sample10, Rental | works | Shows the date with its calendar button. On real data: a sale's purchase date, a rental's rented-on and due-on dates (all three defaulted by D4, the due date to three days out), an account's joined-on date. Typing a past due date into one is how the late-fee path was reached. |
| `numerictextbox` | Sample07, Sample09, Rental, Forms | works | Shows the value with its spinner. On real data: a movie year, a rental cost, an account balance and a customer id, each typed into and saved. |
| `texteditor` | — | no document | Named by no form document and no golden. |
| `grid` | Sample01, Sample03, Sample07, Sample08, Samples, every derived browse | works, with notes | Headers, sort indicator, selection, scrolling and column types all draw. **Neither of its two context menus is reachable from a form**: nothing outside the control itself and Dataphoria assigns `ContextMenuStrip` or `HeaderContextMenu` (searched across `src/windows/`), so a right-click on a sample's grid shows nothing. On persistent data this pass added three things: clicking a column header reorders the grid when the table has an order or key on that column (the rating browse went from its Position order to its ID order, the search box's title followed, and the current row stayed where it was), typing in the search control scrolled the grid past its first fetch, and **a column clips its last character when the declared width is close to the content** — `bug-grid-column-clips-its-last-character`, measured and pre-existing. |
| `textcolumn` | Sample01, Sample03, Sample07, every derived browse | works | On persistent data, columns of String, Integer, Date and Money all draw through this one node type, right-aligned where the type is numeric. |
| `triggercolumn` | Sample03 | works | The per-row "Show" button ran its script and filled the History text. |
| `imagecolumn` | Sample03 | works | Six brand logos drawn in the grid, each a stream fetched from the server. |
| `checkboxcolumn` | Sample03 | works | Clicking a cell toggled it. |
| `sequencecolumn` | Sample03 | works | Dragging a row's handle from position 1 to position 4 resequenced the table and the bound image followed. |
| `search` | Sample07, Samples, every derived browse | works | Incremental search: typing `Can` completed to `Canada` and positioned the grid. On persistent data, typing `17` into a twenty-row video lookup positioned the grid on video 17 and scrolled the display to it — past the rows the first fetch brought back. The control's title is the current order's first column and changes when the order does. |
| `searchcolumn` | Sample07, Samples, every derived browse | works | A derived browse's search has one of these per column of the current order; the movie-actor browse carries two. |
| `editfilteraction` | Sample07 | works | Opened the Edit Filter dialog showing the source's current filter expression. |
| `tree` | Sample11STH, Sample11MTH | works | Both hierarchies draw a root and expand to their children, so the engine's `explode` operator is reached over the wire. |
| `file` | — | no document | Named by no form document and no golden. |
| `quicklookup` | Sample04, Rental | works | Opened a derived browse, and Enter on a row wrote the key back. On persistent data, four of them: a movie's type and rating, a sale's account and a rental's video, each opening a derived browse in lookup mode and writing **two** columns back — the key and the description column beside it. Accepting an account this way also fired the form's row-change script, which revealed a row that had been hidden. |
| `fulllookup` | Sample04 | works | The same, writing **two** columns back. |
| `frame` | every sample | works | Each sample hosts its explanation document in a frame. |
| `notebook` | every `…Docs` form, Rental, DetailAdd | works | Tabs switch. A derived form with an embedded detail puts the detail in one of these. |
| `notebookpage` | every `…Docs` form | works | — |
| `notebookframepage` | Sample10, Rental, DetailAdd | works | The page's text came from a second document loaded when the tab was selected. In the rental application the sale form's one page loads `Form('Sample.Rental', 'SaleItemFrame')`, which is a customization of a derived detail browse — so the embedded detail, its grid, its own triggers and its application transaction all arrive through this node. |
| `scheduleweekgrouped` | — | no document | Named by no form document and no golden. The WPF scheduling controls behind these four have been seen to draw by `ui-frontend-client-port`, but no form document hosts one. |
| `scheduledaygrouped` | — | no document | As above. |
| `scheduleappointmentverb` | — | no document | As above. |
| `scheduletimeblockverb` | — | no document | As above. |
| `copyaction` | — | no document | Named by no form document and no golden. |
| `pasteaction` | — | no document | Named by no form document and no golden. |
| `notifyaction` | — | no document | Named by no form document and no golden. |

## Behaviour that is not a node type

Things a pass proves that no row above covers.

| Behaviour | Pass | Status | Observed |
|---|---|---|---|
| A form document becomes a window | `35-ui-samples-run-harness` | works | The first Dataphor form on screen on .NET 10 was `Sample02`, 2026-11-29. |
| The connect form and the alias editor | `35-ui-samples-run-harness` | works | Both draw; the alias editor's Instance dropdown is filled from the listener. |
| The client's exception dialog | `35-ui-samples-run-harness` | works | `Session.HandleException` showed the message, the server-side stack and a `<< Details` button — this is how both defects below were diagnosed. |
| The client's error list | `35-ui-samples-run-harness` | works | The status-bar warning triangle opens a list of errors raised behind a form, each with its server stack. |
| A derived form on screen | `35-ui-samples-run-harness` | works | `Derive(...)` documents opened as browse and edit forms from `Sample04` and `Sample11MTH`. |
| Help: a popup from a `helpstring` | `35-ui-samples-run-harness` | works | `WinForms.Help.ShowPopup` creates an `hh_popup` window on .NET 10. |
| Help: a compiled help file | `35-ui-samples-run-harness` | works | `Sample02`'s `WindowsClientApplications.HelpDocument` is `LoadBinary('Sample.Components','Sample02Help')`; the client downloaded the 9,430-byte `.chm` into `<bin>\Help` through `FileLoader`, and F1 on a control with a `helpkeyword` opened the HTML Help viewer at that keyword. The only use of `LoadBinary` on this path. |
| Run-time C# compilation in a form | `35-ui-samples-run-harness` | works | `Sample07`'s filter is C#, compiled by the Roslyn `ScriptCompiler`. |
| Stream content across the wire | `35-ui-samples-run-harness` | works | `Sample03`'s images, 1–3 KB each. |
| The grid's two context menus | `35-ui-samples-run-harness` | not exercisable here | Nothing assigns them, so no form can reach them. |
| A customization of a derived form becomes a window | `35.1-ui-samples-run-applications` | works | Six `.dfdx` documents opened: the engine derives the ancestor, the Frontend library merges the delta and the client deserializes the result. `FormCustomizationTest` already proved the merge produces a document; this is the document becoming a window. |
| Multiple visual inheritance | `35.1-ui-samples-run-applications` | works | `Sample.Forms`' add and edit customizations each name **two** ancestors — the derived form and a shared row form — and both open with the row form's titles ("Customized Name" and so on) on the derived form's fields. |
| A browse, an edit, a save, and the row read back elsewhere | `35.1-ui-samples-run-applications` | works | The gate the work item is written around. A movie's year was changed from 1999 to 2001 on a derived edit form and read back as 2001 through `D4Runner` on a separate session; later changed back the same way. |
| An insert and a delete through a derived browse | `35.1-ui-samples-run-applications` | works | A movie was added through the Add action (name typed, type and rating chosen through lookups, year typed) and deleted through the Delete action's confirmation form; both read back over a separate session. |
| An application transaction, accepted and cancelled | `35.1-ui-samples-run-applications` | works | Accepted: a sale with two sale items, a rental and an account balance all landed together. Cancelled: an add form filled in and rejected left no row, and the catalog held the same 2,037 objects before and after, so nothing leaked. Work inside an open transaction is invisible to another session until it commits, which is how it should be and is what a separate `D4Runner` session saw. |
| A detail form embedded in a master | `35.1-ui-samples-run-applications` | works | The rental sale form's sale items, and `Sample.DetailAdd`'s whole subject. Both are a notebook page hosting a second form whose source is linked to the first's. |
| A D4 event handler firing inside an application transaction | `35.1-ui-samples-run-applications` | works | `AddRental` is attached to `RentedVideo` on `after insert`; renting a video through the form incremented that video's rental count, and the increment committed with the sale. |
| The four rental business gestures | `35.1-ui-samples-run-applications` | works | Rent a video, make a sale, process late fees and return a video, each running a D4 operator the library creates. A video returned nine days late was charged $18 — two dollars a day — and the account balance rose by exactly that. Run on 2026-11-29; the late-fee arithmetic is a date difference, so a run on another day sees other numbers. |
| Data that survives a server restart | `35.1-ui-samples-run-applications` | works | `Sample.Rental` keeps its tables on a `SimpleDevice`, which writes one file per table variable under the instance's own `Data` folder as transactions commit. The server was stopped and started and every row, including the ones the forms had just written, was still there. The other two samples are on the memory device and lose theirs, which is a property of those samples and not a defect. |
| A form opened twice, and a form opened from a form | `35.1-ui-samples-run-applications` | works | The rental main form opens six others, two of which open more. Every form was closed and at least one reopened; nothing leaked a window and the client's error list stayed empty. |
| Ordering a grid by clicking a column header | `35.1-ui-samples-run-applications` | works | See the `grid` row above. |
| High-DPI appearance | — | out of scope | The client reports `PROCESS_DPI_UNAWARE` deliberately; `feat-windows-client-dpi-awareness` in the backlog holds the work. |

## Defects this record owes its existence to

| Defect | Where | Resolution |
|---|---|---|
| Every value wrapped for a generic slot came back as the generic `System.Scalar`, which has no conveyor, so the first physical write of it threw a null reference. The client met it on its first document — `Frontend.GetCRC32`, which the document cache calls before loading anything — and could not open any form at all. | `src/engine/DAE/Runtime.Data/DataValue.cs` (2 sites), `src/engine/DAE/Runtime.Data/RowValue.cs` (1 site): all three handed `IValueManager.GetRuntimeType` the value's `Type` instead of the value, after that method's signature changed in 2018. | Fixed in `35-ui-samples-run-harness`, with `GenericSlotRuntimeTypeTest` in `tests/DAE.Server.Tests` as the reproduction. |
| `Sample01`, `Sample11STH` and `Sample11MTH` opened with an empty grid and an error behind it: `Unable to resolve operator reference "GetNextGenerator"`. | Not a product defect. `Sample.Components` has no `Register` document, so nothing called `EnsureGenerators()` for it. | The setup script creates the generators in that library on its behalf. |
| `Sample08` would not open: its C# script calls `Host.Session.Evaluate(…).AsString`, and `Evaluate` returns `IDataValue`, which has no `AsString`. | The sample, not the product: `AsString` is on `IScalar`, and `Session.EvaluateScalar` has existed for this since before the 2015 interface change. The script could not have compiled on .NET Framework either. | Both samples now call `EvaluateScalar`: `Sample08.dfd`, and the three further sites of the same staleness in `samples/Sample.Shipping/Documents/RunTest.dfd` (two `AsString`, one `AsBoolean`), fixed in the review pass. The Shipping fix has not been seen running, because that sample needs a live SQL Server; it is the same three-token change, and `AsString` and `AsBoolean` are both on `IScalar` and neither is on `IDataValue`. |
| `Sample10`'s window caption reads `Sample08`. | `samples/Sample.Components/Documents/Sample10.dfd` declares `text="Sample08"`. | Recorded, not changed: a cosmetic mislabel in a shipped sample with nothing depending on it. |
| The index form's own component list misspells two entries: `ShowLinkAcion` and `SetNextRequestAcion`. | `samples/Sample.Components/Documents/Samples.dfd`, in the `beginscript` that builds the `Components` session table. | Recorded, not changed, for the same reason as the row above. The matching entries in [the tutorial](../users-guide/tutorial-sample-components.md) are spelt correctly. |
| A detail source could not insert a row in an application transaction of its own, so `Sample.DetailAdd` — whose Add action is a script calling `Insert` on the detail browse's own source — inserted nothing. Two faults, both on that one path: first `Unknown identifier "AMasterMain_Master_ID"`, then `Stack index out of range`. | `src/client/DAE.Client/View.cs` (the transaction's cursor was opened without the params that carry the master's key into its restriction) and `src/protocol/Client/Server/LocalCursor.cs` (the client answers a new row's defaults in its own engine, from a program started with no params at all, though the node tree it runs was compiled with one symbol per param). | Fixed in `35.1-ui-samples-run-applications`, with two cases in `OutOfProcessClientTest` as the reproductions — one per fault; the second needs an empty master, because with a master row the view fills the restriction's column itself before the defaults are asked for. |
| A grid column asked for N characters is narrower than N characters of its own text, so a four-digit year shows as three digits and a ten-character date loses its last character. | `src/windows/Frontend.Client.Windows/Grid.cs`: the width is `characters × average character`, and the grid then takes its cell padding out of that. | Not fixed: measured on the font the client actually runs with (Microsoft Sans Serif 8.25 point), the arithmetic gives the same answer it always did, so this is not something the port changed, and every fix moves the layout of every form. Filed as `bug-grid-column-clips-its-last-character`. |
| [The rental tutorial](../users-guide/tutorial-movie-rental.md)'s last section tells the reader to add a Windows client type to the published application. | Not a defect, and not changed: the product does not appear to need the row. Every one of the thirteen applications `SetupSampleApplications` creates has no client-type row, and the client listed and started all thirteen. | Recorded only. That section also publishes the form by dragging it onto `Applications` in Dataphoria's explorer, which is not ported, so the section as a whole is `35.2-ui-windows-client-runs`' to check; this is the one claim in it already known to disagree with the product. |
| The Total box on the rental's sale form stays blank while a sale is being entered. | Not a defect. The aggregate behind it is a sibling source whose master key is `Main.Sale_ID`, which is neither a subset nor a superset of any key of its master, so `DataView.ApplicationTransactionServer` does not enlist it — it reads committed sale items only, and a sale being entered has none. | Recorded, not changed. The sample would have to say `shouldenlist="True"` on that source; changing a shipped sample to make a box fill in is not this pass's business. |

## Measured sizes

`src/windows/DAE.Client.Controls/DBGrid.cs` is **7,080 lines** (measured 2026-11-29) with its own painting, column model, scrolling, drag handling and two context menus. Earlier notes in the run logs said 6,000; no tracked document carries that figure.
