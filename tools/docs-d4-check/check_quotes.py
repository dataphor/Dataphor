#!/usr/bin/env python3
"""Check the documentation blocks that quote one of the product's own source files.

Python 3 standard library only. See README.md in this folder for the rules.

Two sections of the Developer's Guide teach how a scalar type is put together by showing a real
one, copied word for word out of `src/engine/DAE/Schema/DataTypes.d4`. Nothing else can see a copy
drift: every name in it is spelled correctly and the block parses, so neither the class-name check
beside this one nor a parser reports it. In 2026-12 the `Date` block was found publishing a width
of `10` where the engine has had `11` since 2008. This compares each quoted statement with the
statement it quotes.

The comparison is between *token sequences*, not text and not line ranges. Tokenizing first is
what lets the check survive ordinary edits: the source file is tabs and CRLF, the pages are
four-space indents and LF, and a page puts a closing brace and the following clause on one line
where the source splits them - all whitespace between tokens, so none of it is visible here and no
normalizer has to be written or later loosened. Matching each statement by *name* rather than by a
line range is what keeps the check from rotting the moment anything in the source file moves.
"""

import argparse
import collections
import os
import string
import sys

# Both checks want the contents of the same ```d4 fences out of the same pages, and read files the
# same way, so the extractor and the readers are shared. (The README's argument against importing
# the extractor from tools/docs-link-check is that *that* checker wants the opposite thing of the
# same fence rule; within one folder there is no such difference.) Run as a script, Python puts
# this folder on the import path, which is what test_check_d4.py already relies on under
# `unittest discover`.
from check_d4 import Finding, _find_repo_root, _normalise, _read_or_none, d4_blocks


DATA_TYPES = "src/engine/DAE/Schema/DataTypes.d4"

# One declared difference between a source statement and the page's copy of it, as a pair of
# source-text snippets: what the source says, and what the page says instead (empty to say the page
# leaves it out). Rather than loosening the comparison until the deliberate presentation choices
# pass, each one is declared here with its reason, the edits are applied to the source statement's
# tokens, and the result must then equal the page's tokens exactly. An edit must match *exactly
# once* inside that statement, or the check fails - so if the engine later adds another tag beside
# the ones a page omits, or changes the text a page deliberately replaces, somebody is told rather
# than the difference being swallowed.
Edit = collections.namedtuple("Edit", "source page")

# One quoted statement: the page that carries it, the source file it is copied from, the name the
# *source* statement declares, and the edits the page makes to it. The name the page is searched
# under is the one the edited tokens declare, so a quote that renames the type (the `String` block
# below) needs no second field to say so.
Quote = collections.namedtuple("Quote", "page source statement edits")

# The manifest. A table here rather than a separate data file: six entries do not pay for a file
# format, a parser and a missing-file failure mode, and the reason for each declared edit wants to
# sit beside it.
#
# What belongs here is a *quote* - a block the page presents as the product's own text, which the
# surrounding prose then explains line by line. Not every block that happens to declare a type of
# the same name is one. `docs/developers-guide/modeling-process-logic.md` shows `create type Error`
# with the accessors and the conveyor stripped out, keeping only the four component names its prose
# discusses: an illustration, not a quote. The twenty pages under
# `docs/reference/system-library/types/` carry a catalog dump of each type's declaration, in a form
# the source never writes (`} selector class "..."`, no read or write accessors): an abridgement of
# the catalog, not a quote of the source file. Neither kind belongs in this manifest.
MANIFEST = (
    Quote(
        page="docs/developers-guide/d4-programming-topics.md",
        source=DATA_TYPES,
        statement="String",
        edits=(
            # The section's prose and its links call the type `System.String` throughout, so the
            # block writes the name qualified.
            Edit("create type String", "create type System.String"),
            # The section is about representations; the storage-length tag would need a digression
            # to explain, so the block stops at the conveyor.
            Edit('static tags { Catalog.Comment = "System String", Storage.Length = "20" }', ""),
        ),
    ),
    Quote(page="docs/developers-guide/d4-programming-topics.md", source=DATA_TYPES,
          statement="TimeSpan", edits=()),
    Quote(page="docs/developers-guide/d4-programming-topics.md", source=DATA_TYPES,
          statement="DateTime", edits=()),
    Quote(page="docs/developers-guide/d4-programming-topics.md", source=DATA_TYPES,
          statement="Date", edits=()),
    Quote(page="docs/developers-guide/d4-programming-topics.md", source=DATA_TYPES,
          statement="Time", edits=()),
    Quote(
        page="docs/developers-guide/d4-catalog.md",
        source=DATA_TYPES,
        statement="Money",
        edits=(
            # The block is introduced as illustrating the native-accessor metadata tags
            # (`DAE.AsString`, `DAE.AsDisplayString`); the two `Frontend.*` tags the source carries
            # after them are about form layout and are off that paragraph's topic.
            Edit(', dynamic Frontend.Width = "10",'
                 ' dynamic Frontend.NumericTextBox.MaxWidth = "10"', ""),
        ),
    ),
)

# The characters a word token is made of. Everything else that is not whitespace, a string or a
# comment is one token per character. This is a *comparison* tokenizer, not a lexer: it only has to
# agree with itself on both sides, so it need not know D4's operator set - splitting `<=` into two
# tokens is harmless because both sides split it the same way.
WORD = frozenset(string.ascii_letters + string.digits + "_")

# The keywords that open a block closed by `end` and nothing else: `<block>`, `<case statement>`,
# `<case expression>`, `<try finally statement>` and `<try except statement>` in
# docs/reference/d4-grammar.md. `if`, `while`, `for` and `do` open no `end`. They count toward
# depth because an accessor may be a `begin ... end` block whose inner statements are
# `;`-terminated, so a statement splitter that did not know them would cut a statement in half.
OPENS_END = frozenset(("begin", "case", "try"))

OPENS = frozenset("({[")
CLOSES = frozenset((")", "}", "]", "end"))


class Token:
    """One comparison token: its text as written, and the line it begins on."""

    __slots__ = ("text", "line")

    def __init__(self, text, line):
        self.text, self.line = text, line

    def __repr__(self):
        return "Token(%r, %d)" % (self.text, self.line)


def tokens(text, first_line=1):
    """The comparison tokens of a D4 text, comments dropped.

    Three things this has to get right, because they are the only places where whitespace and
    punctuation are content rather than separators:

    - **String literals.** `'` or `"`, a doubled quote character escapes itself, and a literal may
      span lines (`src/engine/DAE/Language/Lexer.cs`, the `TokenType.String` arm). The token's text
      is the literal *as written, quotes included*: a change of quoting form is a difference a
      person should declare, not one this should silently accept.
    - **Comments.** `//` to end of line, and `/* */`, which **nests** in D4 (`Lexer.SkipComments`).
      A non-nesting skipper would end a nested comment at the first `*/` and compare the text after
      it - and since comments are dropped from both sides, it would hide a difference inside the
      comment silently. Dropping both sides' comments is what lets the `DateTime` block omit the
      source's two commented-out tag lines.
    - **The two in combination.** A `//` inside a string literal does not open a comment, and a
      quote inside a comment does not open a string. Scanning left to right, consuming a whole
      string literal when one starts, gets both right.

    An unterminated string or comment runs to the end of the text rather than raising. It needs no
    finding of its own: the rest of the statement is swallowed, so either the comparison reports a
    difference or the statement never reaches its terminating `;`, and both are already findings.
    """
    text = _normalise(text)
    out = []
    line = first_line
    index = 0
    size = len(text)
    while index < size:
        char = text[index]
        if char == "\n":
            line += 1
            index += 1
        elif char.isspace():
            index += 1
        elif char in "'\"":
            start, start_line = index, line
            index += 1
            while index < size:
                if text[index] == char:
                    if index + 1 < size and text[index + 1] == char:
                        index += 2
                        continue
                    index += 1
                    break
                if text[index] == "\n":
                    line += 1
                index += 1
            out.append(Token(text[start:index], start_line))
        elif text.startswith("//", index):
            while index < size and text[index] != "\n":
                index += 1
        elif text.startswith("/*", index):
            depth = 1
            index += 2
            while index < size and depth:
                # A line comment inside a block comment runs to end of line, so a `*/` behind one
                # does not close the block: Lexer.SkipComments calls SkipLineComments on every turn
                # of its block-comment loop, "line comments may be /* block delimiters".
                if text.startswith("//", index):
                    while index < size and text[index] != "\n":
                        index += 1
                elif text.startswith("/*", index):
                    depth += 1
                    index += 2
                elif text.startswith("*/", index):
                    depth -= 1
                    index += 2
                else:
                    if text[index] == "\n":
                        line += 1
                    index += 1
        elif char in WORD:
            start = index
            while index < size and text[index] in WORD:
                index += 1
            out.append(Token(text[start:index], line))
        else:
            out.append(Token(char, line))
            index += 1
    return out


def _is_word(text):
    return text[0] in WORD


class Statement:
    """One `create type` statement: its name, its tokens, and whether it reached its `;`."""

    def __init__(self, name, body, terminated):
        self.name, self.body, self.terminated = name, body, terminated

    @property
    def line(self):
        return self.body[0].line


def create_type_statements(toks):
    """Every `create type` statement in a token sequence, in order.

    Not a split on `;`: a D4 accessor may be a `begin ... end` block whose statements are
    `;`-terminated (docs/reference/d4-grammar.md, `<accessor block> ::= <class definition> |
    <expression> | <block>`), so a naive split cuts a statement in half. Instead each `create`
    `type` pair is consumed to the first `;` at depth zero, where depth counts the brackets and the
    `end`-closed keywords.

    Only `create type` statements are read, which covers every quote in the manifest and every
    candidate a tree-wide sweep for one found. Case is compared exactly, because D4's keyword check
    is ordinal (`Lexer.CheckSymbol`): `Create` is a syntax error, not a synonym.

    NOTE: a quote of some other kind of statement - `create table`, `alter type` - would need this
    widened, along with `statement_name` below. Nothing under docs/ needs it today: of every
    `create` statement in a ```d4 block under docs/, none but a `create type` matches a statement in
    a file under src/ token for token (measured 2026-12-14). That sweep does match plenty of
    statements of the sample and test libraries, which are a parallel telling rather than a quote -
    the README's account of what belongs in the manifest says why.
    """
    found = []
    index = 0
    size = len(toks)
    while index < size:
        if toks[index].text == "create" and index + 1 < size and toks[index + 1].text == "type":
            semicolon = _statement_end(toks, index)
            body = toks[index:semicolon] if semicolon is not None else toks[index:]
            found.append(Statement(statement_name(body), body, semicolon is not None))
            if semicolon is None:
                # Nothing after an unterminated statement can be read reliably, and the statement
                # itself is reported when a quote asks for it.
                break
            index = semicolon + 1
        else:
            index += 1
    return found


def _statement_end(toks, start):
    """The index of the statement's terminating `;`, or None if it has none.

    The `;` itself is left out of the statement's tokens. It can never be a difference - both
    sides are read by consuming to one - so counting it would only inflate every length by one.
    """
    depth = 0
    for index in range(start, len(toks)):
        text = toks[index].text
        if text in OPENS or text in OPENS_END:
            depth += 1
        elif text in CLOSES:
            depth -= 1
        elif text == ";" and depth <= 0:
            return index
    return None


def statement_name(body):
    """The type name a `create type` statement declares: `System.String`, `Date`.

    The maximal run of word tokens separated by dots after `create type`, so a name the page writes
    qualified and the source writes bare are each read whole and can be told apart.
    """
    if len(body) < 3 or body[0].text != "create" or body[1].text != "type":
        return None
    parts = []
    index = 2
    while index < len(body) and _is_word(body[index].text):
        parts.append(body[index].text)
        if index + 1 < len(body) and body[index + 1].text == ".":
            parts.append(".")
            index += 2
        else:
            break
    return "".join(parts) or None


def apply_edit(body, edit):
    """(the statement's tokens with one declared edit applied, how many places it matched).

    The tokens are returned only when the edit matched exactly once; otherwise the count says why.
    The count is of matches within *this statement*, which is what keeps the `Money` quote's edit
    unambiguous - `dynamic Frontend.Width = "10"` is in both the `Money` and the `Time` statements
    of the source file.
    """
    wanted = [token.text for token in tokens(edit.source)]
    if not wanted:
        return None, 0
    texts = [token.text for token in body]
    at = [index for index in range(len(texts) - len(wanted) + 1)
          if texts[index:index + len(wanted)] == wanted]
    if len(at) != 1:
        return None, len(at)
    index = at[0]
    return body[:index] + tokens(edit.page) + body[index + len(wanted):], 1


def first_difference(expected, actual):
    """(line, the page's token, the source's token) at the first difference, or None.

    The line is the page's, because that is where a reader has to go; `None` stands for a side that
    has run out.
    """
    for index in range(max(len(expected), len(actual))):
        mine = expected[index].text if index < len(expected) else None
        theirs = actual[index].text if index < len(actual) else None
        if mine != theirs:
            line = actual[index].line if index < len(actual) else actual[-1].line
            return line, theirs, mine
    return None


def _shown(token):
    return "(end of statement)" if token is None else "'%s'" % token


class Report:
    def __init__(self):
        self.findings = []
        self.quotes = 0

    def count(self, kind):
        return sum(1 for finding in self.findings if finding.kind == kind)


class _Checker:
    def __init__(self, manifest, repo_root):
        self.manifest = manifest
        self.repo_root = repo_root
        self.report = Report()
        self._statements = {}

    def run(self):
        for quote in self.manifest:
            self.report.quotes += 1
            self.check(quote)
        self.report.findings.sort(key=lambda finding: (finding.path, finding.line))
        return self.report

    def fail(self, path, line, message):
        self.report.findings.append(Finding(path, line, "error", message))

    def statements_of(self, path, d4_only):
        """Every `create type` statement of one file, read once however many quotes want it.

        `d4_only` selects the two readings this check needs: a documentation page's statements are
        those inside its ```d4 fences, where a source file's are those of the whole file. None when
        the file could not be read, which is reported here rather than per quote, so one unreadable
        source file does not print the same line six times.
        """
        if (path, d4_only) not in self._statements:
            text = _read_or_none(os.path.join(self.repo_root, path))
            if text is None:
                found = None
                self.fail(path, 1, "cannot read as UTF-8")
            elif d4_only:
                found = []
                for start, block in d4_blocks(text):
                    found.extend(create_type_statements(tokens(block, start)))
            else:
                found = create_type_statements(tokens(text))
            self._statements[(path, d4_only)] = found
        return self._statements[(path, d4_only)]

    def named(self, path, d4_only, name, label):
        """The one statement of that name, or None with a finding saying what was wrong instead."""
        statements = self.statements_of(path, d4_only)
        if statements is None:
            return None
        matches = [statement for statement in statements if statement.name == name]
        if not matches:
            where = " in a ```d4 block" if d4_only else ""
            self.fail(path, 1, "%s: no `create type %s` statement%s" % (label, name, where))
            return None
        if len(matches) > 1:
            # Not a pass, for the same reason an ambiguous class name is not one: nothing says
            # which of them the page is quoting.
            self.fail(path, matches[0].line,
                      "%s: %d `create type %s` statements, on lines %s - which one is quoted?"
                      % (label, len(matches), name,
                         ", ".join(str(statement.line) for statement in matches)))
            return None
        if not matches[0].terminated:
            self.fail(path, matches[0].line,
                      "%s: `create type %s` reaches no terminating `;`" % (label, name))
            return None
        return matches[0]

    def check(self, quote):
        label = "quoted %s" % quote.statement
        source = self.named(quote.source, False, quote.statement, label)
        if source is None:
            return
        expected = source.body
        for edit in quote.edits:
            expected, times = apply_edit(expected, edit)
            if expected is None:
                self.fail(quote.source, source.line,
                          "%s: declared edit `%s` matches the source statement %d times, not once"
                          % (label, edit.source, times))
                return
        page = self.named(quote.page, True, statement_name(expected), label)
        if page is None:
            return
        difference = first_difference(expected, page.body)
        if difference is not None:
            line, theirs, mine = difference
            self.fail(quote.page, line, "%s differs from %s: page has %s, source has %s"
                      % (label, quote.source, _shown(theirs), _shown(mine)))


def check(manifest=MANIFEST, repo_root=None):
    """Compare every quoted statement in the manifest with the statement it quotes."""
    return _Checker(manifest, repo_root or os.getcwd()).run()


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Check the documentation blocks that quote the product's own source files.")
    parser.add_argument("--repo-root", metavar="FOLDER",
                        help="the repository root the manifest's paths are relative to "
                             "(default: found by walking up from this script)")
    args = parser.parse_args(argv)
    # Walking up from the script's own folder rather than from the working directory, so the
    # command works from anywhere.
    root = args.repo_root or _find_repo_root(os.path.dirname(os.path.abspath(__file__)))
    if not root or not os.path.isdir(root):
        parser.error("cannot find the repository root; pass --repo-root")
    report = check(MANIFEST, root)
    for finding in report.findings:
        print(finding)
    errors = report.count("error")
    print("%d quoted statements checked, %d errors" % (report.quotes, errors))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
