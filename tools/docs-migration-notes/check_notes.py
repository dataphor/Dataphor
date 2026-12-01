#!/usr/bin/env python3
"""Check the invariants of the migration notes: the index and its pages.

The record is one page per kind of thing an application contains, each holding one
table, one entry per row, and every entry carries a `Look for` cell naming the
literal strings an application would contain if the change affects it. This checks
the things that would otherwise break it silently - a row whose cell count has
drifted from its table's header (which breaks the whole table's rendering, and
which neither the link check nor the size check looks at), a bare pipe inside a
code span (which is how such a drift happens), an entry that landed with no
`Look for` cell, a page assignment in pages.tsv that no longer matches the text it
was made for, and a page that no index links to.

Python 3 standard library only, no network. See README.md in this folder for the
cell format, the page set and the word limit (which `tools/docs-size-check`
enforces over the real files; nothing here counts words).
"""

import argparse
import hashlib
import re
import sys
from pathlib import Path

# ---------------------------------------------------------------------------
# Configuration. Each of these values lives here and nowhere else.

# The index, the folder its pages live in, and the file recording which page each
# entry is on. The index holds no entries: it says what the record is, how to run
# a pass over an application with it, and where each page is.
INDEX = "docs/migration-notes.md"
PAGE_ROOT = "docs/migration-notes"
PAGES_TSV = "tools/docs-migration-notes/pages.tsv"

# The documentation index, which lists the pages beside the architecture pages. A
# page linked from neither it nor the index is a page a reader cannot reach, and
# the link check cannot see that: it reports a link that points at nothing, never
# a file that nothing points at.
README = "docs/README.md"

# The first-level pages. The taxonomy is what an application *contains*, not which
# subsystem changed, because the reader this record serves walks an application's
# artifacts looking for the ones a change can touch. An entry that fits none of
# these is a finding to raise, not a page to add quietly. A second level appears
# only where a page's measured size needs one - a child page under a folder named
# after the parent, the shape docs/architecture/ has.
PAGES = (
    "d4-language.md",
    "d4-transactions.md",
    "d4-values.md",
    "catalog-and-libraries.md",
    "devices-and-connections.md",
    "forms-and-the-windows-client.md",
    "extensions-engine.md",
    "extensions-catalog.md",
    "extensions-client-and-protocol.md",
    "extensions-user-interface.md",
    "extensions-platform.md",
    "deployment-and-hosting.md",
    "command-line-tools.md",
    "building-from-source.md",
)

# The header the pages' tables carry, and the column this tool is about.
COLUMNS = ("Status", "Change", "Look for", "What to do")
LOOK_FOR = "Look for"

# The form an entry with nothing greppable uses: `nothing literal - <how to tell
# instead>`. A cell holding neither a backtick nor this prefix is prose rather
# than a search list, which is reported but left to a reader to judge.
NOTHING_LITERAL = "nothing literal"

# How many words of the Change cell pages.tsv carries, so a human can read it.
FIRST_WORDS = 8

_BACKSLASH = "\\"
_SEPARATOR_ROW = re.compile(r"^\|(?:\s*:?-{3,}:?\s*\|)+$")
_LINK = re.compile(r"\]\(([^)]+)\)")

# ---------------------------------------------------------------------------
# Reading a table


def split_cells(row):
    """The cells of a Markdown table row, split on **unescaped** pipes only.

    `\\|` is content - it is how a pipe is written inside a table cell, and five
    rows of the record need it - so a split on every pipe would find phantom
    cells in exactly the rows that are hardest to eyeball. The border pipes a
    GitHub row opens and closes with produce an empty field at each end, which is
    dropped the way a renderer drops it; an empty cell in the middle is kept,
    which is what an unfilled `Look for` cell is.
    """
    fields = []
    current = []
    position = 0
    while position < len(row):
        char = row[position]
        if char == _BACKSLASH and position + 1 < len(row):
            current.append(row[position:position + 2])
            position += 2
            continue
        if char == "|":
            fields.append("".join(current))
            current = []
            position += 1
            continue
        current.append(char)
        position += 1
    fields.append("".join(current))
    # NOTE: this drops an empty field at either *end*, which is a border pipe. `Look for` is third
    # of four, so an unfilled cell is interior and survives; were the column ever moved to the end,
    # an unfilled row would read as three cells and be reported as a cell-count error instead.
    if fields and not fields[0].strip():
        fields.pop(0)
    if fields and not fields[-1].strip():
        fields.pop()
    return fields


def code_spans(text):
    """The content of each backtick code span of a line, as (start, end) offsets.

    CommonMark's rule: a run of n backticks opens a span and the next run of
    exactly n closes it. Worth getting right rather than approximating with one
    regular expression, because this is what finds the bare pipe that splits a
    cell, and a mis-paired span would look at the wrong text.
    """
    spans = []
    position = 0
    while True:
        open_at = text.find("`", position)
        if open_at < 0:
            return spans
        length = 1
        while open_at + length < len(text) and text[open_at + length] == "`":
            length += 1
        search = open_at + length
        while True:
            close_at = text.find("`" * length, search)
            if close_at < 0:
                return spans
            after = close_at + length
            if after < len(text) and text[after] == "`":
                # A longer run than we opened with: not a closer, keep looking.
                search = after
                while search < len(text) and text[search] == "`":
                    search += 1
                continue
            break
        spans.append((open_at + length, close_at))
        position = close_at + length


def bare_pipes_in_code(row):
    """Offsets of pipes inside a code span of `row` that are not escaped.

    GitHub splits a table row on its pipes *before* it parses the inline markup,
    so a pipe inside a code span still ends the cell: the span renders in pieces
    and the row grows a column. Two rows of the record shipped this way. The fix
    is to write the pipe as `\\|`, which the table parser unescapes back to a
    pipe inside the span.
    """
    # NOTE: a pipe preceded by an *escaped backslash* reads as escaped here and as a cell boundary
    # in split_cells, which is the correct reading. No row of the record contains that pair, and if
    # one ever does the disagreement is loud rather than silent - the row's cell count is reported.
    found = []
    for start, end in code_spans(row):
        for offset in range(start, end):
            if row[offset] == "|" and not (offset and row[offset - 1] == _BACKSLASH):
                found.append(offset)
    return found


def entry_key(change):
    """The identity of an entry: the first 12 hex digits of its Change cell's SHA-1.

    Position cannot be the identity - each page is appended to, and a positional
    key would renumber every later entry's line on each append. Hashing the text
    instead means an append renumbers nothing and an *edit* is detected rather
    than silently inheriting another entry's line.
    """
    return hashlib.sha1(change.strip().encode("utf-8")).hexdigest()[:12]


def first_words(change, count=FIRST_WORDS):
    return " ".join(change.strip().split()[:count])


class Entry:
    def __init__(self, page, line, row, cells, columns):
        self.page, self.line = page, line
        self.cells = cells
        self.columns = columns
        self.change = self.cell("Change")
        self.look_for = self.cell(LOOK_FOR)
        self.key = entry_key(self.change)

    def cell(self, column):
        """The named cell, or empty where the table's header has no such column.

        A table whose header has already been reported as wrong still parses,
        so that one malformed heading does not hide the rest of the findings.
        """
        return self.cells[self.columns.index(column)].strip() if column in self.columns else ""

    @property
    def filled(self):
        return bool(self.look_for)

    @property
    def nothing_literal(self):
        """The cell says the entry has no string to search for, rather than naming terms."""
        return self.look_for.lower().startswith(NOTHING_LITERAL)


def parse(text, page):
    """One page's entries, and a finding for any table whose shape is wrong.

    Columns are read from each table's own header row rather than assumed by
    position, so a table that has not grown a column is reported instead of
    having its cells silently misread. A page is expected to hold one table, but
    a second one is read as a table rather than as entries: `columns` is reset by
    the first line that is not part of a table.
    """
    findings = []
    entries = []
    columns = None
    for number, raw in enumerate(_normalise(text).split("\n"), 1):
        row = raw.rstrip()
        if not row.startswith("|"):
            columns = None
            continue
        for offset in bare_pipes_in_code(row):
            findings.append(Finding(page, number, "pipe", "bare pipe inside a code span at column %d; write it as %s|" % (offset + 1, _BACKSLASH)))
        cells = split_cells(row)
        if columns is None:
            columns = tuple(cell.strip() for cell in cells)
            if columns != COLUMNS:
                findings.append(Finding(page, number, "header", "table header is %s, expected %s" % (" | ".join(columns), " | ".join(COLUMNS))))
            continue
        if _SEPARATOR_ROW.match(row):
            if len(cells) != len(columns):
                findings.append(Finding(page, number, "cells", "separator row has %d cells, its table's header has %d" % (len(cells), len(columns))))
            continue
        if len(cells) != len(columns):
            findings.append(Finding(page, number, "cells", "row has %d cells, its table's header has %d" % (len(cells), len(columns))))
            continue
        entries.append(Entry(page, number, row, cells, columns))
    return entries, findings


def _normalise(text):
    if text.startswith("﻿"):
        text = text[1:]
    return text.replace("\r\n", "\n").replace("\r", "\n")


def links(text):
    """The link targets of a Markdown text, in order, with any anchor removed."""
    return [target.split("#", 1)[0] for target in _LINK.findall(_normalise(text))]


# ---------------------------------------------------------------------------
# Reading the page assignment

PAGES_HEADER = ("page", "key", "first_words")


class Assignment:
    def __init__(self, line, page, key, words):
        self.line, self.page, self.key, self.first_words = line, page, key, words


def parse_pages(text, path=PAGES_TSV):
    """The page assignment, and a finding for any line that is not one."""
    findings = []
    assignments = []
    seen = {}
    for number, raw in enumerate(_normalise(text).split("\n"), 1):
        row = raw.rstrip("\t ")
        if not row:
            continue
        fields = row.split("\t")
        if number == 1:
            if tuple(fields) != PAGES_HEADER:
                findings.append(Finding(path, number, "malformed", "header is %s, expected %s" % ("/".join(fields), "/".join(PAGES_HEADER))))
            continue
        if len(fields) != len(PAGES_HEADER):
            findings.append(Finding(path, number, "malformed", "%d tab-separated fields, expected %d" % (len(fields), len(PAGES_HEADER))))
            continue
        assignment = Assignment(number, *fields)
        if assignment.key in seen:
            findings.append(Finding(path, number, "malformed", "key %s is already assigned on line %d" % (assignment.key, seen[assignment.key])))
            continue
        seen[assignment.key] = number
        assignments.append(assignment)
    return assignments, findings


def page_is_declared(page, pages=PAGES, page_root=PAGE_ROOT):
    """Whether `page` is a declared page or a child of one.

    A child page is `<page_root>/<parent stem>/<anything>.md`, which is the shape
    a page that outgrows the word limit splits into.
    """
    prefix = page_root + "/"
    if not page.startswith(prefix) or not page.endswith(".md"):
        return False
    rest = page[len(prefix):]
    if "/" not in rest:
        return rest in pages
    parent, child = rest.split("/", 1)
    return parent + ".md" in pages and "/" not in child


# ---------------------------------------------------------------------------
# Checking

# The finding kinds that fail the check. `form` is the one that is only reported:
# a cell a reader should look at rather than a rule the tool can settle.
ERROR_KINDS = ("pipe", "cells", "header", "unfilled", "duplicate", "unkeyed", "stray", "changed",
               "malformed", "page", "unreadable", "index", "unlinked", "unlisted", "empty")


class Finding:
    def __init__(self, path, line, kind, message):
        self.path, self.line, self.kind, self.message = path, line, kind, message

    @property
    def is_error(self):
        return self.kind in ERROR_KINDS

    def __str__(self):
        where = "%s:%d" % (self.path, self.line) if self.line else self.path
        return "%s: %s" % (where, self.message) if where else self.message


class Report:
    def __init__(self):
        self.findings = []
        self.entries = 0
        self.nothing_literal = 0    # cells that name no string to search for
        self.page_counts = []       # (page, entries)

    @property
    def errors(self):
        return sum(1 for finding in self.findings if finding.is_error)


def repo_root():
    """The repository root, derived from this script's own path.

    The script is tools/docs-migration-notes/check_notes.py, so the root is two
    folders above its own: the tool runs from any working directory and needs no
    .git to find itself.
    """
    return Path(__file__).resolve().parents[2]


def unreadable_reason(path):
    """Why a file could not be read, so a missing one is not reported as bad UTF-8."""
    return "no such file" if not Path(path).exists() else "cannot read as UTF-8"


def read_text(path):
    try:
        with open(path, encoding="utf-8-sig", newline="") as stream:
            return stream.read()
    except (OSError, UnicodeDecodeError):
        return None


def find_pages(root, page_root=PAGE_ROOT):
    """Every page under `page_root`, repository-relative, in page order.

    The pages are found on disk rather than read from PAGES, so that a page added
    without being declared, linked or assigned is reported rather than ignored.
    """
    folder = root.joinpath(*page_root.split("/"))
    return sorted(path.relative_to(root).as_posix() for path in folder.glob("**/*.md"))


def check(root=None, index=INDEX, pages_tsv=PAGES_TSV, readme=README, pages=PAGES, page_root=PAGE_ROOT):
    """Check the record below `root`; returns a Report of the findings."""
    root = Path(root) if root is not None else repo_root()
    report = Report()

    index_path = root.joinpath(*index.split("/"))
    index_text = read_text(index_path)
    if index_text is None:
        report.findings.append(Finding(index, 0, "unreadable", unreadable_reason(index_path)))
        return report

    page_paths = find_pages(root, page_root)
    if not page_paths:
        report.findings.append(Finding(page_root, 0, "empty", "no pages under %s" % page_root))
        return report

    # The index carries no entries. An entry appended to it is an entry no page
    # holds and no `Look for` grep of the pages will find.
    for number, raw in enumerate(_normalise(index_text).split("\n"), 1):
        if raw.startswith("|"):
            report.findings.append(Finding(index, number, "index", "the index holds a table row; entries belong on a page"))

    # Every page must be reachable. The link check reports a link that points at
    # nothing and says nothing about a page nothing links to, which is the way a
    # page goes missing from a reader's pass over an application.
    index_links = set(links(index_text))
    readme_path = root.joinpath(*readme.split("/"))
    readme_text = read_text(readme_path)
    if readme_text is None:
        report.findings.append(Finding(readme, 0, "unreadable", unreadable_reason(readme_path)))
        readme_links = set()
    else:
        readme_links = set(links(readme_text))
    prefix = page_root.rsplit("/", 1)[-1] + "/"
    for page in page_paths:
        relative = prefix + page[len(page_root) + 1:]
        if relative not in index_links:
            report.findings.append(Finding(page, 0, "unlinked", "no link to it from %s" % index))
        if relative not in readme_links:
            report.findings.append(Finding(page, 0, "unlisted", "no link to it from %s" % readme))

    entries = []
    for page in page_paths:
        text = read_text(root.joinpath(*page.split("/")))
        if text is None:
            report.findings.append(Finding(page, 0, "unreadable", "cannot read as UTF-8"))
            continue
        if not page_is_declared(page, pages, page_root):
            report.findings.append(Finding(page, 0, "page", "not a declared page or a child of one"))
        found, findings = parse(text, page)
        report.findings.extend(findings)
        entries.extend(found)
        report.page_counts.append((page, len(found)))

    pages_path = root.joinpath(*pages_tsv.split("/"))
    pages_text = read_text(pages_path)
    if pages_text is None:
        report.findings.append(Finding(pages_tsv, 0, "unreadable", unreadable_reason(pages_path)))
        assignments = []
    else:
        assignments, findings = parse_pages(pages_text, pages_tsv)
        report.findings.extend(findings)

    by_key = {}
    for entry in entries:
        first = by_key.setdefault(entry.key, entry)
        if first is not entry:
            # Two entries with the same Change text hash alike, so one pages.tsv
            # line would silently answer for both and the second entry's missing
            # assignment would go unreported.
            report.findings.append(Finding(entry.page, entry.line, "duplicate", "Change cell is identical to the entry at %s:%d (key %s)" % (first.page, first.line, entry.key)))
    # An assignment made before an entry's text was edited still names the entry
    # by its old hash. Matching the leftovers on page and first words tells that
    # case - the fix is to update the key - from an assignment for an entry that
    # is simply gone.
    by_opening = {}
    for entry in entries:
        by_opening.setdefault((entry.page, first_words(entry.change)), []).append(entry)
    assigned = {}
    for assignment in assignments:
        if not page_is_declared(assignment.page, pages, page_root):
            report.findings.append(Finding(pages_tsv, assignment.line, "page", "%s is not a declared page or a child of one" % assignment.page))
        entry = by_key.get(assignment.key)
        if entry is None:
            match = by_opening.get((assignment.page, assignment.first_words))
            if match:
                report.findings.append(Finding(pages_tsv, assignment.line, "changed", "entry text has changed under key %s; it is now %s (%s:%d)" % (assignment.key, match[0].key, match[0].page, match[0].line)))
            else:
                report.findings.append(Finding(pages_tsv, assignment.line, "stray", "key %s matches no entry of the record (%s)" % (assignment.key, assignment.first_words)))
            continue
        if entry.page != assignment.page:
            report.findings.append(Finding(pages_tsv, assignment.line, "changed", "entry %s is on %s, not %s" % (assignment.key, entry.page, assignment.page)))
        assigned[entry.key] = assignment

    for entry in entries:
        report.entries += 1
        report.nothing_literal += 1 if entry.nothing_literal else 0
        if not entry.filled:
            # The back-fill is finished, so an empty cell is now a new entry that
            # skipped the rule rather than work left to do.
            report.findings.append(Finding(entry.page, entry.line, "unfilled", "empty %s cell: %s" % (LOOK_FOR, first_words(entry.change))))
            continue
        if entry.key not in assigned:
            report.findings.append(Finding(entry.page, entry.line, "unkeyed", "%s cell is filled but no %s line assigns it a page (key %s)" % (LOOK_FOR, pages_tsv, entry.key)))
        if "`" not in entry.look_for and not entry.nothing_literal:
            report.findings.append(Finding(entry.page, entry.line, "form", "%s cell is neither backtick-quoted terms nor the '%s - …' form: %s" % (LOOK_FOR, NOTHING_LITERAL, entry.look_for)))

    report.findings.sort(key=lambda finding: (finding.path, finding.line))
    return report


def main(argv=None):
    parser = argparse.ArgumentParser(description="Check the migration notes' table shape, Look for cells and page assignment.")
    parser.add_argument("--root", metavar="DIR", help="read the record from DIR instead of the repository root")
    args = parser.parse_args(argv)
    if args.root is not None and not Path(args.root).is_dir():
        parser.error("not a directory: %s" % args.root)
    report = check(root=args.root)
    for finding in report.findings:
        print(finding)
    for page, entries in report.page_counts:
        print("%s: %d entries" % (page, entries))
    print("%d of the cells use the '%s' form" % (report.nothing_literal, NOTHING_LITERAL))
    print("%d entries on %d pages, %d errors" % (report.entries, len(report.page_counts), report.errors))
    return 1 if report.errors else 0


if __name__ == "__main__":
    sys.exit(main())
