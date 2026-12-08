description: The visual form designer used to delete the parts of a screen it could not read the next time anyone saved that screen; it now writes them back untouched, exactly where they were. One case is left open on purpose: designing a screen that is already running.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Base/BOP/UnreadContent.cs, src/engine/Base/BOP/Deserializer.cs, src/engine/Base/BOP/Serializer.cs, src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/FormDesigner/CustomFormDesigner.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/extensions-user-interface.md, docs/architecture/frontend.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# A save now writes back everything the load read

The rule the ticket set is in place: **a designer save writes back everything the document contained, including the parts the load could not read**, each where it was. Nothing is dropped and nothing is explained to the user at save time; the load-time warnings in the Errors/Warnings pane are unchanged and remain the thing that tells an author something in a form is not understood here.

## What was built

**A per-instance store in BOP** — `src/engine/Base/BOP/UnreadContent.cs`, new: a `ConditionalWeakTable<object, …>` holding, against each object instance, the attributes and the positioned child elements of that instance's element which the deserialization could not read. Cloned on the way in (`new XAttribute(a)` / `new XElement(e)`), because the document being read is transient and because `ConstructInstance` mutates a clone of the element. Reference identity, so a node the user deleted is never visited by the serializer and its unread content is simply never written; weak keys, so a disposed node is not held for the life of the designer window.

**`Deserializer` records, always** (`Deserializer.cs`). A new `UnreadContent` is created by each `Deserialize` call, as `Errors` is cleared by one, and exposed read-only. Three record sites, one per measured loss:

- the attribute loop's `catch` — an attribute no member matches, and equally one whose value the member would not take;
- the child-element loop's `catch`, with the element's index among `node.Elements()` — an element whose class is not in the node-type table, at any depth. One record covers the whole subtree, because both failures that reach that `catch` (unregistered class, `UnableToConstruct`) happen before any of the element's own children are read; a failure *inside* a child that did construct is caught in that child's own loop, against its own instance, which is finer-grained and also right;
- `EndFixups`, for an attribute naming an object the document does not contain — and only after its retry of `InstancesByName`, so a name that did resolve is never recorded. `GetReference`, `AttributeToValue` and `Fixup` now carry the element owner and the `XAttribute` down; all three are private, so no signature anyone could have compiled against moved.

**`Serializer` writes it back only when handed it** (`Serializer.cs`). A settable `UnreadContent`, null by default; `WriteMembers` calls a new `WriteUnreadContent` at the very end and only when `nameQualifier` is empty — the end, so every member and child element is already written; the empty qualifier, because a qualifier means these members are being written onto *another* instance's element (`PublishMethod.Inline`). Attributes skip any name already written, so two attributes of one name can never be produced. Elements go back at their recorded index, ascending, each inserted before whatever is at that index (appended when nothing is), which is the arithmetic that makes two unknown siblings land in the right places.

Because the serializer is inert without a store, **every other BOP caller is untouched**: `Settings.cs`, `Schema/Library.cs`, `Server/InstanceManager.cs`, `DAE.Client/AliasManager.cs`, `Streams/Conveyor.cs`. That is what keeps `.d4l` descriptors, the instance configuration and the alias list out of this change.

**The designer carries it from load to save**, keyed by host rather than cleared on every path. `HostFromDocumentData` (both overloads) stores the deserializer's content together with the host it was read into; `UnreadContentForDesignHost` hands it over only when that host is still the design host; `FormDesigner.RequestSave` and `CustomFormDesigner.RequestSave` set it on the serializer.

**Deliberate departure from the ticket's TODO, worth a reviewer's eye.** The ticket said to clear the store in `New()`/`InternalNew`. That is wrong as written: `CustomFormDesigner.New(Ancestors)` is `InternalNew(HostFromDocumentData(ancestor, …), true)`, and C# evaluates the argument first — so the clear would wipe content collected a moment earlier, and for a *customization* that is worse than a plain drop: `Inheritance.DiffAttrs` writes a `bop:default-<name>="True"` marker for an attribute the ancestor has and the content does not, which on the next merge **deletes** it outright. Keying by host gets every path right with no clearing at all, including the two live-designer entries (`Open(IHost)`, `New(IHost)`), the two `CustomFormDesigner` ones, and `SetDesignHost(null, …)` at dispose.

## What it fixes, and what to try

Three distinct losses, all three now restored in place:

| What the document holds | Before | Now |
|---|---|---|
| an element whose class is not in the node-type table, top-level or nested | element and its whole subtree deleted by the first save | written back at its position |
| an attribute no node has a member for | attribute deleted | written back |
| an attribute naming an object the document does not contain (`source="NoSuchSource"`) | attribute deleted | written back |

**The case to drive by hand** (not done in this ticket — needs a running server and the development environment): open a form belonging to a library whose own assembly is *not* loaded in the session, so its custom node classes are missing from the table. Before: a warning at load, then a save that deleted that library's own elements out of its own form. Expected now: the same warning, and a save that leaves them exactly as they were. The two shipped documents that were losing content today — `libraries/Security/Documents/GroupRightBrowse.dfd` and `RoleRightBrowse.dfd`, whose `search` element names `title`, `document` and `lookupcolumnname` — are the cheap live check: open either in the form designer, save, and the three attributes should still be in the file.

**Also worth driving by hand**: the `.dfdx` customization designer, whose save runs `Inheritance.Diff` over the serialized output. With the restored content the diff sees it as ordinary XML identical to the ancestor's and emits nothing for it; without it the diff would emit a deletion marker (above). No automated test covers that path — `FormCustomizationTest` in `DAE.Server.Tests` exercises merge and diff but not the designer's save.

## Tests

One test added, in `tests/UI.Tests/FormDocumentRoundTripTest.cs` — the fixture that already runs the designer's save path with no server, no session and no window:

- `ASaveGivesBackWhatTheLoadCouldNotRead` — the reproduction. One synthetic document carrying all three losses at once: an unknown element at the head of a known element's children, a second unknown element *between* two known ones, an unknown element nested inside a known one, an unknown attribute, and an attribute naming an object the document does not contain. It asserts the load still reports each failure (so the case cannot pass vacuously if the table or a node class ever grew one of these names), and then that the round trip's only remaining difference is the `usenaturalmaxwidth` addition every grid in the corpus already has. Position is half of what it pins: mutation-checked by making the serializer append instead of insert, which fails the case with all five children reported as written back under the wrong element.

Two recorded entries **changed** in the same fixture, which is the fix showing up in the record: `GroupRightBrowse.dfd` and `RoleRightBrowse.dfd` each lose their three `search` attribute lines and the `SearchMemberVerdict` half of their verdict, keeping only `usenaturalmaxwidth` and `AddedUnmatchedDefaultVerdict`. `SearchMemberVerdict` itself is deleted, nothing else using it. `SurvivesADesignerSave` now sets `serializer.UnreadContent` because `FormDesigner.RequestSave` does, and the fixture's job is to reproduce that method.

`FormDocumentNodeTreeTest` is **unchanged and passes**: the load still cannot read those three attributes and still reports them: it just no longer deletes them. No test for the designer's plumbing — the round-trip case covers the behaviour and the rest is wiring.

## Validation run

```
dotnet build Dataphor.slnx                                                            # 0 errors
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~DesignerRegistrationTest"
                                                                                      # 123 passed
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~InstanceConfigurationTest|FullyQualifiedName~ConveyorTest"
                                                                                      # 138 passed
python tools/docs-migration-notes/check_notes.py                                      # 271 entries, 0 errors
python tools/docs-size-check/check_size.py                                            # 45 files, 0 over the limit
python tools/docs-link-check/check_links.py                                           # 4174 links, 0 errors
```

The second and third filters are the ticket's own targeted set: BOP is shared, so they cover what else reads and writes it (the instance configuration, the alias list's conveyors, the customization merge, the corpus). No pre-existing failures surfaced, so no `.pre-existing-error.md` was written.

## Known gaps, honestly

- **The live designer is still lossy, by design of this ticket.** `FormDesigner.Open(IHost)` and `New(IHost)` (and `CustomFormDesigner`'s own two) attach a host the *running client* loaded — `Host.Load` creates a deserializer of its own and discards it — so nothing of that load's unread content reaches the designer and `UnreadContentForDesignHost` is null for it. A `NOTE:` sits at `FormDesigner.Open(IHost)` saying so and pointing at `bug-live-form-designer-save-drops-what-it-could-not-load` (in `backlog/`), which holds that path and the compatibility decision it needs: a new member on the public `IHost` interface, or a cast to the concrete `Host`.
- **A restored element's position is approximate once the tree has been edited.** The recorded index is the one the document had; a save after the user has added or removed siblings of an unknown element can put it one place out. The case that has to be exact — a save with no edits, which is the one that was deleting content — is exact. Said in a comment at the site.
- **Tripwire, parked as a `NOTE:` in `ConstructInstance`**: constructor-argument attributes are read with no element owner and no attribute, so an unresolvable *reference* there would still be dropped by a save. It cannot happen in this tree — measured: all four `PublishDefaultConstructor` signatures in `src/` take a value type (three a `SourceLinkType` enum, one a `String`), so that call never reaches `GetReference`. It becomes work only if a class ever takes a reference-typed constructor argument, and the NOTE says to pass the two down as the attribute loop does.
- **`bop:typeof-` and `bop:default-` attributes are consumed and never written back.** Pre-existing, unchanged by this ticket, and not reachable: no `.dfd`, `.dfdx`, `.d4l` or node-type document in the tree contains a `bop:typeof-` at all, and the 21 `bop:default-` attributes are all in `.dfdx` deltas, where `Inheritance.Merge` consumes them before BOP sees the merged document. Flagged because it is the one other way a save could write less than a document holds, and a reviewer may want it recorded somewhere; no NOTE was left, since there is no site at which it is currently wrong.
- **No automated coverage of the designer plumbing or of the customization save**, as above. Both need a server and a window.

## Documentation

- `docs/migration-notes/forms-and-the-windows-client.md` — the behaviour entry (2,952 → 3,325 words, cap 4,000). `Look for` uses the `nothing literal` form: there is no string an application contains, and the way to tell is the `Class (` / `Member (` not-found lines in the Errors/Warnings pane when a form opens.
- `docs/migration-notes/extensions-user-interface.md` — the extension-surface entry for the three additive public members (3,050 → 3,279 words). Additive only: nothing an extension compiles against today changes, and a serializer not given a store behaves exactly as before.
- `tools/docs-migration-notes/pages.tsv` — a line for each new entry.
- `docs/architecture/frontend.md` — one paragraph on the rule (637 → 843 words, cap 1,500): the load reports what it cannot read and the save writes it back unchanged, keyed by the node it belongs to, so a form document is never narrowed by a designer that does not understand all of it; the live designer named as the exception.
