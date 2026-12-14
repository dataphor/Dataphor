description: One architecture page has reached the exact word limit the documentation rules set for it, so the next person who adds a sentence to it has to split it first. Split it now, into a parent page and one child, so that work does not land on top of an unrelated change.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/architecture/operand-ownership.md, docs/architecture/operand-ownership/lending-a-value.md, docs/migration-notes/extensions-engine/value-ownership.md, tools/docs-size-check/README.md, src/engine/DAE/Runtime/Stack.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Runtime.Instructions/InstructionNode.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/RowComparisonNodes.cs, src/engine/DAE/Runtime.Instructions/RowNodes.cs, src/engine/DAE/Runtime.Instructions/SystemNodes.cs, tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs
difficulty: easy
----
## The measurement

`docs/architecture/operand-ownership.md` is at **exactly 1,500 words against the 1,500-word cap** that `tools/docs-size-check` applies to every page under `docs/architecture/`, re-measured 2026-12-13:

```
python tools/docs-size-check/check_size.py              # 64 files checked, 0 over the limit
python tools/docs-size-check/check_size.py --limit 1400 # operand-ownership.md: 1500 words
```

It has no headroom at all, and the project's rule for a page that outgrows the cap is to split it rather than raise it. The value-ownership work that writes to this page is live rather than finished - three ownership fixes landed in a row, and the page carries an open tripwire of its own - so the sentence that does not fit is likely to be wanted soon, and the split should not be paid for by whichever engine ticket happens to need the words.

## The shape: parent plus one child, not two siblings

`tools/docs-size-check/README.md`, under *When the check fails*, fixes the shape: **a parent page beside a folder of the same name holding its children, with the parent keeping the overview and linking to each child.** Every split already in this tree has that shape (`devices.md` beside `devices/`, `frontend.md` beside `frontend/`, `third-party-code.md` beside `third-party-code/`, and two more). So:

- `docs/architecture/operand-ownership.md` **stays** and keeps the modifier half.
- `docs/architecture/operand-ownership/lending-a-value.md` is **new** and takes the lending half.

This matters beyond tidiness. The parent path keeps answering every reference that cites the subject as a whole, so `docs/architecture.md` and `docs/architecture/value-lifetime.md` need **no edit at all** - see *What not to touch*. Do not split into two sibling pages.

The page is already two substantive sections of near-equal size plus a short index, measured with the checker's own counter (`check_size.prose_words`, not `wc -w`):

| section | words |
|---|---|
| intro | 55 |
| *An operand's owner depends on its modifier and on its argument* | 634 |
| *How a node says it is lending* | 769 |
| *Where to look* | 42 |

The first is the rule read off the operand's modifier at the call site - what `CallNode` pushes and what `InstructionNodeBase.CleanupOperand` does with each of `in`, `var` and `const`, and the uncalled-operand path. The second is the other question entirely: how a plan node is asked whether it will lend the value it already holds rather than copy it, which nodes can answer yes, and the engine's own nodes that owe that rule by hand because they override the execute entry point and are never reached by the cleanup. Expect the parent at roughly 825 words and the child at roughly 825 once each carries its own framing - room for several entries on either side, which is what the split buys.

**The move is a move.** The lending section's body has no Markdown links in it (checked: `sed -n '/^## How a node says it is lending/,/^## Where to look/p' … | grep -o '](\S*)'` finds none), so nothing inside the moved text needs rewriting. Move the bytes; the only new prose is the child's title and framing paragraph, the parent's pointer paragraph and the child's own *Where to look* table.

## Where each piece of the page goes

**The parent, `docs/architecture/operand-ownership.md`** keeps its existing title and intro paragraph unchanged (it describes the subject as a whole and now links to the child, so `value-lifetime.md`'s promise that this page says "how the two sides of that hand-over agree" stays honoured), then the modifier section in this order:

1. its intro sentence, the three modifier bullets, the *Only the node that produced the argument knows…* paragraph and the *An argument that raises…* paragraph - all unchanged;
2. a new pointer paragraph in the form `devices.md` already uses for its children:

   > **How a node says it is lending has a page of its own.** The two virtuals a consumer asks through, which three nodes can answer yes, and the engine's own nodes that owe the rule by hand because they override the execute entry point: [operand-ownership/lending-a-value.md](operand-ownership/lending-a-value.md).

3. the invariant paragraph, **moved back onto this page unchanged** as the section's last paragraph - the one beginning *"**The invariant worth stating plainly: a node lends only when it was asked…**"* (63 words). It belongs here: the `var` bullet above it says "the invariant at the foot of this page", and both halves of its own conclusion - that `CleanupOperand` releases an `in` operand's value unconditionally, and that an assignment releases what it displaces - are explained on this page, not on the child.

Then *Where to look*, keeping two of its three rows: *Operand cleanup, by modifier* → `InstructionNode.cs` (`CleanupOperand`), and *Operand slots and the result slot of a call* → `ImperativeNodes.cs` (`CallNode`). The lending row moves to the child. Keeping row one here is what makes the `InstructionNode.cs` comment's claim that the page's "own table points back here" stay true.

**The child, `docs/architecture/operand-ownership/lending-a-value.md`**, titled `# How a node says it is lending` (the section heading, promoted - the same move `frontend/layout.md` made), opens with the framing paragraph every child page in this set carries, naming the parent and the invariant it rests on:

> How a plan node is asked whether it will hand over the value it already holds rather than a copy, which nodes can answer yes, and the engine's own nodes that owe the rule by hand. Part of the [Dataphor architecture](../../architecture.md); who owns an operand's value by modifier, and the invariant this page rests on - a node lends only when it was asked, and only the `const` branch asks - are on the parent page, [operand-ownership.md](../operand-ownership.md).

Then the moved body verbatim, minus the invariant paragraph, then a *Where to look* of its own:

| Concern | Code |
|---|---|
| The lending question | `src/engine/DAE/Runtime.Instructions/PlanNode.cs` (`SetByReference`, `ReturnsByReference`) |
| Where it is asked, and where the answer is read back | `src/engine/DAE/Runtime.Instructions/InstructionNode.cs` (`DetermineDataType`, `CleanupOperand`) |
| The checked list of nodes that owe the rule by hand | `tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs` |

## The references to re-point

Fourteen code comments and one documentation link cite this page by path today. Each has to point at the half that answers it, in the same commit. **Neither checker can catch a miss here** - `check_links.py` reads `docs/` only, and a path inside a `//` or `///` comment is not a link anywhere - so the verification is the grep in *How to verify*, read hit by hit.

Ten become the child (`docs/architecture/operand-ownership/lending-a-value.md`), a straight path substitution:

| file:line | why the child |
|---|---|
| `src/engine/DAE/Runtime.Instructions/PlanNode.cs:602` | the remarks on `SetByReference`/`ReturnsByReference` themselves |
| `src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs:1012` | the `ValueNode` NOTE: the const branch and the nodes applying the rule by hand |
| `src/engine/DAE/Runtime.Instructions/RowComparisonNodes.cs:111` | the two halves of the const-operand rule |
| `src/engine/DAE/Runtime.Instructions/RowComparisonNodes.cs:188` | `RowEqualNode` applying it by hand |
| `src/engine/DAE/Runtime.Instructions/RowComparisonNodes.cs:447` | `CompoundScalarEqualNode`, same |
| `src/engine/DAE/Runtime.Instructions/RowNodes.cs:326` | "the const branch … is the only place that asks" |
| `src/engine/DAE/Runtime.Instructions/SystemNodes.cs:931` | `IfNil` asking after its own rewrite |
| `tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs:27` | the fixture's own remarks |
| `tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs:97` | assertion message: where the rule is, and which page to add the node to |
| `tests/DAE.Server.Tests/OperandOwnershipShapeTest.cs:120` | assertion message: which page to remove the node from |
| `docs/migration-notes/extensions-engine/value-ownership.md:19` | the row-equality entry cites the page for the lending rule |

Two name both halves in one sentence and need the sentence split rather than the path swapped. Exact replacements:

`src/engine/DAE/Runtime/Stack.cs:46-48` becomes

```
		/// The whole picture this rule is one rule of - slots, rows and lists - is in docs/architecture/value-lifetime.md;
		/// operands of each modifier are in docs/architecture/operand-ownership.md, and how a plan node says it is lending
		/// a value rather than giving it in docs/architecture/operand-ownership/lending-a-value.md.
```

`src/engine/DAE/Runtime.Instructions/InstructionNode.cs:221-223` becomes

```
		/// The rule each branch below applies is in docs/architecture/operand-ownership.md, whose own table points back
		/// here, and how a plan node says it is lending a value rather than giving it is in
		/// docs/architecture/operand-ownership/lending-a-value.md; the rest of the picture it is part of - stack slots,
		/// rows, lists - is in docs/architecture/value-lifetime.md.
```

Two stay on the parent and change not at all: `src/engine/DAE/Runtime.Instructions/CompiledScalarNode.cs:271` (general - "the value-ownership rules of value-lifetime.md and operand-ownership.md") and `src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs:1321` (the `CallNode` copy, which cites the invariant - and the invariant is on the parent).

The child's path is 22 characters longer than the parent's, so several of these comment blocks need re-wrapping to stay inside the roughly 118-column width the surrounding comments keep. Re-wrap them; do not leave one long line.

## What not to touch

- **`docs/architecture.md`.** No child page in this set is listed in the root index - not `devices/postgresql-device.md`, not `frontend/layout.md`, not `third-party-code/resource-guard.md` - and its one-line summary of operand ownership describes the modifier half, which the parent keeps. It stays the short root index; leave it exactly as it is.
- **`docs/architecture/value-lifetime.md`.** Both of its links cite the subject's front door (line 7) and a `const` operand's slot (line 16), and the parent answers both.
- **`docs/README.md`.** Its architecture list already omits `operand-ownership.md` itself, so there is no bullet to nest a child under. Do not add one and do not half-fix the index: the whole gap is `debt-the-docs-index-omits-nine-architecture-pages` in `backlog/`.
- **No prose rewriting.** The two sections are already self-contained; nothing in either needs restating because the other is now a click away.

## The stale note in the checker's README

`tools/docs-size-check/README.md` carries a `NOTE:` block naming the pages nearest their limit, measured 2026-12-09, which opens *"operand-ownership.md is at 1,500 … so the next ticket with text for one of them splits it first"*. That sentence is this ticket, and it is stale the moment the split lands. Rewrite the architecture half of that note:

- Record the split the way the note already records `devices.md`'s: that `operand-ownership.md` was at 1,500 until this ticket split it, moving the lending section to `operand-ownership/lending-a-value.md`, with the parent's and the child's measured word counts.
- **Re-measure the list of nearest pages at your own commit, and do not copy these figures.** They have already moved since 2026-12-09 (`value-lifetime.md` reads 1,495 rather than 1,493, `libraries-and-class-loading.md` 1,469 rather than 1,489, and two pages the note does not mention - `third-party-code.md` at 1,498 and `third-party-code/resource-guard.md` at 1,496 - are now nearer the cap than anything it names). One command: `python tools/docs-size-check/check_size.py --limit 0` prints every page's count.
- Leave the migration-notes half of the note alone. It is dated 2026-12-11 and this ticket changes no migration-notes page's length meaningfully.

## Edge cases & interactions

- **A citation re-pointed to the wrong half is invisible to CI.** Both checkers pass whether a comment names the parent or the child, because neither reads code comments and both paths exist. This is the ticket's only real failure mode. Verified by reading each grep hit against the table above, not by a test.
- **The fixture's assertion messages are instructions to a future developer.** `OperandOwnershipShapeTest.cs:97` tells whoever adds a node overriding `InternalExecute(Program)` which page to write it on, and `:120` which page to remove it from. The checked list lives on the child after the split, so both strings must name the child or the next node gets documented on the wrong page. Verified by inspection plus the fixture still passing; nothing asserts on the message text, so a compile and a green run are not enough on their own.
- **The `var` bullet's "the invariant at the foot of this page"** is a cross-reference inside the parent. It survives only because the invariant moves back onto the parent. If you decide against that, the bullet needs rewording - but don't: see the reasoning above. Verified by inspection.
- **Heading anchors.** Nothing in the tree links to a heading of this page (`grep -rn "operand-ownership.md#"` finds nothing), so promoting the section heading to a page title breaks no anchor. Re-run that grep to confirm at your commit.
- **The installed documentation set.** `installer/image/installed-docs.txt` ships `users-guide/`, `developers-guide/` and friends, and no architecture page, so `check_links.py --installed-set` has no opinion about either half. Nothing to do; noted so it is not re-derived.
- **Source hygiene.** `docs/architecture/operand-ownership.md` has CRLF line endings and no byte-order mark, as every child page in this set does. Write the new child the same way, and keep the parent's endings when you cut from it.
- **Word counts are the checker's, not `wc -w`'s.** Fenced code and HTML comment text are not prose to `check_size.py`. Confirm both halves with the tool, not by eye.
- **No new test.** This changes no behaviour: it moves prose and re-points comments. The only runtime-visible strings are the fixture's own assertion messages, covered by running that fixture.

## How to verify

Build first - a comment edit that breaks a doc comment's XML is still a build error:

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~OperandOwnershipShapeTest"
python tools/docs-size-check/check_size.py
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
python tools/docs-migration-notes/check_notes.py
```

Then the grep that the checkers cannot do, read hit by hit against the table in *The references to re-point*:

```
grep -rn "operand-ownership" docs src tests tools --include=*.md --include=*.cs
```

Every hit must be either `operand-ownership/lending-a-value.md` or a deliberate parent citation from the three-item list of what stays. Report in the handoff how many hits you read and that each landed on the intended half.

## TODO

- Create `docs/architecture/operand-ownership/lending-a-value.md`: the promoted title, the framing paragraph, the moved body verbatim (minus the invariant paragraph), and its three-row *Where to look*. CRLF, no byte-order mark.
- Cut the *How a node says it is lending* section from `docs/architecture/operand-ownership.md`, move the invariant paragraph back as the last paragraph of the modifier section, add the pointer paragraph before it, and drop the lending row from *Where to look*.
- Re-point the ten child-only citations by path substitution, re-wrapping each comment block to the surrounding width.
- Apply the two exact sentence splits in `Stack.cs` and `InstructionNode.cs`.
- Re-point the one documentation link in `docs/migration-notes/extensions-engine/value-ownership.md`.
- Rewrite the architecture half of the `NOTE:` in `tools/docs-size-check/README.md`, with figures re-measured at your own commit.
- Run the build, the targeted fixture, the three documentation checkers and the grep; say in the handoff what each reported, including the parent's and the child's measured word counts.
