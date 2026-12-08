description: The development environment can attach its visual designer to a screen that is already open in a running application. If that screen contains a part the client could not read, saving from this mode still deletes the part from the file, even after the ordinary designer has been fixed to keep it.
prereq: bug-form-designer-save-drops-what-it-could-not-load
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/FormDesigner/CustomFormDesigner.cs, src/client/Frontend.Client/Host.cs, src/client/Frontend.Client/Interfaces.cs
difficulty: medium
repro: static
severity: corruption
likelihood: contrived
tradeoffs: Closing it needs the loaded form's unread content to travel from the running client to the designer, which means either a new member on the public `IHost` interface — a compatibility surface a custom host implementation would stop compiling against — or a cast to the concrete `Host` class, which is fragile; and the case needs a running application whose form the client has already warned it could not fully read, then a live design session on that very form.
----
# The live designer's save still drops what the load could not read

`bug-form-designer-save-drops-what-it-could-not-load` makes the ordinary designer keep the elements and attributes a form document's load could not read and write them back on save. It does that by keeping the unread XML from the deserializer that loaded the document, which the designer owns.

The **live designer** has no such deserializer. `FormDesigner.Open(IHost)`, `CustomFormDesigner.Open(IHost)` and `CustomFormDesigner.New(IHost)` attach the designer to a form host the *running client* built, through `Host.Load` (`src/client/Frontend.Client/Host.cs:144`), which creates its own deserializer, reports its errors to the client's error list and then discards it. The designer gets the node tree and nothing else — and its *Save* writes to the real document (`BufferFromHost` makes a `DocumentDesignBuffer` for it). So on this path the loss is exactly as it was.

## What it would take

The unread content has to reach the designer from the load that produced the tree. The two routes, neither free:

- **Carry it on the host.** `Host` would keep what its deserializer recorded, and the designer would read it off the host it is handed. The designer holds an `IHost`, so this wants a member on that interface — and `IHost` is public, so a custom host implementation outside this repository would stop compiling. A cast to the concrete `Host` avoids that and is fragile in the way casts are.
- **Recover it at save time.** The designer has `host.Document`, the document expression. It could re-evaluate it, load it into a throwaway tree to find out what was unreadable, and re-insert that content into the serialized output by matching `bop:name` paths. That is the document-correlation approach the sibling ticket deliberately rejected for the main path — it cannot place content under an element with no name, and it would restore content the user had deleted — but on this path there is nothing else, and the correlation only has to work for a form the user has not restructured.

The first route is the honest one and needs the interface decision made; if that decision goes against adding the member, the second is the fallback.

## How a user reaches it

Live design is reached from the running Windows client: the client opens a form, and the development environment is asked to design *that* form rather than its document. For the loss to happen the client must have failed to read part of the form — a node class whose assembly the client does not have, an attribute it has no property for, an attribute naming an element the document does not contain — which the client reports in its own error list when the form opens. Then a save from the live designer writes the form back without it.

## Scope note

Not a second instance of a general defect: the ordinary path is fixed, and this is the one remaining site, with a different mechanism and a compatibility decision in front of it. The sibling ticket leaves a `NOTE:` at `FormDesigner.Open(IHost)` pointing here.
