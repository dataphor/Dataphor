# Node type checklist

One row per entry of the shipped node-type table `libraries/Frontend/Documents/Windows.NodeTypes.dnt`, in that file's own order: 70 entries, 26 in the client-neutral namespace and 44 in the Windows one. A node type is what a form document's element name resolves to, so this table is the record of which parts of the user interface have actually been seen working on .NET 10, and which have not.

It is a *manual* checklist on purpose. The plan's risk note asks for one, because a user-interface suite that pins layout and appearance rots faster than it protects; what a person saw on screen, written down with the date, keeps its value.

Follow [Running the samples](running-the-samples.md) to reproduce any row.

## What each pass ran against

| Pass | Date | Build | Windows | How the client reached the server |
|---|---|---|---|---|
| `35-ui-samples-run-harness` — `Sample.Components` | 2026-11-29 | Debug, .NET SDK 10.0.204 | Windows 10 Pro for Workstations 10.0.19045 | A network connection alias to `localhost`, instance `SampleRun`, through the listener — the server was a separate `DAEServer.exe` process, not in process |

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
| `source` | Sample01, Sample03, Sample04, Sample07 | works | A session table built by the source's `beginscript` reaches a grid; `Sample07` carries 262 rows. |
| `sourceaction` | Sample08 | works | First / Previous / Next / Last Row move the grid's current row. |
| `datascriptaction` | Sample08 | works | "Remove countries in selected Continent" ran its D4 and the row count fell from 262 to 209. |
| `dataargument` | Sample08 | works | The removal script took the selected continent from the form's source. |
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
| `showformaction` | Sample06, Sample11MTH | works | Opened a second form of the sample, and a *derived* edit form over the tree's row. |
| `lookupaction` | Sample04 | works | Opened the derived state browse and wrote the chosen `ID` into the form. |
| `scriptaction` | Sample03, Sample07, Sample08 | works | **This is the C# path**: `Sample07`'s filter is a C# script compiled at run time by the Roslyn `ScriptCompiler`, so K8's fix is proved in a running form, not only in a unit test. |
| `timer` | Sample10 | works | The flight-time display advanced 5 seconds over 5 seconds of wall clock. |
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
| `exposed` | Sample02, derived edit form | works | The toolbar's Reject on a derived edit form closed it. |
| `menu` | Sample02 | works | The Help menu drops down with both items and their images; clicking one ran its action. |
| `trigger` | Sample01, Sample02, Sample06 | works | Buttons execute their bound action. Accelerators are allocated first-come, so Sample02's Help trigger underlines `l`, not `H` — `H` is already the Help menu's. Not a defect; see `AcceleratorManager` in `src/windows/Frontend.Client.Windows/Form.cs`. |
| `group` | every sample | works | Titled boxes with their accelerators. |
| `column` | every sample | works | — |
| `row` | every sample | works | — |
| `statictext` | Sample03, Sample08 | works | Wrapped multi-line text; updated when a script set its `Text`. |
| `staticimage` | Sample03 | works | The sample's car photograph drew from a `.png` in the library. |
| `htmlbox` | Sample05 | works, with notes | Constructs and hosts the framework's `WebBrowser` control, which is the retired Internet Explorer control. The sample's `http://www.alphora.com` is a dead domain, so the box shows Internet Explorer's "Navigation to the webpage was canceled" page. That is the domain and the control's state, not a port defect; `InternalUpdateURL` already swallows a throwing `Navigate`. |
| `text` | Sample08, Sample10 | works | A data-bound label: "The Continent of Asia has 54 Countries", recomputed as the row moved. |
| `image` | Sample03 | works | A `Graphic` column drawn from the row. **This is the first time stream *content* crossed the wire in this port**: over a network alias a stream-backed value is marshalled as a stream identifier, and the client fetched the bytes through its own stream manager. Moving between rows refetched and redrew. The sample's images are 1–3 KB; a large value is `35.2-ui-windows-client-runs`' business. |
| `textbox` | Sample01, Sample02, Sample07 | works | Typing, and multi-line display. |
| `checkbox` | Sample09 | works | — |
| `choice` | Sample09 | works | Switching Triangle to Circle rebuilt the group and recomputed the results. |
| `datetimebox` | Sample10 | works | Shows the date with its calendar button. |
| `numerictextbox` | Sample07, Sample09 | works | Shows the value with its spinner. |
| `texteditor` | — | no document | Named by no form document and no golden. |
| `grid` | Sample01, Sample03, Sample07, Sample08, Samples | works, with notes | Headers, sort indicator, selection, scrolling and column types all draw. **Neither of its two context menus is reachable from a form**: nothing outside the control itself and Dataphoria assigns `ContextMenuStrip` or `HeaderContextMenu` (searched across `src/windows/`), so a right-click on a sample's grid shows nothing. |
| `textcolumn` | Sample01, Sample03, Sample07 | works | — |
| `triggercolumn` | Sample03 | works | The per-row "Show" button ran its script and filled the History text. |
| `imagecolumn` | Sample03 | works | Six brand logos drawn in the grid, each a stream fetched from the server. |
| `checkboxcolumn` | Sample03 | works | Clicking a cell toggled it. |
| `sequencecolumn` | Sample03 | works | Dragging a row's handle from position 1 to position 4 resequenced the table and the bound image followed. |
| `search` | Sample07, Samples | works | Incremental search: typing `Can` completed to `Canada` and positioned the grid. |
| `searchcolumn` | Sample07, Samples | works | — |
| `editfilteraction` | Sample07 | works | Opened the Edit Filter dialog showing the source's current filter expression. |
| `tree` | Sample11STH, Sample11MTH | works | Both hierarchies draw a root and expand to their children, so the engine's `explode` operator is reached over the wire. |
| `file` | — | no document | Named by no form document and no golden. |
| `quicklookup` | Sample04 | works | Opened a derived browse, and Enter on a row wrote the key back. |
| `fulllookup` | Sample04 | works | The same, writing **two** columns back. |
| `frame` | every sample | works | Each sample hosts its explanation document in a frame. |
| `notebook` | every `…Docs` form | works | Tabs switch. |
| `notebookpage` | every `…Docs` form | works | — |
| `notebookframepage` | Sample10 | works | The page's text came from a second document loaded when the tab was selected. |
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
| High-DPI appearance | — | out of scope | The client reports `PROCESS_DPI_UNAWARE` deliberately; `feat-windows-client-dpi-awareness` in the backlog holds the work. |

## Defects this record owes its existence to

| Defect | Where | Resolution |
|---|---|---|
| Every value wrapped for a generic slot came back as the generic `System.Scalar`, which has no conveyor, so the first physical write of it threw a null reference. The client met it on its first document — `Frontend.GetCRC32`, which the document cache calls before loading anything — and could not open any form at all. | `src/engine/DAE/Runtime.Data/DataValue.cs` (2 sites), `src/engine/DAE/Runtime.Data/RowValue.cs` (1 site): all three handed `IValueManager.GetRuntimeType` the value's `Type` instead of the value, after that method's signature changed in 2018. | Fixed in `35-ui-samples-run-harness`, with `GenericSlotRuntimeTypeTest` in `tests/DAE.Server.Tests` as the reproduction. |
| `Sample01`, `Sample11STH` and `Sample11MTH` opened with an empty grid and an error behind it: `Unable to resolve operator reference "GetNextGenerator"`. | Not a product defect. `Sample.Components` has no `Register` document, so nothing called `EnsureGenerators()` for it. | The setup script creates the generators in that library on its behalf. |
| `Sample08` would not open: its C# script calls `Host.Session.Evaluate(…).AsString`, and `Evaluate` returns `IDataValue`, which has no `AsString`. | The sample, not the product: `AsString` is on `IScalar`, and `Session.EvaluateScalar` has existed for this since before the 2015 interface change. The script could not have compiled on .NET Framework either. | Both samples now call `EvaluateScalar`: `Sample08.dfd`, and the three further sites of the same staleness in `samples/Sample.Shipping/Documents/RunTest.dfd` (two `AsString`, one `AsBoolean`), fixed in the review pass. The Shipping fix has not been seen running, because that sample needs a live SQL Server; it is the same three-token change, and `AsString` and `AsBoolean` are both on `IScalar` and neither is on `IDataValue`. |
| `Sample10`'s window caption reads `Sample08`. | `samples/Sample.Components/Documents/Sample10.dfd` declares `text="Sample08"`. | Recorded, not changed: a cosmetic mislabel in a shipped sample with nothing depending on it. |
| The index form's own component list misspells two entries: `ShowLinkAcion` and `SetNextRequestAcion`. | `samples/Sample.Components/Documents/Samples.dfd`, in the `beginscript` that builds the `Components` session table. | Recorded, not changed, for the same reason as the row above. The matching entries in [the tutorial](../users-guide/tutorial-sample-components.md) are spelt correctly. |

## Measured sizes

`src/windows/DAE.Client.Controls/DBGrid.cs` is **7,080 lines** (measured 2026-11-29) with its own painting, column model, scrolling, drag handling and two context menus. Earlier notes in the run logs said 6,000; no tracked document carries that figure.
