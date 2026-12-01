description: Fill in the search-words field for the second half of the entries about custom C# extensions in the list of changes existing applications will notice, and record which page each one belongs on.
prereq: debt-migration-notes-look-for-extensions
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
----
## Scope

The remaining entries of the `## Custom C# extensions` section of `docs/migration-notes.md` whose `Look for` cell is still empty - **45 of the section's 90**, the first 45 having been filled by `debt-migration-notes-look-for-extensions`.

Scope is defined by state, not by line number: `python tools/docs-migration-notes/check_notes.py` lists the empty cells. Read `tools/docs-migration-notes/README.md` and the cells the previous ticket wrote in this section, so the two halves read as one page once they are moved.

## What this half holds

The tail of the section: `DeviceSession.BeginTransaction` on a failed inner begin; enumerating `ServerChildObjects`; `ClientServer` raising the server's own exception; the client keep-alive ping and connection relinquishing; `NativeCLISession` pinging and being reclaimed; `DataphorServiceUtility.ListenerPortNumber`; `Table.CopyNativeAs`; the object identifier generator and the `Schema.Key`, `Schema.Order` and `Schema.Object` constructors that no longer take one from a process-wide counter; per-engine numbering and the repository engine; `RemoteServerConnection.IdleTime`; the new `ChannelHolder<T>` and `ServiceClient<T>`'s type constraint; `ClientServer.Open()` left closed on failure; channel reuse and socket count; `RemoteSession.TransactionCount`; the proposable-call timestamps; `Stack.PokeOwned` and `Stack.ReleaseAbove`; the removed plan node and compiler methods; `InstructionNodeBase.CleanupOperand` and `ReleaseUncalledOperands`; `ListValue` honouring `ValuesOwned`; `foreach` slot and `var` parameter changes; `IfNil`; cursor disposal; row equality; the removed `Redefine` nodes and REST types; five unused public types; the non-embedded in-process alias; `ColumnNameEditor`'s move; the removed design-time types; `DAEDataSet.StopProcessHandler`; the ADO.NET provider's `GetSchemaTable`, remote cursor posting and alias connections; `DataValue.FromNative`; the development environment's node base class, menus, configuration file, Win32 structures, editor package, disposal and debugger thread.

Expect `extensions-engine.md` (the runtime, compiler and plan-node members, value ownership, the stack), `extensions-catalog.md` (schema object identity and the identifier generator), `extensions-client-and-protocol.md` (the client, the channels, the native CLI, the provider) and `extensions-user-interface.md` (the controls, the editors, the development environment).

## Edge cases & interactions

- **The object-identifier entries are a block of five that belong together** - the generator, `Schema.Key` and `Schema.Order`, `Schema.Object`, per-engine numbering, the repository engine. Assign them all to the same page; an extension author reading one needs the rest.
- **Several entries describe engine-internal ownership rules that an extension only notices if it subclasses a plan node.** `CleanupOperand`, `ReleaseUncalledOperands`, `PokeOwned`, `ReleaseAbove`, `ValuesOwned`. The search words are the member names, which a subclass would contain - these are real cells, not `nothing literal` ones.
- **The removed public types are high-value search words** - `RESTResult`, `RESTMarshal`, `IndexList`, `TemporaryStream`, `DeallocateVariableNode`, `Compiler.CompileDeallocate…`, `DAEDataSet.StopProcessHandler`, the design-time editors. An extension containing one of these will not compile.
- **The development-environment entries are only relevant to an extension that subclasses Dataphoria's own types**, which is rare. They still get cells - `BaseNode`, `BaseNode.DefaultMenuItem`, `NMHDR`, `NMTVCUSTOMDRAW` - and they go on `extensions-user-interface.md`.
- **Keep the section's two halves consistent** with the conventions the previous ticket settled for short versus fully-qualified names and for member names.
- **Do not edit any existing cell**, and do not revisit the first half's cells; a disagreement goes in the handoff.
- **Line endings.** CRLF working copy, LF index, no byte-order mark. Check with `git diff --stat`.

## TODO

- Read `tools/docs-migration-notes/README.md` and the `Look for` cells the previous ticket wrote in this section.
- Run `check_notes.py` to list the remaining empty cells, and `look_for_candidates.py` for their candidate tokens.
- Fill the `Look for` cell for every remaining entry of the section, and add a `pages.tsv` line for each.
- Run `check_notes.py` again: no empty cell left in this section, every entry keyed and assigned, and note the per-page word totals. Split a page over 4,000 words into a parent beside a folder of its own name rather than raising the limit.
- Run `python tools/docs-link-check/check_links.py docs` and `python tools/docs-size-check/check_size.py`; both clean and unchanged.
- In the handoff: the count filled, how many used the `nothing literal` form, the page distribution and per-page totals, any page already over the limit, and any entry that fitted none of the declared pages.
