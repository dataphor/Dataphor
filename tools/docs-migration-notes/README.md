# docs-migration-notes — the search field and page assignment of the migration notes

The migration notes are the running record of every change an existing application, a deployment script or a custom C# extension can notice in the move from 3.1 to 4.0. [docs/migration-notes.md](../../docs/migration-notes.md) is the index; the entries are on the pages under `docs/migration-notes/`, one page per kind of thing an application contains. The record is 345 entries over 34 pages, 41,215 words when it was one file (the word count measured 2026-12-01, before the record grew; the entry and page counts 2026-12-13, read off this tool's own output), and it grows by the project's rules, which make every change that an application could notice add an entry in the same commit. Re-measure rather than quoting a word count; the entry count is the stable one.

Someone holding an application — D4 libraries, form documents, extension source, a deployment script — has to find out which of those changes touch *their* application. Reading the whole record to answer that is not a checklist, it is an investigation. So **every entry says what to search for**, in a `Look for` cell, and the answer becomes: grep the application for the terms, read the entries that matched.

These tools build and guard that field. Standard library Python 3, one file per job, no network.

## Run them

```
python tools/docs-migration-notes/check_notes.py                        # the invariants of the index and every page
python tools/docs-migration-notes/look_for_candidates.py                # the pages, with their entry counts
python tools/docs-migration-notes/look_for_candidates.py forms          # one page's candidate terms, for a new entry
python tools/docs-migration-notes/look_for_candidates.py forms --unfilled
python -m unittest discover -s tools/docs-migration-notes               # their tests
python tools/docs-migration-notes/split_record.py --revision <pre-split commit> --dry-run    # re-verify the split (see below)
```

The two checkers take `--root DIR` to read a record somewhere other than the repository root, which is what lets the tests exercise the real configuration without writing into `docs/`; `split_record.py` reads a *revision* instead and writes with `--out DIR`. The root is otherwise derived from each script's own path, so they run from any working directory and need no `.git` - except `split_record.py`, which reads through `git show`.

**The word limit is not here.** [`tools/docs-size-check`](../docs-size-check/README.md) gates every page at 4,000 words as its second checked set, run by `.github/workflows/docs.yml`; nothing in this folder counts words.

NOTE: `docs/migration-notes/devices-and-connections.md` reached exactly 4,000 of those 4,000 words on 10 December 2026 and was split on 11 December 2026, by `bug-pgsql-device-renders-dates-and-amounts-as-wrong-text`, which needed an entry on it and had no words to put one in. The PostgreSQL device's three entries moved to a child page of their own, `devices-and-connections/the-postgresql-device.md`, and the parent measured 2,726 words afterwards. The method is the one every child page under `devices-and-connections/` was made by, and the one to use on the next page that fills up: move a subject's entries onto a child page, rewrite the links inside them for the child's folder, link the child from the parent and from both indexes, and move their `pages.tsv` lines with them - re-keying any entry whose text the link rewrite changed - rather than cutting an entry down to fit. `docs/migration-notes/d4-language.md` filled up next, on 11 December 2026, and was split the same way by `bug-a-decimal-literal-with-an-exponent-fails-to-compile`, which owed it an entry and had 23 words of room: the four entries about a statement run again - the plan cache and a plan prepared with `PrepareStatement` or `PrepareExpression` - moved to `d4-language/prepared-plans-and-the-plan-cache.md`, and the parent measured 2,836 words before its new entry went on. `devices-and-connections.md` filled up a second time on 12 December 2026 and was split again by `bug-mssql-device-renders-values-as-text-the-engine-does-not`, whose entry put it 11 words over: the four entries about what a D4 operator answers when the expression holding it is pushed into a SQL device - the current-time operators, the maps that render a value as text and the maps that count its characters - moved to `devices-and-connections/operators-pushed-into-a-device.md`, leaving the parent at 2,606 words and the child at 1,590. None of the four rows held a link, so that split rewrote none and re-keyed none. `d4-language.md` filled up a second time on 13 December 2026 and was split again by `bug-the-keys-of-an-expression-cannot-be-read`, whose entry put it 69 words over: the three entries about what identifies a row - the keys a `create table ... from` copies, what an unenforced `key` clause promises, and what `KeyColumns` answers - moved to `d4-language/keys.md`, leaving the parent at 3,395 words and the child at 775. None of those three rows held a link either, so that split rewrote none and re-keyed none. `catalog-and-libraries.md` filled up on 13 December 2026 and was split by `debt-a-library-must-register-against-its-declared-requisites`, whose entry put it 47 words over: the four entries about where the catalog itself is kept - the embedded store, the SQL Server store, the PostgreSQL store, and when a transaction holds the store's write lock - moved to `catalog-and-libraries/the-catalog-store.md`, leaving the parent at 3,304 words and the child at 845. Two of those four rows held a link, each in its `What to do` cell, which the split repointed for the child's depth; neither entry's `Change` cell held one, so the key is a hash of that cell alone and no row was re-keyed. That split also moved the page's only `nothing literal` cell to the child, which `docs/migrating-to-4.0.md` names page by page. Re-measure before planning against this, per the rule above about quoting word counts.

## The `Look for` cell

Each table of the record is `| Status | Change | Look for | What to do |`. The field is third because it answers "does this touch me?", which a reader asks before "what do I do about it?".

**What goes in the cell**: the literal strings an application would contain if the change affects it, backtick-quoted and comma-separated — a D4 operator, type, class or metadata tag name, a `.d4l` attribute, a setting name, an error code, a CLR type or member name, a file or assembly name. Not a description, not a subsystem name, not prose. An error code written as a bare number in the entry is a search word and goes in as the number.

**Prefer the strings an application's *author* wrote** over the ones the product wrote: `ODBCConnection.ODBCConnection` appears in an application's D4, `System.Data.Odbc` does not.

**Keep it short.** Three or four terms is normal. The point is a grep list, not a second copy of the entry.

**A term that is a prefix rather than a whole name says so**, in the form `` `FHIR.`, `CQF.` (class-name prefixes) `` - the annotation outside the backticks, after the last term. A library that registers a dozen D4 class names under one namespace is one prefix rather than a dozen names, and the reader has to know the term is deliberately incomplete. Note that a namespace is not always the library's own name with a dot appended: the parked `FHIR.Server` library registers under `FHIRServer`, so a cell naming the prefix `FHIR.` misses it. Read `D4ClassDefinitionNameSpace` in the library's `Register.cs` rather than inferring the prefix from the library name.

**An operator's name is the term; its argument list is not.** `` `ScriptCatalog()` `` is right because that operator takes no arguments and the empty parentheses are what an application contains, but a `Script('MyOperator')` call contains no `Script()`, so that entry's term is `` `Script` ``. A cell written from the entry's own prose inherits the prose's shorthand - prose writes `Script()` for "the `Script` operator" - and a parenthesized term that no call matches is the invented-symbol failure in a different costume.

**A statement fragment is a term only in the one spelling the grammar forces.** Parts of a D4 statement are optional or variable, and a term that carries one of them misses every application that wrote the other: `attach operator F to ...` and `attach F to ...` are the same statement, because the parser takes the `operator` keyword only if it is there, and `libraries/Frontend/Documents/Register.d4` writes it both ways; an event clause is written `on change` or `on { change, validate }`, and no D4 in this tree writes `on validate` at all - every validate handler in it is `on { validate }`. So the term is the part the grammar forces, `attach` and `detach`, and the event kind is left to the entry's prose. Keyword case is the exception that needs no rule: the lexer compares a keyword with `StringComparison.Ordinal`, so the lowercase spelling is the only one.

**A form document, an alias list and an instance file spell a name in lower case.** Every one of these is written by BOP, which lowercases each element and attribute name it emits (`GetElementName` in `src/engine/Base/BOP/Persistence.cs` and the `member.Name.ToLower()` calls in `Serializer.cs`), so a `.dfd` holds `<scriptaction compilewithdebug="True">` where the C# property is `CompileWithDebug`, `Aliases.config` holds `clientconfigurationname` and `isembedded`, and `ServerConfigurations.config` holds `catalogstoreclassname`. An entry whose reader greps one of those files therefore takes the lower-case spelling; an entry whose reader greps C# takes the member's own case; where a change is about both - a form element and the control class behind it - the document spelling leads and the class name follows, as entry *A `showlinkaction` node opens its URL again* does with `` `showlinkaction`, `ShowLinkAction` ``. An attribute *value* is data and keeps its case, which is why a name/value setting read through `Settings.GetSetting` - `HelpFileName` - is a search word exactly as the code spells it.

**An entry with nothing greppable says so**, in this form:

```
nothing literal - <how to tell instead>
```

An entry saying every assembly is now version 4.0.0.0 has no string an application contains; the way to tell is that the application references a Dataphor assembly at all. Sixteen entries of the record were expected to need this form. How many actually do is a line of `check_notes.py`'s output rather than a figure to hand-count or to quote from here - and it is not the same as what a `grep -c "nothing literal"` over the pages and the index returns, which is higher: the index's maintenance paragraph and its how-to-check steps each name the form, an entry's own prose may use the phrase, and a cell that names some terms and says `nothing literal` for the rest is a grep hit that this count deliberately leaves out. Measured 2026-12-12 the script's count was 23 and the grep's 29. Read the expectation as the scale a new entry's cell should be judged against, never as a budget spent to the penny and never as a reason a cell is owed a symbol. Do not invent a plausible-looking symbol to fill a cell — a wrong search term is worse than an honest "nothing literal", because a reader who greps for it and misses concludes the change does not affect them.

`check_notes.py` reports a filled cell that holds neither a backtick nor `nothing literal` as a `form` finding. That is a prompt to look, not an error: whether a cell's terms are the *right* terms is a judgement for a reader, and no script makes it.

One mechanical cross-check helps that reader, and is **not** in `check_notes.py` because it cannot be made into a rule: list each cell's backtick-quoted terms that do not appear anywhere in the entry's own row.

```
python - <<'EOF'
import re, sys; sys.path.insert(0, 'tools/docs-migration-notes')
import check_notes as cn
entries = []
for page in cn.find_pages(cn.Path('.')):
    entries += cn.parse(cn.read_text(cn.Path('.') / page), page)[0]
for e in entries:
    row = e.change + ' ' + e.cell('What to do')
    absent = [t for t in re.findall(r'`([^`]+)`', e.look_for) if t not in row]
    if absent:
        print('%s:%d' % (e.page, e.line), absent)
EOF
```

Most hits are **correct**: a cell may name a related artifact the entry's prose never spells - the D4 operator a rebuild script contains, the descriptor extension a validate command reads, the assembly name of a deleted project. On the `Platform and deployment` section five of its six hits were that, and one needed the deleted project's `AssemblyName` read out of git history to confirm. So treat a hit as a row to read, and confirm the term exists somewhere real - the source tree, or git history for a removed one - before accepting it. It is the only cheap way to catch the failure the paragraph above warns about, an invented symbol.

## The page assignment, and `pages.tsv`

The record is split into one page per **kind of thing an application contains** — not per subsystem that changed, because the reader this record serves walks an application's artifacts. `tools/docs-migration-notes/pages.tsv` records, for each entry, the page it is on. It was written in the same pass as the `Look for` cell — one read of an entry decided both — and it survives the split as the ledger of that decision: `check_notes.py` checks that each entry is on the page its line names, which is what makes an entry quietly moved, dropped or reworded a reported error rather than a diff nobody reads.

| Column | What |
|---|---|
| `page` | the page the entry is on, repository-relative under `docs/migration-notes/` |
| `key` | the first 12 hex digits of the SHA-1 of the entry's `Change` cell |
| `first_words` | the first eight words of the `Change` cell, so a human can read the file |

The lines are ordered by page, and within a page in the page's own order. The file had a fourth column, `section`, naming the `##` heading the entry sat under in the single-file record; the split retired it, because the page column is what there now is to check an entry against.

The key is a hash rather than a position because each page is appended to: a positional key would renumber every later entry's line on each append, and an *edited* entry would silently inherit another entry's line. With a hash, an append renumbers nothing and an edit is **reported** — `entry text has changed under key …`, naming the new key. The fix is to update the key, not to re-decide the page.

**A new entry needs a line here too.** Add the row to its page, run `check_notes.py`, and copy the key from the `Look for cell is filled but no … line assigns it a page` finding into a new line. The check is what keeps the step from being forgotten.

### The declared pages

`PAGES` in `check_notes.py`, under `docs/migration-notes/`. An entry that fits none of them is a finding to raise in a handoff, not a page to add quietly; `check_notes.py` reports a page on disk that the list does not declare, and a page that neither the index nor `docs/README.md` links.

| Page | The artifacts it covers |
|---|---|
| `d4-language.md` | D4 statements, expressions and operator signatures; the D4 class names the shipped libraries register; printed and emitted D4; error codes an application's handlers test |
| `d4-transactions.md` | transactions, application transactions, isolation levels, commit and rollback; rights and object ownership |
| `d4-values.md` | what an application sees of value lifetime — binary and graphic values, lists, rows, cursors, assignment |
| `catalog-and-libraries.md` | the catalog store; `.d4l` descriptors; registering, attaching, upgrading and dropping libraries; the System library's version; library assemblies and their dependencies |
| `devices-and-connections.md` | the SQL Server, PostgreSQL and ODBC devices and connections; the ones that are parked; what reaches a back end differently |
| `forms-and-the-windows-client.md` | form documents and node behaviour, script actions, the Windows client's own behaviour, drawing at the display's real resolution |
| `extensions-engine.md` | public engine, compiler and runtime types a custom C# extension builds against |
| `extensions-catalog.md` | the catalog device session, the store abstraction, schema object identity |
| `extensions-client-and-protocol.md` | the WCF contracts and hosts, the client, the native CLI, the ADO.NET provider |
| `extensions-user-interface.md` | the controls, the Frontend client and the development environment's public surface |
| `extensions-platform.md` | assembly names, versions and strong names; .NET APIs that are gone or throw at run time; third-party package versions |
| `deployment-and-hosting.md` | the host executables and the Windows service, instance folders and settings, ports and secured connections |
| `command-line-tools.md` | the `dataphor` tool's commands and the five 3.1 executables |
| `building-from-source.md` | the repository layout, the projects and the packages |

**One entry, one page.** An entry touching two artifacts goes on the page of the artifact an application is most likely to be searched for; the root index tells a reader that a search may need more than one page's terms. Duplicating an entry onto two pages makes two things to maintain and is not done.

**The in-memory device has no page named for it.** `devices-and-connections.md` covers the back-end devices and what reaches a back end differently, and the in-memory device (`System.Temp`, class `System.MemoryDevice`) has no back end, so entries about it land on the D4 pages by what their advice is about - transaction isolation on `d4-transactions.md`, statement behaviour and cost on `d4-language.md`. That is a split, not a home: if the rest of the back-fill adds enough of them that a reader cannot find them from the index, the answer is to widen `devices-and-connections.md`'s stated scope to all devices, not to add a fifteenth page.

**A second level appears only where measurement needs one.** A page that outgrows the limit is split into a child page under a folder named after the parent, the shape `docs/architecture/` already has, and the child is recorded in `pages.tsv` and linked from both indexes like any other page. `check_notes.py` accepts `docs/migration-notes/<parent>/<child>.md` for any declared parent. Do not create a child before the parent's measured size needs one.

NOTE: a parent page does not link its own children - the nesting is on the two indexes only, and each page carries a back-link to the index instead. The condition this was first written against - that it holds while a parent has one or two children - has passed: measured 13 December 2026, `d4-language.md` has five children, `devices-and-connections.md` five and `extensions-user-interface.md` three, and no parent lists any of them. Kept anyway, for two reasons rather than the first one. Readers arrive through `docs/migration-notes.md` or `docs/README.md`, both of which already list every child under its parent, so a children line duplicates a list that exists twice over and has to be kept in step with both on every cut. And the line costs words a parent may not have: `d4-language.md` stood at exactly its 4,000-word limit when that was written, so it could not have taken one without being cut again first; it was cut again the same day and stands at 3,550. Revisit if arriving mid-record from a cross-page link becomes the common way in, or if either index stops listing children - and then in one pass over all seven parents, so the record is never half-converted. It costs the `split_record.py --out` re-verification nothing either way: that check regenerates the pages from the revision before the split and diffs them against the split commit's own trees, so an edit made to a page today cannot enter it.

**The children that exist today.** Seven pages have passed the limit so far, the first three while the section that filled it was being keyed. `d4-language.md` passed it on the second half of the `D4, catalog and libraries` section - 6,568 words over the entries then assigned to it, cells filled - so it has three children, and three entries the first half had put on the parent moved onto the first of them. `extensions-client-and-protocol.md` and `extensions-engine.md` passed it on the second half of the `Custom C# extensions` section, and each has one child. `deployment-and-hosting.md` is the first to have passed it on an ordinary append rather than on a keying pass: it stood at 3,964 words when `security-admin-password-warning` arrived with an entry, so that ticket cut the child below before adding it. `d4-language.md` is the second, and the first page to have been cut twice: it stood at 3,893 words when `bug-binary-comparison-needs-the-mssql-device` arrived with one, so that ticket cut the server-link child below - three entries, 892 words - which left the parent at 3,601 with its own entry added. `extensions-user-interface.md` is the third: it stood at 3,798 words when `bug-collection-browse-dialogs-show-no-columns` arrived with two entries of 380 words between them, so that ticket cut the resolution child below - five entries, 1,093 words - which left the parent at 3,050 with both of its entries added. `devices-and-connections.md` is the fourth, and the second page to have been cut twice: `bug-device-reconciled-length-is-not-a-character-count` cut the adopting-a-schema child from 3,803 words - two entries, 1,110 words - and `bug-pgsql-device-money-loses-precision` cut the column-types child from 3,860 - one entry, 699 words - which left the parent at 3,207 with its own entry added to the child rather than to the parent, that entry being about a column type the device declares. NOTE: that parent stands at 4,000 words, which is its whole limit (measured 2026-12-11; it was 3,870 on 2026-12-09 and `bug-mssql-device-time-renders-as-wrong-text` spent the rest), so the next entry whose subject belongs on the parent rather than on one of its children has to cut another child first. **A child is a page like any other and the first of them has now been cut too**: `devices-and-connections/adopting-an-existing-schema.md` reached 4,018 words with the entry `bug-an-excluded-column-costs-a-reconciled-table-its-key` was adding - 18 over the gate, which no amount of trimming one entry answers on a page whose entries average some 560 words - so that ticket cut the column-types-a-device-*adopts* child below, three entries and 1,854 words, which left it at 2,267 with its own entry added. The child was cut as a fourth child of `devices-and-connections.md` rather than as a child of the page it came off, because `page_is_declared` accepts one level of nesting and no more.

| Child | The entries it covers |
|---|---|
| `d4-language/printed-and-scripted-d4.md` | the D4 text the server writes out rather than runs: a stored create script, `ScriptCatalog()` and `Script` output, the emitter's spelling and its tag order. An application that compares emitted D4 as text, or that rebuilds a catalog from scripts, is the reader |
| `d4-language/defaults-checks-and-handlers.md` | a column's or a table's default, check and event handler, and what a client outside the server - a form, in practice - is told about them while it is running |
| `d4-language/tables-in-memory.md` | what a table on the in-memory device contains that the device reads differently: the order its rows are physically kept in, the indexes it keeps for the table's keys and its declared `order` clauses, and what a statement that narrows or searches such a table costs. The reader is someone holding D4 that declares a table in memory, and the parent keeps what a statement *means* |
| `d4-language/server-links.md` | what a `create server` statement and the sessions that use it contain: the connection a session holds to another Dataphor server, the link's own settings and its link users, and what a statement does when that connection has died or the link has been changed under it |
| `extensions-client-and-protocol/client-and-provider.md` | what a program that *connects* to a server contains: the client classes and their channels (`ClientServer`, `ServiceClient`, `ChannelHolder`), the keep-alive, the alias list, the native CLI client, the data-access client and the ADO.NET provider |
| `extensions-engine/value-ownership.md` | who owns a value a plan node is handed or hands back: the const-operand rule, stack-slot ownership and scope exit, list and row elements, and the members added and removed with them |
| `extensions-user-interface/resolution-and-dots.md` | what a program of this product draws at the display's own resolution rather than at 96 dots per inch, and the public members whose sizes moved with it: the development environment and the design-time dialogs its property grid opens, the control library's settable sizes, and the drawing engine behind the query analyzer's plan diagram. The reader is someone holding a custom C# control, form node or designer that computes a size in dots |
| `extensions-user-interface/menus-and-toolbars.md` | the Windows Forms menu, toolbar and status bar classes that compile on .NET 10 and throw when constructed, what replaced them across the controls and the development environment, and the public members whose types changed with them. The reader is someone holding a custom C# control, object-tree node or form node that builds or overrides a pop-up menu |
| `extensions-user-interface/design-time-dialogs.md` | the dialogs the development environment's property grid opens over a derived form's definitions - an adorn's column expressions, a table's constraints, its orders and its keys - and the two metadata editors behind the tag list: whether one opens at all, what it shows in its list, and which keys it answers. The reader is someone holding a custom C# extension that derives from one of those forms, opens one, or registers an editor that does |
| `deployment-and-hosting/installing-and-the-service.md` | what an installation and a Windows service registration contain: where the installer puts the product and what it records, the firewall rule and the event-log source it creates, and how the service is registered, started and removed - by the installer, by the service executable's own switches, by the `dataphor` tool or by the configuration utility. The reader is someone holding an installation or a deployment script, and the parent keeps what a *running* server contains |
| `forms-and-the-windows-client/saving-in-the-designer.md` | what a *Save* in the form designer writes into a document: the elements and attributes the session could not read and used to drop, and the state a running form holds that used to be written out as though an author had chosen it. The reader is someone holding form documents that have been saved from the designer, or from the **Design** command on a running form, and the parent keeps what a form document *means* when the client reads it |
| `devices-and-connections/adopting-an-existing-schema.md` | what a SQL Server or PostgreSQL device makes of a table it did not create: which columns reach the table variable, as what D4 type, and with what declared length. The reader is someone pointing a device at a schema that is already there rather than letting Dataphor create one |
| `devices-and-connections/column-types-a-device-declares.md` | the column type each device declares when it *creates* a table, and what a table a deployment already has needs as a result: the type an existing column has to be altered to, and whether the old one fails loudly or quietly until it is. The reader is someone holding a schema Dataphor created, and the parent keeps what reaches a back end differently |
| `devices-and-connections/column-types-a-device-adopts.md` | which column types of a table a device did *not* create reach the table variable it builds, and as what D4 type: the types one device or the other newly takes, and the ones it leaves out and why. The reader is someone pointing a device at a schema that is already there and asking whether a particular column will arrive at all |

**The two `Custom C# extensions` splits cut by side of the wire, and by subject.** `extensions-client-and-protocol.md` holds what a program that *hosts* a server contains - the host classes, the WCF service classes, the binding hooks, service control, and the server-side connection and session surface - and the child holds the client side; nine entries the first half had put on the parent moved onto the child, because a cut that left `ClientServer.Start()` on one page and `ClientServer.Open()` on another would not be one. `extensions-engine.md` keeps the engine surface an extension builds against generally, and the child takes the value-ownership rules, which arrived as one set of changes and are read as one.

**`extensions-user-interface.md` has been cut three times, and `d4-language.md` is the page to watch now.** `bug-grid-column-clips-its-last-character` left it at 3,977 words - 23 short of the limit, which no entry fits in - so `debt-split-the-user-interface-migration-notes-page` cut the menu-and-toolbar child below, eight entries and 859 words, and left the parent at 3,118. That is the first cut made for headroom alone rather than inside the ticket that was adding an entry, and the 882 words it bought are about six entries of that page's average size, which is why the page wanted a third child six entries later: `bug-tag-and-metadata-dialogs-ignore-enter-and-escape` found it at 3,889 words on 13 December 2026 with an entry of some 330 words to add, and cut the design-time-dialogs child below - the three entries about the dialogs a property grid opens, 504 words - which left the parent at 3,385 and the child at 907 with the new entry on it. None of the three moved rows held a link, so that cut rewrote none and re-keyed none. `d4-language.md` is also the first page to have been cut three times, and the first whose cut was made to hold the entry being added rather than to make room beside it: `bug-memory-device-offers-an-index-it-does-not-keep` found it at 4,000 words - its whole limit, so no entry fitted - and cut the tables-in-memory child below, which took the page's two existing entries about the in-memory device, 450 words, and carries the new one as its third, leaving the parent at 3,550 and the child at 962. One of the two moved rows held a link into `docs/`, which the cut repointed for the child's depth and re-keyed. Six pages have been cut on an ordinary append so far: `d4-language.md` by `bug-binary-comparison-needs-the-mssql-device`, `deployment-and-hosting.md` by `security-admin-password-warning`, `extensions-user-interface.md` by `bug-collection-browse-dialogs-show-no-columns`, `forms-and-the-windows-client.md` by `bug-grid-column-clips-its-last-character`, which cut the designer-save child below before adding its own entry - three entries, 1,036 words - and left the parent at 3,238, `catalog-and-libraries.md` by `debt-a-library-must-register-against-its-declared-requisites`, and `devices-and-connections.md` twice, as the paragraph above records. Measured 2026-12-08 after the money cut, the pages nearest the limit are `d4-language.md` at 3,963 words - 37 short of the limit, which no entry fits in, so the next ticket with an entry for it has to cut first - then `catalog-and-libraries.md` at 3,618, `extensions-user-interface.md` at 3,448, `forms-and-the-windows-client.md` at 3,238, `d4-transactions.md` at 3,208 and `devices-and-connections.md` at 3,207, with the child `extensions-engine/value-ownership.md` at 3,422 - a child being a page like any other, and splittable again under its parent's folder. Nothing is over the limit. The record only grows, so the next appends are what will push a page over: an entry about a D4 class name a removed extension type was registered under belongs to `d4-language.md` however the entry is worded, which is how the second half of the `Custom C# extensions` section came to add the removed `redefine` plan nodes to it. When a page passes the limit the answer is another child, not a reassignment of entries that already belong there - and the cut is made *before* the append that would break the gate, as `security-admin-password-warning` and `bug-binary-comparison-needs-the-mssql-device` both had to. `check_notes.py` prints every page's running total and `python tools/docs-size-check/check_size.py --limit 0` every page's word count, so take the numbers from a run rather than from this file.

## The limit, and why it is not 1,500

The architecture pages are capped at 1,500 words by [`tools/docs-size-check`](../docs-size-check/README.md). **The record's pages have their own limit of 4,000 words**, the `migration notes` set's limit in that tool's `CHECKED`. This file is where the number is reasoned out; that tool enforces it.

The reasoning behind 1,500 does not transfer. The architecture pages are prose a reader navigates; this is a lookup table a reader greps. At roughly 40,000 words a 1,500-word cap forces about twenty-seven leaf pages, and since the artifact taxonomy above has fourteen members the extra splits would have to be made **by subsystem** — the producer's taxonomy that this record's whole criterion rejects. It would also multiply the one failure mode that hurts a later reader most: an entry filed on the wrong page when it lands. "Which artifact did I change" is a question a landing agent answers correctly against fourteen artifact-named pages; it is not one it answers correctly against twenty-seven subsystem-named ones.

4,000 words is about 5,300 tokens, so a page stays cheap to read whole in order to use one entry, and it leaves today's content at eighteen pages averaging about 2,350 words, room to grow by roughly half again on the average page - though the two fullest are within 450 words of the cap and are the ones that split first. If a dozen pages later proves too coarse, **lowering** this limit splits them further without moving anything else, because the taxonomy is unchanged and only leaf boundaries move. Climbing back out of twenty-seven subsystem pages is the expensive direction, which is why this is the way round to start.

The response to a page over its limit is the architecture set's: **split it. Do not raise the limit, and do not add an exception.**

**One tool counts the words, and it is not this one.** Before the split `check_notes.py` predicted each page's total from the entries assigned to it, because the pages were a plan rather than files. They are files now, so `check_size.py` measures them directly and `check_notes.py` counts entries only: two tools printing two word counts for the same page is a way to be wrong twice. `python tools/docs-size-check/check_size.py --limit 0` prints every page with its count, which is how to see what each page has left.

## What `check_notes.py` reports

It exits 1 on anything that would silently break the record, and 0 otherwise.

| Finding | Error? | What it means |
|---|---|---|
| `pipe` | yes | a bare pipe inside a code span of a row (see below) |
| `cells` | yes | a row whose cell count differs from its table's own header row |
| `header` | yes | a table's header is not `Status / Change / Look for / What to do` |
| `duplicate` | yes | two entries whose `Change` text is identical, and so whose keys are |
| `unkeyed` | yes | an entry whose cell is filled but which no `pages.tsv` line assigns a page |
| `changed` | yes | a `pages.tsv` key whose entry text has since been edited, or whose entry is on another page |
| `stray` | yes | a `pages.tsv` key that matches no entry of the record |
| `malformed` | yes | a `pages.tsv` line that is not three tab-separated fields, or a duplicate key |
| `page` | yes | a `page` value that is not a declared page or a child of one |
| `unreadable` | yes | the index, `docs/README.md`, a page or `pages.tsv` is missing, or is not valid UTF-8 |
| `unfilled` | yes | an entry that landed with no `Look for` cell |
| `index` | yes | a table row on the index, where entries do not belong |
| `unlinked` | yes | a page the index does not link |
| `unlisted` | yes | a page `docs/README.md` does not link |
| `empty` | yes | no pages at all under `docs/migration-notes/` |
| `form` | no | a filled cell that is neither backtick-quoted terms nor the `nothing literal` form |

**An empty `Look for` cell is an error now.** It was a report while the back-fill ran, because the list of them was how each back-fill ticket found its work. All 247 entries are filled, so an empty cell is a new entry that skipped the project's rule — an entry no `grep` of an application will ever find, which is the whole point of the column. An entry with an empty cell is also not expected in `pages.tsv` — one read decides both — so a missing assignment is only an error for an entry whose cell is filled.

**`unlinked` and `unlisted` are the checks the link check cannot make.** It reports a link that points at nothing and says nothing about a page that nothing points at, which is how a page drops out of a reader's pass over an application: they pick pages off the index, so a page the index does not name does not exist to them.

**An entry refers to another entry by name, never by position.** `the entry below` and `see the next section` named something a reader could follow while the record was one file; across pages they name nothing. So name the target - a symbol, a setting, an error code - and link the page holding it where that is another page. The split rewrote the thirteen references that broke this way and left the positional ones whose target is on the same page, where order is preserved and `above` still means above.

### The pipe rule, which is the one that bites

GitHub splits a table row on its pipes **before** it parses the inline markup, so a pipe inside a code span still ends the cell: the span renders in pieces and the row grows a column. Two entries of the record shipped that way, in `` `--logging on|off` `` and `` `\o text|json` ``, and nothing caught them — the link check does not read tables and the size check only counts words. Write the pipe as `` `\|` `` and the table parser puts it back inside the span.

Everything here therefore counts cells by **unescaped** pipes only. Five rows of the record need the escape, and a split on every pipe would find phantom cells in exactly the rows that are hardest to check by eye.

## Re-verifying the split

`split_record.py` is the one-shot that turned the single-file record into these pages, kept so that the move can be checked rather than taken on trust. `--dry-run` reads the record and `pages.tsv` at a revision, applies the split, and proves that the multiset of rows written out equals the multiset of the record's rows with two declared transforms applied: a relative link repointed for the page's depth under `docs/`, and a cross-reference the split broke rewritten. It fails rather than guessing if any of its thirteen rewrites does not match exactly once, or if a row's page has moved.

**`--revision` has no default, and the revision has to be the commit before the split.** That is the last one where `docs/migration-notes.md` is the record rather than the index and where `pages.tsv` still has the `section` column this script reads; pointed at anything later it stops on the field count.

So to check that nothing was lost or reworded in the move, regenerate the pages from that commit and diff them against what the split commit landed. **Diff against that commit's trees, not against today's pages.** The record only grows, so every entry and child page added since the split shows up against the working tree as a difference the split did not make - the split commit's `pages.tsv` names 243 entries on 18 pages and today's names 278 on 23, which is why this is spelled out rather than left to `docs/`.

```
SPLIT=$(git log --grep='ticket(implement): debt-split-the-migration-notes' -1 --format=%H)
python tools/docs-migration-notes/split_record.py --revision "$SPLIT^" --out <scratch>/generated
mkdir -p <scratch>/landed
git archive "$SPLIT" docs/migration-notes tools/docs-migration-notes/pages.tsv | tar -x -C <scratch>/landed
diff -r <scratch>/generated/docs/migration-notes <scratch>/landed/docs/migration-notes
diff <scratch>/generated/tools/docs-migration-notes/pages.tsv <scratch>/landed/tools/docs-migration-notes/pages.tsv
```

An empty diff from both is the proof, and both were empty when this was last run, on 2026-12-08. `--out` writes `pages.tsv` below that folder too, so the real one is left alone.

## CI

`check_notes.py` runs in `.github/workflows/docs.yml`, in its *Migration notes* step, on every push and pull request that touches `docs/`, this tool or the workflow itself. These tests run in `.github/workflows/hygiene.yml`, in its *Tool unit tests* step, which finds every `tools/*/test_*.py` rather than naming any tool, so this folder needs no workflow edit of its own. Running `python tools/docs-migration-notes/check_notes.py` after editing a page is still the fast way to see a failure, but nothing depends on anybody remembering to. The *word limit* over these pages is gated too, by `tools/docs-size-check` in that same documentation workflow.
