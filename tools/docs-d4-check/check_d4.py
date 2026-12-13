#!/usr/bin/env python3
"""Check the plug-in class names that the documentation's D4 examples write.

Python 3 standard library only. See README.md in this folder for the rules.

A D4 example that writes `class "System.MemoryDevice"` is naming a *registered class* - the same
string an application writes, which the engine resolves against `ClassLoader.Classes` and against
nothing else. This reads the class names out of every ```d4 block under the roots it is given and
resolves each one against the inventory of registered classes that
`tests/goldens/registered-classes.txt` carries, by the rule the engine itself uses.
"""

import argparse
import os
import re
import sys


# A class definition is `class <string>` (docs/reference/d4-grammar.md, <class definition>), the
# string in either quoting form. Matched lower-case because the keyword *is* lower-case: the parser
# reaches it through Lexer.CheckSymbol, which compares with StringComparison.Ordinal
# (src/engine/DAE/Language/Lexer.cs), so `Class "..."` is not a class definition a reader could copy
# - it is a syntax error. Matched as a whole word because an attribute *name* that ends in `class`
# must not be read as one - hence the lookbehind, which also keeps the string `"class"` from
# opening a match.
# NOTE: a D4 comment inside a block is not stripped, so a class name written inside one would be
# checked as if it were code. No block under docs/ does that today (measured 2026-12-13: of the 783
# class strings in d4 blocks, none follows a `//` or sits inside a `/* */`). If one appears, strip
# D4 comments from a block's text before the names are taken out of it. That is a condition of
# the roots being documentation: pointing this tool at the D4 *source* trees instead would make
# comment-stripping mandatory on the first run, because almost every unresolved class string in
# libraries/, samples/, src/ and tests/libraries/ is a commented-out line (measured 2026-12-13).
CLASS = re.compile(r"""(?<![\w."'])class\s*(?:"([^"\r\n]*)"|'([^'\r\n]*)')""")

# The fence rule of tools/docs-link-check/check_links.py: three or more backticks or tildes, closed
# by the same character at least as many times, a backtick fence's info string holding no backtick.
# An unclosed fence runs to the end of the file. Written again here rather than imported because
# that checker *skips* fenced blocks and this one wants their contents: the two want opposite
# things of the same rule, and sharing a private function across that difference would tie each
# tool's reading of a block to the other's. One deliberate difference, the same way round as
# tools/docs-size-check makes it: the link checker treats a fence indented four spaces or more
# outside a list item as an indented code block rather than a fence, and this one takes it as a
# fence, because over-reading a block can only add a finding for a person to look at while
# under-reading one would let a bad class name through. No block under docs/ is indented that far
# today (measured 2026-12-13).
FENCE = re.compile(r"^[ \t]*(?P<fence>`{3,}|~{3,})(?P<info>.*)$")

# The info strings that mean "this block is D4". Compared case-insensitively on the first word, so
# that a page labelling a block ```D4 is gated rather than silently skipped.
D4_LABELS = ("d4",)


def d4_blocks(text):
    """(first content line number, text) for each fenced block labelled as D4."""
    blocks = []
    fence = None
    start = 0
    content = []
    for number, line in enumerate(_normalise(text).split("\n"), 1):
        if fence is None:
            opener = FENCE.match(line)
            if opener and not (opener.group("fence")[0] == "`" and "`" in opener.group("info")):
                info = opener.group("info").strip()
                label = info.split()[0].lower() if info else ""
                fence = (opener.group("fence")[0], len(opener.group("fence")), label in D4_LABELS)
                start = number + 1
                content = []
            continue
        stripped = line.strip()
        if len(stripped) >= fence[1] and stripped == fence[0] * len(stripped):
            if fence[2]:
                blocks.append((start, "\n".join(content)))
            fence = None
            continue
        content.append(line)
    if fence is not None and fence[2]:
        blocks.append((start, "\n".join(content)))
    return blocks


def class_names(text):
    """(line number, class name) for each `class "..."` in the D4 blocks of one document."""
    found = []
    for start, block in d4_blocks(text):
        for match in CLASS.finditer(block):
            group = 1 if match.group(1) is not None else 2
            # The line of the class name itself: a long page's reader should not be sent to the
            # line the fence opens on and left to find the name.
            found.append((start + block[:match.start(group)].count("\n"), match.group(group)))
    return found


def _suffixes(name):
    """A registered name and each of its suffixes that begins at a qualifier boundary.

    This is what the engine indexes a registered class under: `ClassLoader.Classes` is always past
    the size at which the list builds its name index (the System library alone registers over a
    thousand classes), and that index holds each name once per qualifier it carries, dequalified
    from the left (`Schema.Objects.IndexObject` in src/engine/DAE/Schema/Schema.cs).
    """
    out = [name]
    rest = name
    while "." in rest:
        rest = rest.split(".", 1)[1]
        out.append(rest)
    return out


class ClassIndex:
    """The registered class names, indexed the way a running engine resolves one."""

    def __init__(self, names):
        self.names = set(names)
        self.suffixes = {}
        for name in sorted(self.names):
            for suffix in _suffixes(name):
                self.suffixes.setdefault(suffix, []).append(name)

    def matches(self, written):
        """The registered names the written string resolves to: none, one, or ambiguously many.

        A name beginning with `.` is *rooted* and matches one name exactly, the dot dropped
        (`Schema.Objects.InternalIndexOfName`). Any other name matches a registered name it equals
        or is a suffix of, the suffix beginning at a qualifier boundary - which is why
        `class "MSSQLDevice"` reaches `MSSQLDevice.MSSQLDevice`. The comparison is case-sensitive,
        the index being an ordinary string dictionary: `class "system.memorydevice"` is reported by
        a running engine as *Class alias "system.memorydevice" not found*.
        """
        if written.startswith("."):
            return [written[1:]] if written[1:] in self.names else []
        return self.suffixes.get(written, [])


class ClassListError(Exception):
    pass


def read_class_list(path):
    """The class names of the registered-class inventory: its first, tab-separated column.

    A missing, unreadable or empty inventory raises rather than checking nothing: an inventory that
    came back short would report every example in the tree as a defect, and one that came back
    empty would make this check pass by looking at nothing.
    """
    try:
        with open(path, encoding="utf-8-sig", newline="") as stream:
            text = stream.read()
    except OSError as error:
        raise ClassListError("cannot read class list %s: %s" % (path, error.strerror))
    except UnicodeDecodeError:
        raise ClassListError("cannot read class list %s as UTF-8" % path)
    names = set()
    for line in _normalise(text).split("\n"):
        if line.strip() and not line.startswith("#"):
            names.add(line.split("\t")[0].strip())
    names.discard("")
    if not names:
        raise ClassListError("class list %s names no class" % path)
    return names


class Finding:
    def __init__(self, path, line, kind, message):
        self.path, self.line, self.kind, self.message = path, line, kind, message

    def __str__(self):
        return "%s:%d: %s: %s" % (self.path, self.line, self.kind, self.message)


class Report:
    def __init__(self):
        self.findings = []
        self.files = 0
        self.names = 0

    def count(self, kind):
        return sum(1 for f in self.findings if f.kind == kind)


class _Checker:
    def __init__(self, roots, classes, repo_root=None):
        self.roots = [os.path.realpath(root) for root in roots]
        self.repo_root = os.path.realpath(repo_root) if repo_root else _find_repo_root(self.roots[0])
        self.index = classes if isinstance(classes, ClassIndex) else ClassIndex(classes)
        self.report = Report()

    def display(self, path):
        base = self.repo_root if self.repo_root and _is_within(path, self.repo_root) else os.getcwd()
        try:
            return os.path.relpath(path, base).replace(os.sep, "/")
        except ValueError:
            return path.replace(os.sep, "/")

    def run(self):
        for root in self.roots:
            for folder, subfolders, files in os.walk(root):
                subfolders.sort()
                for name in sorted(files):
                    if name.lower().endswith(".md"):
                        self.check_file(os.path.join(folder, name))
        self.report.findings.sort(key=lambda f: (f.path, f.line))
        return self.report

    def check_file(self, path):
        self.report.files += 1
        shown = self.display(path)
        text = _read_or_none(path)
        if text is None:
            self.report.findings.append(Finding(shown, 1, "error", "cannot read as UTF-8"))
            return
        for line, written in class_names(text):
            self.report.names += 1
            matches = self.index.matches(written)
            # Every finding, not the first: the value of this check is the sweep.
            if not matches:
                self.report.findings.append(Finding(
                    shown, line, "error", 'not a registered class: class "%s"' % written))
            elif len(matches) > 1:
                self.report.findings.append(Finding(
                    shown, line, "error",
                    'matches more than one registered class (%s): class "%s"'
                    % (", ".join(matches), written)))


def _normalise(text):
    if text.startswith("﻿"):
        text = text[1:]
    return text.replace("\r\n", "\n").replace("\r", "\n")


def _read_or_none(path):
    try:
        with open(path, encoding="utf-8-sig", newline="") as stream:
            return _normalise(stream.read())
    except (OSError, UnicodeDecodeError):
        return None


def _find_repo_root(path):
    current = os.path.abspath(path)
    while True:
        if os.path.exists(os.path.join(current, ".git")):
            return current
        parent = os.path.dirname(current)
        if parent == current:
            return None
        current = parent


def _is_within(path, folder):
    try:
        return os.path.commonpath([path, folder]) == folder
    except ValueError:
        return False


def check(roots, classes, repo_root=None):
    """Check the class names of every *.md under roots against the registered-class names."""
    return _Checker(roots, classes, repo_root).run()


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Check the plug-in class names the documentation's D4 examples write.")
    parser.add_argument("roots", nargs="*", default=["docs"], metavar="ROOT",
                        help="folders to scan (default: docs)")
    parser.add_argument("--classes", metavar="FILE", required=True,
                        help="the registered-class inventory to resolve against, "
                             "tests/goldens/registered-classes.txt")
    args = parser.parse_args(argv)
    for root in args.roots:
        if not os.path.isdir(root):
            parser.error("not a directory: %s" % root)
    try:
        classes = read_class_list(args.classes)
    except ClassListError as error:
        parser.error(str(error))
    report = check(args.roots, classes)
    for finding in report.findings:
        print(finding)
    errors = report.count("error")
    print("%d files scanned, %d class names checked, %d errors" % (report.files, report.names, errors))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
