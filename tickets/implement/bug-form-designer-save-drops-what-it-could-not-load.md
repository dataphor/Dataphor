description: When the visual form designer opens a screen containing a part it does not recognise, it warns once and then quietly saves the screen without that part — the part is deleted from the file for good. Keep those parts and write them back exactly as they came in, so a save never removes something the designer could not read.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Base/BOP/Deserializer.cs, src/engine/Base/BOP/Serializer.cs, src/engine/Base/BOP/Persistence.cs, src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/FormDesigner/CustomFormDesigner.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/UI.Tests/FormDocumentNodeTreeTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/architecture/frontend.md
difficulty: hard
repro: verified
----
# A save must not write less than the load read

The form loader is lenient on purpose. `Deserializer.ReadObject` (`src/engine/Base/BOP/Deserializer.cs`) wraps both of its reading loops in `try`/`catch` and puts each failure in `Errors` rather than throwing, so a form that names a class or an attribute this installation does not have still opens, and `FormDesigner.HostFromDocumentData` shows those failures in the Errors/Warnings pane as warnings (`src/windows/Dataphoria/FormDesigner/FormDesigner.cs:672` and `:702`). That half works and should stay.

The other half is missing. Whatever could not be read is **absent from the node tree**, and `FormDesigner.RequestSave` (`FormDesigner.cs:400`) serializes that tree straight over the document. The content is gone from the file, and the save says nothing.

The rule this ticket establishes is the plain one: **a save writes back everything the document contained, including the parts the load could not read.** Nothing is dropped and nothing has to be explained to the user at save time.

## What it loses, measured

Measured 2026-12-08 at the lowest layer that shows it — the client's `Deserializer` and `Serializer` over the shipped node-type table, no designer, no server, no window. The probe deserialized this document and serialized the resulting tree straight back:

```xml
<interface xmlns:bop="www.alphora.com/schemas/bop" bop:name="Probe" text="Probe form">
  <column bop:name="Root">
    <notarealnode bop:name="MissingClass" caption="keep me" />
    <statictext bop:name="StrangeAttribute" text="Probe" notarealattribute="surprise" />
    <grid bop:name="Grid" source="NoSuchSource" />
    <row bop:name="Row"><notarealnode bop:name="Nested" /></row>
  </column>
</interface>
```

The load reported four failures, every one of them exact about what it could not read:

```
Class (notarealnode) not found.
Member (notarealattribute) not found for class (Alphora.Dataphor.Frontend.Client.Windows.StaticText).  Overloaded and indexed properties are not supported.
Class (notarealnode) not found.
A referenced object (NoSuchSource) is not found.
```

The save reported nothing and produced this:

```xml
<interface xmlns:bop="www.alphora.com/schemas/bop" bop:name="Probe" text="Probe form">
  <column bop:name="Root">
    <statictext bop:name="StrangeAttribute" text="Probe" />
    <grid bop:name="Grid" usenaturalmaxwidth="False" />
    <row bop:name="Row" />
  </column>
</interface>
```

So there are **three distinct ways** a document loses content, not the two the bug report named:

- **An element whose class is not in the node-type table** is dropped, with everything under it — at the top level (`MissingClass`) and nested (`Nested`). Dropped in the child-element loop's `catch` in `ReadObject`.
- **An attribute no node has a member for** (`notarealattribute`) is dropped. Dropped in the attribute loop's `catch` in `ReadObject`.
- **An attribute naming an object that is not in the document** (`source="NoSuchSource"`) is dropped. This one is a different code path: `GetReference` queues a `Fixup`, the member is left null, `EndFixups` records the failure, and `Serializer.WriteValue` writes nothing for a null reference. It was not in the bug report and is the same loss.

(The added `usenaturalmaxwidth="False"` is a separate, already-recorded defect — `debt-node-defaults-are-unchecked`. Not this ticket's.)

## It is not hypothetical: two shipped documents lose content today

`libraries/Security/Documents/GroupRightBrowse.dfd` and `libraries/Security/Documents/RoleRightBrowse.dfd` each have a `<search>` element naming `title`, `document` and `lookupcolumnname`, which `Search` has no property for. `FormDocumentNodeTreeTest` records the three load errors and `FormDocumentRoundTripTest` records the three attributes as lost on a save, with the verdict calling it "the one place in the corpus where a save loses something a reader of the file would miss". Those are the only two of the 54 form documents in the repository that load lossily — so after this fix, those recorded entries change (see the TODO).

The case that actually bites a customer is the one the bug report named: a form belonging to a library whose own assembly is not loaded in this session. Its custom node classes are not in the table, the designer opens the form and warns once in a pane the user may not have open, and the next save deletes that application's elements out of its own form.

## The fix: the load keeps what it could not read, and the save writes it back

Everything needed is in hand at the moment of each failure. In `ReadObject`'s attribute loop the failing `XAttribute` is in scope together with the instance whose element it sits on; in the child-element loop the failing `XElement` is in scope together with that same instance. So the deserializer can **keep the unread XML, keyed by the object instance whose element it belongs to**, and the serializer — which writes exactly one element per instance — can put it back when it writes that instance's element.

Keying on the instance rather than on a position in the document is the decision that makes this work, and it is worth stating because the obvious-looking alternative is worse. A document-level merge (keep the original `XDocument`, and after serializing re-insert anything the new document lacks) has to correlate old elements with new ones, which only `bop:name` can do and not every element has one — and it would resurrect content the user **deliberately deleted** in the designer. With instance keying both problems disappear: a node the user deleted is never visited by the serializer, so its unread content is never written, which is exactly right. And no node class changes, so the node tree is what it was.

### Shape

A small class in BOP — `src/engine/Base/BOP/Persistence.cs` or a file of its own — holding, per instance, the attributes and the indexed elements that were not read. A plain name, not a coined one; `UnreadContent` reads well (`Deserializer.UnreadContent`, `Serializer.UnreadContent`), but pick what reads best at the call sites.

- **Keyed by instance, by reference.** `ConditionalWeakTable<object, …>` is the right container: it keys on reference identity without `Equals`, and it does not hold a node alive after the designer has deleted and disposed it. A `Dictionary<object, …>` works too and leaks disposed nodes for the life of the designer window; if you choose it, say why and leave a `NOTE:` at the site.
- **Clone what you keep.** `new XAttribute(attribute)` / `new XElement(element)`. The source document is transient, and `ConstructInstance` already works on a clone of the node for types with a `PublishDefaultConstructor` signature.
- **Elements keep their position.** Record the failing child's index among `node.Elements()` and re-insert at that index among the written element's children, clamped to the number there. Child order is form layout order, so an unknown element between two known ones has to come back between them. The index is approximate once the user has added or removed siblings; that is acceptable and should be said in a comment, because the case that matters is a save with no edits.
- **Attach at the end of `WriteMembers`, and only when `nameQualifier` is empty.** `Serializer.WriteMembers` is called with an empty qualifier exactly when the instance owns the element it is writing to (the root, and each list item), and with a qualifier for `PublishMethod.Inline`, where it does not. By the end of the method every member and every child element has been written, so attributes and positioned children can both go in there.
- **Never write a duplicate attribute.** If the serializer already wrote an attribute of that name, skip the unread one — two attributes of one name make the document unreadable. Measured today this cannot happen (`WriteValue` returns without writing for a null reference, which is the unresolved-reference case), but the guard is what keeps that true.
- **The unresolved-reference case needs plumbing.** `Fixup` is created inside `GetReference`, which is reached from `AttributeToValue` and does not know the element owner or the `XAttribute`. Pass both down (these are private methods, so the signatures are free) and have `EndFixups` record the unread attribute when the name is still not found. Record it **only** when the reference genuinely fails: `EndFixups` retries `InstancesByName` first, and a name resolved there is not a loss.
- **The serializer only writes it back when it is handed it.** `Deserializer` always records; `Serializer` emits only when its `UnreadContent` is set. So every other BOP caller — `Settings.cs`, `Schema/Library.cs`, `Server/InstanceManager.cs`, `DAE.Client/AliasManager.cs`, `Streams/Conveyor.cs` — is unchanged, which is the property that keeps `.d4l` files, the instance configuration and the alias list out of this change.

### In the designer

`FormDesigner.HostFromDocumentData` (both overloads) is where the deserializer lives and `RequestSave` is where the serializer lives, so the designer holds the unread content between them, on the designer instance:

- set it in both `HostFromDocumentData` overloads, replacing whatever was there — a designer is one document for its life, but `New()` and `InternalNew` must clear it so a new form starts with none;
- hand it to the serializer in `FormDesigner.RequestSave` (`FormDesigner.cs:400`) **and** in `CustomFormDesigner.RequestSave` (`CustomFormDesigner.cs:170`), which is the `.dfdx` customization designer and has a save of its own. `CustomFormDesigner.RequestLoad` loads through the base `HostFromDocumentData` after merging ancestors, so the unread content it collects is the merged document's and needs nothing extra; its save then runs `Inheritance.Diff` over the serialized output, which sees the restored content as ordinary XML.

### What this ticket does not fix: the live designer

`FormDesigner.Open(IHost)` and `CustomFormDesigner.Open(IHost)`/`New(IHost)` attach the designer to a host the **running client** loaded (`Host.Load`, `src/client/Frontend.Client/Host.cs:144`, which creates its own deserializer and discards it). Nothing about that load reaches the designer, so a live-design save stays lossy. Leave a `NOTE:` at `FormDesigner.Open(IHost)` saying so and pointing at `bug-live-form-designer-save-drops-what-it-could-not-load`, which holds that path and the compatibility decision it needs (a new member on the public `IHost` interface, or a cast to the concrete `Host`). Do not try to solve it here.

### Why not ask the user instead

The bug report's first option — remember that the load was lossy and have *Save* ask, naming what will be lost — was rejected. It does not keep the content, and it puts a dialog in front of an ordinary gesture: two shipped `libraries/Security` browse forms would prompt on every save today. Preserving the content makes the prompt unnecessary, and the load-time warning in the Errors/Warnings pane stays as the thing that tells the author something is missing.

## TODO

### Phase 1 — BOP keeps and writes back the unread content

- Add the per-instance store of unread attributes and indexed elements to BOP, keyed by reference identity, cloning what it keeps.
- Record from `ReadObject`'s attribute loop `catch`: the failing `XAttribute`, against the instance whose element it is on.
- Record from `ReadObject`'s child-element loop `catch`: the failing `XElement` and its index among `node.Elements()`, against the same instance. This covers a whole subtree whose root element could not be constructed, because `UnableToConstruct` propagates out of the nested `ReadObject` into that `catch`.
- Pass the element owner and the `XAttribute` down to `GetReference`, carry them on `Fixup`, and record from `EndFixups` when the reference is still not found.
- Have `Serializer.WriteMembers` write the instance's unread attributes and elements at the end of the method when `nameQualifier` is empty, skipping any attribute name already written and inserting elements at their clamped recorded index.
- Leave `Serializer` inert unless its unread-content store is set, so no other BOP caller changes behaviour.

### Phase 2 — the designer carries it from load to save

- Hold the unread content on the `FormDesigner` instance; set it in both `HostFromDocumentData` overloads and clear it in `New()`/`InternalNew`.
- Hand it to the serializer in `FormDesigner.RequestSave` and in `CustomFormDesigner.RequestSave`.
- Leave the `NOTE:` at `FormDesigner.Open(IHost)` for the live-designer gap.

### Phase 3 — tests

- Add the reproduction to `tests/UI.Tests/FormDocumentRoundTripTest.cs`, which already runs the designer's save path with no server, no session and no window. One case over a synthetic document covering all three losses together — an unknown element at the top level, an unknown element nested inside a known one, an unknown attribute, and an attribute naming an object the document does not contain — asserting that the save gives every one of them back in place. The probe document above is a working starting point; its `<interface>` must hold exactly one element node (a form interface rejects more, with *"Interfaces can only contain a single element node"*).
- Update the two recorded entries in that fixture's `_differences` table: `libraries/Security/Documents/GroupRightBrowse.dfd` and `libraries/Security/Documents/RoleRightBrowse.dfd` lose their three `search` attribute lines each, and the `SearchMemberVerdict` part of their verdict. Both keep their `usenaturalmaxwidth` line and the `AddedUnmatchedDefaultVerdict`. The table is asserted both ways, so the fixture fails if the entries are left as they are — which is the point. Delete `SearchMemberVerdict` itself if nothing else uses it.
- `FormDocumentNodeTreeTest`'s recorded load errors for those two documents are unchanged: the load still cannot read those attributes and still reports them. Check the fixture still passes rather than editing it.
- Do not add a test for the plumbing (that the designer passes the store along) — the round-trip case covers the behaviour, and the rest is wiring.

### Phase 4 — documentation

- Add the behaviour entry to `docs/migration-notes/forms-and-the-windows-client.md` (2,952 of its 4,000 words used, measured 2026-12-08): a designer save keeps the elements and attributes the load could not read, and writes them back where they were, so saving a form in a session that is missing a library's assembly no longer deletes that library's elements. `Look for` wants the literal strings an application would contain — there is no single one, so use the `nothing literal - <how to tell instead>` form, telling the reader to check the Errors/Warnings pane for `Class (…) not found` or `Member (…) not found` when opening a form.
- New public members on `BOP.Deserializer` and `BOP.Serializer` are an extension surface: add the entry to `docs/migration-notes/extensions-user-interface.md` (3,050 of 4,000 words) unless `python tools/docs-migration-notes/check_notes.py` says otherwise. Additive only — nothing an extension compiles against today changes.
- Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Add the rule to `docs/architecture/frontend.md` (637 of its 1,500 words used) in a sentence or two: the load reports what it cannot read and the save writes it back unchanged, keyed by the node it belongs to, so a form document is never narrowed by a designer that does not understand all of it — and the live designer is the exception.

## Validating

Build, then the targeted set — BOP is shared, so the run covers what else reads and writes it:

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~DesignerRegistrationTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~InstanceConfigurationTest|FullyQualifiedName~ConveyorTest"
```

Baseline, measured 2026-12-08 before any change: the two `UI.Tests` form-document fixtures pass 111 cases in about a second.

## How it was found

Reproduced 2026-12-08 at the BOP layer with a throwaway NUnit probe in `tests/UI.Tests` (deleted), over the shipped node-type table read from `libraries/Frontend/Documents/Windows.NodeTypes.dnt` the way `UI.Tests`' `NodeTypes.Load()` reads it. The designer-level measurement in the original bug report, by hand on 2026-11-30 under `ui-dataphoria-form-designer`, agrees: the warnings appear at load and the save is silent.
