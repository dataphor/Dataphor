# docs-split-plan — the one-time split of the modernization plan's record sections

[`docs/modernization-plan.md`](../../docs/modernization-plan.md) held three sections that were records rather than plan prose: the **Known defects** register, **Appendix A Spike results** and **Appendix B Inventory**. `split_plan.py` moved each onto a page of its own under `docs/modernization-plan/`, rewrote the plan without them, repointed the links on both sides of the cut, and fixed one malformed table row it was moving. It ran once, for ticket `debt-split-the-modernization-plan`, and is kept rather than thrown away so that the move can be **re-verified instead of trusted** — the recipe is below. Standard library Python 3 plus `git` on the path; one file.

**Every workstream section stayed exactly where it was**, which is the whole point of the shape that was chosen: a ticket's `architecture: docs/modernization-plan.md#ws3-test-suite` anchor still resolves, and no ticket file was touched by the move.

## What it moved

Words of prose as [`tools/docs-size-check`](../docs-size-check/README.md) counts them, measured 2026-12-01:

| | Words |
|---|---|
| the plan before the split | 70,686 |
| [Known defects](../../docs/modernization-plan/known-defects.md) | 13,733 (13,697 moved + a title, a sentence of scope and a back-link) |
| [Appendix A Spike results](../../docs/modernization-plan/appendix-a-spike-results.md) | 1,302 (1,264 moved) |
| [Appendix B Inventory](../../docs/modernization-plan/appendix-b-inventory.md) | 400 (358 moved) |
| the plan after the split | 55,413 |

So the move took 15,319 words, **21.7%**, out of the plan. The largest section left is WS6 Windows client and Dataphoria, at 15,433 words — larger than the register — and it stays: splitting the workstream sections is what moves every ticket's anchor, and that was decided against.

Apart from each page's promoted heading and the three lines added above its moved text, five lines of the moved text changed and nothing else:

| On | Was | Is |
|---|---|---|
| Appendix A | `[reorganization](#repository-layout)` | `[reorganization](../modernization-plan.md#repository-layout)` |
| Appendix A | `[WS4](#ws4-catalog-store)` | `[WS4](../modernization-plan.md#ws4-catalog-store)` |
| Appendix B | `[Repository layout](#repository-layout)` | `[Repository layout](../modernization-plan.md#repository-layout)` |
| Appendix B | `](reference/compiler-defines.md)` | `](../reference/compiler-defines.md)` |
| the K41 row | `` `Name~Atomicity|Name~References` `` | `` `Name~Atomicity\|Name~References` `` |

The first four are links that were written from `docs/` and are read from one folder deeper now. The fifth is a defect fixed in passing, because this is what moved the row: GitHub's table parser splits a row on every `|` that is not backslash-escaped, inside inline code as readily as outside it, so that row rendered with six cells and its `Status` and `Fix in` cells sat one place to the right. It was the only malformed row of the 48, and the script checks every `| K` row for five cells, which is both how the fix is shown to work and how a second one would be caught.

## Run it

```
python tools/docs-split-plan/split_plan.py --revision <commit before the split> --dry-run
python tools/docs-split-plan/split_plan.py --revision <commit before the split> --out C:\temp\regen
```

`--revision` is **required and has no default**: the only revision the script can read is the one *before* the split, because at and after it the three sections are no longer in the plan. (`--revision ''` reads the working copy, for a worktree checked out before the split.) `--out DIR` writes the four files below `DIR` instead of into the repository. `--dry-run` checks and writes nothing.

Nothing is written unless every check passes, and each one prints what it saw. The checks are listed in the script's own docstring; the two that carry the move are:

- **The move is a move.** Each page's body, with the five rewrites above *reversed*, has to be byte-identical to the text cut from the revision. Stated as a reversible transform rather than as a rule about which lines may change, so the title, the scope sentence and the back-link are provably the only new bytes.
- **Nothing still points at a moved anchor.** One `git grep` over the tracked files, with the four files the script is about to write standing in for their own paths, has to find no remaining `#known-defects`, `#appendix-a-spike-results` or `#appendix-b-inventory` reference to the plan. This matters because [`tools/docs-link-check`](../docs-link-check/README.md) reads `docs/` only: a stale link in `AGENTS.md`, the root `README.md` or a ticket would pass CI. An occurrence inside a backquoted code span does not fail the check — a document that *quotes* a retired anchor in order to talk about it, this file included, is not a link anyone can follow.

## Re-verify the move

The claim is that the four files that landed are what the script produces from the commit before the split. Check it:

```sh
# the commit that did the split: the one that added the register's page
SPLIT=$(git log --diff-filter=A --format=%H -1 -- docs/modernization-plan/known-defects.md)

python tools/docs-split-plan/split_plan.py --revision "$SPLIT^" --out regen

for page in modernization-plan.md modernization-plan/known-defects.md \
            modernization-plan/appendix-a-spike-results.md modernization-plan/appendix-b-inventory.md; do
    git show "$SPLIT:docs/$page" | tr -d '\r' > before.txt
    tr -d '\r' < "regen/docs/$page" > after.txt
    diff -q before.txt after.txt && echo "same: $page"
done
rm before.txt after.txt
```

Three things about that recipe:

- **It compares against the split commit, not the working copy.** The plan is edited by most tickets and the register grows with the port's defects, so a diff against today's files says nothing. `git show "$SPLIT:…"` is the tree as the split left it.
- **`tr -d '\r'` is not papering over a difference.** `core.autocrlf` is `true` here and `.gitattributes` sets no `text` rule for Markdown, so these files are CRLF in a working copy and LF in the index; `git show` hands back the index form while the script writes the working-copy form. The script checks the encoding itself, on both sides of the move.
- **Neither way of finding the commit depends on a hash written down here**, so both survive a rebase. `git log --grep=debt-split-the-modernization-plan --oneline` finds it too — the runner's commit message names the ticket — and is the form to fall back on if the register's page is ever renamed.
