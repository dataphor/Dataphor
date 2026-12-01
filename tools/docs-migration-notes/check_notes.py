#!/usr/bin/env python3
"""Check the invariants of docs/migration-notes.md and its page assignment.

The record is one table per section, one entry per row, and every entry carries a
`Look for` cell naming the literal strings an application would contain if the
change affects it. This checks the things that would otherwise break it silently -
a row whose cell count has drifted from its table's header (which breaks the whole
table's rendering, and which neither the link check nor the size check looks at), a
bare pipe inside a code span (which is how such a drift happens), and a page
assignment in pages.tsv that no longer matches the text it was made for. It also
reports the work the back-fill has left: an entry whose `Look for` cell is still
empty.

Python 3 standard library only, no network. See README.md in this folder for the
cell format, the declared page set and the word limit.
"""

import argparse
import hashlib
import re
import sys
from pathlib import Path

# ---------------------------------------------------------------------------
# Configuration. Each of these values lives here and nowhere else.

# The record, and the file recording which page each of its entries belongs on.
RECORD = "docs/migration-notes.md"
PAGES_TSV = "tools/docs-migration-notes/pages.tsv"

# The folder the record will be split into, and its declared first-level pages.
# The taxonomy is what an application *contains*, not which subsystem changed,
# because the reader this record serves walks an application's artifacts looking
# for the ones a change can touch. The set is fixed for the back-fill chain: an
# entry that fits none of these is a finding to raise, not a page to add quietly.
# A second level appears only where a page's measured total needs one - a child
# page under a folder named after the parent, the shape docs/architecture/ has.
PAGE_ROOT = "docs/migration-notes"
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

# Words one page of the record may hold. It is not the architecture pages' 1,500:
# README.md records why, and the gate that enforces it lands with the split
# (debt-split-the-migration-notes). Until then a page over the limit is reported
# and is not an error, because the page is still a plan rather than a file and the
# answer - a child page - is the split ticket's to write.
LIMIT = 4000

# The header the record's tables carry, and the column this tool is about.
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

    Position cannot be the identity - the record is appended to constantly, and a
    positional key would renumber every later entry's page assignment on each
    append. Hashing the text instead means an append renumbers nothing and an
    *edit* is detected rather than silently reassigning another entry's page.
    """
    return hashlib.sha1(change.strip().encode("utf-8")).hexdigest()[:12]


def first_words(change, count=FIRST_WORDS):
    return " ".join(change.strip().split()[:count])


def row_words(row):
    """The entry's size, counted over the **raw row** as `wc -w` counts it.

    The row's own pipes are words to `wc -w`, and so to check_size.py, which is
    what will measure these pages once the split lands - so they are counted
    here too, or a page measured at the limit would land over it. An entry is one
    line and so can hold no fenced code block, which is why this needs none of
    the size check's fence machinery: the rule for a single line is the same in
    both tools, so these totals are comparable with its page counts.
    """
    return len(row.split())


class Entry:
    def __init__(self, path, line, section, row, cells, columns):
        self.path, self.line, self.section = path, line, section
        self.cells = cells
        self.columns = columns
        self.change = self.cell("Change")
        self.look_for = self.cell(LOOK_FOR)
        self.key = entry_key(self.change)
        self.words = row_words(row)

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


def parse(text, path=RECORD):
    """The record's entries, and a finding for any table whose shape is wrong.

    Columns are read from each table's own header row rather than assumed by
    position, so a table that has not grown the new column is reported instead of
    having its cells silently misread.
    """
    findings = []
    entries = []
    section = None
    columns = None
    # NOTE: one table per `##` section. The first row of a section's table is its header; a section
    # that ever grew a *second* table would have that table's header read as an entry whose Change
    # cell is the word "Change". If the record gains a second table under an entry heading, reset
    # `columns` on the blank line that ends a table rather than on the heading alone.
    for number, raw in enumerate(_normalise(text).split("\n"), 1):
        row = raw.rstrip()
        if row.startswith("## "):
            section, columns = row[3:].strip(), None
            continue
        if not row.startswith("|"):
            continue
        for offset in bare_pipes_in_code(row):
            findings.append(Finding(path, number, "pipe", "bare pipe inside a code span at column %d; write it as %s|" % (offset + 1, _BACKSLASH)))
        cells = split_cells(row)
        if columns is None:
            columns = tuple(cell.strip() for cell in cells)
            if columns != COLUMNS:
                findings.append(Finding(path, number, "header", "table header is %s, expected %s" % (" | ".join(columns), " | ".join(COLUMNS))))
            continue
        if _SEPARATOR_ROW.match(row):
            if len(cells) != len(columns):
                findings.append(Finding(path, number, "cells", "separator row has %d cells, its table's header has %d" % (len(cells), len(columns))))
            continue
        if len(cells) != len(columns):
            findings.append(Finding(path, number, "cells", "row has %d cells, its table's header has %d" % (len(cells), len(columns))))
            continue
        entries.append(Entry(path, number, section, row, cells, columns))
    return entries, findings


def _normalise(text):
    if text.startswith("﻿"):
        text = text[1:]
    return text.replace("\r\n", "\n").replace("\r", "\n")


# ---------------------------------------------------------------------------
# Reading the page assignment

PAGES_HEADER = ("section", "key", "page", "first_words")


class Assignment:
    def __init__(self, line, section, key, page, words):
        self.line, self.section, self.key, self.page, self.first_words = line, section, key, page, words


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
    a page that outgrows the limit splits into.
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

# The finding kinds that fail the check. The two that are only reported are the
# back-fill's own state: `pending` is an entry whose cell is not filled yet, and
# `over` is a planned page that has grown past the limit before the split ticket
# can give it a child page. `form` is a cell a reader should look at.
ERROR_KINDS = ("pipe", "cells", "header", "duplicate", "unkeyed", "stray", "changed", "malformed", "page", "unreadable", "section")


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
        self.filled = 0
        self.nothing_literal = 0    # filled cells that name no string to search for
        self.sections = []          # (section, entries, filled)
        self.page_totals = []       # (page, entries, words)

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


def section_names(entries):
    """The record's `##` headings, in the order they appear."""
    names = []
    for entry in entries:
        if entry.section not in names:
            names.append(entry.section)
    return names


def check(root=None, record=RECORD, pages_tsv=PAGES_TSV, limit=LIMIT, pages=PAGES, section=None):
    """Check the record below `root`; returns a Report of the findings.

    `section` narrows the per-entry findings - `pending`, `unkeyed` and `form` -
    to one `##` heading, which is how a back-fill ticket sees its own remaining
    work; the table-shape checks and the pages.tsv checks always cover the whole
    record, because a broken table elsewhere is still broken. A name matching no
    section is an error rather than an empty report.
    """
    root = Path(root) if root is not None else repo_root()
    report = Report()
    record_path = root.joinpath(*record.split("/"))
    record_text = read_text(record_path)
    if record_text is None:
        report.findings.append(Finding(record, 0, "unreadable", unreadable_reason(record_path)))
        return report
    entries, findings = parse(record_text, record)
    report.findings.extend(findings)

    pages_path = root.joinpath(*pages_tsv.split("/"))
    pages_text = read_text(pages_path)
    if pages_text is None:
        report.findings.append(Finding(pages_tsv, 0, "unreadable", unreadable_reason(pages_path)))
        assignments = []
    else:
        assignments, findings = parse_pages(pages_text, pages_tsv)
        report.findings.extend(findings)

    if section is not None and not any(entry.section == section for entry in entries):
        # A mistyped --section would otherwise report nothing and exit 0, which
        # reads exactly like a section with no work left in it.
        report.findings.append(Finding(record, 0, "section", "no section named '%s'; the record has %s" % (section, ", ".join("'%s'" % name for name in section_names(entries)))))

    by_key = {}
    for entry in entries:
        first = by_key.setdefault(entry.key, entry)
        if first is not entry:
            # Two entries with the same Change text hash alike, so one pages.tsv
            # line would silently answer for both and the second entry's missing
            # assignment would go unreported.
            report.findings.append(Finding(record, entry.line, "duplicate", "Change cell is identical to the entry at line %d (key %s)" % (first.line, entry.key)))
    # An assignment made before an entry's text was edited still names the entry
    # by its old hash. Matching the leftovers on section and first words tells
    # that case - the fix is to update the key - from an assignment for an entry
    # that is simply gone.
    by_opening = {}
    for entry in entries:
        by_opening.setdefault((entry.section, first_words(entry.change)), []).append(entry)
    assigned = {}
    for assignment in assignments:
        if not page_is_declared(assignment.page, pages, PAGE_ROOT):
            report.findings.append(Finding(pages_tsv, assignment.line, "page", "%s is not a declared page or a child of one" % assignment.page))
        entry = by_key.get(assignment.key)
        if entry is None:
            match = by_opening.get((assignment.section, assignment.first_words))
            if match:
                report.findings.append(Finding(pages_tsv, assignment.line, "changed", "entry text has changed under key %s; it is now %s (%s:%d)" % (assignment.key, match[0].key, record, match[0].line)))
            else:
                report.findings.append(Finding(pages_tsv, assignment.line, "stray", "key %s matches no entry of the record (%s)" % (assignment.key, assignment.first_words)))
            continue
        if entry.section != assignment.section:
            report.findings.append(Finding(pages_tsv, assignment.line, "changed", "entry %s is under '%s', not '%s'" % (assignment.key, entry.section, assignment.section)))
        assigned[entry.key] = assignment

    totals = {}
    counts = {}
    sections = []
    for entry in entries:
        if sections and sections[-1][0] == entry.section:
            sections[-1][1] += 1
            sections[-1][2] += 1 if entry.filled else 0
        else:
            sections.append([entry.section, 1, 1 if entry.filled else 0])
        report.entries += 1
        report.filled += 1 if entry.filled else 0
        report.nothing_literal += 1 if entry.nothing_literal else 0
        if section is not None and entry.section != section:
            continue
        if not entry.filled:
            # The back-fill's remaining work, not an error: an entry with no cell
            # yet is also not expected in pages.tsv, since one read decides both.
            report.findings.append(Finding(record, entry.line, "pending", "empty %s cell (%s): %s" % (LOOK_FOR, entry.section, first_words(entry.change))))
            continue
        if entry.key not in assigned:
            report.findings.append(Finding(record, entry.line, "unkeyed", "%s cell is filled but no %s line assigns it a page (key %s)" % (LOOK_FOR, pages_tsv, entry.key)))
        if "`" not in entry.look_for and not entry.nothing_literal:
            report.findings.append(Finding(record, entry.line, "form", "%s cell is neither backtick-quoted terms nor the '%s - …' form: %s" % (LOOK_FOR, NOTHING_LITERAL, entry.look_for)))
    report.sections = [tuple(row) for row in sections]

    for entry in entries:
        assignment = assigned.get(entry.key)
        if assignment is None:
            continue
        totals[assignment.page] = totals.get(assignment.page, 0) + entry.words
        counts[assignment.page] = counts.get(assignment.page, 0) + 1
    for page in sorted(totals):
        report.page_totals.append((page, counts[page], totals[page]))
        if totals[page] > limit:
            report.findings.append(Finding(page, 0, "over", "%d words in %d entries (limit %d): it needs a child page when the split lands" % (totals[page], counts[page], limit)))

    report.findings.sort(key=lambda finding: (finding.path, finding.line))
    return report


def main(argv=None):
    parser = argparse.ArgumentParser(description="Check the migration notes' table shape, Look for cells and page assignment.")
    parser.add_argument("--root", metavar="DIR", help="read the record from DIR instead of the repository root")
    parser.add_argument("--section", metavar="NAME", help="report per-entry findings for this ## heading only")
    args = parser.parse_args(argv)
    if args.root is not None and not Path(args.root).is_dir():
        parser.error("not a directory: %s" % args.root)
    report = check(root=args.root, section=args.section)
    for finding in report.findings:
        print(finding)
    for name, entries, filled in report.sections:
        print("%s: %d entries, %d filled, %d to fill" % (name, entries, filled, entries - filled))
    for page, entries, words in report.page_totals:
        print("%s: %d entries, %d words (limit %d)" % (page, entries, words, LIMIT))
    print("%d of the filled cells use the '%s' form" % (report.nothing_literal, NOTHING_LITERAL))
    print("%d entries, %d filled, %d to fill, %d errors" % (report.entries, report.filled, report.entries - report.filled, report.errors))
    return 1 if report.errors else 0


if __name__ == "__main__":
    sys.exit(main())
