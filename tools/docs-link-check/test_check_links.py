"""Tests for check_links: the heading-slug rule and the fixture trees.

Run with: python -m unittest discover -s tools/docs-link-check
"""

import contextlib
import io
import os
import shutil
import tempfile
import unittest

import check_links


class HeadingSlugTest(unittest.TestCase):
    CASES = [
        ("Event Handlers", "event-handlers"),
        ("D4 Lexer BNF", "d4-lexer-bnf"),
        ("User’s Guide", "users-guide"),
        ("Event_Handlers", "event_handlers"),
        ("`select` Statement", "select-statement"),
        ("Client-side Buffering Controls", "client-side-buffering-controls"),
        ("Using Dataphor Controls (UI Components)", "using-dataphor-controls-ui-components"),
        ("[Link](x.md) text", "link-text"),
        ("Two  spaces", "two--spaces"),
    ]

    def test_slugs(self):
        for heading, slug in self.CASES:
            with self.subTest(heading=heading):
                self.assertEqual(check_links.heading_slugs("# %s\n" % heading), [slug])

    def test_duplicates(self):
        self.assertEqual(check_links.heading_slugs("# x\n\n## x\n\nx\n-\n"), ["x", "x-1", "x-2"])


class CodeSpanTest(unittest.TestCase):
    def test_a_code_span_ending_in_a_backslash_does_not_swallow_the_next_link(self):
        # Backslash escapes do not work inside a code span, so the backtick after the trailing
        # backslash closes it. Treating that backtick as escaped left the span open, and the link
        # after it was neither checked nor reported. A Windows path in a table is how this arises.
        links, _ = check_links.extract_links("A path `C:\\bin\\` and then [a link](target.md).\n")
        self.assertEqual([(1, "target.md", "link")], links)

    def test_an_escaped_backtick_does_not_open_a_code_span(self):
        links, _ = check_links.extract_links("Literal \\` then [a link](target.md).\n")
        self.assertEqual([(1, "target.md", "link")], links)


FIXTURE = {
    "docs/guide/README.md": "# Guide\n",
    "docs/guide/a.md": (
        "# Page A\n"
        "\n"
        "## Details\n"
        "\n"
        "## Details\n"
        "\n"
        "```\n"
        "# Fenced Heading\n"
        "[broken](in-fence.md)\n"
        "```\n"
    ),
    "docs/pending/p.md": "[later](later.md)\n",
    "pending.tsv": "page\ttarget\nindex.md\tpending/later.md\npending/p.md\tlater.md\n",
    # A file of its own rather than more lines in index.md, which the tests above index by line.
    "docs/retired.md": (
        "# Retired\n"
        "\n"
        "[the website that is gone](http://www.alphora.com/tiern.asp?ID=DATDEVFAQ)\n"
        "[a mail address at the same host](mailto:someone@alphora.com)\n"
    ),
    "docs/index.md": (
        "# Index\n"
        "\n"
        "[valid](guide/a.md#details)\n"
        "[missing file](guide/nope.md)\n"
        "[wrong case](Guide/a.md)\n"
        "[missing anchor](guide/a.md#nothing)\n"
        "[duplicate](guide/a.md#details-1)\n"
        "[fenced heading](guide/a.md#fenced-heading)\n"
        "In code `[broken](in-span.md)` is ignored.\n"
        '<img src="images/missing.png" width="10">\n'
        "[later](pending/later.md)\n"
        "[external](https://example.com/)\n"
        '<a data-href="not-a-link.md">x</a>\n'
    ),
}


class FixtureTreeTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tree = tempfile.mkdtemp()
        os.mkdir(os.path.join(cls.tree, ".git"))
        for path, text in FIXTURE.items():
            full = os.path.join(cls.tree, *path.split("/"))
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, "w", encoding="utf-8", newline="") as stream:
                stream.write(text)
        with open(os.path.join(cls.tree, "docs", "latin1.md"), "wb") as stream:
            stream.write(b"# Caf\xe9\n")
        pending = check_links.read_pending(os.path.join(cls.tree, "pending.tsv"))
        report = check_links.check([os.path.join(cls.tree, "docs")], pending=pending)
        cls.findings = {(f.path, f.line): f for f in report.findings}
        cls.report = report

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.tree)

    def finding(self, line):
        return self.findings.get(("docs/index.md", line))

    def test_valid_link_with_anchor(self):
        self.assertIsNone(self.finding(3))

    def test_missing_file(self):
        self.assertEqual(self.finding(4).kind, "error")
        self.assertIn("missing file", self.finding(4).message)

    def test_wrong_case(self):
        self.assertEqual(self.finding(5).kind, "error")
        self.assertIn("'Guide' is 'guide'", self.finding(5).message)

    def test_missing_anchor(self):
        self.assertIn("missing anchor '#nothing'", self.finding(6).message)

    def test_duplicate_heading_anchor(self):
        self.assertIsNone(self.finding(7))

    def test_heading_in_fence_is_not_an_anchor(self):
        self.assertIn("missing anchor '#fenced-heading'", self.finding(8).message)

    def test_links_in_code_are_ignored(self):
        self.assertIsNone(self.finding(9))
        self.assertFalse([f for f in self.report.findings if f.path == "docs/guide/a.md"])

    def test_data_attribute_is_not_a_link(self):
        self.assertIsNone(self.finding(13))

    def test_undecodable_file_is_an_error_not_a_crash(self):
        self.assertIn("cannot read as UTF-8", self.findings[("docs/latin1.md", 1)].message)

    def test_raw_html_image(self):
        self.assertEqual(self.finding(10).kind, "error")
        self.assertIn("images/missing.png", self.finding(10).message)

    def test_pending(self):
        self.assertEqual(self.finding(11).kind, "pending")
        # The pending target is relative to whichever root is checked, so the same file serves both runs.
        with contextlib.redirect_stdout(io.StringIO()) as output:
            code = check_links.main([os.path.join(self.tree, "docs", "pending"), "--pending", os.path.join(self.tree, "pending.tsv")])
        self.assertEqual(code, 0, output.getvalue())
        self.assertIn("pending: later.md", output.getvalue())

    def test_external(self):
        self.assertEqual(self.finding(12).kind, "external")
        # docs/retired.md contributes one of each: the dead link and the mail address beside it.
        self.assertEqual(self.report.count("error"), 7)
        self.assertEqual(self.report.count("pending"), 2)
        self.assertEqual(self.report.count("external"), 2)

    def test_a_link_to_a_retired_host_is_an_error(self):
        # The host is taken apart rather than searched for, so a host that merely ends in the same
        # letters is not the retired one, and a `mailto:` is never examined at all - a future entry
        # on the list must not start erroring on mail addresses at the same host.
        dead = self.findings[("docs/retired.md", 3)]
        self.assertEqual(dead.kind, "error")
        self.assertIn("retired host alphora.com", dead.message)
        self.assertEqual(self.findings[("docs/retired.md", 4)].kind, "external")
        matches = [
            ("http://alphora.com/x", "alphora.com"),
            ("https://www.alphora.com", "alphora.com"),
            ("http://user@www.alphora.com:8080/x", "alphora.com"),
            ("http://WWW.Alphora.COM./x", "alphora.com"),
            ("http://notalphora.com/x", None),
            ("http://alphora.com.example.org/x", None),
            ("mailto:someone@alphora.com", None),
            ("guide/a.md", None),
        ]
        for dest, expected in matches:
            with self.subTest(dest=dest):
                self.assertEqual(check_links.retired_host(dest), expected)


# The installer ships only part of docs/ (installer/image/installed-docs.txt says which part), so a
# shipped page that links to a page the installer leaves out resolves in the repository and leads
# nowhere once installed. INSTALLED is a tree of that shape: users-guide/ and glossary.md shipped,
# architecture/ not.
INSTALLED = {
    "installed-docs.txt": "# the folders and files the installer ships\nusers-guide/\nglossary.md\n",
    "installed-docs-renamed.txt": "users-guide/\nglossary.md\nreference/\n",
    "docs/glossary.md": "# Glossary\n",
    "docs/users-guide/a.md": (
        "# Shipped\n"
        "\n"
        "[inside the set](../glossary.md)\n"
        "[outside the set](../architecture/notes.md)\n"
    ),
    "docs/architecture/notes.md": "# Notes\n",
    "docs/architecture/index.md": "# Architecture\n\n[the same page](notes.md)\n",
}


class InstalledSetTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tree = tempfile.mkdtemp()
        os.mkdir(os.path.join(cls.tree, ".git"))
        for path, text in INSTALLED.items():
            full = os.path.join(cls.tree, *path.split("/"))
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, "w", encoding="utf-8", newline="") as stream:
                stream.write(text)
        cls.docs = os.path.join(cls.tree, "docs")

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.tree)

    def check(self, list_file):
        installed = check_links.read_installed_set(os.path.join(self.tree, list_file))
        report = check_links.check([self.docs], installed=installed)
        return {(f.path, f.line): f for f in report.findings}

    def test_a_shipped_page_may_link_inside_the_set_and_not_outside_it(self):
        findings = self.check("installed-docs.txt")
        self.assertIsNone(findings.get(("docs/users-guide/a.md", 3)))
        outside = findings[("docs/users-guide/a.md", 4)]
        self.assertEqual(outside.kind, "error")
        self.assertIn("not installed", outside.message)
        self.assertIn("docs/architecture/notes.md", outside.message)

    def test_a_page_the_installer_leaves_out_may_link_to_the_same_place(self):
        findings = self.check("installed-docs.txt")
        self.assertEqual([], [str(f) for f in findings.values() if f.path == "docs/architecture/index.md"])

    def test_a_listed_path_that_does_not_exist_is_an_error(self):
        # A shipped folder renamed without editing the list would otherwise empty the set, and an
        # empty set makes every page a page the installer does not ship: the check would pass by
        # checking nothing.
        findings = self.check("installed-docs-renamed.txt")
        missing = findings[("installed-docs-renamed.txt", 3)]
        self.assertEqual(missing.kind, "error")
        self.assertIn("listed folder does not exist", missing.message)


# --index-coverage asks a different question from every other rule here: not whether a link points
# at something, but whether every page of a declared set is linked from the index that claims to
# list all of them. COVERED is a tree of that shape - docs/pages/ holds three pages, of which
# docs/README.md lists two - plus docs/blank/, a declared folder with no page in it. The sets are
# declared in the tests rather than read from the module, so that these cases stand whatever
# docs/ grows next.
COVERED = {
    "docs/README.md": (
        "# Docs\n"
        "\n"
        "- [listed plainly](pages/listed.md)\n"
        "- [listed with a fragment](pages/fragment.md#a-heading)\n"
    ),
    "docs/pages/listed.md": "# Listed\n",
    "docs/pages/fragment.md": "# Fragment\n\n## A heading\n",
    "docs/pages/unlisted.md": "# Unlisted\n",
    "docs/blank/not-a-page.txt": "Not a page, so docs/blank/ holds none.\n",
}

PAGES_SET = (check_links.IndexedSet("test pages", "docs/pages", ("docs/README.md",)),)


class IndexCoverageTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tree = tempfile.mkdtemp()
        os.mkdir(os.path.join(cls.tree, ".git"))
        for path, text in COVERED.items():
            full = os.path.join(cls.tree, *path.split("/"))
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, "w", encoding="utf-8", newline="") as stream:
                stream.write(text)
        cls.docs = os.path.join(cls.tree, "docs")

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.tree)

    def check(self, indexed):
        report = check_links.check([self.docs], indexed=indexed)
        return report, {(f.path, f.line): f for f in report.findings}

    def test_a_page_no_index_links_is_an_error(self):
        # The failure the link rules cannot see: the page resolves, every link to it resolves, and
        # the index that promises to list the whole set simply does not name it.
        report, findings = self.check(PAGES_SET)
        unlisted = findings[("docs/pages/unlisted.md", 0)]
        self.assertEqual(unlisted.kind, "error")
        self.assertIn("not indexed", unlisted.message)
        self.assertIn("docs/README.md", unlisted.message)
        self.assertEqual(report.count("error"), 1)

    def test_a_page_the_index_links_is_clean(self):
        # Both forms count, because the link is resolved rather than matched: written plainly, and
        # written with a fragment on the end, which is how an index links into a long page.
        _report, findings = self.check(PAGES_SET)
        self.assertIsNone(findings.get(("docs/pages/listed.md", 0)))
        self.assertIsNone(findings.get(("docs/pages/fragment.md", 0)))

    def test_without_the_option_an_unindexed_page_is_not_reported(self):
        # The install-image run passes no sets and must behave exactly as it did before the option.
        report, findings = self.check(())
        self.assertEqual(report.count("error"), 0, [str(f) for f in findings.values()])

    def test_a_declaration_naming_a_missing_folder_or_index_is_an_error(self):
        # A set whose folder was renamed would otherwise hold no page and check nothing, and an
        # index that moved would be read as listing nothing: both have to fail against the
        # declaration instead.
        _report, findings = self.check((
            check_links.IndexedSet("ghost pages", "docs/ghost", ("docs/README.md",)),
            check_links.IndexedSet("test pages", "docs/pages", ("docs/ghost.md",)),
        ))
        folder = findings[("docs/ghost", 0)]
        self.assertEqual(folder.kind, "error")
        self.assertIn("not a folder", folder.message)
        index = findings[("docs/ghost.md", 0)]
        self.assertEqual(index.kind, "error")
        self.assertIn("no such file", index.message)

    def test_a_declared_folder_holding_no_pages_is_an_error(self):
        _report, findings = self.check((check_links.IndexedSet("blank pages", "docs/blank", ("docs/README.md",)),))
        blank = findings[("docs/blank", 0)]
        self.assertEqual(blank.kind, "error")
        self.assertIn("holds no page", blank.message)


if __name__ == "__main__":
    unittest.main()
