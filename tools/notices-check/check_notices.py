#!/usr/bin/env python3
"""Check THIRD-PARTY-NOTICES.txt against a built install image.

The notice is written by hand, because package metadata carries licence *names*
and not licence *texts*, and because three of its entries are decisions no
metadata supplies (README.md says which). What a hand-written file cannot give
on its own is currency: nothing stops it falling behind what is actually built.
This is what stops that. It compares the notice with the image on three axes:

  the package set       every package and .NET runtime pack the image ships has a
                        component list entry, and every entry ships
  file accounting       every file in every folder of the image but docs\\ is owned
                        by something - a .deps.json entry, the layout's
                        shipped-package manifest, a line of one of the notice's two
                        lists, or a named exclusion - and every file either list
                        names is there
  the licence sections  every licence identifier the two lists use has a licence
                        text block, and every block is used

With --pinned it runs a second, narrower check that needs no build: every version
Directory.Packages.props pins, and the release of the three .NET runtime packs that
DataphorDotnetVersion in Directory.Build.targets pins, must be among the versions
the component list names for that package, where it names the package at all. That
catches a version raised without the notice in the same push; the image check above
stays the authority on everything else.

Python 3 standard library only, no network: every licence text is in the notice
already, and nothing here fetches anything. See README.md in this folder for the
notice's format and for what to do when the check fails.
"""

import argparse
import json
import os
import sys
import xml.etree.ElementTree as ElementTree
from pathlib import Path

# ---------------------------------------------------------------------------
# Configuration. Each of these values lives here and nowhere else.

NOTICE_NAME = "THIRD-PARTY-NOTICES.txt"

# The two hand-edited MSBuild files the pinned-version check reads, at the
# repository root.
PACKAGES_PROPS_NAME = "Directory.Packages.props"
BUILD_TARGETS_NAME = "Directory.Build.targets"
DOTNET_VERSION_PROPERTY = "DataphorDotnetVersion"

# The runtime packs every self-contained publish carries, at DataphorDotnetVersion:
# the KnownFrameworkReference override beside that property in
# Directory.Build.targets is what makes the build tools resolve them at it.
DOTNET_RUNTIME_PACKS = (
    "Microsoft.NETCore.App.Runtime.win-x64",
    "Microsoft.AspNetCore.App.Runtime.win-x64",
    "Microsoft.WindowsDesktop.App.Runtime.win-x64",
)

# A pinned version containing any of these is a property reference, a range or a
# floating version, which the pinned-version check does not evaluate.
UNEVALUATED_VERSION_TEXT = ("$(", "[", "(", ",", "*")

# The notice's block markers. These lines are the contract between the notice and
# this tool; README.md states them for a person editing the notice by hand.
COMPONENT_LIST = "COMPONENT LIST"
SHIPPED_FILE_LIST = "SHIPPED FILE LIST"
LICENCE_TEXT = "LICENCE TEXT: "
MARKER = "----- %s -----"
END_MARKER = "----- END %s -----"

# The image folders that must be there at all: an image without one of them is a
# broken or half-built image, and saying so is better than checking what is there
# and passing.
REQUIRED_FOLDERS = ("bin", "Libraries")

# The image folders deliberately not walked - this project's own documentation.
# Every *other* folder of the image is walked, named here or not, so that a folder
# added to the image later has its files accounted for rather than silently
# skipped: a disclosure check whose coverage has to be widened by hand each time
# the product grows is the kind that falls behind.
#
# The files at the image's root are not walked and need no exclusion: LICENSE is
# this project's own licence, and the notice files debt-ship-third-party-licence-notices
# puts beside it are this notice and Microsoft's own two for the .NET runtime.
UNCHECKED_FOLDERS = ("docs",)

# The library folders have this name in both the image and the runtime layout,
# which is what makes the layout manifest's paths usable against the image.
# NOTE: that rests on installer/image/InstallImage.csproj copying Libraries\ from
# the layout, which is how there comes to be one definition of what a library
# folder holds. If the image ever assembled library folders itself, the manifest
# would stop describing them and this axis would have to read the image's own
# provenance instead.
LIBRARIES_FOLDER = "Libraries"

# Where the layout and its manifest sit relative to the image, for the default
# --packages path: the image is <artifacts>/image/<configuration>/ and the
# manifest is <artifacts>/layout/<configuration>-shipped-packages.txt.
LAYOUT_FOLDER = "layout"
MANIFEST_SUFFIX = "-shipped-packages.txt"

# The program files a .deps.json does not list: for each `<program>.deps.json` in
# bin\, these three are the build's own output for that program rather than
# anything third-party. A rule rather than 21 names, so that a program added or
# renamed needs no edit here.
PROGRAM_FILE_SUFFIXES = (".exe", ".deps.json", ".runtimeconfig.json")

# Files that are this project's own and that nothing else accounts for, each with
# the reason it is here. Nothing goes in this list to make a real third-party file
# pass: the answer to such a finding is a shipped file list entry in the notice.
#
# All three are syntax-highlighting definitions that Dataphoria deploys beside
# itself. They are here, and the other two definitions beside them are in the
# notice's shipped file list, because of what each file says about itself:
# CS-Mode.xshd and Text-Mode.xshd carry the text editor's ancestry in their
# opening comments ("by Mike Krueger") and these three carry no attribution of any
# kind. SQL.xshd was the one worth a second look - it is 431 lines against the 199
# of the definition the editor package embeds under the Microsoft Public License,
# with a different structure and none of its header, so it is not that file
# (measured 2026-12-12).
EXCLUDED_FILES = {
    "bin/D4-Mode.xshd": "Dataphor's own D4 highlighting definition; no third-party attribution in it",
    "bin/Result-Mode.xshd": "Dataphor's own result-pane highlighting definition; no third-party attribution in it",
    "bin/SQL.xshd": "Dataphor's own SQL highlighting definition; not the editor package's embedded one",
}

# The .deps.json library types that are third-party components. A `project` entry
# is one of this repository's own assemblies and a `reference` entry is a
# compile-time reference that ships no file.
COMPONENT_LIBRARY_TYPES = ("package", "runtimepack")

# A runtime pack's .deps.json library key carries this prefix, which is not part of
# the package id: `runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.8` is the
# pack `Microsoft.NETCore.App.Runtime.win-x64` at 10.0.8.
RUNTIMEPACK_PREFIX = "runtimepack."
RUNTIMEPACK_TYPE = "runtimepack"

# The asset sections of a .deps.json target entry. The image is a flattened
# self-contained publish, so a file is matched by its name and not by the
# package-relative path these sections use.
# NOTE: matching by name means a file of the right name and the wrong content - a
# different build of an assembly dropped into bin\ by hand - is accounted for. The
# axis asks "is anything here undisclosed", not "is every byte the one the build
# produced"; if that question ever needs answering, compare against the publish
# items rather than widening this.
ASSET_SECTIONS = ("runtime", "native", "resources")

# The commands that produce each input, named in the finding when one is missing.
# A missing input must never read as "nothing to check".
BUILD_IMAGE = "dotnet build installer/image/InstallImage.csproj -c <configuration>"
BUILD_LAYOUT = "dotnet build Dataphor.slnx -c <configuration>"

# ---------------------------------------------------------------------------
# Findings

# Every finding fails the check; there is no reported-but-allowed kind.


class Finding:
    def __init__(self, where, message):
        self.where, self.message = where, message

    def __str__(self):
        return "%s: %s" % (self.where, self.message) if self.where else self.message


class Report:
    def __init__(self):
        self.findings = []
        self.components = 0       # component list entries read
        self.shipped_files = 0    # shipped file list entries read
        self.sections = 0         # licence text blocks read
        self.files = 0            # image files accounted for
        self.pinned = 0           # pinned packages read (--pinned)
        self.pinned_named = 0     # of those, the ones the component list names (--pinned)

    def add(self, where, message):
        self.findings.append(Finding(where, message))

    @property
    def ok(self):
        return not self.findings


# ---------------------------------------------------------------------------
# Inputs


def repo_root():
    """The repository root, derived from this script's own path.

    The script is tools/notices-check/check_notices.py, so the root is two folders
    above it: the tool runs from any working directory.
    """
    return Path(__file__).resolve().parents[2]


def default_packages_path(image_dir):
    """The layout's shipped-package manifest for this image's configuration.

    Derived rather than spelled, so that a Debug image is checked against the
    Debug manifest. tools/layout/Layout.csproj writes the manifest beside the
    layout folder rather than in it, and says why.
    """
    image = Path(image_dir).resolve()
    return image.parent.parent / LAYOUT_FOLDER / (image.name + MANIFEST_SUFFIX)


def read_text(path):
    """The decoded contents of a text file, or None when it cannot be read.

    utf-8-sig rather than utf-8: the notice carries a byte-order mark, so that
    double-clicking it on an older Windows shows its copyright signs correctly,
    and MSBuild's WriteLinesToFile writes the manifest without one.
    """
    try:
        with open(path, encoding="utf-8-sig") as stream:
            return stream.read()
    except OSError:
        return None


# ---------------------------------------------------------------------------
# The notice


class Notice:
    def __init__(self, shown):
        self.shown = shown        # the notice's file name, for findings
        self.components = []      # (id/version, licence, copyright, line number)
        self.files = []           # (image-relative path, licence, copyright, line number)
        self.sections = {}        # licence -> line number of its marker


def _marked(line):
    """The block name on a `----- <name> -----` line, or None."""
    stripped = line.strip()
    if stripped.startswith("----- ") and stripped.endswith(" -----") and len(stripped) > 12:
        return stripped[len("----- "):-len(" -----")]
    return None


def _blocks(lines, report, shown):
    """{block name: (marker line number, [(line number, text)])} for each marked block.

    A block runs from `----- <name> -----` to `----- END <name> -----`. An
    unterminated or repeated block is a finding and is dropped rather than half
    read: a half-read block would be reported as a hundred missing entries.
    """
    found, open_name, open_at, content = {}, None, None, []
    for index, line in enumerate(lines):
        name = _marked(line)
        if open_name is None:
            if name is None:
                continue
            if name.startswith("END "):
                report.add("%s:%d" % (shown, index + 1),
                           "end marker for %r without its opening marker" % name[len("END "):])
                continue
            open_name, open_at, content = name, index + 1, []
            continue
        if name == "END " + open_name:
            if open_name in found:
                report.add("%s:%d" % (shown, open_at), "a second %r block" % open_name)
            else:
                found[open_name] = (open_at, content)
            open_name = None
            continue
        if name is not None:
            report.add("%s:%d" % (shown, index + 1),
                       "the %r block is not closed before this marker; expected %r"
                       % (open_name, END_MARKER % open_name))
            open_name = None
            continue
        content.append((index + 1, line))
    if open_name is not None:
        report.add("%s:%d" % (shown, open_at),
                   "the %r block has no %r line" % (open_name, END_MARKER % open_name))
    return found


def _entries(content, report, shown, what):
    """[(first column, licence, rest, line number)] for one of the two lists.

    Three columns separated by whitespace, the third taking the rest of the line:
    a copyright holder may contain spaces and a licence identifier may not.
    """
    entries = []
    for number, line in content:
        if not line.strip():
            continue
        fields = line.split(None, 2)
        if len(fields) != 3:
            report.add("%s:%d" % (shown, number),
                       "%s entry needs three columns (name, licence, copyright): %r"
                       % (what, line.strip()))
            continue
        entries.append((fields[0], fields[1], fields[2].strip(), number))
    return entries


def read_notice(path, report):
    """Parse the notice. Returns a Notice, or None when it could not be read."""
    shown = Path(path).name
    text = read_text(path)
    if text is None:
        report.add(shown, "cannot read the notice at %s" % path)
        return None
    notice = Notice(shown)
    blocks = _blocks(text.splitlines(), report, shown)

    for name, target, what in ((COMPONENT_LIST, notice.components, "component list"),
                               (SHIPPED_FILE_LIST, notice.files, "shipped file list")):
        if name not in blocks:
            report.add(shown, "no %r block; it must run from %r to %r"
                       % (name, MARKER % name, END_MARKER % name))
            continue
        target.extend(_entries(blocks[name][1], report, shown, what))
        if not target:
            report.add("%s:%d" % (shown, blocks[name][0]), "the %r block has no entries" % name)

    for name, (number, content) in sorted(blocks.items()):
        if not name.startswith(LICENCE_TEXT):
            continue
        licence = name[len(LICENCE_TEXT):].strip()
        if not licence:
            report.add("%s:%d" % (shown, number), "licence text block with no licence name")
        elif not any(line.strip() for _, line in content):
            report.add("%s:%d" % (shown, number),
                       "the licence text block for %s is empty; a missing licence text is worse than none"
                       % licence)
        else:
            notice.sections[licence] = number

    # Both lists, not just the components: a line repeated in either one is an
    # editing slip, and the same (name, licence) key is what lets one package or
    # one file appear twice under two different licences on purpose.
    seen = {}
    for name, licence, _, number in notice.components + notice.files:
        if (name, licence) in seen:
            report.add("%s:%d" % (shown, number), "%s is already listed under %s on line %d"
                       % (name, licence, seen[(name, licence)]))
        seen[(name, licence)] = number
    return notice


# ---------------------------------------------------------------------------
# The image


class Image:
    def __init__(self, root):
        self.root = Path(root)
        # Findings name a file as the caller spelled the image plus a forward-slash
        # path, which is how every other checker under tools/ prints a path.
        self.shown = str(root).replace("\\", "/").rstrip("/")
        self.components = {}      # id/version -> the .deps.json file name that names it
        self.assets = set()       # lower-case file names the .deps.json files provide
        self.programs = set()     # program names, from <program>.deps.json
        self.files = []           # image-relative paths, forward slashes


def read_image(root, report):
    """Read the image's .deps.json files and list its files. Returns an Image or None."""
    image = Image(root)
    bin_folder = image.root / "bin"
    deps = sorted(bin_folder.glob("*.deps.json")) if bin_folder.is_dir() else []
    if not deps:
        report.add(str(bin_folder),
                   "no .deps.json files here; build the install image with `%s`" % BUILD_IMAGE)
        return None
    for path in deps:
        image.programs.add(path.name[:-len(".deps.json")])
        text = read_text(path)
        if text is None:
            report.add(str(path), "cannot read")
            continue
        try:
            document = json.loads(text)
        except ValueError as error:
            report.add(str(path), "cannot be parsed as JSON: %s" % error)
            continue
        for key, library in document.get("libraries", {}).items():
            if library.get("type") not in COMPONENT_LIBRARY_TYPES:
                continue
            identity, _, version = key.rpartition("/")
            if library.get("type") == RUNTIMEPACK_TYPE:
                identity = identity[len(RUNTIMEPACK_PREFIX):]
            image.components.setdefault("%s/%s" % (identity, version), path.name)
        for entries in document.get("targets", {}).values():
            for info in entries.values():
                for section in ASSET_SECTIONS:
                    for asset in info.get(section, {}):
                        image.assets.add(os.path.basename(asset.replace("\\", "/")).lower())

    for folder in REQUIRED_FOLDERS:
        if not (image.root / folder).is_dir():
            report.add(str(image.root / folder),
                       "the image has no %s folder; build it with `%s`" % (folder, BUILD_IMAGE))
    unchecked = {name.lower() for name in UNCHECKED_FOLDERS}
    for start in sorted(entry for entry in image.root.iterdir()
                        if entry.is_dir() and entry.name.lower() not in unchecked):
        for walked, _, names in os.walk(start):
            for name in names:
                image.files.append(Path(walked, name).relative_to(image.root).as_posix())
    image.files.sort()
    return image


# ---------------------------------------------------------------------------
# The layout's shipped-package manifest


class Manifest:
    def __init__(self, shown):
        self.shown = shown        # the manifest's file name, for findings
        self.packages = {}        # id/version -> line number
        self.files = {}           # lower-case library-relative path -> (owner, line number)


def read_manifest(path, report):
    """Parse the layout's shipped-package manifest. Returns a Manifest or None.

    A manifest that is absent is an error naming the build that writes it, and
    never a silent pass: without it the packages that reach only a library folder
    are invisible here and the component list could lose them unnoticed.
    """
    shown = Path(path).name
    text = read_text(path)
    if text is None:
        report.add(str(path),
                   "cannot read the layout's shipped-package manifest; build the runtime layout with `%s`"
                   % BUILD_LAYOUT)
        return None
    manifest = Manifest(shown)
    for number, line in enumerate(text.splitlines(), 1):
        stripped = line.strip()
        if not stripped or stripped.startswith("#"):
            continue
        fields = stripped.split(None, 2)
        if fields[0] == "package" and len(fields) == 2:
            manifest.packages.setdefault(fields[1], number)
        elif fields[0] == "file" and len(fields) == 3:
            manifest.files.setdefault(fields[2].replace("\\", "/").lower(), (fields[1], number))
        else:
            report.add("%s:%d" % (shown, number), "cannot parse: %r" % stripped)
    if not manifest.packages or not manifest.files:
        report.add(shown, "names no packages or no files; rebuild the runtime layout with `%s`" % BUILD_LAYOUT)
        return None
    return manifest


# ---------------------------------------------------------------------------
# The three axes


def check_package_set(notice, image, manifest, report):
    """The shipped package set and the component list must be equal, both ways."""
    shipped = dict(image.components)
    for identity in manifest.packages:
        shipped.setdefault(identity, manifest.shown)
    declared = {name for name, _, _, _ in notice.components}
    for identity in sorted(set(shipped) - declared):
        report.add(notice.shown, "add a component list entry for %s: %s names it, and no entry covers it"
                   % (identity, shipped[identity]))
    for name, _, _, number in notice.components:
        if name not in shipped:
            report.add("%s:%d" % (notice.shown, number),
                       "remove this component list entry: nothing in the image ships %s" % name)
    for path, (owner, number) in sorted(manifest.files.items()):
        if owner != "-" and owner not in manifest.packages:
            report.add("%s:%d" % (manifest.shown, number),
                       "%s is owned by %s, which the manifest's own package lines do not name"
                       % (path, owner))


def check_file_accounting(notice, image, manifest, report, excluded_files):
    """Every file in the image's checked folders must be owned by something."""
    listed = {path.replace("\\", "/").lower() for path, _, _, _ in notice.files}
    programs = {("bin/%s%s" % (program, suffix)).lower()
                for program in image.programs for suffix in PROGRAM_FILE_SUFFIXES}
    excluded = {path.replace("\\", "/").lower() for path in excluded_files}
    libraries = LIBRARIES_FOLDER.lower() + "/"
    for shown in image.files:
        lowered = shown.lower()
        owned = (lowered in listed or lowered in excluded or lowered in programs
                 or (lowered.startswith("bin/") and os.path.basename(lowered) in image.assets)
                 or (lowered.startswith(libraries) and lowered[len(libraries):] in manifest.files))
        if owned:
            report.files += 1
            continue
        report.add("%s/%s" % (image.shown, shown),
                   "not accounted for; add it to the %r block of %s if it is third-party code, or to "
                   "EXCLUDED_FILES in tools/notices-check/check_notices.py with its reason if it is ours"
                   % (SHIPPED_FILE_LIST, notice.shown))
    # The other direction, which the package set has and this list needs just as
    # much: a file that stops shipping leaves an entry claiming it still does.
    # Asked of the image rather than of the files walked above, so that a disclosure
    # for a file outside the walked folders is not read as a stale one.
    for path, _, _, number in notice.files:
        if not (image.root / path.replace("\\", "/")).is_file():
            report.add("%s:%d" % (notice.shown, number),
                       "remove this shipped file list entry: the image has no %s" % path)


def check_licence_sections(notice, report):
    """Every licence identifier the lists use has a section, and every section is used."""
    used = {}
    for name, licence, _, number in notice.components + notice.files:
        used.setdefault(licence, (name, number))
    for licence, (name, number) in sorted(used.items()):
        if licence not in notice.sections:
            report.add("%s:%d" % (notice.shown, number),
                       "%s is listed under %s, which has no %r block"
                       % (name, licence, MARKER % (LICENCE_TEXT + licence)))
    for licence, number in sorted(notice.sections.items()):
        if licence not in used:
            report.add("%s:%d" % (notice.shown, number),
                       "no entry is listed under %s; remove its licence text block, or list what it covers"
                       % licence)


# ---------------------------------------------------------------------------
# The check


def check(image_dir, notice_path=None, packages_path=None, excluded_files=None):
    """Check the notice against a built install image. Returns a Report.

    `notice_path`, `packages_path` and `excluded_files` default to the real notice,
    the manifest beside the image and EXCLUDED_FILES; the tests pass their own, so
    that they exercise this function against a fixture image.
    """
    report = Report()
    notice_path = Path(notice_path) if notice_path else repo_root() / NOTICE_NAME
    packages_path = Path(packages_path) if packages_path else default_packages_path(image_dir)
    notice = read_notice(notice_path, report)
    image = read_image(image_dir, report)
    manifest = read_manifest(packages_path, report)
    if notice is None or image is None or manifest is None:
        return report
    report.components = len(notice.components)
    report.shipped_files = len(notice.files)
    report.sections = len(notice.sections)
    check_package_set(notice, image, manifest, report)
    check_file_accounting(notice, image, manifest, report,
                          EXCLUDED_FILES if excluded_files is None else excluded_files)
    check_licence_sections(notice, report)
    return report


# ---------------------------------------------------------------------------
# The pinned-version check


def normalise_version(version):
    """A NuGet version in the form two spellings of one version share.

    Build metadata dropped, at least three numeric parts, a fourth part of 0
    dropped, letter case ignored: `13.0` and `13.0.0` compare equal.
    """
    version = version.split("+", 1)[0].strip()
    release, dash, label = version.partition("-")
    parts = release.split(".")
    while len(parts) < 3:
        parts.append("0")
    if len(parts) == 4 and parts[3] == "0":
        parts = parts[:3]
    return (".".join(parts) + dash + label).lower()


def _is_plain_version(version):
    return bool(version) and not any(text in version for text in UNEVALUATED_VERSION_TEXT)


def _local_name(element):
    """An element's name with any XML namespace stripped, so a file that gains the
    old MSBuild xmlns still reads."""
    return element.tag.rsplit("}", 1)[-1] if isinstance(element.tag, str) else ""


def _parse_msbuild(path, report):
    """The root element of an MSBuild file, or None after a finding."""
    shown = Path(path).name
    text = read_text(path)
    if text is None:
        report.add(shown, "cannot read %s" % path)
        return None
    try:
        return ElementTree.fromstring(text)
    except ElementTree.ParseError as error:
        report.add(shown, "cannot be parsed as XML: %s" % error)
        return None


def _not_evaluable(what):
    return "%s; the pinned-version check has to be extended to evaluate it" % what


def _parents(root):
    return {child: parent for parent in root.iter() for child in parent}


def _is_conditioned(element, parents):
    """Whether the element applies only sometimes: it, or an element enclosing it,
    carries a Condition, or it sits in a Choose's When or Otherwise."""
    while element is not None:
        if element.get("Condition") is not None or _local_name(element) in ("When", "Otherwise"):
            return True
        element = parents.get(element)
    return False


def read_package_pins(path, report):
    """[(id, version)] for every PackageVersion item, or None after a finding.

    Anything the check cannot evaluate is a finding rather than a pin quietly left
    out: a skipped pin would pass whatever the notice said about it.
    """
    shown = Path(path).name
    root = _parse_msbuild(path, report)
    if root is None:
        return None
    parents = _parents(root)
    for element in root.iter():
        if _local_name(element) == "Import":
            report.add(shown, _not_evaluable(
                "it imports %s, whose pins are not read" % element.get("Project")))
    pins, seen = [], 0
    for group in root.iter():
        if _local_name(group) != "ItemGroup":
            continue
        for item in group:
            if _local_name(item) != "PackageVersion":
                continue
            seen += 1
            identity, version = item.get("Include"), item.get("Version")
            if not identity or not version:
                report.add(shown, _not_evaluable(
                    "a PackageVersion item with no Include or no Version (%r)" % identity))
            elif _is_conditioned(item, parents):
                report.add(shown, _not_evaluable(
                    "the pin of %s is conditioned" % identity))
            elif not _is_plain_version(version):
                report.add(shown, _not_evaluable(
                    "%s is pinned at %r, which is not a plain version" % (identity, version)))
            else:
                pins.append((identity, version))
    if not seen:
        report.add(shown, _not_evaluable(
            "no PackageVersion items found; the file has moved or been restructured"))
    return pins


def read_dotnet_version(path, report):
    """The value of DataphorDotnetVersion, or None after a finding."""
    shown = Path(path).name
    root = _parse_msbuild(path, report)
    if root is None:
        return None
    found = []
    for group in root.iter():
        if _local_name(group) != "PropertyGroup":
            continue
        for prop in group:
            if _local_name(prop) == DOTNET_VERSION_PROPERTY:
                found.append(prop)
    if len(found) != 1:
        report.add(shown, _not_evaluable(
            "%d definitions of %s, where one is expected" % (len(found), DOTNET_VERSION_PROPERTY)))
        return None
    prop = found[0]
    value = (prop.text or "").strip()
    if _is_conditioned(prop, _parents(root)):
        report.add(shown, _not_evaluable("%s is conditioned" % DOTNET_VERSION_PROPERTY))
        return None
    if not _is_plain_version(value):
        report.add(shown, _not_evaluable(
            "%s is %r, which is not a plain version" % (DOTNET_VERSION_PROPERTY, value)))
        return None
    return value


def check_pinned(notice_path=None, packages_props_path=None, build_targets_path=None):
    """Check the notice's component list against the versions the repository pins.

    For each pinned package the component list names at all, the pinned version must
    be among the versions it names; a pinned package it does not name is the image
    check's question, because not every pinned package ships. Returns a Report.

    NOTE: a VersionOverride on a project's PackageReference makes the version that
    ships differ from the pin, and this check cannot see one; the image check can.
    None exists outside legacy/ today (2026-12-18). If one is added, the image check
    is what holds the notice to it.
    """
    report = Report()
    root = repo_root()
    notice_path = Path(notice_path) if notice_path else root / NOTICE_NAME
    packages_props_path = Path(packages_props_path) if packages_props_path else root / PACKAGES_PROPS_NAME
    build_targets_path = Path(build_targets_path) if build_targets_path else root / BUILD_TARGETS_NAME

    notice = read_notice(notice_path, report)
    pins = [(identity, version, Path(packages_props_path).name)
            for identity, version in (read_package_pins(packages_props_path, report) or [])]
    dotnet = read_dotnet_version(build_targets_path, report)
    if dotnet is not None:
        source = "%s in %s" % (DOTNET_VERSION_PROPERTY, Path(build_targets_path).name)
        pins.extend((pack, dotnet, source) for pack in DOTNET_RUNTIME_PACKS)
    if notice is None:
        return report

    listed = {}   # lower-case id -> [(version, line number)]
    for name, _, _, number in notice.components:
        identity, _, version = name.rpartition("/")
        listed.setdefault(identity.lower(), []).append((version, number))

    report.pinned = len(pins)
    for identity, version, source in pins:
        entries = listed.get(identity.lower())
        if not entries:
            continue
        report.pinned_named += 1
        if normalise_version(version) in {normalise_version(v) for v, _ in entries}:
            continue
        report.add("%s:%d" % (notice.shown, entries[0][1]),
                   "%s pins %s at %s, and the component list names it only at %s; correct the "
                   "entry, or add one for %s if both ship"
                   % (source, identity, version, ", ".join(v for v, _ in entries), version))
    return report


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Check %s against a built install image, or with --pinned against the "
                    "versions the repository pins." % NOTICE_NAME)
    parser.add_argument("image", metavar="IMAGE", nargs="?",
                        help="a built install image folder (artifacts/image/<configuration>)")
    parser.add_argument("--pinned", action="store_true",
                        help="check the component list against %s and %s instead of an image; "
                             "needs no build" % (PACKAGES_PROPS_NAME, DOTNET_VERSION_PROPERTY))
    parser.add_argument("--notice", metavar="FILE",
                        help="the notice to check (default: %s at the repository root)" % NOTICE_NAME)
    parser.add_argument("--packages", metavar="FILE",
                        help="the layout's shipped-package manifest (default: "
                             "artifacts/layout/<configuration>%s, derived from IMAGE)" % MANIFEST_SUFFIX)
    args = parser.parse_args(argv)
    if args.pinned:
        if args.image is not None:
            parser.error("give either IMAGE or --pinned, not both")
        if args.packages is not None:
            parser.error("--packages belongs to the image check, not to --pinned")
        report = check_pinned(notice_path=args.notice)
        for finding in report.findings:
            print(finding)
        print("%d pinned packages, %d named in the component list, %s" % (
            report.pinned, report.pinned_named, _findings(report)))
        return 0 if report.ok else 1
    if args.image is None:
        parser.error("give IMAGE, or --pinned")
    if not Path(args.image).is_dir():
        parser.error("not a directory: %s" % args.image)
    report = check(args.image, notice_path=args.notice, packages_path=args.packages)
    for finding in report.findings:
        print(finding)
    print("%d components, %d shipped files, %d licence texts, %d image files accounted for, %s" % (
        report.components, report.shipped_files, report.sections, report.files, _findings(report)))
    return 0 if report.ok else 1


def _findings(report):
    return "1 finding" if len(report.findings) == 1 else "%d findings" % len(report.findings)


if __name__ == "__main__":
    sys.exit(main())
