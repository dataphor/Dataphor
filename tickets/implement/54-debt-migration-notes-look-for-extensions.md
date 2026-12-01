description: Fill in the search-words field for the first half of the entries about custom C# extensions in the list of changes existing applications will notice, and record which page each one belongs on.
prereq: debt-migration-notes-look-for-d4-rest
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
----
## Scope

The first **45 entries** of the `## Custom C# extensions` section of `docs/migration-notes.md` whose `Look for` cell is still empty, in the order they appear. The section holds 90 entries and 12,916 words (measured 2026-11-30) - the most entries of any section - so it is filled by two tickets; `debt-migration-notes-look-for-extensions-rest` takes the remainder.

Scope is defined by state, not by line number: `python tools/docs-migration-notes/check_notes.py` lists the empty cells, and `look_for_candidates.py` prints each entry's backtick-quoted tokens to curate from. The cell format, the `nothing literal - …` form and the declared page set are in `tools/docs-migration-notes/README.md`; read it before starting.

## What this half holds

Recompiling for .NET 10 and the assembly versions and strong name; third-party components; the removed .NET Remoting and distributed-transaction members; `PathUtility`; the new hosting assembly and `InstanceManager`; the ASP.NET Core shared runtime requirement; the client and host constructors that changed; `DataphorServiceHost`'s new properties and `Stop` behaviour; the binding built inside the hosting assembly; `ClassLoader.TryGetProperty`; the listener port already in use; the CoreWCF service and fault types; parameterized statements over a network connection; the .NET APIs that are gone or throw; the Windows Forms menu classes that throw when constructed; the SQL Server client types; connection-pool clearing; Newtonsoft.Json; the parser's end positions; the catalog store's connection, cursor and parameterized statements; `TableNode.DeterminePotentialDevice`; and the new and changed `CatalogDeviceSession` members.

Expect these to land on `extensions-platform.md` (assembly names, versions, removed APIs, package versions), `extensions-client-and-protocol.md` (the hosts, the contracts, the client, the native CLI) and `extensions-catalog.md` (the store, the catalog device session), with a few on `extensions-engine.md`.

## Edge cases & interactions

- **This section's search words are CLR names, and an extension's *source* is what gets searched** - a type name, a member name, a namespace, an assembly name, a package name. Give the name as an extension's C# would spell it (`DataphorServiceHost.Stop`, `Alphora.Dataphor.DAE.Server.IServerDTCTransaction`, `BinaryFormatter`, `Newtonsoft.Json`), and include the member where the entry is about a member rather than a type.
- **A fully-qualified type name and its short name are different searches.** Extension source usually carries the short name plus a `using`. Where an entry names a type in full, put the short name in the cell too if that is what source would contain; do not list both for every entry, only where it changes whether a grep matches.
- **An entry about a removed member is a search word that an extension will definitely contain if affected** - `ITrackingHandler`, `ServerDTCTransaction`, `DeallocateVariableNode`, the removed design-time types. These are the highest-value cells in the section.
- **Several entries here are not extension facts at all.** The entry about the ASP.NET Core shared runtime is a deployment fact; the entry about the Windows Forms menu classes is a user-interface fact. Assign on the artifact, not on the section the entry sits in today - the section boundaries are what this chain is replacing.
- **Watch for entries whose only literal is a package version.** `Microsoft.Data.SqlClient` 7.1.2, `Npgsql` 10.0.4, `Newtonsoft.Json` 13, `System.Data.SQLite.Core` 1.0.119, `ICSharpCode.TextEditorEx` 1.4.0. A project file contains the package name; put the package name in the cell and the version in the entry where it already is.
- **Do not edit any existing cell**; changing a `Change` cell changes its `pages.tsv` key.
- **Leave the second half alone**, so the next ticket's "first N empty cells" scope is exactly the remainder.
- **Line endings.** CRLF working copy, LF index, no byte-order mark. Check with `git diff --stat`.

## TODO

- Read `tools/docs-migration-notes/README.md` for the cell format and the declared page set.
- Run `check_notes.py` to list this section's empty cells, and `look_for_candidates.py` for its candidate tokens.
- Fill the `Look for` cell for the first 45 empty entries of the section, and add a `pages.tsv` line for each.
- Run `check_notes.py` again: 45 empty cells left in this section, every filled entry keyed and assigned, and note the per-page word totals. Split a page that has passed 4,000 words into a parent beside a folder of its own name rather than raising the limit.
- Run `python tools/docs-link-check/check_links.py docs` and `python tools/docs-size-check/check_size.py`; both clean and unchanged.
- In the handoff: the count filled, how many used the `nothing literal` form, the page distribution and per-page totals, the entries reassigned away from the extension pages and why, and any entry that fitted none of the declared pages.
