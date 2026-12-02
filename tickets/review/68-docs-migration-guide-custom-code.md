description: A new page tells someone moving an application from release 3.1 to 4.0 what to do, in the order to do it, instead of leaving them to search a running list of every change written in the order the changes happened.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migrating-to-4.0.md, docs/migration-notes.md, docs/README.md, docs/users-guide/administration.md, docs/modernization-plan.md, docs/contributing/writing-docs.md
difficulty: medium
----
# Review: a guide for moving an application from 3.1 to 4.0

## What landed

**New: `docs/migrating-to-4.0.md`** (3,541 words by `wc -w`, which is the same rule `tools/docs-size-check` counts by). Eight chapters in the order of the move, then a checklist:

- *Before you start* — that 4.0 neither reads nor converts a 3.x catalog; what to have in hand; that the 3.1 installation stays up throughout so this is not a timed cutover; and the one question to settle first, whether the application has custom C# at all, with the four concrete tells.
- *Stand up a 4.0 instance* — mostly links to `users-guide/installing-dataphor.md` and `users-guide/administration.md`, plus the four things that are migration-specific rather than administrative (scratch instance, a **copy** of the library folders, a port of its own, no 4.0 service where a 3.x one holds the name).
- *Move the libraries and the form documents* — the library's name is its folder's name; `dataphor library validate` before a server sees the copy, and that parsing is not compiling; the file formats are unchanged; registration from scripts rather than in-place upgrade.
- *Rebuild the catalog* — links the command, keeps only what is migration-specific: that users, roles, rights and device users live only in the store and so only in whatever script creates them, that a 3.1 deployment without such a script needs one written, that `--fresh` is the iteration mechanism with its four refusals, `catalog verify` to finish, clients to restart.
- *Recompile custom C# extensions* — what a 4.0 extension project looks like (SDK-style, `net10.0` / `net10.0-windows`, assemblies at `4.0.0.0` with public key token `5202040c6ce50aea`, names and namespaces unchanged, third-party components needing .NET 10 versions), then the six pages in the order they break a port, one line each on what the page is for.
- *Open the application* — what "done" means, the ClickOnce route, and that the screens will look different because both programs now draw at the display's real resolution.
- *What will have changed under you* — the chapter for changes no `grep` finds. See *The ticket's premise was wrong here* below; this is the part most worth a reviewer's attention.
- *A checklist* — eleven task-list lines, one per step.

**Edited:**

- `docs/migration-notes.md` — the forward-reference sentence in the first paragraph became a link to the guide plus the line saying which reader each document is for (record versus plan). Nothing else on that page changed, as the ticket required.
- `docs/users-guide/administration.md` — the guide cited **by path with no link**, appended to the existing *Moving a deployment from release 3.x* paragraph, because a User's Guide page may not link outside the installed set.
- `docs/README.md` — the guide listed under *Project documents*, immediately above the migration notes it orders.
- `docs/modernization-plan.md` — the `docs-migration-guide-custom-code` row of the WS8 table marked **Done**, naming the page, the three things the guide decides rather than restates, and the decision not to install it with its reversal path.
- `docs/contributing/writing-docs.md` — **two edits outside the ticket's file list**, both deliberate; see *Edits beyond the ticket* below.

## Checks run

All three clean, which is the whole acceptance set for this ticket (no behaviour is ported or changed, so the project's characterization-test rule does not reach it, and no test asserts prose):

| Command | Result |
|---|---|
| `python tools/docs-link-check/check_links.py docs` | 551 files, 4,156 links, **0 errors** |
| `python tools/docs-size-check/check_size.py` | 43 files, **0 over the limit** — the new page is at the `docs/` root and in neither gated set, and was **not** added to either |
| `python tools/docs-migration-notes/check_notes.py` | 251 entries on 19 pages, **0 errors**; 15 cells use the `nothing literal` form |

`dotnet build Dataphor.slnx` also run: **0 errors**, 204 pre-existing warnings. No targeted test run and none owed: the diff is Markdown under `docs/` only, no coverage-manifest entry moved, and `.github/workflows/build.yml` ignores `docs/**` on purpose.

## The ticket's premise was wrong here, and how the chapter was written instead

The ticket said the *What will have changed under you* chapter's pages are ones whose "entry's `Look for` cell says `nothing literal`", and named `d4-values.md`, `d4-transactions.md` and `d4-language/defaults-checks-and-handlers.md`. **Those three pages carry no `nothing literal` cell at all** — every one of their entries has literal search terms. The 15 such cells are on seven *other* pages: `deployment-and-hosting.md` (6), `extensions-platform.md` (4), and one each on `catalog-and-libraries.md`, `command-line-tools.md`, `extensions-engine.md`, `extensions-user-interface.md` and `extensions-client-and-protocol/client-and-provider.md`.

The ticket's *intent* still holds, so the chapter was written in two halves rather than one:

1. **Changes with no literal string at all** — the 15 cells, with all seven pages named (which is what the ticket's edge-case row asked to be true by inspection) and the `grep` command that lists them.
2. **Changes whose terms are real but tell you nothing** — the three behavioural pages the ticket actually named, on the accurate ground that their terms (`Binary`, `Graphic`, `attach`, `BeginTransaction`, `commit`) are words an application either contains everywhere or does not contain while being squarely affected. A form that edits a picture column contains none of them.

**What a reviewer should check here:** that all seven pages are named in half 1 and the counts (15, seven, six, four) still match `grep -c "nothing literal" docs/migration-notes/*.md docs/migration-notes/*/*.md`, and that half 2 characterizes those three pages without copying their entries.

## Two other numbers in the ticket were stale

- The ticket said the notes pages are "about 21,400 words". Measured with the project's own tool on 2026-12-02: **44,832 words** across the index and nineteen pages — out by about half. The plan row states the measured number, the command that produced it, and that the ticket's figure was wrong, because the no-install decision rests on that magnitude.
- The ticket said "thirteen pages under `docs/migration-notes/`". There are **19** (14 top-level plus 5 sub-pages), carrying 251 entries. Nothing in the guide states a page count, so nothing there depends on this.

## Edits beyond the ticket

Both in `docs/contributing/writing-docs.md`, which the ticket did not list:

- **Its *Where a page goes* table still had an `admin/` row** saying "Not written yet; the plan's `docs-admin-guide` work item adds it". That folder was never created — the prerequisite ticket landed its chapters in the User's Guide instead, and the plan now records why. The row was removed and replaced with a short paragraph naming the five User's Guide chapters that hold the material and the two reasons it lives there. A local, obvious fix to a now-false statement, met along the way.
- **Its enumeration of the documents that sit at the top of `docs/`** now includes the new guide. This one is arguably in scope rather than beyond it: that sentence is the convention page's list of root pages, so filing the page correctly means appearing in it.

A reviewer who disagrees with either can drop them without touching anything else; neither is load-bearing for the guide.

## Deliberate decisions worth confirming rather than re-deriving

- **Not installed with the product, and not in a word-capped set.** Both are the ticket's own decisions, with the reasoning and the reversal path now recorded in the plan row so the next reader does not re-litigate them. The page is at the `docs/` root precisely so neither cap applies; **do not add it to `check_size.py`**.
- **`devices-and-connections.md` was added to the rebuild chapter's page list**, which the ticket's chapter sketch did not name. The reason is in the guide: registering a library reconciles its devices against the databases behind them, so a device in the script set reaches a back end at that step and not at any other.
- **Anchors were verified by the link checker, not by assumption.** Every section anchor linked (`#side-by-side-with-release-3x`, `#the-case-where-the-install-finishes-and-no-service-appears`, `#rebuilding-exporting-and-checking-a-catalog`, `#dataphor-catalog-rebuild`, `#libraries`, `#upgrading-a-3x-clickonce-deployment`, `#what-you-need`) resolves. The `--fresh` sub-heading was deliberately **not** linked: its GitHub slug starts with the literal `--` and the gain was not worth the risk, so the parent section is linked instead.
- **Nothing is said about how passwords are stored or what the transport protects.** The rebuild chapter says the script set carries every account's password "in whatever form the release stores" — true however the three open security decisions land — and points at `users-guide/security-posture.md` as the page that owns the subject and will change there. No ticket slug appears in the guide.

## Known gaps and honest uncertainties

- **One claim in the guide is marked unknown on purpose.** Whether a server-state script produced by a *3.1* server, carrying 3.1's stored passwords, is accepted by a 4.0 server has not been tried by anyone. The guide says so and tells the reader to budget for writing the user and role script by hand. If a reviewer knows the answer, that sentence should become the answer.
- **The guide has never been executed.** `compat-application-run` is the work item that runs the port against a real application corpus following this page, and it has not started. The opening carries that caveat explicitly. A reviewer cannot test this page by following it either; what they can test is that each link resolves (the checker does), that each claim traces to an entry or to a User's Guide chapter, and that no entry is restated.
- **Tripwire parked in the guide's own prose, not as a `NOTE:`.** The guide carries a handful of one-clause gists drawn from entries (the removed-API list, the Windows Forms menu classes, the resolution change) and two measured counts, so an entry whose substance changes could leave the guide subtly behind. The resolution rule is stated in the guide's second paragraph, in the reader's own terms: where the guide and an entry disagree, **the entry is right and the guide should have linked it**. A `NOTE:` tag was not added, because the honest home for it would be the *How to maintain it* section of `docs/migration-notes.md`, and the ticket is explicit that that page takes only the forward-reference edit. **If the reviewer wants that maintenance note, it is theirs to add** — one sentence in that section saying the guide links pages rather than entries and carries two counts a single `grep` re-measures.
- **The guide is 3,541 words against the ticket's "roughly 2,500 to 3,500"**, about 40 of them markdown punctuation that `wc -w` counts as words (heading markers, list bullets, checklist boxes). Three trimming passes were made; further squeezing started removing the ordering rationale that is the page's reason to exist. Cut more if you disagree — the chapter most able to lose words without losing its job is *Recompile custom C# extensions*, whose per-page lines could each lose a clause.

## What the reviewer is specifically asked to look at

- **Does it restate entries anywhere?** This is the failure mode the ticket names first. The gists listed under the tripwire above are the candidates; judge each on whether it tells the reader *which page to open* or *what the change was*.
- **Is the ordering right?** The claims that carry the page are: the libraries must be in place before the rebuild; the accounts script must exist before the first `--fresh`; `extensions-platform.md` before the other extension pages; the screens last, because they are the proof. Each should be true and each should be stated as the reason for its position.
- **Is anything in it un-followable by someone with an application in front of them?** It is written as a procedure, and `compat-application-run` will execute it. A sentence that reads as an overview rather than an instruction is a defect here.
- **Privacy.** No customer name, path, schema, library name or data anywhere; the generic shapes are the ones `command-line-tools.md` already uses. Worth one pass, since this repository is public.
