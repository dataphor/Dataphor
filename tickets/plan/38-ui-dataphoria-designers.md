description: Get the four designer tools inside the development environment working again — the visual form designer, the schema diagram designer, the debugger and the query analyzer — and prove that a form saved by the designer is byte-for-byte the kind of document the product has always written.
prereq: ui-editor-and-docking
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/, src/windows/Dataphoria/SchemaDesigner/, src/windows/Dataphoria/Visual/, src/windows/Dataphoria/Debug/, src/windows/Dataphoria/Analyzer/, src/windows/Dataphoria/Designers/, src/client/Frontend.Client/Serializer.cs, tests/UI.Tests/, docs/modernization-plan.md
difficulty: hard
----
# Verify and fix Dataphoria's designers

Last of the WS6 application items. `ui-dataphoria-port` leaves the development environment building, starting, browsing the catalog and running scripts; `ui-editor-and-docking` leaves it on supported editor, docking and panel components. What is left is the four tools that are the reason the IDE exists, none of which has been run on .NET 10:

| Tool | Where | Lines |
|---|---|---|
| form designer | `FormDesigner/`, `FormDesigner/DesignerTree/`, `FormDesigner/ToolBox/` | 3,448 |
| schema designer | `SchemaDesigner/` with the diagramming surface in `Visual/` | 7,212 |
| debugger | `Debug/` | 2,505 |
| query analyzer | `Analyzer/` | 1,127 |
| designer framework | `Designers/` | 937 |

Measured 2026-11-28. The mechanical control replacements in all of these files are `ui-dataphoria-port`'s pass (the schema designer's two status bars and the form designer's drop menu are in its table); this item is about whether the tools *work*, and fixing what does not.

## What each tool needs proving

- **The form designer** is the one that matters most and the one with the deepest coupling: it instantiates a live node tree for the document being edited, shows the real controls, and writes the document back. Its palette is the control `ui-editor-and-docking` replaced, so this item is the first to exercise that replacement. Prove: open each kind of sample form, drag an element from the palette onto the tree and onto the surface, edit properties through the property grid (which opens the control library's own editors and reads `EditorDocumentTypeAttribute` through `Services/PropertyTextEditor.cs`), reorder and delete nodes, save, and reopen.
- **The schema designer** draws the catalog as a diagram and edits it. `Visual/` is 3,686 lines of its own drawing and hit-testing — custom painting is the part of a WinForms port that compiles cleanly and looks wrong, and there is no test that can see it. Prove by opening a sample library's schema, adding and connecting objects, and saving.
- **The debugger** attaches to a server process, sets breakpoints in the script editor's gutter, steps, and shows the call stack, the session list and the process list. Its markers are built on the editor's bookmark model, which `ui-editor-and-docking` may have changed — that is the specific risk here. The *server* side of the debugger is proven: `DebuggerSessionTest`, the `DebugLibrary` and `DebugStepping` coverage scripts and `bug-debugstepping-fails-intermittently-in-ci` all landed, so a failure here is in the IDE, which narrows the search.
- **The query analyzer** renders a prepared plan. It reads what the engine emits for a plan; if it is broken in a way that is the engine's, that is a server-side defect with a server-side reproduction, not an IDE fix.

## The one test worth writing: the document round trip

A form document (`.dfd`) and a customization (`.dfdx`) are **declared compatibility surfaces** in this project's rules, and the form designer is the only thing in the product that *writes* them. The test that pays for itself here is a round trip through the client's own serializer, which needs no designer window and no server: deserialize every repository form into a node tree (`ui-windows-client-port` leaves that pass in place), serialize it back with `Frontend.Client.Serializer`, and compare with the document on disk. Where a document does not round-trip exactly, the difference is either a defect or a deliberate, documented normalization — decide which per case, and pin the decision, the way `D4EmitterRoundTripTest` does for D4 text and `FormCustomizationTest` for merged customizations.

That test is the guard that a designer save does not quietly reshape every form in an application the first time someone opens and saves one. It is worth more than any number of cases that drive the designer's window.

Beyond it, expect the verification to be by hand. These are four drawing-and-interaction tools; a test that constructs a designer form pins its construction and nothing a user depends on. Be explicit in the handoff about what is covered by the round trip, what by the by-hand pass, and what by neither.

## Edge cases the implement tickets must carry

- **This is 15,000 lines across four tools and will not fit one agent run.** Cut it one tool per ticket, chained with `prereq:`, with the slug `ui-dataphoria-designers` on whichever finishes the work item. The form designer first: it exercises the replaced palette and the property editors, so a defect there blocks the others' verification.
- **The property grid is the shared surface.** All four tools edit through it, and it reaches `MultiLineEditor`, `PasswordEditor`, `GridColumnCollectionEditor`, `ColumnNameEditor` and `AdornExpressionDesigner` in the control library, plus the `EditorDocumentTypeAttribute` the client library keeps for it. A fault there looks like four separate faults.
- **The form designer hosts live client nodes in a process that also holds a client session and possibly an in-process server.** That is the three-way interaction the plan flags and `bug-object-id-counter-is-process-wide` was found in; a form designer open over an in-process alias is the configuration to try.
- **Deserialization errors are reported, not thrown.** `Host.Load` collects an `ErrorList` and raises `OnDeserializationErrors`; the designer's own error reporting (`IErrorSource`, `ErrorListView`) is how a user sees a form that half-loaded. Check that path deliberately with a deliberately broken document, because a designer that silently drops nodes it could not load would then *save* the document without them.
- **Custom node classes in application assemblies** are out of scope (decision D16) but reach the designer through the node-type table and `Assembly.LoadFrom`; the designer must keep loading a node type from a library assembly it downloaded, which is the same path `ui-windows-client-port` settled for the client.
- **Images and icons.** `FormDesigner/FormDesigner.resx` and `ToolBox.resx` hold five of the tree's ten binary-serialized resource entries, all `ImageList` image streams, which .NET 10 reads (measured). The designer icons the palette shows come from `Frontend.Client.Windows/Images/DesignerIcons` through `DesignerImage` attributes on the node classes — a missing icon is a silent blank in the palette, so count them rather than eyeballing.
- **High-DPI stays unaware**, which matters most in `Visual/`, where coordinates are computed rather than laid out.
