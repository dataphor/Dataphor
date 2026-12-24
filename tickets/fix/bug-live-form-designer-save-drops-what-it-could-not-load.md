description: Saving a screen from the visual designer now keeps the parts this installation could not read, but two ways of working still lose them: designing a screen that is already running, and copying a piece of a screen and pasting it elsewhere.
prereq: bug-form-designer-save-drops-what-it-could-not-load
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/FormDesigner/CustomFormDesigner.cs, src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs, src/engine/Base/BOP/UnreadContent.cs, src/client/Frontend.Client/Host.cs, src/client/Frontend.Client/Interfaces.cs
difficulty: medium
repro: static
severity: corruption
likelihood: unusual
tradeoffs: Closing it needs the loaded form's unread content to travel from the running client to the designer, which means either a new member on the public `IHost` interface — a compatibility surface a custom host implementation would stop compiling against — or a cast to the concrete `Host` class, which is fragile; and the case needs a running application whose form the client has already warned it could not fully read, then a live design session on that very form. The copy arm is cheaper to close but loses only the fidelity of a copy the user asked for, never content the document already held.
----
**Gardener, 2026-12-24:** In the 4.0 release cut. The interface question is settled: do not add a member to the public `IHost`. Carry the unread content through a separate, optional interface that `Host` implements and the designer tests for; a host without it keeps today's behaviour.

# Two designer paths still drop what the load could not read

`bug-form-designer-save-drops-what-it-could-not-load` makes the ordinary designer keep the elements and attributes a form document's load could not read and write them back on save. It does that by keeping the unread XML from the deserializer that loaded the document, which the designer owns.

The **live designer** has no such deserializer. `FormDesigner.Open(IHost)`, `CustomFormDesigner.Open(IHost)` and `CustomFormDesigner.New(IHost)` attach the designer to a form host the *running client* built, through `Host.Load` (`src/client/Frontend.Client/Host.cs:144`), which creates its own deserializer, reports its errors to the client's error list and then discards it. The designer gets the node tree and nothing else — and its *Save* writes to the real document (`BufferFromHost` makes a `DocumentDesignBuffer` for it). So on this path the loss is exactly as it was.

## What it would take

The unread content has to reach the designer from the load that produced the tree. The two routes, neither free:

- **Carry it on the host.** `Host` would keep what its deserializer recorded, and the designer would read it off the host it is handed. The designer holds an `IHost`, so this wants a member on that interface — and `IHost` is public, so a custom host implementation outside this repository would stop compiling. A cast to the concrete `Host` avoids that and is fragile in the way casts are.
- **Recover it at save time.** The designer has `host.Document`, the document expression. It could re-evaluate it, load it into a throwaway tree to find out what was unreadable, and re-insert that content into the serialized output by matching `bop:name` paths. That is the document-correlation approach the sibling ticket deliberately rejected for the main path — it cannot place content under an element with no name, and it would restore content the user had deleted — but on this path there is nothing else, and the correlation only has to work for a form the user has not restructured.

The first route is the honest one and needs the interface decision made; if that decision goes against adding the member, the second is the fallback.

## How a user reaches it

Live design is reached from the running Windows client: the client opens a form, and the development environment is asked to design *that* form rather than its document. For the loss to happen the client must have failed to read part of the form — a node class whose assembly the client does not have, an attribute it has no property for, an attribute naming an element the document does not contain — which the client reports in its own error list when the form opens. Then a save from the live designer writes the form back without it.

## Second arm: a copy and paste inside the designer loses it as well

`DesignerNode.CopyToClipboard` (`src/windows/Dataphoria/FormDesigner/DesignerTree/DesignerNode.cs:127`) copies a form element by serializing it, with a serializer nobody hands the unread content to; `PasteFromClipboard` reads that text back into a *new* object, and the unread content of *that* read lives in a deserializer the method throws away. So an element copied in the designer silently arrives without the attributes and child elements this session could not read, and the next save writes that incomplete copy into the file. `CopyFromNode` - the copying drag - has the same shape and will lose the same content once `bug-duplicating-a-node-in-the-form-designer-fails` makes that gesture work at all.

Nothing the document already held is destroyed by this arm: the element copied *from* keeps its own unread content and is still written back in full. What is lost is the fidelity of a copy, which is why this arm is the smaller of the two - and why it is here as an arm rather than as a ticket of its own.

Neither route above reaches it. This one needs the designer's store to be *added to* rather than replaced: the copy's serializer handed the store, so that the clipboard text is complete, and the paste's deserializer's records merged into the store against the newly created objects. `BOP.UnreadContent` has no merge today and `FormDesigner`'s field is replaced wholesale by each load, so the arm is a small extension of that class plus a way for `DesignerNode` to reach the store, which is `protected` on `FormDesigner`.

## Scope note

The ordinary save path is fixed. What is left is the two places where the content cannot travel because the objects being written are not the ones this designer read: the live designer, which has a compatibility decision in front of it, and the copy arm, which has none. The review of the sibling ticket found the second arm and left this ticket holding both; that ticket also leaves a `NOTE:` at `FormDesigner.Open(IHost)` pointing here.
