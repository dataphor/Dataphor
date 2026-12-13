# path-hygiene-check — gate against network share paths and machine-local paths in tracked files

This repository is public, so no tracked file may name an internal server, a network share or a path on somebody's own machine. Two project files were found carrying exactly that inside publish settings — an address on an internal file server, and an absolute path on a developer's own machine — and neither was typed deliberately: a publishing wizard in the development tools wrote them into the project file as a side effect of someone publishing a build once. That can happen again to any project file at any time, and neither the build nor the test suite would notice. This is the check that notices.

Searching for the names themselves is not an option, because writing the list of names to search for into a tracked file is the very thing the rule forbids. So the check is **name-free**: it looks for the *shape* of a path that should never appear, not for any particular organization. It needs nothing beyond Python 3: one file, standard library only, no network.

## Run it

```
python tools/path-hygiene-check/check_paths.py                  # the gate
python tools/path-hygiene-check/check_paths.py --root C:\temp\tree
python -m unittest discover -s tools/path-hygiene-check         # its tests
```

Output is one line per finding, paths relative to the repository root with forward slashes, then one line per path prefix that suppressed a file, then a summary:

```
docs/x/y.md:33: network share path (\\<host>\<a>)                 an error
src/windows/Z/Z.csproj:12: absolute path with a drive letter (C:\) an error
legacy/a/b.cs: cannot read                                        an error: a tracked file that could not be opened
no text files scanned                                            an error
tools/path-hygiene-check/test_check_paths.py: exempt (…)              not a finding: an exempted path
4037 files scanned, 360 skipped as binary, 0 findings             the summary
```

Exit code 0 when there is no finding, 1 when there is, 2 for a bad argument (a `--root` that is not a folder).

A finding prints **the regular expression's own match**, not the line it sits on. The match is bounded at one character of the share name or one character past the drive letter, so the output says where the leak is without reprinting it. That matters beyond tidiness: this runs in the log of a public CI job, and by the time it runs the content is already in a public commit — so printing enough to find it is right, and printing the rest of it is pointless.

- No arguments is what the gate runs: every tracked file of this repository. The root is derived from the script's own path, so the tool runs from any working directory.
- `--root DIR` checks the tracked files of another work tree instead. `DIR` has to be a git work tree, because that is where the file list comes from.
- `check(root, files, build_suffixes, placeholder_hosts, exempt_prefixes)` returns a report of the findings, so the tests do not have to parse the output; `files` is the `(mode, path)` listing to check instead of asking git, which is how the tests exercise the real patterns against a temporary tree.

## What is scanned

The **tracked** files, from `git ls-files -s -z` in the root. That is exactly the right scope and it is free: it excludes `artifacts/`, every `bin/` and `obj/`, and the contents of the `tess` submodule — `git ls-files` yields a submodule as a single gitlink entry rather than the files inside it, which is correct, because they are not this project's files. The gitlink is dropped by its mode (`160000`) before anything tries to open it; it is a directory on disk, so without that rule the unreadable-file finding below would fail the check on every run.

If `git` cannot be run, the root is not a work tree, or `git ls-files` fails, the check **fails** with that message. It never reports clean. For the same reason, a run that scanned zero text files is an error: a gate that silently inspects nothing is worse than no gate.

Each tracked file is read as bytes. A NUL byte in the first 8 KiB means binary, and the file is skipped and counted in the summary. Otherwise it is decoded as UTF-8 with `errors="replace"` — the shapes being looked for are pure ASCII, so a replacement character can never hide one, and this avoids guessing at the encoding of the older ANSI-ish sources. A tracked file that cannot be opened at all is a `cannot read` finding and an error, because a file the gate could not open is a file it did not check. A file git still tracks but that is gone from the working tree - a deletion not yet staged - is one of those findings, so a local run while a file is pending deletion fails until the deletion is staged or committed; CI only ever sees committed trees, so this costs nothing there.

Measured on the tree on 2026-12-12: `git ls-files` lists 4,399 entries — 4,037 text files scanned, 360 binary files (images, icons, fonts, three DLLs inside the parked `legacy/` tree, and a handful of documents), the one `tess` gitlink and the one exempted file below. The 4,037 read and scan in about a second.

## The two shapes

### A network share path — every tracked text file

Two arms, because a UNC path reaches a tracked file in two forms: written plainly, as in XML, PowerShell or prose, or escaped inside a C-style string literal. Both require a host name of **two characters or more** followed by a **single** separator and then a share name.

Each of those rules was arrived at by running the pattern over the whole tree, and each is load-bearing — the obvious simplification of the pattern reports eleven matches instead of three:

- **A single separator after the host** is what distinguishes a real UNC path from a C-style escaped string of relative segments. A key-file path written as a string literal in a project file has a *doubled* backslash after every segment, so it does not match; the escaped arm, which expects doubled separators throughout, is what catches the escaped UNC form.
- **A host of two characters or more**, because a one-character host is what an escape pair looks like. A regular-expression character class excluding a quote, a backslash, a carriage return and a newline — the vendored jQuery copies under `legacy/` contain one — reads as host `r`, share `n` to a one-character-host pattern. That was eight of those eleven matches, in eight files.

The three matches on the tree today are all the generic example deployment address that the ClickOnce deployment documentation and `installer/clickonce/Publish-WindowsClient.ps1` use, and all three must stay. They are allowed by `PLACEHOLDER_HOSTS`, not by weakening the pattern.

### An absolute path rooted at a drive letter — build files only

`.csproj`, `.vbproj`, `.vcxproj`, `.wixproj`, `.proj`, `.props`, `.targets`, `.sln`, `.slnx`, `.slnf`, `.user`, `.pubxml`, `.wxs` and `.wxi`, compared case-insensitively — which is also how `.pubxml.user` is covered, through `.user`. `.pubxml` is in the list although nothing in the tree has one: it is where a publish wizard writes a deployment address for a web project, and the incident this tool guards against was that same wizard writing ClickOnce `PublishUrl` and `InstallUrl` properties straight into a `.csproj`.

A **single** letter before the colon is the whole trick, and it is what keeps `http:`, `https:` and `file:` out — those are what a build file is full of, every `xmlns="http://schemas.microsoft.com/…"`. Without that rule the same scan reports hundreds of matches, essentially all of them XML namespace declarations. With it, the build files measure clean today, so this arm needs no exemption.

Only build files, because prose and comments elsewhere legitimately use example paths: `docs/users-guide/command-line-tools.md` shows a configuration file holding a `C:\Program Files\…` library directory, and that is exactly right there. Scripts are deliberately out of scope for the same reason, although the tracked `.ps1`, `.cmd`, `.bat`, `.yml` and `.json` files measured clean of drive-letter paths as well: a script's help block is prose, and the first documented example path in one would be a false positive. Recorded here so that widening the arm later is a decision rather than a re-discovery.

## The two exemption mechanisms

Both are in the Configuration block of `check_paths.py`, both mapping the thing exempted to the reason it is exempt:

| | What it holds | Today |
|---|---|---|
| `PLACEHOLDER_HOSTS` | Host names the project's own documentation uses as a generic example, compared case-insensitively because Windows host names are | One entry, for the ClickOnce example deployment address |
| `EXEMPT_PREFIXES` | Repository-relative path prefixes, forward slashes, excluded from the scan entirely | One entry, for this check's own test file |

`PLACEHOLDER_HOSTS` is an allowlist of *placeholders*, which is not what the privacy rule forbids: the rule forbids writing down real internal names, and these are the project's own invented ones. Its one entry is tied to what the ClickOnce deployment documentation and `installer/clickonce/Publish-WindowsClient.ps1` use as their example, so changing the example there means changing this.

`EXEMPT_PREFIXES` was built for a vendored tree whose own example paths are not this project's to edit — the case it was expected to need, the generic paths in the vendored WiX 3.5 targets files, is gone, because `installer-msi` deleted that whole directory. Its one entry today is `test_check_paths.py`, the file that cannot be written any other way: prose about a share path is written with its parts in angle brackets, which the patterns cannot match, but a test *of* the patterns has to hold the real shape, so this check's own test file is ten findings against itself — and the gate was red on the commit that added it, which is how this was found. Exempting that one file is what keeps its fixtures readable as the literal shapes under test. Nothing else goes in the list: the answer to a real finding is to remove the path.

## When the check fails

**Remove the path.** Delete the property or the line, or replace the host with the documented placeholder if what you need is an example. Adding an entry to `EXEMPT_PREFIXES` to make a real leak pass is the wrong answer — and the leak is already in a public commit by the time the check reports it, so removing it from the working tree is the floor, not the fix: if what leaked is a real internal name, say so to whoever owns the repository rather than only deleting the line.

If the finding is in a document that needs to *talk* about a share path, write the example with its parts in angle brackets rather than as a working path — the check's own README and the architecture text do that, which is why they do not trip it.

## What this check cannot see

Stated so that none of these is mistaken for coverage:

- **A share on a single-character machine name.** The cost of the two-character host rule. Widening the host to one character re-admits every regular-expression character class in the tree, which is the worse trade.
- **A UTF-16 text file**, which is skipped as binary because every ASCII character in one carries a NUL byte. No UTF-16 file is tracked today, so nothing readable is lost; one added later would need the binary rule extended rather than this gate trusted.
- **A share path written with forward slashes** (`//<host>/<share>`), which Windows accepts in many places. Matching it means matching every URL and every C++ comment in the tree, so it is not looked for; the form a publishing wizard writes is the backslash one.
- **A path split across two lines.** Scanning is line by line. A path a wizard wrote is on one line.
- **A leak in a commit message** rather than in a tracked file. Nothing mechanical here can see it.
- **Anything inside `tools/path-hygiene-check/test_check_paths.py`**, the one exempted file, which is also the file most likely to be filled with host-name-shaped examples. Invent the names in its fixtures; never paste a real one. The exemption prints on every run, so it is never silent.
- **Any other inherited name.** A path-shaped check finds a path-shaped leak. A general audit of the tree for names belonging to outside parties needs a human reading it; `hygiene-scrub-inherited-identifiers` did one such pass, for one name.

A finding inside a code fence or a code span in a document is still a finding, deliberately: the three live sites are inside code spans and are allowed by the placeholder host, not by where they sit.

## CI

`.github/workflows/hygiene.yml` runs the check on every push and pull request, with **no path filter at all**. These tests run in the same workflow, but not by a step naming this tool: its *Tool unit tests* step finds every `tools/*/test_*.py` and runs it. The absent filter is the point: `build.yml` ignores `docs/**` and `tickets/**`, and `docs.yml` triggers only on an inclusion list of documentation paths, so neither can host a check whose share-path arm covers the whole tree — a leak in a document or in a ticket has to be caught too. It also means this check is safe to require in branch protection, which neither of those two is.
