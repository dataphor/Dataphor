"""Tests for check_quotes: the tokenizer, the statement splitter, and what the check reports.

Run with: python -m unittest discover -s tools/docs-d4-check
"""

import os
import shutil
import tempfile
import unittest

import check_quotes


SOURCE = "src/engine/DAE/Schema/DataTypes.d4"
PAGE = "docs/guide.md"


def texts(markup):
    return [token.text for token in check_quotes.tokens(markup)]


class Tree:
    """A repository root holding one source file and one page, for one quote."""

    def __init__(self, test, source, page):
        self.root = tempfile.mkdtemp()
        test.addCleanup(shutil.rmtree, self.root, True)
        self.write(SOURCE, source)
        self.write(PAGE, page)

    def write(self, path, text):
        full = os.path.join(self.root, path.replace("/", os.sep))
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w", encoding="utf-8", newline="") as stream:
            stream.write(text)

    def check(self, statement, edits=()):
        quote = check_quotes.Quote(page=PAGE, source=SOURCE, statement=statement, edits=edits)
        return [str(finding) for finding in check_quotes.check((quote,), self.root).findings]


def block(body):
    return "Prose.\n\n```d4\n%s\n```\n" % body


# The shape the real quotes have, small enough to edit in a test: a type with one representation,
# a conveyor and a tag block.
MONEY = """create type Money
{
\trepresentation Money
\t{
\t\tValue : Decimal
\t\t\tread class "System.ScalarReadAccessorNode"
\t} class "System.ScalarSelectorNode"
}
\tclass "System.DecimalConveyor"
\tstatic tags { Catalog.Comment = "System Money" };
"""


class TokenizerTest(unittest.TestCase):
    def test_whitespace_and_indentation_are_not_compared(self):
        # The design's whole point: the source file is tabs and CRLF where the pages are spaces and
        # LF, and a page moves a clause onto another line.
        self.assertEqual(texts("} \r\n\tclass \"X\";"), texts("}\n    class \"X\" ;"))

    def test_a_string_literal_is_one_token_as_written(self):
        # Quotes included, so a change of quoting form is a difference somebody declares rather
        # than one this silently accepts; and a doubled quote character escapes itself.
        doubled = '"it""s"'
        self.assertEqual([doubled], texts(doubled))
        self.assertEqual(["'a''b'"], texts("'a''b'"))
        self.assertNotEqual(texts("'x'"), texts('"x"'))

    def test_a_line_comment_inside_a_string_literal_does_not_open_a_comment(self):
        self.assertEqual(['"// not a comment"', ";"], texts('"// not a comment";'))

    def test_a_nested_block_comment_ends_where_d4_ends_it(self):
        # Lexer.SkipComments counts depth, so a non-nesting skipper would end this comment at the
        # first `*/` and compare `*/ b` as code. Comments are dropped from both sides, so getting
        # this wrong hides a difference *inside* a comment silently - the one failure mode of this
        # design that would make the check pass by looking at nothing.
        self.assertEqual(["a", "b"], texts("a /* outer /* inner */ still in */ b"))

    def test_a_line_comment_inside_a_block_comment_hides_the_block_delimiter_behind_it(self):
        # Lexer.SkipComments calls SkipLineComments on every turn of its block-comment loop, with
        # the note "line comments may be /* block delimiters", so a `*/` behind a `//` does not
        # close the block and `a` is still inside the comment. Odd, and matched on purpose: this
        # pins it, because the obvious simplification is to drop the SkipLineComments arm.
        self.assertEqual(["b"], texts("""/* comment // */ a
*/ b"""))

    def test_a_quote_inside_a_comment_does_not_open_a_string(self):
        self.assertEqual(["a", "b"], texts("a // it's a comment\nb"))
        self.assertEqual(["a", "b"], texts("a /* it's a comment */ b"))

    def test_case_is_compared_exactly(self):
        # D4's keyword check is ordinal (Lexer.CheckSymbol), so `Create` is a syntax error rather
        # than a synonym and must not compare equal to `create`.
        self.assertNotEqual(texts("create"), texts("Create"))


class StatementTest(unittest.TestCase):
    def test_a_semicolon_inside_a_begin_end_accessor_does_not_end_the_statement(self):
        # No file in the tree has one, which is why this needs a test rather than inspection: a
        # D4 accessor may be a `begin ... end` block whose statements are `;`-terminated
        # (docs/reference/d4-grammar.md, <accessor block>), and a splitter that did not know
        # `begin` would cut the statement in half and compare only its front.
        found = check_quotes.create_type_statements(check_quotes.tokens(
            "create type T { representation T { V : Integer read begin x := 1; end } };"
            "\ncreate type U;"))
        self.assertEqual(["T", "U"], [statement.name for statement in found])
        self.assertEqual(["end", "}", "}"], [token.text for token in found[0].body[-3:]])

    def test_the_name_is_read_whole_however_it_is_qualified(self):
        def name(text):
            return check_quotes.create_type_statements(check_quotes.tokens(text))[0].name
        self.assertEqual("System.String", name("create type System.String { };"))
        self.assertEqual("ID", name("create type ID like Integer;"))


class ReportTest(unittest.TestCase):
    def test_a_quote_that_matches_its_source_reports_nothing(self):
        self.assertEqual([], Tree(self, MONEY, block(MONEY)).check("Money"))

    def test_a_changed_value_is_reported_at_the_pages_line_with_both_tokens(self):
        # The defect this check exists to catch, in miniature: the published copy says one thing
        # and the engine another, every name is spelled correctly and the block parses.
        tree = Tree(self, MONEY, block(MONEY.replace('"System Money"', '"System Moneys"')))
        self.assertEqual(
            ["docs/guide.md:13: error: quoted Money differs from %s: "
             "page has '\"System Moneys\"', source has '\"System Money\"'" % SOURCE],
            tree.check("Money"))

    def test_a_page_that_has_run_out_is_reported_as_the_end_of_the_statement(self):
        # The `String` quote's shape with its `static tags` edit removed: the page stops early.
        tree = Tree(self, MONEY, block(MONEY.replace(
            '\tstatic tags { Catalog.Comment = "System Money" };', ";")))
        self.assertEqual(
            ["docs/guide.md:12: error: quoted Money differs from %s: "
             "page has (end of statement), source has 'static'" % SOURCE],
            tree.check("Money"))

    def test_two_statements_of_the_same_name_are_a_finding_not_a_picked_first_match(self):
        twice = Tree(self, MONEY, block(MONEY) + block(MONEY))
        self.assertEqual(
            ["docs/guide.md:4: error: quoted Money: 2 `create type Money` statements, "
             "on lines 4, 19 - which one is quoted?"],
            twice.check("Money"))
        both = Tree(self, MONEY + "\n" + MONEY, block(MONEY))
        self.assertEqual(
            ["%s:1: error: quoted Money: 2 `create type Money` statements, "
             "on lines 1, 12 - which one is quoted?" % SOURCE],
            both.check("Money"))

    def test_a_statement_that_never_reaches_a_terminating_semicolon_is_a_finding(self):
        tree = Tree(self, MONEY.replace(" };", " }"), block(MONEY))
        self.assertEqual(
            ["%s:1: error: quoted Money: `create type Money` reaches no terminating `;`" % SOURCE],
            tree.check("Money"))

    def test_a_declared_edit_that_no_longer_matches_once_is_a_finding(self):
        # The finding that fires when the engine changes exactly the text a page deliberately
        # omits, which is the half of this gate a reader would otherwise never hear about.
        gone = check_quotes.Edit('static tags { Catalog.Comment = "System Pounds" }', "")
        tree = Tree(self, MONEY, block(MONEY))
        self.assertEqual(
            ["%s:1: error: quoted Money: declared edit "
             "`static tags { Catalog.Comment = \"System Pounds\" }` matches the source statement "
             "0 times, not once" % SOURCE],
            tree.check("Money", (gone,)))

    def test_an_edit_matching_twice_in_one_statement_is_a_finding(self):
        # Scoping "exactly once" to the statement is what keeps the real `Money` edit unambiguous -
        # `dynamic Frontend.Width = "10"` is in both the `Money` and the `Time` statements of the
        # source file - so the ambiguity this reports has to be ambiguity *within* the statement.
        twice = MONEY.replace(
            '\tstatic tags { Catalog.Comment = "System Money" };',
            '\tstatic tags { Frontend.Width = "10", Frontend.MaxWidth = "10" };')
        tree = Tree(self, twice, block(twice))
        self.assertEqual(
            ["%s:1: error: quoted Money: declared edit `= \"10\"` matches the source statement "
             "2 times, not once" % SOURCE],
            tree.check("Money", (check_quotes.Edit('= "10"', ""),)))

    def test_a_file_that_cannot_be_read_is_a_finding_rather_than_a_traceback(self):
        tree = Tree(self, MONEY, block(MONEY))
        with open(os.path.join(tree.root, "docs", "guide.md"), "wb") as stream:
            stream.write(b"```d4\ncreate type Money \xff\xfe;\n```\n")
        self.assertEqual(["docs/guide.md:1: error: cannot read as UTF-8"], tree.check("Money"))


def workflow_paths_filters():
    """The entries of each `paths:` list in the documentation workflow, one list per filter.

    Read without a YAML parser, the standard library having none: the entries that follow each
    `paths:` line, up to the first line that is neither an entry nor a comment. Searching the whole
    file for the path instead would assert nothing, because the *Quoted source blocks* step's own
    comment names the source file too - both filter entries could be deleted and such a test would
    still pass.
    """
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    with open(os.path.join(root, ".github", "workflows", "docs.yml"),
              encoding="utf-8-sig") as stream:
        lines = stream.read().replace("\r\n", "\n").split("\n")
    filters = []
    collecting = False
    for line in lines:
        stripped = line.strip()
        if stripped == "paths:":
            filters.append([])
            collecting = True
        elif collecting:
            if stripped.startswith("- "):
                filters[-1].append(stripped[2:].strip().strip("'\""))
            elif stripped and not stripped.startswith("#"):
                collecting = False
    return filters


class WorkflowFilterTest(unittest.TestCase):
    def test_every_source_file_the_manifest_quotes_is_in_both_docs_workflow_filters(self):
        # Keeping the filters in step with the manifest is a standing obligation, because without
        # the source file in them the gate only works in one direction: a documentation edit gets a
        # run, but an engine change that moves the published value away from the page gets none -
        # this is the only workflow that runs this check, and build.yml ignores docs/** on purpose.
        # Both filters, because the push and pull_request copies gate different events and a path
        # in only one of them is a gate with a hole in it. Asserted here rather than in the checker,
        # so the checker keeps no knowledge of CI.
        filters = workflow_paths_filters()
        self.assertGreaterEqual(len(filters), 2, "the push and pull_request paths: filters")
        sources = sorted({quote.source for quote in check_quotes.MANIFEST})
        for index, paths in enumerate(filters):
            for source in sources:
                self.assertIn(source, paths, "paths: filter %d" % index)


if __name__ == "__main__":
    unittest.main()
