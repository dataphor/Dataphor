description: Review the search-words field just filled in for the last 34 entries about the D4 language, the catalog and libraries in the list of changes existing applications will notice, the page each was assigned to, and the split of one over-full page into two children.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
difficulty: medium
----
## What landed

The `Look for` cell of the **remaining 34 entries** of the `## D4, catalog and libraries` section of `docs/migration-notes.md` (lines 87-120 as they now stand), a `pages.tsv` line for each, and - because the parent page went over the 4,000-word limit - two child pages of `d4-language.md`, with three of the first half's entries moved onto one of them.

```
docs/migration-notes.md              34 +  34 -   (one line per row, the third cell only)
tools/docs-migration-notes/pages.tsv 37 +   3 -   (34 new lines, 3 reassigned)
tools/docs-migration-notes/README.md  7 +   0 -   (the two children and what each covers)
```

No `Change` or `What to do` cell was edited, no cell of the first half was revisited, no new file, no code.

Counts: **34 cells filled, none of them using the `nothing literal - …` form.** The section is now complete: 69 of 69. **No entry fitted none of the declared pages** - nothing needs to be added to `PAGES`.

## The page split, which is the largest call in this ticket

With these 34 added, `d4-language.md` measured **6,568 words** - 64% over the limit. Per `tools/docs-migration-notes/README.md` it was split rather than excepted, into the parent and two children:

| Page | Entries | Words | What it covers |
|---|---|---|---|
| `d4-language.md` | 15 | 3014 | the rest: statements, operators, error codes, the parked libraries' class prefixes |
| `d4-language/printed-and-scripted-d4.md` | 7 | 1721 | the D4 text the server writes out rather than runs - a stored create script, `Script`/`ScriptCatalog()` output, the emitter's spelling and tag order |
| `d4-language/defaults-checks-and-handlers.md` | 6 | 1833 | a column's or a table's default, check and event handler, and what a client outside the server is told about them while it is running |

**Three entries of the first half moved**, from the parent onto `printed-and-scripted-d4.md`: the operator source text entry (line 68), the `D4TextEmitter` re-parse entry (line 80) and the printed-tag-order entry (line 82). They are the printed-D4 entries the first half had, and leaving them on the parent would have made a child page that excludes its own kin. This is the one place where this ticket touched the first half's work; no `Look for` cell of theirs was changed, only the `page` column.

The README gained a short table naming the two children, so the split ticket and the next back-fill ticket inherit the boundary rather than re-deciding it.

## Page distribution of the 34

| Page | Entries from this half |
|---|---|
| `d4-language.md` | 9 - JSON depth limit, `Dynamic` rendering, `alter constraint` with no tags, the repeated `alter class`, the plan cache nine, `StopProcess` after `ExecuteAsync`, `iRedefine` removed, `PrepareStatement` recompiling, `System.Error` readable |
| `d4-transactions.md` | 7 - the dead server link, the remote snapshot, isolation level reaching a back end, the two half-committed-commit entries, the rolled-back device class setting, the rolled-back session operator |
| `d4-language/defaults-checks-and-handlers.md` | 6 - the rolled-back column default, `create constraint` raising the summary, the type change reaching a form, the validate row order, attaching a handler, the already-open form |
| `d4-values.md` | 5 - the `var` parameter write-back, the `const` decision, writing through a representation, the copy that followed its original, the list of streamed values |
| `d4-language/printed-and-scripted-d4.md` | 4 - printed parentheses, create-statement tags, view tags, `Script` on a type with no specials |
| `catalog-and-libraries.md` | 3 - `DropLibrary` in a transaction, `Frontend.ClientTypes`, `AttachLibrary` |

## Per-page word totals after this half

`check_notes.py`, limit 4,000: `building-from-source.md` 1509 (11), `catalog-and-libraries.md` 2407 (12), `command-line-tools.md` 2189 (7), `d4-language.md` 3014 (15), `d4-language/defaults-checks-and-handlers.md` 1833 (6), `d4-language/printed-and-scripted-d4.md` 1721 (7), `d4-transactions.md` 3305 (17), `d4-values.md` 1411 (6), `deployment-and-hosting.md` 1916 (16), `devices-and-connections.md` 1667 (9), `extensions-client-and-protocol.md` 702 (4), `extensions-engine.md` 302 (1), `extensions-platform.md` 175 (5). **Nothing is over.**

**`d4-transactions.md` at 3305 words (83% of the limit) is now the fullest page in the record** and the one to watch. Nothing in the two remaining sections is obviously a transaction entry, so it will probably finish the back-fill where it is - but it has under 700 words of headroom, so one long transaction entry added later tips it over. Parked as a note here rather than as a ticket: the split ticket measures every page before it writes any file, and that is the right moment to decide.

## Checks run

- `python tools/docs-migration-notes/check_notes.py` - **0 errors**, 0 cells left in this section, every entry keyed and on a declared page or a declared page's child, and **no `form` or `over` finding**. No `changed` finding, which is the mechanical proof that no existing `Change` cell was edited.
- The README's cross-check snippet - 13 of the 34 rows name a term the row itself does not contain. Every one was confirmed against the tree or git history before it was written; the list is below.
- `python -m unittest discover -s tools/docs-migration-notes` - 7 tests, OK.
- `python tools/docs-link-check/check_links.py docs` - 521 files, 3876 links, 0 errors (unchanged).
- `python tools/docs-size-check/check_size.py` - 23 files, 0 over the limit (unchanged; neither the record nor the tool README is in that set).
- `dotnet build Dataphor.slnx` - 0 errors, 204 warnings, all pre-existing. No C# changed; run only because the project rule asks for a build every stage.
- No .NET tests were run and none were added: the change is one Markdown table column, one data file and seven lines of tool documentation, with no behaviour to characterize. The tool's own unittests cover the scripts and pass.
- `git diff --numstat` confirms 34/34 on the record and 37/3 on `pages.tsv`; the record is still CRLF with no byte-order mark, and `pages.tsv` and the README are still LF. (Git warns that their LF will become CRLF the next time it touches them; that is those files' pre-existing state, not something this ticket introduced.)

## What a reviewer should actually check

The scripts cannot judge whether a cell holds the *right* terms or whether an entry is on the *right* page. The split above is the first thing to weigh; these are the rest.

**Terms confirmed out of the tree or git history, not out of the entry's prose.** The cross-check lists 13 rows. Each term below was read somewhere real first:

- **Line 112, `iRedefine`: the ticket's own class names were wrong.** The ticket asks for `SQLDevice.SQLRedefineNode`; the string the removed D4 actually carried is **`SQLDevice.SQLRedefine`**, read out of commit `df1b9609`'s deleted lines in `libraries/MSSQLDevice/Source/SystemCatalog.d4` and `libraries/PGSQLDevice/Source/SystemCatalog.d4`. The cell names the real one. `RedefineNode` is written as a bare suffix on purpose: it matches both `System.RedefineNode` and `System.RowRedefineNode`, which that commit removed from `src/engine/DAE/Schema/SystemCatalog.d4`, in one grep. A reviewer who wants the two full names spelled out instead should say so - it is the only cell in the half that uses a suffix rather than a whole name or a declared prefix.
- `attach operator` and `detach operator` (lines 93, 101, 103, 104) - observed in `libraries/Frontend/Documents/Register.d4:315` and `libraries/Security/Documents/Security.d4:455`. The event spellings `on change`, `on validate` and `on default` are the parser's own (`src/engine/DAE/Language.D4/Parser.cs:7965-7967`); only `on change` appears in a shipped library, but all three are real syntax an application can contain.
- `BeginTransaction`, `CommitTransaction`, `RollbackTransaction` (lines 89, 91, 92, 93) - the three operators the parser rewrites a `try … commit;` block into (`Parser.cs:4123,4143,4152`), and `BeginTransaction();` is written literally in `libraries/Frontend/Upgrades/Upgrade.2.0.8.d4:130`. The bare keyword `commit` is in the cells of 92 and 93 beside them, because a D4 script contains the keyword and not the operator name.
- `SetDefaultIsolationLevel` (line 91) - `src/engine/DAE/Runtime.Instructions/SystemNodes.cs:2065`, called with `"Browse"`/`"Isolated"` in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Transaction.Isolation.Run.d4:22`. This follows the convention the first half settled on its entry 20, which took `BeginTransaction("Browse")` back out for being a plausible-looking literal that no D4 in the tree writes.
- `create server` (line 89) - `tests/libraries/TestFramework.Coverage.Scripts/Documents/ServerLink.d4:8`.
- `alter view` (line 98) - `Parser.cs:6282`, and `tests/libraries/TestFramework.Coverage.Scripts/Documents/Views.d4:42`. The entry says "and the same two on a view" without spelling the statement.
- `alter tags` (line 115) - `tests/libraries/TestFramework.Coverage.Scripts/Documents/Domains.d4:41`. The entry writes the shorthand `alter … tags`, which is not greppable.
- `Script` and `ScriptCatalog()` (line 105) - `src/engine/DAE/Schema/SystemCatalog.d4:519-524`. Same spelling as the first half's entries 17 and 29.
- `Binary` and `Graphic` (line 108) - that entry's prose says "a picture or document value" and names neither type; its four neighbours do, and all five cells carry the same two terms so that one grep finds the whole run.

**Page calls another reader could reasonably decide differently.**

- **The dead-server-link entry (line 88) is on `d4-transactions.md`, not with `drop server` on `d4-language.md`.** Its terms are `106212`, `104229`, `drop server`, `System.RemoteSessions`, and `drop server` is also in the first half's entry 32 on the parent page - so a reader grepping `drop server` gets hits on two pages. It went to transactions because the release rule it documents is stated in terms of open transactions, and because the entry immediately after it (the remote snapshot, line 89) is unambiguously a transaction entry and the two read as a pair. The other reading - that the headline is "a statement no longer fails", which is statement behaviour - is available.
- **The rolled-back column default (line 95) is on the new `defaults-checks-and-handlers.md`, while the rolled-back device class setting (line 94) and the rolled-back session operator (line 97) stayed on `d4-transactions.md`.** Three entries of one shape ("a rollback no longer leaves the running server out of step") split across two pages. 95 moved because its whole visible effect is a form that stops defaulting a column, which is what the child page is for, and because the four entries it sits beside there are its direct kin. A reviewer who would rather keep the three rollback entries together should say which page wins.
- **The validate row-order entry (line 102) is on `defaults-checks-and-handlers.md`** although it is not a catalog-change entry at all - it is the server answering a remote validate call against the wrong row. It is there because it is the same call as its four neighbours and a reader who meets one should read all five.
- **`PrepareStatement` (line 114) is on `d4-language.md`, not `extensions-client-and-protocol.md`.** `PrepareStatement` is a client API call, so the client page is arguable; the entry went to the language page because what an application notices is D4 - a new object identifier, and error 105214 where it used to get 113106.
- **`System.Error` (line 120) is on `d4-language.md`.** The entry changes a physical representation and a registered conveyor class name, which reads like `d4-values.md` - but that page's declared scope is value *lifetime*, and the artifact a rebuild script contains is the class name `System.BOPObjectConveyor`, which is a D4 class name.
- **`Frontend.ClientTypes` (line 118) is on `catalog-and-libraries.md`** rather than on the forms page, because the artifact is a catalog table a rebuild script inserts into. The removed `Web` and `Silverlight` row values are in the cell, as the ticket asks.
- **The four entries about a change reaching an already-open form went to the D4 pages, as the ticket predicted** - all four onto `defaults-checks-and-handlers.md`. Having read them, the ticket's reasoning holds: each is about the engine deciding whether a client may answer a question itself, and the artifact an application is searched for is the D4 handler or type it declares. None of them describes anything a form document contains.

## Known gaps and disagreements with the ticket

- **No cell in this half uses the `nothing literal` form, where the ticket expected most of the value-lifetime entries to need it.** They did not: `Binary`, `Graphic`, `var`, `const`, `.Value`, `Add` and `foreach` are all real strings a D4 script contains, and the entries name them. The ticket's other warning - not to let `nothing literal` become the easy answer - is the one that applied. The already-open-form entry (line 104), which the candidate tool also flagged as needing the form, has `attach operator`, `alter type`, `on change` and `on default` for the same reason. If the reviewer thinks a cell that only repeats its neighbours' terms is worth less than an honest "nothing literal", line 104 is the one to argue about.
- **The copy-of-a-value entry (line 110) holds two terms and no more.** A copy of a `Binary` is taken by a declaration, an assignment or a row column, and none of those is greppable; `Binary` and `Graphic` are the whole honest answer. It is the thinnest cell in the half.
- **The plan-cache entry (line 100) names four of the nine statements it covers.** The cell is `drop device`, `alter device`, `drop server`, `create sort`; `drop role`, `alter sort`, `drop sort`, `drop constraint` and the drop of an event handler are not in it. The four are the ones the entry's own examples turn on - a device re-created with an altered setting, a sort created after a statement was compiled. A reader whose script only does `drop role` will miss the entry. The alternative, nine terms, breaks the README's three-or-four rule, and there is no prefix that covers them.
- **`commit` (lines 92, 93) and `var` (line 107) are noisy terms, knowingly.** Nearly every D4 library contains both. Both entries' advice is conditional, so a false positive costs a reader one entry read, and leaving them out would have left two entries carrying only error codes that an application does not contain yet.
- **`.Value` (line 109) is a member access, not a name.** It is drawn verbatim from the entry's own `MyPicture.Value := …` and is the only greppable shape for "a write through a representation", but a reader whose representation is named something else will not match it. The write accessor of a `Binary` is `Value`; a user-defined scalar type with its own representation name is not covered by the cell, and the entry does not say whether such a type is affected.
