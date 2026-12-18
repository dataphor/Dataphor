"""Tests for check_notices: one case per behaviour, each against a fixture image.

Every case builds a tiny install image, a notice and a shipped-package manifest in
a temporary folder and hands check() their paths, so that the real parsing and the
real three axes are what get exercised and nothing touches a built image or the
tracked notice. The fixture is close to the smallest thing the checker accepts -
one program, one package, one runtime pack, one library folder - and each case
mutates one part of it.

Run with: python -m unittest discover -s tools/notices-check
"""

import json
import os
import shutil
import tempfile
import unittest

import check_notices

# One program with one package and one runtime pack, in the shape a real
# .deps.json has: `libraries` names the components and `targets` names their files,
# at their package-relative paths, which a self-contained publish flattens.
DEPS = {
    "runtimeTarget": {"name": ".NETCoreApp,Version=v10.0/win-x64"},
    "targets": {
        ".NETCoreApp,Version=v10.0/win-x64": {
            "Demo/1.0.0": {"runtime": {"Demo.dll": {}}},
            "Widget/2.3.4": {"runtime": {"lib/net10.0/Widget.dll": {}},
                             "native": {"runtimes/win-x64/native/widget_native.dll": {}}},
            "runtimepack.Runtime.win-x64/10.0.8": {"runtime": {"System.Private.CoreLib.dll": {}}},
        }
    },
    "libraries": {
        "Demo/1.0.0": {"type": "project"},
        "Widget/2.3.4": {"type": "package"},
        "runtimepack.Runtime.win-x64/10.0.8": {"type": "runtimepack"},
    },
}

# The files the deps above account for, flattened as a self-contained publish is.
IMAGE_BIN = ["Demo.dll", "Widget.dll", "widget_native.dll", "System.Private.CoreLib.dll"]

# The three files a program contributes that no .deps.json lists.
PROGRAM_FILES = ["Demo.exe", "Demo.deps.json", "Demo.runtimeconfig.json"]

# A loose third-party file beside the programs, which the notice's shipped file
# list is what accounts for.
LOOSE_FILE = "Loose.xshd"

COMPONENTS = [
    ("Widget/2.3.4", "MIT", "Copyright (c) 2026 Widget Authors"),
    ("Runtime.win-x64/10.0.8", "MIT", "Nobody in particular"),
    ("Gadget/1.2.3", "GADGET-TERMS", "Gadget Ltd"),
]
SHIPPED_FILES = [("bin/" + LOOSE_FILE, "MIT", "Somebody else")]
LICENCES = ["MIT", "GADGET-TERMS"]

# Gadget reaches a library folder only, as the ODBC and OLE DB providers do in the
# real layout, so the manifest is the only thing that names it.
MANIFEST = [
    "# a comment, and a blank line follows",
    "",
    "package Gadget/1.2.3",
    "file Gadget/1.2.3 Sample\\Gadget.dll",
    "file - Sample\\Sample.d4l",
]
IMAGE_LIBRARIES = ["Sample/Gadget.dll", "Sample/Sample.d4l"]

GADGET_ENTRY = "Gadget/1.2.3  GADGET-TERMS  Gadget Ltd"
GADGET_TEXT = "The text of GADGET-TERMS, which nothing here reads."


def notice_text(components=COMPONENTS, shipped_files=SHIPPED_FILES, licences=LICENCES):
    lines = ["Opening prose that the checker ignores.", ""]
    lines.append(check_notices.MARKER % check_notices.COMPONENT_LIST)
    lines.extend("%s  %s  %s" % entry for entry in components)
    lines.append(check_notices.END_MARKER % check_notices.COMPONENT_LIST)
    lines.append(check_notices.MARKER % check_notices.SHIPPED_FILE_LIST)
    lines.extend("%s  %s  %s" % entry for entry in shipped_files)
    lines.append(check_notices.END_MARKER % check_notices.SHIPPED_FILE_LIST)
    for licence in licences:
        name = check_notices.LICENCE_TEXT + licence
        lines.append(check_notices.MARKER % name)
        lines.append("The text of %s, which nothing here reads." % licence)
        lines.append(check_notices.END_MARKER % name)
    return "\r\n".join(lines) + "\r\n"


def licence_marker(licence):
    return check_notices.MARKER % (check_notices.LICENCE_TEXT + licence)


class NoticeCheckTest(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.root, True)
        self.image = os.path.join(self.root, "image")

    def write(self, relative, content):
        path = os.path.join(self.root, *relative.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as stream:
            stream.write(content if isinstance(content, bytes) else content.encode("utf-8"))
        return path

    def build(self, deps=None, notice=None, manifest=MANIFEST,
              bin_files=(), library_files=None, write_manifest=True):
        """The fixture image, notice and manifest. Returns their three paths."""
        # The deps file is written last: PROGRAM_FILES names it too, as one of the
        # files a program contributes that no .deps.json lists, and those are
        # written empty.
        for name in IMAGE_BIN + PROGRAM_FILES + [LOOSE_FILE] + list(bin_files):
            self.write("image/bin/" + name, "")
        self.write("image/bin/Demo.deps.json", json.dumps(DEPS if deps is None else deps))
        for name in (IMAGE_LIBRARIES if library_files is None else library_files):
            self.write("image/Libraries/" + name, "")
        notice_path = self.write(
            "image-notice.txt",
            b"\xef\xbb\xbf" + (notice_text() if notice is None else notice).encode("utf-8"))
        manifest_path = os.path.join(self.root, "manifest.txt")
        if write_manifest:
            self.write("manifest.txt", "\r\n".join(manifest) + "\r\n")
        return self.image, notice_path, manifest_path

    def check(self, excluded_files={}, **kwargs):
        image, notice, manifest = self.build(**kwargs)
        return check_notices.check(image, notice_path=notice, packages_path=manifest,
                                   excluded_files=excluded_files)

    def lines(self, report):
        return [str(finding) for finding in report.findings]

    def line_of(self, notice, text):
        """The 1-based line number of `text` in a notice, so that a case can pin the
        number it reports without writing the fixture's shape out twice."""
        return notice.split("\r\n").index(text) + 1

    # -- the fixture itself ---------------------------------------------------

    def test_a_notice_that_matches_the_image_passes(self):
        report = self.check()
        self.assertEqual(self.lines(report), [])
        self.assertTrue(report.ok)
        self.assertEqual(report.components, 3)
        self.assertEqual(report.shipped_files, 1)
        self.assertEqual(report.sections, 2)
        self.assertEqual(report.files,
                         len(IMAGE_BIN) + len(PROGRAM_FILES) + 1 + len(IMAGE_LIBRARIES))

    # -- axis one: the package set -------------------------------------------

    def test_a_package_the_image_ships_and_the_notice_omits_fails(self):
        report = self.check(notice=notice_text(
            components=[entry for entry in COMPONENTS if entry[0] != "Widget/2.3.4"]))
        self.assertEqual(self.lines(report), [
            "image-notice.txt: add a component list entry for Widget/2.3.4: "
            "Demo.deps.json names it, and no entry covers it"])

    def test_a_package_only_the_manifest_names_must_be_declared_too(self):
        """The library-folder-only case: no .deps.json names Gadget."""
        report = self.check(notice=notice_text(
            components=[entry for entry in COMPONENTS if entry[0] != "Gadget/1.2.3"],
            licences=["MIT"]))
        self.assertEqual(self.lines(report), [
            "image-notice.txt: add a component list entry for Gadget/1.2.3: "
            "manifest.txt names it, and no entry covers it"])

    def test_a_package_the_notice_declares_and_the_image_does_not_ship_fails(self):
        notice = notice_text(components=COMPONENTS + [("Ghost/9.9.9", "MIT", "Nobody")])
        report = self.check(notice=notice)
        self.assertEqual(self.lines(report), [
            "image-notice.txt:%d: remove this component list entry: "
            "nothing in the image ships Ghost/9.9.9"
            % self.line_of(notice, "Ghost/9.9.9  MIT  Nobody")])

    # -- axis two: file accounting -------------------------------------------

    def test_a_file_nothing_accounts_for_fails(self):
        report = self.check(bin_files=["Surprise.dll"])
        self.assertEqual(len(report.findings), 1)
        self.assertIn("bin/Surprise.dll: not accounted for", self.lines(report)[0])

    def test_an_excluded_file_passes(self):
        report = self.check(bin_files=["Surprise.dll"],
                            excluded_files={"bin/Surprise.dll": "ours, for this test"})
        self.assertEqual(self.lines(report), [])

    def test_a_library_folder_file_the_manifest_does_not_name_fails(self):
        report = self.check(library_files=IMAGE_LIBRARIES + ["Sample/Stranger.dll"])
        self.assertEqual(len(report.findings), 1)
        self.assertIn("Libraries/Sample/Stranger.dll: not accounted for", self.lines(report)[0])

    def test_a_shipped_file_the_image_no_longer_carries_fails(self):
        """The other direction of the shipped file list: a file that stopped shipping."""
        notice = notice_text(shipped_files=SHIPPED_FILES + [("bin/Gone.xshd", "MIT", "Nobody")])
        report = self.check(notice=notice)
        self.assertEqual(self.lines(report), [
            "image-notice.txt:%d: remove this shipped file list entry: "
            "the image has no bin/Gone.xshd"
            % self.line_of(notice, "bin/Gone.xshd  MIT  Nobody")])

    def test_a_repeated_shipped_file_list_entry_fails(self):
        repeated = "bin/%s  MIT  Somebody else" % LOOSE_FILE
        notice = notice_text(shipped_files=SHIPPED_FILES + [("bin/" + LOOSE_FILE, "MIT",
                                                             "Somebody else")])
        report = self.check(notice=notice)
        self.assertEqual(self.lines(report), [
            "image-notice.txt:%d: bin/%s is already listed under MIT on line %d"
            % (self.line_of(notice, repeated) + 1, LOOSE_FILE, self.line_of(notice, repeated))])

    def test_a_folder_the_image_grows_later_is_walked_too(self):
        """Coverage is every folder but the named exclusions, not a named pair.

        A folder added to the image after this tool was written must have its files
        accounted for, or an undisclosed component could arrive in one and pass.
        """
        image, notice, manifest = self.build()
        self.write("image/plugins/Vendor.dll", "")
        report = check_notices.check(image, notice_path=notice, packages_path=manifest,
                                     excluded_files={})
        self.assertEqual(len(report.findings), 1)
        self.assertIn("plugins/Vendor.dll: not accounted for", self.lines(report)[0])

    def test_one_file_name_in_bin_and_in_a_library_folder_needs_one_entry(self):
        """Ownership is per component and accounting is per path.

        Real cases: Newtonsoft.Json.dll and Microsoft.Data.SqlClient.SNI.dll are each
        in bin\\ and in a library folder, and one component entry covers every copy.
        """
        report = self.check(library_files=IMAGE_LIBRARIES + ["Sample/Widget.dll"],
                            manifest=MANIFEST + ["package Widget/2.3.4",
                                                 "file Widget/2.3.4 Sample\\Widget.dll"])
        self.assertEqual(self.lines(report), [])
        self.assertEqual(report.files,
                         len(IMAGE_BIN) + len(PROGRAM_FILES) + 1 + len(IMAGE_LIBRARIES) + 1)

    def test_two_versions_of_one_package_are_two_component_entries(self):
        """Newtonsoft.Json ships at 13.0.1 and 13.0.4, the first in a library folder only."""
        manifest = MANIFEST + ["package Gadget/2.0.0", "file Gadget/2.0.0 Other\\Gadget.dll"]
        library_files = IMAGE_LIBRARIES + ["Other/Gadget.dll"]
        report = self.check(manifest=manifest, library_files=library_files)
        self.assertEqual(self.lines(report), [
            "image-notice.txt: add a component list entry for Gadget/2.0.0: "
            "manifest.txt names it, and no entry covers it"])
        second = notice_text(components=COMPONENTS + [("Gadget/2.0.0", "GADGET-TERMS", "Gadget Ltd")])
        report = self.check(notice=second, manifest=manifest, library_files=library_files)
        self.assertEqual(self.lines(report), [])

    # -- axis three: the licence sections ------------------------------------

    def test_a_licence_identifier_with_no_section_fails(self):
        notice = notice_text(licences=["MIT"])
        report = self.check(notice=notice)
        self.assertEqual(self.lines(report), [
            "image-notice.txt:%d: Gadget/1.2.3 is listed under GADGET-TERMS, which has no %r block"
            % (self.line_of(notice, GADGET_ENTRY), licence_marker("GADGET-TERMS"))])

    def test_a_section_no_entry_uses_fails(self):
        notice = notice_text(licences=LICENCES + ["UNUSED"])
        report = self.check(notice=notice)
        self.assertEqual(self.lines(report), [
            "image-notice.txt:%d: no entry is listed under UNUSED; "
            "remove its licence text block, or list what it covers"
            % self.line_of(notice, licence_marker("UNUSED"))])

    def test_an_empty_licence_section_fails(self):
        notice = notice_text().replace(GADGET_TEXT + "\r\n", "")
        report = self.check(notice=notice)
        self.assertEqual(sorted(self.lines(report)), sorted([
            "image-notice.txt:%d: the licence text block for GADGET-TERMS is empty; "
            "a missing licence text is worse than none"
            % self.line_of(notice, licence_marker("GADGET-TERMS")),
            "image-notice.txt:%d: Gadget/1.2.3 is listed under GADGET-TERMS, which has no %r block"
            % (self.line_of(notice, GADGET_ENTRY), licence_marker("GADGET-TERMS")),
        ]))

    # -- the inputs ----------------------------------------------------------

    def test_a_missing_manifest_fails_rather_than_checking_nothing(self):
        report = self.check(write_manifest=False)
        self.assertEqual(len(report.findings), 1)
        self.assertIn("cannot read the layout's shipped-package manifest", self.lines(report)[0])
        self.assertIn(check_notices.BUILD_LAYOUT, self.lines(report)[0])
        self.assertEqual(report.files, 0)

    def test_an_image_with_no_deps_files_fails(self):
        image, notice, manifest = self.build()
        os.remove(os.path.join(image, "bin", "Demo.deps.json"))
        report = check_notices.check(image, notice_path=notice, packages_path=manifest)
        self.assertEqual(len(report.findings), 1)
        self.assertIn("no .deps.json files here", self.lines(report)[0])

    def test_a_malformed_component_entry_fails(self):
        report = self.check(notice=notice_text().replace(GADGET_ENTRY, "Gadget/1.2.3  GADGET-TERMS"))
        self.assertIn("component list entry needs three columns", self.lines(report)[0])

    def test_an_unclosed_block_is_dropped_and_not_half_believed(self):
        """A half-read list would read as "remove every entry in it"; it must not.

        The cascade that follows - every shipped package now undeclared - is the
        honest consequence of an unreadable list, and the first finding is the one
        that says what to repair.
        """
        notice = notice_text().replace(
            check_notices.END_MARKER % check_notices.COMPONENT_LIST + "\r\n", "")
        report = self.check(notice=notice)
        self.assertIn("is not closed before this marker", self.lines(report)[0])
        self.assertIn("no 'COMPONENT LIST' block", "\n".join(self.lines(report)))
        self.assertEqual([line for line in self.lines(report) if "remove this" in line], [])

    def test_the_default_manifest_path_is_derived_from_the_image(self):
        derived = str(check_notices.default_packages_path(
            os.path.join(self.root, "artifacts", "image", "release")))
        self.assertEqual(os.path.basename(derived), "release-shipped-packages.txt")
        self.assertEqual(os.path.basename(os.path.dirname(derived)), "layout")


# -- the pinned-version check ------------------------------------------------

PACKAGES_PROPS = """<Project>
  <!-- A comment naming PackageVersion, which is not an item. -->
  <ItemGroup>
    <PackageVersion Include="Widget" Version="2.3.4" />
    <PackageVersion Include="Gadget" Version="1.2.3" />
    <PackageVersion Include="TestOnly" Version="5.0.0" />
  </ItemGroup>
</Project>
"""

BUILD_TARGETS = """<Project>
  <PropertyGroup>
    <DataphorDotnetVersion>10.0.8</DataphorDotnetVersion>
  </PropertyGroup>
</Project>
"""

PINNED_COMPONENTS = [
    ("Widget/2.3.4", "MIT", "Widget Authors"),
    ("Gadget/1.2.2", "MIT", "Gadget Ltd"),
    ("Gadget/1.2.3", "MIT", "Gadget Ltd"),
    ("Microsoft.NETCore.App.Runtime.win-x64/10.0.8", "MIT", "Microsoft"),
]


class PinnedVersionCheckTest(unittest.TestCase):
    """check_pinned against a fixture props file, targets file and notice."""

    def setUp(self):
        self.root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.root, True)

    def write(self, name, text):
        path = os.path.join(self.root, name)
        with open(path, "w", encoding="utf-8", newline="") as stream:
            stream.write(text)
        return path

    def check(self, components=PINNED_COMPONENTS, props=PACKAGES_PROPS, targets=BUILD_TARGETS):
        self.notice = notice_text(components=components, licences=["MIT"])
        return check_notices.check_pinned(
            notice_path=self.write("notice.txt", self.notice),
            packages_props_path=self.write("Directory.Packages.props", props),
            build_targets_path=self.write("Directory.Build.targets", targets))

    def lines(self, report):
        return [str(finding) for finding in report.findings]

    def test_a_pinned_package_listed_at_two_versions_passes_when_the_pin_is_one(self):
        """Gadget is listed at 1.2.2 and 1.2.3 (as Newtonsoft.Json is), pinned at the second;
        TestOnly is pinned and not listed, because nothing that ships uses it."""
        report = self.check()
        self.assertEqual(self.lines(report), [])
        self.assertEqual((report.pinned, report.pinned_named), (6, 3))

    def test_a_pinned_package_the_notice_does_not_name_is_not_a_finding(self):
        report = self.check(components=[c for c in PINNED_COMPONENTS if not c[0].startswith("Widget/")])
        self.assertEqual(self.lines(report), [])
        self.assertEqual(report.pinned_named, 2)

    def test_a_pin_the_notice_does_not_list_fails(self):
        """The ProtectedData incident: the version was raised and the notice was not."""
        report = self.check(props=PACKAGES_PROPS.replace('Version="2.3.4"', 'Version="3.0.0"'))
        self.assertEqual(self.lines(report), [
            "notice.txt:%d: Directory.Packages.props pins Widget at 3.0.0, and the component "
            "list names it only at 2.3.4; correct the entry, or add one for 3.0.0 if both ship"
            % (self.notice.split("\r\n").index("Widget/2.3.4  MIT  Widget Authors") + 1)])

    def test_a_raised_dotnet_version_fails(self):
        report = self.check(targets=BUILD_TARGETS.replace("10.0.8", "10.0.9"))
        self.assertEqual(len(report.findings), 1)
        self.assertIn("DataphorDotnetVersion in Directory.Build.targets pins "
                      "Microsoft.NETCore.App.Runtime.win-x64 at 10.0.9", self.lines(report)[0])

    def test_a_conditioned_pin_is_a_finding_and_not_a_silent_pass(self):
        props = PACKAGES_PROPS.replace(
            '<PackageVersion Include="Widget" Version="2.3.4" />',
            '<PackageVersion Include="Widget" Version="9.9.9" Condition="\'$(X)\' == \'y\'" />')
        report = self.check(props=props)
        self.assertEqual(len(report.findings), 1)
        self.assertIn("the pin of Widget is conditioned", self.lines(report)[0])
        self.assertIn("has to be extended to evaluate it", self.lines(report)[0])

    def test_a_pin_in_a_choose_or_an_imported_file_is_a_finding_and_not_a_silent_pass(self):
        """Neither carries a Condition on the item or its ItemGroup, which is all the check
        first looked at, so both used to pass whatever the notice said."""
        widget = '<PackageVersion Include="Widget" Version="2.3.4" />'
        chosen = ('<Choose><When Condition="\'$(X)\' == \'y\'"><ItemGroup>'
                  '<PackageVersion Include="Widget" Version="9.9.9" /></ItemGroup></When></Choose>')
        for props, expected in (
                (PACKAGES_PROPS.replace(widget, "").replace("<ItemGroup>", chosen + "<ItemGroup>"),
                 "the pin of Widget is conditioned"),
                (PACKAGES_PROPS.replace("<ItemGroup>", '<Import Project="More.props" /><ItemGroup>'),
                 "it imports More.props, whose pins are not read")):
            with self.subTest(expected):
                findings = self.lines(self.check(props=props))
                self.assertEqual(len(findings), 1)
                self.assertIn(expected, findings[0])


if __name__ == "__main__":
    unittest.main()
