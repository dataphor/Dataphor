description: The second half of the entries about custom C# extensions in the list of changes existing applications will notice now say what words to search an application for, and each records which page it will move to; one word list was missing an error code a reader would search for, and two counts quoted in the tool's own documentation were wrong and are corrected.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, tools/docs-migration-notes/check_notes.py
----
## What landed

`docs/migration-notes.md` is the running record of every change an existing application, a deployment script or a custom C# extension can notice in the move from 3.1 to 4.0. Its `Look for` cell names the literal strings an application would contain if the change affects it, so that "does this touch me?" is a grep rather than a 41,000-word read. This ticket filled that cell for the **second 45 of the 90 entries** of the record's `## Custom C# extensions` section and decided each entry's future page. That section is now complete, and the record stands at **206 of 243** filled - the 37 left are the whole `Forms and the Windows client` section, which is `debt-migration-notes-look-for-forms`' work.

Landed by `ticket(implement): debt-migration-notes-look-for-extensions-rest`:

- **The 45 entries carry a `Look for` cell**, 44 of them backtick-quoted terms (135 distinct terms, one to six per cell) and one the `nothing literal - <how to tell instead>` form (the entry about a client holding fewer sockets open, which changes no string an application contains).
- **`tools/docs-migration-notes/pages.tsv` gained a line per entry**, 45 lines, and **nine lines of the earlier halves were reassigned** onto a new child page so that one class does not end up described on two pages.
- **Two planned pages passed the 4,000-word limit and were given a child**, which is what the tool's README says the filling ticket does: `extensions-client-and-protocol/client-and-provider.md` (what a program that *connects* to a server contains) and `extensions-engine/value-ownership.md` (who owns a value a plan node is handed or hands back).
- **Two README paragraphs were rewritten** to record the two splits and to stop the "sixteen entries are expected to need `nothing literal`" sentence reading as a budget.

Added by the review pass:

- **One cell gained a missing error code**, and the README's two wrong counts were corrected (below).
- **`check_notes.py` now prints how many filled cells use the `nothing literal` form**, so that figure comes from a run instead of being hand-counted.

No code outside that one Python tool changed, and no D4. `dotnet build Dataphor.slnx` is clean (0 errors, 204 pre-existing warnings).

## Where things stand

`python tools/docs-migration-notes/check_notes.py`: **243 entries, 206 filled, 37 to fill, 0 errors**, and `14 of the filled cells use the 'nothing literal' form`. Every finding printed is a `pending` line for a `Forms and the Windows client` entry; no `form` finding and no `over` finding anywhere.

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

Every entry fitted a declared page; none needed a page the set does not have. `d4-language.md` is the page to watch - 3,541 words against the 4,000-word limit - and the README says so without quoting the number, because `check_notes.py` prints it on every run.

## Review findings

**What was checked.** The implement diff was read before the handoff summary. Then: that no cell but `Look for` moved, by parsing the pre-implement revision and the working tree and comparing all four cells of all 274 lines - exactly 45 lines differ and in every one only the third cell changed; the README's mechanical cross-check (each cell's terms that appear nowhere in the entry's own row), which reports **zero rows** for these 45; a sweep of all **135 distinct terms** of these cells against `src`, `libraries`, `tests`, `samples`, `external`, `Setup` and `Utilities`, and of the 23 that are absent against the repository's whole history, where all 23 are confirmed removals or renames and none is invented; a rule-driven check that every error code an entry's prose names is a term of its own cell, and that every D4 class name it names is either a term or a class the entry says is unchanged; all 54 page assignments (45 new, 9 moved) against each page's declared scope in the tool README; all 45 `pages.tsv` lines for section, key, page and the eight-word `first_words` field, recomputed from the record - 0 mismatches; the two children's names against the shape `check_notes.py` accepts; the downstream tickets `debt-migration-notes-look-for-forms` and `debt-split-the-migration-notes` for text the two new children stale; `docs/contributing/writing-docs.md`, `docs/README.md` and the record's own maintenance paragraph for figures this change moved; and the line endings and byte-order-mark state of every file touched.

Run: the tool's 7 unit tests (OK), `check_notes.py` whole-record and `--section "Custom C# extensions"`, `look_for_candidates.py`, `check_size.py` (23 files, 0 over), `check_links.py` over `docs` (3,876 links, 0 errors) and over `tools/docs-migration-notes`, and `dotnet build Dataphor.slnx` (0 errors). That is the whole ring for this diff: there is no test area narrower than the tool's own tests, and nothing here has engine behaviour to regress.

**One cell was blind, and is fixed in this pass.** Line 174's advice ends "the engine refuses it with `SchemaException` 113249 when it is cached or stored", and its cell named five CLR symbols but not the code. The README's rule is explicit - an error code written as a bare number in the entry is a search word and goes in as the number - and the two neighbouring entries that raise the same code (172, 173) both carry it. An application whose handler tests for `113249` would have reached those two and not the one entry whose advice is about constructing a schema object from a name alone, which is a different cause of the same error. The cell now carries it, at six terms; six breaks the README's three-or-four guidance, as line 172 already does, and a knowingly blind cell would break the rule that matters.

**Two counts in the README were wrong, and the way one of them was measured is the root cause.**

- **The `nothing literal` count was fifteen and is fourteen.** `grep -c "nothing literal" docs/migration-notes.md` returns 15, but one of those lines is the record's own maintenance paragraph at line 5, which names the form; only 14 are cells. So the fix is not just the word: `check_notes.py` already distinguishes such a cell in order to decide its `form` finding, and now reports the count as a line of its own output. The README takes the figure from a run and says why the grep over-counts. This is the same class of defect as the figure the README's first paragraph already warns about ("Re-measure rather than quoting the figure"), and `debt-migration-notes-look-for-forms` fills 37 more cells, so a hand-count would have been repeated within one ticket.
- **"Two pages have passed the limit so far" named three of them** - `d4-language.md`, `extensions-client-and-protocol.md` and `extensions-engine.md`. Corrected to three; the paragraph that follows it, which was "Those two splits", now names the section whose two splits it describes, so that the antecedent survives the correction.

**Weighed and deliberately left.**

- **Every page call the handoff flagged as arguable stands**, checked against each page's declared scope rather than re-litigated from the prose. The client cut in particular holds at its edges: `DataphorServiceUtility.ListenerPortNumber` says in its own prose that it is "the client half of the protocol only" and went to the child; the reclaimed native CLI session and the twice-relinquished `RemoteServerConnection` are server-side facts and stayed on the parent; and no `## Custom C# extensions` entry is on a page that contradicts the parent/child sentence the README now carries.
- **The removed `redefine` plan nodes on `d4-language.md` are right, and they land beside the entry a reader needs.** The record's D4 section already has an entry (line 112) for the removed `iRedefine` operators whose cell carries `iRedefine`, `RedefineNode` and `SQLDevice.SQLRedefine`, and `pages.tsv` puts it on the same page. A reader grepping any of those three terms gets both entries on one page, which is what the overlap buys.
- **`Analyzer` (line 214) stays, and it is noisier than the handoff says.** The class is `Alphora.Dataphor.Dataphoria.Analyzer.Analyzer`, so almost every modern `.csproj` false-positives on it through `EnableNETAnalyzers`, `RunAnalyzers` and Roslyn package names. Qualifying it would be strictly worse: an extension that derives from it writes `using …Dataphoria.Analyzer;` and then `Analyzer`, so a dotted term matches nothing real. One short entry read is the price of the only term that can match.
- **Terms left out because another term already finds them** - `RowRedefineNode` inside `RedefineNode`, `ListForEachNode` and `TableForEachNode` inside `ForEachNode`, `CustomFormDesigner` inside `FormDesigner`, `DebugContexts` inside `DebugContext`, `GenericDotNetCommand` under the `GenericDotNet` prefix - were all confirmed as true substring matches, and the `GenericDotNet` prefix was confirmed not to match the `DotNetConnection` the same entry says is unchanged and stays. The habit is the half's main economy and it is sound; the cost is that a reader scanning a cell for a name they hold will not see it spelled out, which is the tradeoff the README's "keep it short" already accepts.
- **`System.String` and `System.Integer` (line 205), `System.Debug.WaitForPause` and `System.Debug.GetDebuggers` (line 215), and `Connection.DotNetConnection` (line 197) are correctly absent** from their cells: each names something the entry says is *unchanged*, so a term for it would send a reader to an entry that does not affect them.
- **`BitArray` as a single-term cell (line 203) stands.** The entry's usual reader - someone whose form failed to post over a network - holds nothing greppable, but an extension that builds a value-flags array itself does contain the term, and a cell with a real term beats one that says there is none.
- **The two halves' conventions agree.** Both were read together and no disagreement with the first half's cells was found; the short-name-unless-ungreppable rule, the prefix annotation and the one-entry-one-page rule are the first half's, extended rather than changed.

**Noticed, parked, not filed.**

- **`debt-split-the-migration-notes` says "four of the seventeen" positional cross-references point at an entry on a different page; the measured figure is five, plus three not yet decidable.** Re-measured both before and after this commit: the five are the record's lines 30, 33, 39, 137 and 221, and lines 221, 234 and 241 are `Forms and the Windows client` entries with no page assigned yet. This ticket did not move the figure - it was five before the implement commit too - and it cannot be final until `debt-migration-notes-look-for-forms` assigns those three. Recorded here rather than edited into that ticket, whose own text says `pages.tsv` is the authority: the forms ticket's handoff should state the final count.
- **`tools/docs-migration-notes/README.md` is 3,467 words and has no cap over it.** It is the design record the next back-fill agent reads whole, about 4,600 tokens, and it grows by a paragraph per split. Not a concern yet and not worth a gate; the number is here so the split ticket, which rewrites that file's rule sections anyway, can judge whether it wants one.

**Three figures in the handoff are inaccurate; none of them changes a cell or a page.**

- **The two "would have reached" word totals are low.** Measured now from the record and `pages.tsv`, an unsplit `extensions-client-and-protocol.md` weighs **5,127** words over 36 entries and an unsplit `extensions-engine.md` **4,292** over 22; the handoff says 5,063 and 4,237. The gap is the words the last cells added after the split was decided. Both pages were over 4,000 on either measurement, so the decision to split stands either way.
- **"Fifteen of the four filled sections use the `nothing literal` form" is fourteen**, as above - the handoff repeats the README's figure, and the next ticket reads this handoff.
- **The `pages.tsv` and README line endings are LF in the worktree, as this handoff says**, which contradicts the review of the first half (`debt-migration-notes-look-for-extensions`): that one reported all three files CRLF in the worktree. `git ls-files --eol` today gives `i/lf w/crlf` for `docs/migration-notes.md` and `i/lf w/lf` for both files under `tools/`, and git's own "LF will be replaced by CRLF the next time Git touches it" notice on the two tools files confirms it. A later agent should preserve what `git ls-files --eol` reports per file rather than normalising all three one way.

**Nothing found in these categories, and why.** No correctness, resource-cleanup, error-handling or type-safety findings: the diff is table text and a data file plus a nine-line counter in one Python tool, and the invariants over both are what `check_notes.py` and its seven tests already enforce. No new test: the counter has no branching beyond one boolean, the `form` finding it also now feeds is the same expression it replaced, and the project's testing rule asks for a characterization test where behaviour is ported or changed - this ports nothing. No `NOTE:` tripwire at a code site: both conditional concerns above belong to documents rather than to a line of code, and are parked in this section where their owners will meet them.

## Known gaps, for the split ticket

- **The pages do not exist yet.** All of this is a plan in `pages.tsv`; `debt-split-the-migration-notes` writes the files. Both new children are the shape `check_notes.py` accepts (`docs/migration-notes/<parent>/<child>.md`), and that ticket already says `pages.tsv` is the authority over its own list of pages, so no ticket text needed changing.
- **The word totals are the pre-split estimate.** They count each entry's raw row the way `wc -w` will count it, but a real page also carries a heading, a scope sentence and a table header - a few dozen words per page. Only `d4-language.md`, at 3,541, is close enough for that to matter.
- **Whether a cell's terms are the *right* terms stays a reader's judgement**, as the README says and no script decides. A cell changed later needs no other edit: `pages.tsv` keys off the `Change` cell, not the `Look for` cell.
