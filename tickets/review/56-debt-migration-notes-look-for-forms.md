description: Review the search-words field that was filled in for the entries about forms and the Windows client in the list of changes existing applications will notice, and the pages each one was assigned to. This completed the field for every entry in the record.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
----
## What landed

The `## Forms and the Windows client` section of `docs/migration-notes.md` is complete, and with it the whole record: **all 243 entries now carry a `Look for` cell and a page assignment**, this ticket filling the last **37** (record lines 221-257, the versioned settings folders through the order and key definition editors). Each of the 37 gained a line in `tools/docs-migration-notes/pages.tsv`. That is the state `debt-split-the-migration-notes` was waiting for.

Three things beyond filling cells, each a judgement to push on:

- **No page needed a child.** The ticket predicted `forms-and-the-windows-client.md` would pass the 4,000-word limit and be split at the high-resolution block into `forms-and-the-windows-client/high-resolution.md`. It did not: the page measures **2,352 words in 13 entries**, because most of the high-resolution entries are about the development environment or a control class and went to `extensions-user-interface.md` instead, as the ticket's own edge-case note directed. No child page was created and none is recorded in `pages.tsv`.
- **A new convention paragraph in the tool's README**: names in a form document, an alias list or an instance file are lower case, because BOP lowercases every element and attribute name it writes. Ten of this section's terms are the lower-case spelling of a C# member, which is the single biggest reason a reviewer running the cross-check below will see rows.
- **Four README paragraphs were brought up to date** now that the back-fill is over - the record's measured size, the `nothing literal` count, which page wants the next child, and the sentence that said `pending` is how a back-fill ticket finds its work.

Nothing else in the tree changed. No code, no tests, no D4.

## Numbers from the run

`python tools/docs-migration-notes/check_notes.py`: **243 entries, 243 filled, 0 to fill, 0 errors**. No `pending` finding, no `form` finding, no `over` finding, anywhere in the record.

Where this section's 37 entries went, and each page's total afterwards (limit 4,000):

| Page | This section | Entries | Words |
|---|---|---|---|
| `extensions-user-interface.md` | 15 | 26 | 3,513 |
| `forms-and-the-windows-client.md` (first entries on it) | 13 | 13 | 2,352 |
| `deployment-and-hosting.md` | 8 | 26 | 2,926 |
| `extensions-platform.md` | 1 | 15 | 997 |

Every page of the record, after this ticket:

| Page | Entries | Words |
|---|---|---|
| `d4-language.md` | 17 | 3,541 |
| `extensions-user-interface.md` | 26 | 3,513 |
| `deployment-and-hosting.md` | 26 | 2,926 |
| `d4-transactions.md` | 16 | 2,905 |
| `extensions-engine/value-ownership.md` | 11 | 2,886 |
| `extensions-client-and-protocol.md` | 19 | 2,669 |
| `extensions-catalog.md` | 14 | 2,502 |
| `extensions-client-and-protocol/client-and-provider.md` | 17 | 2,458 |
| `catalog-and-libraries.md` | 12 | 2,407 |
| `forms-and-the-windows-client.md` | 13 | 2,352 |
| `command-line-tools.md` | 7 | 2,189 |
| `d4-language/defaults-checks-and-handlers.md` | 6 | 1,824 |
| `d4-language/printed-and-scripted-d4.md` | 7 | 1,721 |
| `devices-and-connections.md` | 9 | 1,667 |
| `building-from-source.md` | 11 | 1,509 |
| `d4-values.md` | 6 | 1,411 |
| `extensions-engine.md` | 11 | 1,406 |
| `extensions-platform.md` | 15 | 997 |

Eighteen pages - the fourteen declared parents and four children - and the entry counts sum to 243.

**Sixteen cells use the `nothing literal` form across the whole record**, which is the tool's own count line. Two of them are this section's: the Windows client needing the ASP.NET Core shared runtime, and the development environment's icons, panes and tree indentation following the display's resolution - neither puts a string in anybody's application. (`grep -c "nothing literal" docs/migration-notes.md` returns 17; the extra hit is the record's own paragraph naming the form.)

**Every entry fitted a declared page**; the fourteen-page set needed no fifteenth member and no new child.

## How to check it, in the order that finds the most

Run from the repository root. Nothing here needs the test suite; the diff is three text files.

- `python tools/docs-migration-notes/check_notes.py` - expect `243 entries, 243 filled, 0 to fill, 0 errors` and the per-page totals above, with **no per-entry finding printed at all**. That silence is the whole point of the ticket: before it, the same command printed 37 `pending` lines.
- `python tools/docs-migration-notes/check_notes.py --section "Forms and the Windows client"` - same, narrowed.
- **The invented-symbol cross-check**, the one thing no script does for you. The snippet is in `tools/docs-migration-notes/README.md` under "The `Look for` cell". It reports **ten rows** for this section, every one of them deliberate; they are itemised under "Terms that are not in their own row" below, with where each was confirmed. A reviewer's job on this list is to disbelieve it row by row.
- `python -m unittest discover -s tools/docs-migration-notes` - 7 tests, OK. Unchanged by this ticket; run because the README it documents changed.
- `python tools/docs-link-check/check_links.py docs` - `521 files scanned, 3876 links checked, 0 errors`. `python tools/docs-size-check/check_size.py` - `23 files checked, 0 over the limit`. Neither changed; the record and this README are in neither checked set yet (the record's gate arrives with the split).
- `git diff --stat` - three files, 80 insertions and 41 deletions. `docs/migration-notes.md` shows **37 modified lines and nothing else**, which is the proof that no existing cell and no `Change` cell was touched; a touched `Change` cell would also have shown up as a `changed` error from `check_notes.py`.
- `git ls-files --eol` still reports `i/lf w/crlf` for `docs/migration-notes.md` and `i/lf w/lf` for the two files under `tools/`, and none has a byte-order mark. The "LF will be replaced by CRLF" warnings on the two `tools/` files are pre-existing and were there before this ticket.
- `dotnet build Dataphor.slnx` was run anyway, as the project rule asks: clean, 0 errors, 204 pre-existing warnings. **No test was added or run.** The diff is documentation text plus a data file whose invariants `check_notes.py` and its seven unit tests already enforce; there is no new branching logic to pin, and a test asserting "the cells are filled" would restate the check script.

## The calls worth arguing with

**Fifteen of the 37 went to `extensions-user-interface.md`, not to the forms page.** The ticket's edge cases asked for exactly this twice over - the control and Frontend classes an extension subclasses, and the entries that are about the development environment rather than about anybody's application - and it is why the predicted high-resolution split did not happen. The entries moved off the forms page this way: the two menu-control type changes, `BuildContextMenu` widening, the context-menu disposal, the two "subclass in another assembly" fixes (`DBFile` and `BaseForm`), the new `ScriptCompiler` and `ScriptAction.ComposeSource`, the `Frame.Filter` editor, the two control members now in display dots, and the six development-environment entries (Help and About, drawing at the display's real resolution, the design-time dialogs, the icons and panes, the plan diagram, the order and key definition editors). The argument against: a reader holding only form documents who wants to know what the high-resolution switch did to their forms now reads one entry on the forms page (*A fixed number of dots in a form document*) and has to be told by the index that the rest is on a page named for extensions. The argument for, which won: that reader is not affected by any of the fifteen, and sending them through 2,000 words of Dataphoria internals to find out is worse.

**`forms-and-the-windows-client.md` has no child, against the ticket's expectation.** Measured 2,352 words. The README's rule is explicit - do not create a child before the parent's measured total needs one - so none was created. If a reviewer prefers the block split anyway on readability grounds, it is a `pages.tsv` edit and a line in the split ticket, nothing more.

**`extensions-user-interface.md` is now the page to watch, alongside `d4-language.md`.** 3,513 and 3,541 words, 487 and 459 short of the limit. The README now names both. Nothing is over, so nothing was split.

**The removed code-access-security attributes went to `extensions-platform.md`, not to `extensions-user-interface.md`.** The entry is about two assembly-level attributes in `Alphora.Dataphor.Frontend.Client.Windows`, which argues for the user-interface page; it was filed on the platform page because its subject is a .NET feature that no longer exists and its reader is an extension carrying CAS attributes of its own, which is that page's stated scope. The cell names `SecurityPermissionAttribute` and `UIPermissionAttribute` either way.

**`WindowsClient.exe`'s deleted `app.config` went to the forms page, not to `deployment-and-hosting.md`.** This follows the precedent the previous ticket set for the development environment's deleted `app.config`, which went with the development environment rather than with the deployment page: the subject is that program's own configuration. The counter-argument is the stronger one here than it was there, because the entry's only reader is a deployment that shipped an edited `WindowsClient.exe.config`. One entry, one page, and the cell names the file.

**The in-process alias entries split between the forms page and the deployment page.** The alias that starts a server with network endpoints (now working again) and the ASP.NET Core shared-runtime requirement both went to `deployment-and-hosting.md`, as did the `ClientConfigurationName` alias setting - the ticket's edge case says an alias entry goes where its artifact is, and an alias lives in `Aliases.config`, a deployment file. Note that the related entry from the previous section (error 121137, the host factory a custom application must install) is on `extensions-client-and-protocol.md`, because its reader writes C#. Three closely related facts on two pages is the cost of "one entry, one page".

**Form-document element names lead, class names follow.** `showlinkaction` before `ShowLinkAction`; `file` before `DBFile`; `tree` before `DBTreeView`. Two of those cells carry a parenthesised note saying the first term is the element name, because `file` and `tree` are unusable as grep terms without it. The alternative considered was dropping the generic element names and naming only the control class, which would have missed every reader who holds documents and no C#.

**The fixed-dots entry's cell names six document attributes, with `margin` as a prefix.** The ticket said this cell should name the attributes a form carries a fixed size in. It names `margin` (annotated as the prefix for the four margin attributes), `imagewidth`, `imageheight`, `pixelwidth`, `pixelheight` and `maxrowheight`. Six terms is past the README's "three or four is normal"; the entry affects every form that sets a size, and a reader who cannot grep for their own attribute gets nothing from a shorter cell. The theme image margins (`TopMargin` and friends on `ImageAlignmentTheme`) were left out as a C# surface the entry's own prose already spells.

**The order chooser entry's cell is `200127`, `Derive`, `OrderBrowse`.** `Derive` is broad on purpose: the defect hit every derived browse with a visible order column, so "does your application derive forms" *is* the question. `OrderBrowse` is the page type name, confirmed in `libraries/Frontend/Source/Derivation/Derivation.cs` and `libraries/Frontend/Documents/Register.d4`, for an application that names the page type itself.

**The detail-source entry's cell carries an error-message fragment, `Stack index out of range`.** An application contains `.Insert()` and `scriptaction`, not the message; the fragment is there for an author who hit the failure and remembers it, which follows the `database is locked` and `Invalid session handle` cells of earlier sections. Arguable, and cheap to drop.

**Two cells are a single term** - `DAEConfigUtil.exe` on the tray utility's menu rebuild, and `DisplayScale.Factor` on the development environment drawing at the display's real resolution. Both were weighed against `nothing literal` and kept, on the same reasoning the previous ticket used for `BitArray`: a real term beats a cell that says there is none.

**No disagreement with the four earlier sections' cells was found.** The conventions here are theirs, extended with the lower-case rule.

## Terms that are not in their own row

The cross-check's ten rows, and where each term was confirmed. None is an invented symbol.

| Line | Terms | Confirmed |
|---|---|---|
| 221 | `Alphora\Dataphor\3.1` | `BuildAppPath` in `src/engine/Base.Windows/PathUtility.cs` builds `<root>\Alphora\Dataphor\<major>.<minor>\`; the row writes the tail as `…\3.1\` |
| 223 | `clientconfigurationname`, `Aliases.config` | property `ClientConfigurationName` in `src/client/DAE.Client/Alias.cs`, written lower case by BOP; `AliasManager` writes `Aliases.config` through `BOP.Serializer` |
| 224 | `Derive`, `OrderBrowse` | `DerivationUtility.OrderBrowse` in `libraries/Frontend/Source/Derivation/Derivation.cs`, registered in `libraries/Frontend/Documents/Register.d4`; `Derive` is the Frontend operator a `.dfdx` ancestor expression calls |
| 231 | `scriptaction`, `compilewithdebug` | node type `scriptaction` in `libraries/Frontend/Documents/Windows.NodeTypes.dnt`; property `CompileWithDebug` in `src/client/Frontend.Client/ScriptAction.cs`, lower case in a document |
| 232, 246, 247 | `scriptaction` | same node type table; `samples/Sample.ScriptAction/Documents/BCLAccess.dfd` holds a real `<scriptaction …>` element |
| 239 | `inprocessalias`, `isembedded`, `Aliases.config` | `InProcessAlias.IsEmbedded` in `src/client/DAE.Client/Alias.cs`, lower case in the file; it carries no `[DefaultValue]`, so BOP writes it for a cleared box as well as a set one |
| 243, 245 | `DAEConfigUtil.exe` | the executable the other entries of this section name; also in the cells of entries 11 and 271 |
| 245 | `catalogstoreclassname` | `ServerConfiguration.CatalogStoreClassName` in `src/engine/Server/Server/ServerConfiguration.cs`; the spelling three earlier cells already use |
| 246 | `.Insert()` | `samples/Sample.DetailAdd/Documents/DetailBrowse.dfdx` contains `Main.Insert();` inside its script action |

## Known gaps

- **The pages still do not exist.** All of this is a plan in `pages.tsv`; `debt-split-the-migration-notes` writes the files. What that ticket should know: every entry is now keyed and assigned, no page is over the limit, the children are the four the README's table lists and no more, and `forms-and-the-windows-client.md` is a page it creates from scratch rather than one it carves out.
- **Word totals are the pre-split estimate**, counting each row the way `wc -w` will. A real page also carries a heading, a sentence and a table header - a few dozen words. The two pages near the cap are named above.
- **The lower-case rule was derived from the serializer, not from a checked-in file.** `Aliases.config` and `ServerConfigurations.config` are machine-local and not in the tree, so `clientconfigurationname`, `isembedded` and `catalogstoreclassname` were confirmed from `GetElementName` in `src/engine/Base/BOP/Persistence.cs` and the `member.Name.ToLower()` calls in `Serializer.cs` plus the lower-case attributes of the `.dfd` files that *are* in the tree. A reviewer with one of those files on a machine could confirm it directly in a second.
- **Whether a cell's terms are the *right* terms is a reader's judgement**, as the README says and no script decides. A cell changed on review needs no other edit: `pages.tsv` keys off the `Change` cell, not the `Look for` cell.
