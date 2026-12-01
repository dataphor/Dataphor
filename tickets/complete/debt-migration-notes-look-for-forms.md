description: The list of changes existing applications will notice now tells a reader, for every one of its 243 entries, which words to search their own application for and which page the entry will live on. This finished a job that ran across five tickets.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md
----
# The search words are complete — landed

`docs/migration-notes.md` is the running list of every change an existing application, a deployment script or a custom C# extension can notice in the move from 3.1 to 4.0. Each entry carries a `Look for` cell — the literal strings an application would contain if that change affects it — so that checking an application is a `grep` of its D4, its form documents and its extension source rather than a read of a 41,000-word document. This ticket filled the last **37** of those cells, the `## Forms and the Windows client` section, and assigned each of the 37 a page in `tools/docs-migration-notes/pages.tsv`.

**All 243 entries are now filled and keyed.** `python tools/docs-migration-notes/check_notes.py` prints `243 entries, 243 filled, 0 to fill, 0 errors` with no per-entry finding at all. That is the state `debt-split-the-migration-notes` was waiting for, and it is the end of the five-ticket chain that began with `debt-migration-notes-look-for-column`.

Implemented in `ticket(implement): debt-migration-notes-look-for-forms`; reviewed in this ticket. No code, no tests, no D4 changed — three text files.

## What the section decided

- **No page needed a new child.** The implement ticket expected `forms-and-the-windows-client.md` to pass the 4,000-word limit and be split at the high-resolution block. Measured, it is **2,352 words in 13 entries**, because most of the high-resolution entries are about the development environment or a control class an extension subclasses and went to `extensions-user-interface.md` instead. The record's page set is the fourteen declared parents plus the four children that already existed, and nothing is over the limit.
- **Fifteen of the 37 went to `extensions-user-interface.md`** rather than to the forms page: the menu and context-menu control changes, the two "subclass in another assembly" fixes, the new `ScriptCompiler` surface, and the six development-environment entries. The reader holding only form documents is not affected by any of them, and sending that reader through 2,000 words of IDE internals to find out would be worse.
- **A new convention in the tool's README**: a name in a form document, an alias list or an instance file is lower case, because BOP lowercases every element and attribute name it writes. Ten of this section's terms are the lower-case spelling of a C# member because of it.

| Page | Entries from this section | Entries | Words (limit 4,000) |
|---|---|---|---|
| `extensions-user-interface.md` | 15 | 26 | 3,513 |
| `forms-and-the-windows-client.md` | 13 | 13 | 2,352 |
| `deployment-and-hosting.md` | 8 | 26 | 2,926 |
| `extensions-platform.md` | 1 | 15 | 997 |

Eighteen pages hold the record's 243 entries; the fullest are `d4-language.md` at 3,541 words and `extensions-user-interface.md` at 3,513, and both are the ones that will split first. Sixteen cells across the whole record use the `nothing literal` form, two of them this section's.

## Review findings

**What was read.** The implement diff first, before the handoff: 37 modified rows of `docs/migration-notes.md` (37 insertions, 37 deletions — no `Change` cell touched, which a `changed` finding would have caught), 37 new lines of `pages.tsv`, and six changed lines of the tool README. Then every claim in the handoff against the source tree.

**Search terms — the one failure that would matter, and it is not there.** A `Look for` cell naming a string that does not exist is worse than an honest `nothing literal`, because a reader who greps for it and misses concludes the change does not affect them. Every term of all 37 cells was confirmed against the tree or git history. The README's cross-check reports ten rows for this section (terms a cell names that the entry's own prose does not spell); all ten were confirmed: `Alphora\Dataphor\3.1` from `BuildAppPath` in `src/engine/Base.Windows/PathUtility.cs`; `clientconfigurationname` and `isembedded` from `src/client/DAE.Client/Alias.cs` through BOP's lowercasing; `catalogstoreclassname` from `ServerConfiguration.cs`; `Derive` and `OrderBrowse` from `libraries/Frontend/Source/Derivation/Derivation.cs` and `libraries/Frontend/Documents/Register.d4`; `scriptaction` and `compilewithdebug` from `Windows.NodeTypes.dnt` and `src/client/Frontend.Client/ScriptAction.cs`; `.Insert()` from `samples/Sample.DetailAdd/Documents/DetailBrowse.dfdx`; `DAEConfigUtil.exe` from `src/windows/ConfigurationUtility`. The in-row terms were spot-checked too — `DataphorData`, `SerializableParamData`, `TreeSurface`, `GridSurface`, `DisplayScale`, `EmbedErrors`, `InitializeImages`, `ScriptCompiler`, `ComposeSource`, `MultiLineEditor`, `ServiceUtility`, `OrderDefinitionEdit`, `KeyDefinitionEdit`, `LoadBitmap`, and error codes 200127, 201150 and 121137 all exist; `AssemblyReferenceName` exists only in history, which is correct because its entry says it was removed (`ticket(implement): ui-scriptaction-roslyn`).

**Under-matching, which the cross-check cannot see.** The README's own lower-case rule raises a question it does not answer: BOP omits a property that holds its declared default, so a term naming such a property misses every document that left it alone. Checked each. `Language`, `References` and `CompileWithDebug` all carry `[DefaultValue]`, so a plain C# script action contains none of `language`, `references` or `compilewithdebug` — but both cells that name them lead with `scriptaction`, which is always written, so no affected form is missed and the extra terms narrow correctly to the forms the entry's prose is about. `InProcessAlias.IsEmbedded` carries no `[DefaultValue]`, exactly as the README claims, so `isembedded` is written for a cleared box as well as a set one. `MarginLeft` carries `[DefaultValueMember("GetDefaultMarginLeft")]`, so `marginleft` appears only in a form that actually sets a margin — confirmed against `samples/Sample.Components`, where most documents have no occurrence and one has two. That makes the six-term cell on the fixed-dots entry discriminating rather than universal, which is what the implement ticket argued and had not measured.

**Page assignments.** All 37 checked against the declared taxonomy in `tools/docs-migration-notes/README.md`; all 37 name a declared page or a child of one, which `check_notes.py` also enforces. The one place the record could have become inconsistent is the three deleted `app.config` entries, and it did not: the development environment's went to `extensions-user-interface.md` in an earlier section, the Windows client's to `forms-and-the-windows-client.md` and the configuration utility's to `deployment-and-hosting.md` — each to its own program's page, which is one rule, not three judgements.

**Fixed in this pass (minor).**

- `tools/docs-migration-notes/README.md` said the two fullest pages "are the fullest pages that have no child", two paragraphs below a paragraph stating that `d4-language.md` has two children. The sentence was rewritten by the implement commit and the clause is simply wrong for `d4-language.md`. Reworded to "the fullest pages of the record", with a sentence saying that what `d4-language.md` will want next is a third child of the same parent while `extensions-user-interface.md` has none yet.
- The same README said the limit "leaves today's content at about a dozen pages with room to grow by roughly half again before any page splits" — written before the record was fully keyed, and contradicted by the implement commit's own new sentence that two pages are within a few hundred words of the cap. Measured: eighteen pages, 40,883 words assigned, averaging 2,271. Replaced with the measured figures and the note that the average page has the headroom while the two fullest do not.
- `tickets/implement/57-debt-split-the-migration-notes.md` still told its implementer that `forms-and-the-windows-client.md` "is the expected one" to be over the limit, and carried the pre-back-fill 39,616-word figure in two places. The implement handoff listed this as something that ticket "should know" and then left the ticket unedited, which would have sent the next agent looking for a split that is not needed. Corrected in place: no page is over the limit, eighteen pages with the two fullest named, why the forms page did not grow, and an instruction to re-run `check_notes.py` first because every landing entry adds words.

**Filed as tickets: none.** Nothing found rises to the filing bar. The three findings above are one-line factual corrections at a single site each, fixed here; none names a class-level invariant and none is a latent defect.

**Tripwires: none added.** The one conditional concern — every measured figure in the README and in ticket 57 goes stale on the next landing entry — already has its note in place: the README's first paragraph says "Re-measure rather than quoting the figure; the entry count is the stable one", and the sentence added to ticket 57 says to re-run `check_notes.py` before trusting the page totals. A second `NOTE:` would only repeat them.

**Considered and left alone.** Two cells are weaker than their neighbours and were kept on the README's own reasoning that a real term beats a cell claiming there is none. The settings-folder cell names both `Alphora\Dataphor\3` and `Alphora\Dataphor\3.1`, the first being a prefix of the second and so redundant as a grep — kept because the entry describes two folder families and naming both says which is which. The Help-and-About cell names `HelpFileName` and `Dataphor.chm`, which only a deployment that edited the IDE's help setting would contain; both are real strings a settings file can hold, and the alternative was `nothing literal` on an entry that does have one.

**Tests: none added, none cut.** The diff is documentation prose plus a data file whose invariants `check_notes.py` and its seven unit tests already enforce; there is no new branching logic to pin, and a test asserting that the cells are filled would restate the check script. The implement ticket added none either, correctly.

## Checks run

Build first, per the project rule, even though no C# changed: `dotnet build Dataphor.slnx` — 0 errors, 204 pre-existing warnings.

No C# or D4 test covers this change, so the review ring is the Python tool suites and the documentation gates rather than a widening set of fixtures — stated explicitly because an empty ring is a reason, not a silence. All run from the repository root:

- `python tools/docs-migration-notes/check_notes.py` — `243 entries, 243 filled, 0 to fill, 0 errors`, with no `pending`, `form` or `over` finding anywhere; and `--section "Forms and the Windows client"` the same, narrowed.
- `python -m unittest discover -s tools/docs-migration-notes` — 7 tests, OK. Run because the README it documents changed.
- `python -m unittest discover -s tools/docs-size-check` — 7 tests, OK; `python -m unittest discover -s tools/docs-link-check` — 14 tests, OK. The neighbouring tools the README's limit reasoning cites.
- `python tools/docs-size-check/check_size.py` — `23 files checked, 0 over the limit, 0 excepted`. `python tools/docs-link-check/check_links.py docs` — `521 files scanned, 3876 links checked, 0 errors`. Neither tool's checked set includes the record or this README yet; the record's gate arrives with the split.
- `python tools/docs-migration-notes/look_for_candidates.py` — all five sections, `0 to fill`, exit 0; and `forms --unfilled` prints nothing, which is the correct end state. A mistyped section name still fails loudly in both tools rather than reading as finished work.
- `git ls-files --eol` and a byte check: all five touched files are LF in the index with no byte-order mark, `docs/migration-notes.md` CRLF in the working copy as before. The "LF will be replaced by CRLF" warnings on the files under `tools/` and `tickets/` are pre-existing.

## What `debt-split-the-migration-notes` inherits

Every entry is keyed and assigned; no page is over the limit; the page set is the fourteen declared parents plus the four existing children and nothing more; `forms-and-the-windows-client.md` is a page that ticket creates from scratch rather than one it carves out. The per-page word totals are the pre-split estimate — a real page also carries a heading, a sentence and a table header, a few dozen words — so re-run `check_notes.py` rather than trusting the numbers above, which every landing entry since will have moved.
