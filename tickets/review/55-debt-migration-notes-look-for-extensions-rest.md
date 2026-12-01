description: Review the search-words field that was filled in for the second half of the entries about custom C# extensions in the list of changes existing applications will notice, and the pages each one was assigned to.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
----
## What landed

The `## Custom C# extensions` section of `docs/migration-notes.md` is complete: all **90** entries now carry a `Look for` cell, this ticket filling the **45** that were still empty (record lines 171-215, `Table.CopyNativeAs` through the development environment's debugger thread). Each of the 45 also gained a line in `tools/docs-migration-notes/pages.tsv` saying which page it moves to when `debt-split-the-migration-notes` lands.

Three things beyond filling cells, each a judgement a reviewer should push on:

- **Two pages passed the 4,000-word limit and were given a child**, which is what the tool's README says the filling ticket does. `extensions-client-and-protocol.md` would have reached 5,063 words and `extensions-engine.md` 4,237.
- **Nine page assignments the first half had made were moved** onto the new client child, so that one class does not end up on two pages.
- **Two README paragraphs were rewritten** to record the splits and to stop the "sixteen entries are expected to need `nothing literal`" sentence reading as a budget (fifteen of the four filled sections use the form, with 37 entries still to fill).

Nothing else in the tree changed. No code, no tests, no D4.

## Numbers from the run

`python tools/docs-migration-notes/check_notes.py`: **243 entries, 206 filled, 37 to fill, 0 errors**. The 37 are the whole `Forms and the Windows client` section, which is `debt-migration-notes-look-for-forms`' work. No `form` finding and no `over` finding anywhere.

How this half's 45 entries distributed, and each page's total afterwards (limit 4,000):

| Page | This half | Entries | Words |
|---|---|---|---|
| `extensions-engine/value-ownership.md` (new child) | 11 | 11 | 2,886 |
| `extensions-user-interface.md` | 10 | 11 | 1,365 |
| `extensions-client-and-protocol/client-and-provider.md` (new child) | 8 | 17 | 2,458 |
| `extensions-catalog.md` | 6 | 14 | 2,501 |
| `extensions-engine.md` | 4 | 11 | 1,406 |
| `extensions-client-and-protocol.md` | 4 | 19 | 2,669 |
| `d4-language.md` | 1 | 17 | 3,541 |
| `extensions-platform.md` | 1 | 14 | 941 |

One cell uses the `nothing literal` form: the entry about a client holding fewer sockets open, which changes no string an application contains. Every other cell is backtick-quoted terms, one to six of them.

**Every entry fitted a declared page**; none needed a page the set does not have. `d4-language.md` is the page to watch - it is at 3,541 words, 459 short of the limit, and the README now says so.

## How to check it, in the order that finds the most

Run from the repository root. Nothing here needs a build or the test suite; the diff is three text files.

- `python tools/docs-migration-notes/check_notes.py` - expect `243 entries, 206 filled, 37 to fill, 0 errors` and the per-page totals above. Every finding printed should be a `pending` line for a `Forms and the Windows client` entry.
- `python tools/docs-migration-notes/check_notes.py --section "Custom C# extensions"` - expect no per-entry finding at all, only the summary lines.
- **The invented-symbol cross-check**, which is the one thing no script does for you. The snippet is in `tools/docs-migration-notes/README.md` under "The `Look for` cell"; it lists each cell's terms that do not appear in the entry's own row. Expect **zero rows** for lines 171-215: every term was taken from the entry it serves. A reviewer's real question is the opposite one - whether a term that *is* in the row is the right term, which is in the list of calls below.
- `python -m unittest discover -s tools/docs-migration-notes` - 7 tests, OK. Unchanged by this ticket; run because the README it documents changed.
- `python tools/docs-link-check/check_links.py docs` - `521 files scanned, 3876 links checked, 0 errors`. `python tools/docs-link-check/check_links.py tools/docs-migration-notes` - `2 links checked, 0 errors`. No link was added or moved.
- `python tools/docs-size-check/check_size.py` - `23 files checked, 0 over the limit`. The record is not in its checked set yet; that arrives with the split.
- `git diff --stat` - three files, 105 insertions and 58 deletions. `docs/migration-notes.md` shows 45 modified lines and nothing else, which is the proof that no existing cell was touched. `git ls-files --eol` still reports `i/lf w/crlf` for `docs/migration-notes.md` and `i/lf w/lf` for the two files under `tools/`, and none of the three has a byte-order mark.
- `dotnet build Dataphor.slnx` was run anyway and is clean (0 errors, 204 pre-existing warnings), since the project rule asks for a build before a handoff. No test was added or run: the diff is documentation text and a data file, and the invariants over both are what `check_notes.py` and its seven unit tests already check. Nothing here has branching logic to pin.

## The calls worth arguing with

These are where a second reader earns their keep. Each is a decision, not an oversight.

**The `extensions-client-and-protocol.md` cut is by side of the wire.** The parent keeps what a program that *hosts* a server contains - the host classes, the WCF service classes, the binding hooks, service control, and the server-side connection and session surface (`RemoteServerConnection.IdleTime`, `RemoteSession.TransactionCount`, the native session reclaimed by the host, the in-process host factory and the host-stop deadlock). The child, `client-and-provider.md`, holds what a program that *connects* contains: `ClientServer`, `ServiceClient`, `ChannelHolder`, the keep-alive, the alias list and its environment variable, the native CLI client, the data-access client and the ADO.NET provider. The alternative cut considered was "the hosts and the services" against everything else, which left the parent at about 3,430 words - under the limit but with little headroom on a record that grows by rule. The nine moved assignments are the price of this cut; the smallest coherent alternative was to leave `ClientServer.Start()` on the parent and put `ClientServer.Open()` on the child, which is not a page boundary anybody could use.

**The `extensions-engine.md` cut is by subject.** The child, `value-ownership.md`, takes the eleven entries of the value-lifetime work - `PokeOwned` and `ReleaseAbove`, the removed `DeallocateVariableNode` and its two compiler methods, `CleanupOperand`'s const-operand rule, `ListValue` honouring `ValuesOwned`, `ReleaseUncalledOperand`, the two `foreach` entries, `IfNil`, the cursor's stack-window copy and row equality. They arrived as one set of changes, they all resolve to one rule, and two of them link the same architecture pages. `Table.CopyNativeAs` stayed on the parent: it is cursor-reset semantics, not ownership. Disagree and the fix is a `pages.tsv` edit, nothing more.

**The removed `redefine` plan nodes went to `d4-language.md`, not to an extensions page.** The entry removes CLR classes, three D4 class names and a compiler constant at once. The tool's README says explicitly that an entry about a D4 class name a removed extension type was registered under belongs to `d4-language.md` however the entry is worded, so that is where it went. It is the one entry of this half that leaves its page tight.

**The development environment's deleted `app.config` went to `extensions-user-interface.md`, not `deployment-and-hosting.md`.** Its reader is a deployment that replaced `Dataphoria.exe.config`, which argues for the deployment page; it was filed with the other development-environment entries instead, because the subject is that program's own configuration and the deployment page is about the server's hosts, service and instance folders. The cell names `Dataphoria.exe.config` either way, so a grep finds it from either page.

**The code editor's package change went to `extensions-platform.md`.** It renames a third-party assembly (`ICSharpCode.TextEditor` to `ICSharpCode.TextEditorEx`), which is that page's subject, even though what an extension subclasses (`TextEdit`, `DBTextEdit`) is user-interface. One entry, one page.

**Short names, qualified only where the bare name is unusable as a grep term.** This follows the first half, which wrote `GetInstallationDirectory` and `InternalBeginTransaction` rather than their full names. So `ResultTableVar` and `CopyNativeAs` are bare, while `Schema.Key`, `Schema.Order`, `SQLDevice.SQLRedefine`, `Instructions.Redefine`, `Frontend.GetCRC32` and `Dataphoria.exe.config` are qualified - grepping an application for `Key` or `Order` is not a check.

**Terms left out deliberately because another term already finds them.** `RowRedefineNode` (inside `RedefineNode`), `ListForEachNode` and `TableForEachNode` (inside `ForEachNode`), `CustomFormDesigner` (inside `FormDesigner`), `DebugContexts` (inside `DebugContext`), `GenericDotNetCommand` (covered by the `GenericDotNet` prefix form). This is the most arguable habit in the diff: it keeps cells to the README's "three or four terms" but a reader who scans a cell for a name they hold will not see it spelled out. Three cells use the README's prefix annotation instead - `GenericDotNet` (a type-name prefix), `Icons.Data` and `Icons.DAE` (resource-name prefixes, covering the six removed toolbox bitmaps), and `ShouldCallProposables` (part of a member name, covering four members that share it).

**One cell is a single term, `BitArray`,** on the entry about posting a change through a remote cursor. The entry's reader is usually someone whose form failed to post over a network, which is not greppable, so the `nothing literal` form was considered. `BitArray` was kept because an extension that builds a value-flags array itself does contain it, and a cell with a real term beats a cell that says there is none.

**No disagreement with the first half's cells was found.** The two halves were read together; the conventions above are the first half's, extended rather than changed.

## Known gaps

- **The pages do not exist yet.** All of this is a plan recorded in `pages.tsv`; `debt-split-the-migration-notes` writes the files. Both new children are the shape `check_notes.py` accepts (`docs/migration-notes/<parent>/<child>.md`), and that ticket already says `pages.tsv` is the authority over its own list of pages, so no ticket text needed changing.
- **Word totals are the pre-split estimate.** They count each entry's raw row the way `wc -w` will count it, but a real page also carries a heading, a sentence and a table header - a few dozen words per page. Nothing here is close enough to 4,000 for that to matter except `d4-language.md`, which the README now flags.
- **Whether a cell's terms are the *right* terms is a reader's judgement**, as the README says and no script decides. The calls above are where to look; a cell changed on review needs no other edit, since `pages.tsv` keys off the `Change` cell and not the `Look for` cell.
