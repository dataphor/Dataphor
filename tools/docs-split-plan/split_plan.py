#!/usr/bin/env python3
"""Move the modernization plan's three record sections onto pages of their own.

Run once, by `debt-split-the-modernization-plan`. `docs/modernization-plan.md`
held three sections that are records rather than plan prose - the **Known
defects** register, **Appendix A Spike results** and **Appendix B Inventory** -
and this writes each as a page under `docs/modernization-plan/`, rewrites the
plan without them, and repoints the links on both sides of the cut. Every
workstream section stays where it is, so every ticket's `architecture:` anchor
keeps resolving.

It is kept rather than thrown away so that the move can be *re-verified* instead
of trusted: `--revision` names the revision to read the plan from and `--out`
writes the four files somewhere else, so a reviewer can regenerate them from the
commit before the split and diff them against what landed. `--revision` has no
default because the only revision it can read is the one *before* the split: at
and after it the three sections are no longer in the plan.

Nothing is written unless every check below passes, and each one prints what it
saw:

* **The cut.** Each of the three `## ` headings occurs exactly once, its section
  runs to the next `## ` or to end of file, and no section carries a `###`
  subheading - only the first line of each page changes heading level, and a
  deeper one would need a decision this script will not guess at.
* **The move is a move.** Each page's body, with this script's own rewrites
  *reversed*, is byte-identical to the text cut from the revision. The title, the
  one sentence of scope and the back-link are the only new bytes.
* **The rewrites.** Each of the four links in the moved text that was written
  from `docs/` and now sits one folder deeper matches exactly once, inside the
  section named; so does each of the plan's own links into a moved section, and
  each sentence of the plan's prose that had to change with the move.
* **A defect fixed in passing.** The K41 row writes two coverage-script filters
  as one backquoted term with a `|` between them, and GitHub's table parser
  splits a row on `|` whether or not it is inside inline code - so that row
  renders with six cells and its last two shift one place right. The pipe is
  escaped, and every `| K` row is then checked to have exactly five cells: one
  fails before the escape, all 48 pass after.
* **Shape and encoding.** The retained plan has no run of two blank lines and
  ends with exactly one line terminator; all four files are CRLF with no
  byte-order mark, which is checked to be what the plan on disk is today.
* **Nothing still points at a moved anchor.** A scan of the tracked files finds
  no remaining `#known-defects`, `#appendix-a-spike-results` or
  `#appendix-b-inventory` reference to the plan, and reports the count of
  references to the plan before and after, so the ones that must not change can
  be seen not changing.

Python 3 standard library plus `git` on the path. See README.md in this folder.
"""

import argparse
import io
import re
import subprocess
import sys
from pathlib import Path

PLAN = "docs/modernization-plan.md"
PAGE_ROOT = "docs/modernization-plan"

# The plan is CRLF with no byte-order mark in the working copy and the new pages
# must match; `.gitattributes` sets no `text` rule for Markdown, so what is
# written is what lands in the index.
NEWLINE = "\r\n"

# ---------------------------------------------------------------------------
# The pages: the section that moves, the file it moves to, the one sentence of
# scope it gains, and the clause that completes its back-link. The file name is
# the section heading's GitHub slug, so `# Appendix B Inventory` alone on its page
# still slugs to `appendix-b-inventory` and an inbound link can keep its fragment.

PAGES = (
    ("## Known defects",
     "known-defects.md",
     "The bugs the port has found, each naming the workstream that fixes it. Cited by number (K1…) from tickets, documents and code comments.",
     "that page says how the register is used"),
    ("## Appendix A Spike results",
     "appendix-a-spike-results.md",
     "What the baseline survey's spike measured and still measures: the source patches it applies, the compile result per project, and the runtime results.",
     "*Where we are starting from* there summarises what this established"),
    ("## Appendix B Inventory",
     "appendix-b-inventory.md",
     "What the baseline survey counted: the size of the tree, the compiler constants to preserve, the wire contracts, the tests, the checked-in bulk and the local toolchain.",
     "*Where we are starting from* there summarises what this established"),
)

# ---------------------------------------------------------------------------
# The edits, each asserted to match exactly once in the text named.

# Links in the moved text that were written from `docs/` and are read from
# `docs/modernization-plan/` once the text moves. The section is part of each
# entry, so a link rewritten in the wrong section fails the run.
MOVED_LINKS = (
    ("## Appendix A Spike results",
     "[reorganization](#repository-layout)",
     "[reorganization](../modernization-plan.md#repository-layout)"),
    ("## Appendix A Spike results",
     "[WS4](#ws4-catalog-store)",
     "[WS4](../modernization-plan.md#ws4-catalog-store)"),
    ("## Appendix B Inventory",
     "[Repository layout](#repository-layout)",
     "[Repository layout](../modernization-plan.md#repository-layout)"),
    ("## Appendix B Inventory",
     "[docs/reference/compiler-defines.md](reference/compiler-defines.md)",
     "[docs/reference/compiler-defines.md](../reference/compiler-defines.md)"),
)

# The defect in the K41 row. GitHub splits a table row on every `|` that is not
# backslash-escaped, inside inline code as readily as outside it, so this term
# gave that row six cells.
K41_PIPE = ("`Name~Atomicity|Name~References`", "`Name~Atomicity\\|Name~References`")

# The plan's own links into a moved section, as (anchor, times it occurs). The
# count is part of the check: `[Appendix B](#appendix-b-inventory)` is written
# twice, in *Where we are starting from* and in a WS1 work-item row, and a rule
# of "exactly once" would reject the very file it was written for.
INBOUND = (
    ("known-defects", 1),
    ("appendix-a-spike-results", 1),
    ("appendix-b-inventory", 2),
)

# Sentences of the plan that are about where the three sections are. Each must
# match exactly once in the retained plan.
PROSE = (
    ("- **Known defects** (K1…) are bugs already found. Each names the workstream that fixes it.",
     "- **Known defects** (K1…) are bugs already found, on [their own page](modernization-plan/known-defects.md). Each names the workstream that fixes it."),
    ("- \"Verified\" means observed by running code during the baseline survey; \"static\" means inferred from reading code.",
     "- \"Verified\" means observed by running code during the baseline survey; \"static\" means inferred from reading code."
     + NEWLINE +
     "- Three sections that used to be in this document are pages beside it now, under `modernization-plan/`: the [known defects](modernization-plan/known-defects.md) register, [Appendix A Spike results](modernization-plan/appendix-a-spike-results.md) and [Appendix B Inventory](modernization-plan/appendix-b-inventory.md). Every workstream section is still here, so a ticket's `architecture:` anchor still resolves."),
    ("- Each known defect is fixed inside the named work item with its reproduction test;",
     "- Each [known defect](modernization-plan/known-defects.md) is fixed inside the named work item with its reproduction test;"),
)

# ---------------------------------------------------------------------------
# The reference scan

# Folders it does not read: an archived ticket is a record of what was true when
# it was written and is not repointed, `legacy/` is parked code, and the other two
# are generated. `split_plan.py` excludes itself because it is the one file that
# has to name the retired anchors in order to check that nothing else does.
SCAN_SKIP_PREFIXES = ("tickets/complete/", "legacy/", ".runs/", "tickets/.logs/")
SCAN_SKIP_PATHS = ("tools/docs-split-plan/split_plan.py",)

_PLAN_REFERENCE = re.compile(r"modernization-plan\.md(?:#([A-Za-z0-9._-]+))?")
_MOVED_ANCHORS = ("known-defects", "appendix-a-spike-results", "appendix-b-inventory")

_SEPARATOR_ROW = re.compile(r"^\|(?:\s*:?-{3,}:?\s*\|)+$")
_CELL_SPLIT = re.compile(r"(?<!\\)\|")


def repo_root():
    """The repository root, two folders above this script."""
    return Path(__file__).resolve().parents[2]


def prose_words():
    """`prose_words` from the size-check tool, which is what counts a page's words."""
    sys.path.insert(0, str(repo_root() / "tools" / "docs-size-check"))
    import check_size
    return check_size.prose_words


def decode(raw, shown):
    """Text, with line endings normalized to CRLF as a checkout produces them.

    `core.autocrlf` is `true` in this repository and `.gitattributes` sets no
    `text` rule for Markdown, so the plan is CRLF in the working copy and LF in
    the index: `git show` hands back the LF form. Normalizing here is what makes
    the byte-for-byte comparison the comparison a reader cares about - the text as
    it sits in a working copy - rather than one that depends on which of the two
    forms it was read from.
    """
    if raw.startswith(b"\xef\xbb\xbf"):
        raise SystemExit("%s has a byte-order mark; the plan and its pages have none" % shown)
    text = raw.decode("utf-8")
    return text.replace("\r\n", "\n").replace("\r", "\n").replace("\n", NEWLINE)


def read_at_revision(revision, path):
    """The file's text at `revision`, read as bytes so nothing renormalizes it."""
    raw = subprocess.run(["git", "show", "%s:%s" % (revision, path)], cwd=str(repo_root()),
                         check=True, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL).stdout
    return decode(raw, "%s:%s" % (revision, path))


def read_working(path):
    with io.open(str(repo_root().joinpath(*path.split("/"))), "rb") as stream:
        return decode(stream.read(), path)


def cells(row):
    """A table row's cells as GitHub divides them: on every `|` that is not escaped.

    Inline code does not shield a pipe - which is the whole of the K41 defect -
    so this must not try to be cleverer than the renderer.
    """
    parts = _CELL_SPLIT.split(row)
    if parts[0].strip() or parts[-1].strip():
        raise SystemExit("table row does not start and end with a pipe: %s" % row[:80])
    return parts[1:-1]


def replace_once(text, old, new, where):
    found = text.count(old)
    if found != 1:
        raise SystemExit("%s: %r occurs %d times, expected 1" % (where, old[:70], found))
    return text.replace(old, new)


def reverse_rewrites(text, heading):
    """Undo this script's edits, so what is left can be compared with the original."""
    for section, old, new in MOVED_LINKS:
        if section == heading:
            text = text.replace(new, old)
    if heading == "## Known defects":
        text = text.replace(K41_PIPE[1], K41_PIPE[0])
    return text


def check_working_encoding():
    """The plan on disk is CRLF with no byte-order mark - which is why NEWLINE is."""
    with io.open(str(repo_root().joinpath(*PLAN.split("/"))), "rb") as stream:
        raw = stream.read()
    if raw.startswith(b"\xef\xbb\xbf"):
        raise SystemExit("%s has a byte-order mark in the working copy" % PLAN)
    if raw.count(b"\n") != raw.count(b"\r\n"):
        raise SystemExit("%s is not CRLF throughout in the working copy" % PLAN)
    print("%s in the working copy: CRLF, no byte-order mark, so the pages are written that way" % PLAN)


def split_sections(plan_text):
    """The plan's lines, and for each moved section its (start, end) line indices."""
    lines = plan_text.split(NEWLINE)
    heads = [index for index, line in enumerate(lines) if line.startswith("## ")]
    spans = {}
    for heading, _, _, _ in PAGES:
        at = [index for index in heads if lines[index] == heading]
        if len(at) != 1:
            raise SystemExit("%r occurs %d times as a section heading, expected 1" % (heading, len(at)))
        start = at[0]
        following = [index for index in heads if index > start]
        spans[heading] = (start, following[0] if following else len(lines))
    return lines, spans


def build(revision):
    """The text of the three pages and of the retained plan, with every check made."""
    check_working_encoding()
    plan_text = read_at_revision(revision, PLAN) if revision else read_working(PLAN)
    lines, spans = split_sections(plan_text)
    count_words = prose_words()
    print("%s at %s: %d lines, %d words of prose"
          % (PLAN, revision or "the working copy", len(lines) - 1, count_words(plan_text)))

    written = {}
    for heading, name, scope, back in PAGES:
        start, end = spans[heading]
        section = lines[start:end]
        if section[1] != "":
            raise SystemExit("%r is not followed by a blank line" % heading)
        if section[-1] != "":
            raise SystemExit("%r does not end with a blank line" % heading)
        body = section[2:-1]
        deeper = [line for line in body if line.startswith("###")]
        if deeper:
            raise SystemExit("%r has a subheading (%r); only the first line's level is meant to change"
                             % (heading, deeper[0][:60]))
        moved = NEWLINE.join(body)
        for section_heading, old, new in MOVED_LINKS:
            if section_heading == heading:
                moved = replace_once(moved, old, new, name)
        if heading == "## Known defects":
            moved = replace_once(moved, K41_PIPE[0], K41_PIPE[1], name)
            wide = [row for row in moved.split(NEWLINE)
                    if row.startswith("| K") and len(cells(row)) != 5]
            if wide:
                raise SystemExit("%d of the register's rows do not have five cells: %s"
                                 % (len(wide), ", ".join(row[:8] for row in wide)))
            counted = [row for row in moved.split(NEWLINE) if row.startswith("| K")]
            print("    the register: %d defect rows, every one of them five cells" % len(counted))
        page = NEWLINE.join(
            ["# " + heading[3:], "", scope, "",
             "Part of the [modernization plan](../modernization-plan.md); %s." % back, ""] +
            moved.split(NEWLINE)) + NEWLINE
        # The move is a move: strip what was added and undo what was rewritten,
        # and what is left has to be the bytes that were cut.
        back_again = reverse_rewrites(NEWLINE.join(page.split(NEWLINE)[6:-1]), heading)
        if back_again != NEWLINE.join(body):
            raise SystemExit("%s is not the text cut from %r" % (name, heading))
        written["%s/%s" % (PAGE_ROOT, name)] = page
        print("    %-30s %5d words, %3d lines moved byte for byte"
              % (name, count_words(page), len(body)))

    # The retained plan: the three spans dropped, the links into them repointed,
    # and the sentences that say where they are brought up to date.
    dropped = set()
    for heading, _, _, _ in PAGES:
        dropped.update(range(*spans[heading]))
    kept = [line for index, line in enumerate(lines) if index not in dropped]
    plan = NEWLINE.join(kept).rstrip("\r\n") + NEWLINE

    pages_by_anchor = {name[:-len(".md")]: name for _, name, _, _ in PAGES}
    folder = PAGE_ROOT.split("/")[-1]
    for anchor, times in INBOUND:
        fragment = "](#%s)" % anchor
        found = plan.count(fragment)
        if found != times:
            raise SystemExit("the plan links %s %d times, expected %d" % (fragment, found, times))
        plan = plan.replace(fragment, "](%s/%s)" % (folder, pages_by_anchor[anchor]))
        print("    repointed %d link%s to #%s" % (times, "" if times == 1 else "s", anchor))
    for old, new in PROSE:
        plan = replace_once(plan, old, new, PLAN)
    print("    brought %d sentences of the plan's own prose up to date" % len(PROSE))
    left_over = [anchor for anchor in _MOVED_ANCHORS if "](#%s)" % anchor in plan]
    if left_over:
        raise SystemExit("the plan still links a moved section: %s" % ", ".join(left_over))

    plan_lines = plan.split(NEWLINE)
    doubles = [index + 1 for index in range(len(plan_lines) - 1)
               if plan_lines[index] == "" and plan_lines[index + 1] == ""]
    if doubles:
        raise SystemExit("the retained plan has a blank line followed by a blank line, at %s"
                         % ", ".join(str(line) for line in doubles))
    if not plan.endswith(NEWLINE) or plan.endswith(NEWLINE * 2):
        raise SystemExit("the retained plan does not end with exactly one line terminator")
    written[PLAN] = plan
    print("    %-30s %5d words, %3d lines (was %d)"
          % (PLAN, count_words(plan), len(plan_lines) - 1, len(lines) - 1))

    for path, text in written.items():
        if text.startswith("﻿"):
            raise SystemExit("%s would be written with a byte-order mark" % path)
        if text.count("\n") != text.count(NEWLINE):
            raise SystemExit("%s would be written with a bare line feed" % path)
    print("    all %d files CRLF, no byte-order mark" % len(written))
    return written


# ---------------------------------------------------------------------------
# The scan

def in_code_span(line, column):
    """Whether `column` of `line` falls inside a backtick-delimited code span.

    An odd number of backticks before it means a span is open. Rough, and
    deliberately so: what it is for is telling a *link* a reader can follow, or a
    ticket's `architecture:` header, apart from a backquoted string that some
    document quotes in order to talk about it - the ticket that ran this split,
    and this folder's README, both name the retired anchors that way.
    """
    return line.count("`", 0, column) % 2 == 1


def grep_lines(revision):
    """Every tracked line naming the plan, as (path, line number, line text).

    `git grep` rather than a read of every tracked file: the tree holds 4,500
    files and reading each one at a revision costs a `git show` apiece, which
    takes minutes. `-I` skips the binaries for the same reason the per-file read
    skipped them - a binary holds no link to follow.
    """
    command = ["git", "grep", "-n", "-I", "-F", "-e", "modernization-plan.md"]
    if revision:
        command.append(revision)
    found = subprocess.run(command, cwd=str(repo_root()), capture_output=True, text=True,
                           encoding="utf-8", errors="replace")
    if found.returncode not in (0, 1):      # 1 is "no match", which is not an error
        raise SystemExit("git grep failed: %s" % found.stderr.strip())
    prefix = revision + ":" if revision else ""
    lines = []
    for raw in found.stdout.split("\n"):
        if not raw:
            continue
        if prefix and not raw.startswith(prefix):
            raise SystemExit("unexpected git grep output: %s" % raw[:80])
        path, number, text = raw[len(prefix):].split(":", 2)
        if path.startswith(SCAN_SKIP_PREFIXES) or path in SCAN_SKIP_PATHS:
            continue
        lines.append((path, int(number), text))
    return lines


def scan(lines, shown):
    """Count the references, and report the ones that still point at a moved section."""
    total = anchored = 0
    files = set()
    following = []
    for path, number, line in lines:
        for match in _PLAN_REFERENCE.finditer(line):
            total += 1
            files.add(path)
            if match.group(1):
                anchored += 1
            if match.group(1) in _MOVED_ANCHORS and not in_code_span(line, match.start()):
                following.append("%s:%d: %s" % (path, number, match.group(0)))
    print("%s: %d references to the plan over %d files, %d of them anchored"
          % (shown, total, len(files), anchored))
    return following


def check_references(revision, written):
    """The before and after scan, with the written files standing in for their paths.

    This runs *before* anything is written, which is what lets it gate the write:
    the files this script produces are scanned as the text it is about to write,
    and every other file as it stands in the working copy - so a link in
    `AGENTS.md` or `docs/reference/compiler-defines.md` that still points at a
    moved section fails the run rather than being left behind. The link checker
    would not catch those: it reads `docs/` only, and nothing reports a link into
    `docs/` from outside it.
    """
    scan(grep_lines(revision), "before (%s)" % (revision or "the working copy"))
    after = [entry for entry in grep_lines(None) if entry[0] not in written]
    for path in sorted(written):
        for number, line in enumerate(written[path].split(NEWLINE), 1):
            if "modernization-plan.md" in line:
                after.append((path, number, line))
    following = scan(after, "after ")
    if following:
        raise SystemExit("these still point at a moved section:\n    " + "\n    ".join(following))
    print("    nothing points at #known-defects, #appendix-a-spike-results or #appendix-b-inventory")


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Move the modernization plan's record sections onto pages of their own.")
    parser.add_argument("--revision", metavar="REV", required=True,
                        help="read the plan at this revision, which has to be the commit before the split "
                             "(no default; see this script's docstring). --revision '' reads the working copy")
    parser.add_argument("--out", metavar="DIR",
                        help="write the four files below DIR instead of into the repository (for re-verification)")
    parser.add_argument("--dry-run", action="store_true", help="check and report, write nothing")
    args = parser.parse_args(argv)

    written = build(args.revision or None)
    check_references(args.revision or None, written)
    if args.dry_run:
        print("checked, wrote nothing (--dry-run)")
        return 0
    base = Path(args.out) if args.out else repo_root()
    for path, text in sorted(written.items()):
        target = base.joinpath(*path.split("/"))
        target.parent.mkdir(parents=True, exist_ok=True)
        with io.open(str(target), "w", encoding="utf-8", newline="") as stream:
            stream.write(text)
    print("wrote %d files below %s" % (len(written), base))
    return 0


if __name__ == "__main__":
    sys.exit(main())
