description: One architecture page had reached its word limit exactly, so it was split into a parent page and a child page before the next person who needs a sentence on it had to pay for the split. All the comments and links that cited the old page now point at whichever half answers them.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/architecture/operand-ownership.md, docs/architecture/operand-ownership/lending-a-value.md, docs/migration-notes/extensions-engine/value-ownership.md, tools/docs-migration-notes/pages.tsv, tools/docs-size-check/README.md, tools/docs-link-check/README.md, src/engine/DAE/Runtime/Stack.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Runtime.Instructions/InstructionNode.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/RowComparisonNodes.cs, src/engine/DAE/Runtime.Instructions/RowNodes.cs, src/engine/DAE/Runtime.Instructions/SystemNodes.cs, tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs
----
## What landed

`docs/architecture/operand-ownership.md` was at exactly 1,500 words against the 1,500-word cap `tools/docs-size-check` applies to every page under `docs/architecture/`. It is now a parent page beside a folder of the same name, the shape every other split in this tree has:

| page | words (`check_size.py --limit 0`) |
|---|---|
| `docs/architecture/operand-ownership.md` | 830 |
| `docs/architecture/operand-ownership/lending-a-value.md` | 834 |

The parent keeps the title, the intro paragraph, the whole modifier section - who owns an operand's value for each of `in`, `var` and `const`, and the uncalled-operand path - and the invariant paragraph, which was moved back onto the parent as that section's last paragraph so the `var` bullet's reference to "the invariant at the foot of this page" stays true. A pointer paragraph to the child sits just before it, in the form `devices.md` already uses. *Where to look* keeps two of its three rows; the lending row moved to the child.

The child, titled `# How a node says it is lending`, carries the section body verbatim, preceded by the framing paragraph the other child pages in this set carry and followed by a three-row *Where to look* of its own. Twenty-six citations of the old path were read hit by hit and each left on the half that answers it; `tools/docs-size-check/README.md`'s `NOTE:` about the pages nearest their limit was rewritten with figures re-measured at the commit.

The work is `ticket(implement): debt-split-the-operand-ownership-architecture-page`, with the review's own two edits on top.

## Review findings

Read the implement diff before the handoff. The one thing worth saying about the diff's shape: every change under `src/` is comment-only - verified mechanically, by stripping all `//`-leading lines from each file at `89b90e99^` and at `89b90e99` and comparing what was left, which was byte-identical for all seven engine files. Only `tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs` changed non-comment text, and only inside two assertion-message string literals. That is why the test ring below stops where it does: there is no executable change for a D4 coverage script to exercise.

### Checked and correct

- **Every citation lands on the intended half.** Re-derived independently from the grep rather than trusting the handoff's count: 26 hits, each read against the plan's own table of which half answers it. The eleven child citations, the two sentence-splits (`Stack.cs:47-48`, `InstructionNode.cs:221-223`) and the four deliberate parent citations are all as specified. `tests/DAE.Server.Tests/AssignmentValueOwnershipOperandTest.cs:89` is the phrase "operand-ownership case", not a path.
- **The reflows dropped no word.** Five comment blocks were re-wrapped because the child's path is 22 characters longer. Compared as word sequences rather than by eye - each block's removed lines, comment markers stripped and joined, against its added lines, with `operand-ownership.md` substituted for the child path - and all five are word-for-word identical. The only two blocks that differ in words are the two the plan specified as sentence splits.
- **Widths stay inside each block's own.** Measured with tabs at four columns: the added lines reach at most the width the surrounding block already had in every file but one. The exception is `OperandOwnershipShapeTest.cs:97` at 134 columns against the block's 132 - two columns, in a string literal, and left alone rather than churned.
- **The `pages.tsv` re-key is right.** `check_notes.py` keys each entry by a SHA-1 of its `Change` cell, so the checker passing with 0 errors over 352 entries is the proof that `da685477a7a9` is the hash of the edited cell. No hand-verification needed beyond running it.
- **Source hygiene preserved.** Byte-order-mark state, tab indentation and line endings are unchanged in all eleven edited files (the three engine files with a BOM still have one; the mixed-ending files kept their exact counts), and the new child page is CRLF with no BOM, like every other page under `docs/architecture/`.
- **The checker README's re-measured figures are each correct at this commit.** `third-party-code.md` 1,498, `third-party-code/resource-guard.md` 1,496, `value-lifetime.md` 1,495, `sessions-processes-plans.md` 1,491, `devices.md` 1,488, `catalog-and-store.md` 1,487 - all confirmed by `check_size.py --limit 0`, and `libraries-and-class-loading.md`, which the previous note listed at 1,489, now measures 1,469 and rightly dropped off.
- **Nothing was owed in the places this change could have broken and did not touch.** No architecture page is in `installer/image/installed-docs.txt`, so the installed-set rule has no opinion about either half. `docs/architecture.md` links parent pages only - checked, it carries no child link at all - so not adding the child there follows its convention rather than overlooking it. No tracked file quotes a count of the architecture pages. `grep -rn "operand-ownership.md#"` still finds nothing, so promoting the section heading to a page title broke no anchor.

### Found and fixed in this pass (minor)

- **A backlog ticket this ticket's own plan stage filed hours earlier went stale by one page, and nobody updated it.** `debt-the-docs-index-omits-nine-architecture-pages` records, with a measured table dated the same day, that `docs/README.md` omits nine of the pages under `docs/architecture/`. The split added a tenth. Re-measured by matching the `architecture/*.md` links in `docs/README.md` against the files on disk: eighteen linked of twenty-eight, ten missing. Fixed in that ticket - the new child added as a row, nine corrected to ten in both the `description:` and the body, the "nineteen of the twenty-eight" count corrected to the measured eighteen, and a note that the slug keeps saying nine because other tickets name slugs.
- **Two claims in that same ticket were wrong and are now right.** It said all the missing pages "*are* listed in `docs/architecture.md` … so nothing is unreachable". They are not: that index links parent pages only, so the seven children among the ten are reachable through their own parents rather than listed there. The sentence now says which is which, and points the fix at `docs/README.md`, which does nest children one level.

### Noticed, deliberately left

- **The implement handoff gives the wrong reason for not editing `docs/README.md`.** It says "No child page in this set is listed in the root index". Five are - the memory device, the PostgreSQL device, the form-layout page, and the two `third-party-code` children - nested under their parents. The plan's sentence was about `docs/architecture.md`, where it is true; the handoff reused it about `docs/README.md`, where it is not. The decision not to edit `docs/README.md` is still right, for the plan's *other* reason: `operand-ownership.md` itself is not on that list, so there is no bullet to nest a child under. Nothing in the tree is wrong because of this, so there was nothing to change beyond saying so here and in the backlog ticket.
- **`docs/architecture/value-lifetime.md:7` and `docs/architecture.md:44` still cite the parent, and each sentence's second clause is now the child's subject** ("how the two sides of that hand-over agree about which of them it was", "and on the node that produced the argument"). Left on the parent on purpose: the parent's own intro paragraph makes the same promise in nearly the same words and forwards to the child in its body, so a reader lands one hop from the answer, and the parent is the front door of the subject. Splitting these two into both-halves sentences would mean maintaining the same forward in three places.
- **`PlanNode.cs:602`** now says "the ownership rule the whole set rests on is in … lending-a-value.md". "The whole set" is the set of nodes that can lend, which is the child's subject, so the child is the right half - although a reader could read "the ownership rule" as the parent's invariant. The child's framing paragraph forwards to the parent for the invariant, so either reading arrives. Left.
- **`tools/docs-size-check/README.md:21` shows `architecture pages: 23 files`.** It is a sample of the tool's output format, in the same block as a fictional `docs/architecture/x.md: 1623 words`, not a measured claim - so not stale data, and not worth editing into a figure that would go stale for real.

### Tripwire planted

- **Nothing checks a `docs/` path written inside a source comment.** Ninety such citations in C# under `src/` and `tests/` name thirty distinct pages (measured 2026-12-13); all thirty resolve today, so nothing is broken. But a path in a `//` comment is a link to nothing: `check_links.py` reads `docs/` only and the compiler has no opinion, so a page renamed, split or deleted leaves those citations pointing nowhere silently. Two splits have now had to re-point them by a grep read hit by hit - `devices.md` (commit `5dfb3c4e`) and this one. Recorded as a `NOTE:` in `tools/docs-link-check/README.md`, beside the existing note about what that checker does not cover, saying what it would cost to resolve those paths there if a grep ever misses - and saying explicitly that even then it would not catch this ticket's actual failure mode, a citation re-pointed to the *wrong half* of a split, because both halves exist.

### Tickets filed

None. The one class-level concern worth naming is conditional - nothing is broken today - so it is the tripwire above rather than a ticket, per the review rules. Nothing else reached the filing bar: the diff carries no behaviour, no resource to clean up, no error path and no type surface, and the only defect found was a stale figure in a ticket, fixed in place.

### Tests

**No test added, and none cut.** This changes no behaviour, so the project's characterization-test rule has nothing to attach to; the only runtime-visible strings are the fixture's own assertion messages, which nothing asserts on and which were verified by reading them. `OperandOwnershipShapeTest` itself is not wiring - it reflects over the engine assembly and compares the set of nodes overriding `InternalExecute(Program)` with a checked-in list, which is a real invariant and earns its run.

## Verification run

One ring wider than implement's single fixture, run once:

- `dotnet build Dataphor.slnx` - 0 errors, 203 warnings (the unchanged pre-existing WFDEV/CS0618 set).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~OperandOwnershipShapeTest|FullyQualifiedName~AssignmentValueOwnership|FullyQualifiedName~ContainerValueOwnershipTest|FullyQualifiedName~BufferedOperatorColumnOwnershipTest"` - 44 passed, 0 failed, 23s. That is the implement stage's one fixture plus every neighbouring value-ownership fixture in the same area. No D4 coverage scripts and no part command: `src/` is comment-only here, proved above, so there is no engine behaviour for a script to regress.
- `python tools/docs-size-check/check_size.py` - 65 files, 0 over the limit, 0 excepted.
- `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - 573 files, 4,311 links, 0 errors.
- `python tools/docs-migration-notes/check_notes.py` - 352 entries on 35 pages, 0 errors.
- `python -m unittest discover -s tools/docs-link-check` - 20 tests, OK (run because this review edited that tool's README).
- `python tools/path-hygiene-check/check_paths.py` - 4,111 files, 0 findings.
- No pre-existing failures surfaced.

## The ledger edit worth knowing about

Re-pointing the one documentation link inside the row-equality entry of `docs/migration-notes/extensions-engine/value-ownership.md` changed that entry's `Change` cell, which `check_notes.py` keys by hash - so the implement stage's first run reported an `unkeyed` entry and a `changed` key. The fix was the re-key the tool's own README prescribes for exactly this case: `tools/docs-migration-notes/pages.tsv:135` carries `da685477a7a9` in place of `e23d6de520ff`, same page and same `first_words`. The checker passing is what confirms it.
