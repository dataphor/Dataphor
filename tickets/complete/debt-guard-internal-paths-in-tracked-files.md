description: An automated check now stops network share paths and personal machine paths from being committed into this public repository.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: tools/path-hygiene-check/check_paths.py, tools/path-hygiene-check/test_check_paths.py, tools/path-hygiene-check/README.md, .github/workflows/hygiene.yml, AGENTS.md, docs/modernization-plan.md
----
## What landed

A standard-library Python 3 guard, `tools/path-hygiene-check/check_paths.py`, modelled on `tools/docs-size-check/check_size.py`: a Configuration block holding every tunable value, a `Finding`/`Report` pair, `check(root, files, build_suffixes, placeholder_hosts, exempt_prefixes)` taking its configuration as parameters so the tests exercise the real patterns against a temporary tree, and `main()` with `--root` returning 0 clean, 1 on a finding and 2 on a bad argument.

It scans the **tracked** files, from `git ls-files -s -z` in the root, dropping mode-`160000` gitlink entries (the `tess` submodule) before anything tries to open them. A NUL byte in the first 8 KiB means binary and the file is skipped and counted; everything else is decoded as UTF-8 with `errors="replace"`. A tracked file that cannot be opened, a run that scanned zero text files, and any failure of `git ls-files` are each errors — the check never reports clean in those cases.

Two shapes:

- A **network share path** in every tracked text file, in a plain arm and a C-escaped arm. The host must be two characters or more and the separator after it a single backslash in the plain arm; both rules are what hold the tree at 3 matches rather than 11, and the reasoning for each is a comment at the pattern.
- An **absolute path rooted at a drive letter** in build files only (`.csproj`, `.vbproj`, `.vcxproj`, `.wixproj`, `.proj`, `.props`, `.targets`, `.sln`, `.slnx`, `.slnf`, `.user`, `.pubxml`, `.wxs`, `.wxi`, case-insensitive). A single letter before the colon is what keeps `http:`, `https:` and `file:` out.

Exemptions: `PLACEHOLDER_HOSTS` holds the one invented host name the ClickOnce deployment documentation and `installer/clickonce/Publish-WindowsClient.ps1` use for their example deployment address, compared case-insensitively. `EXEMPT_PREFIXES` holds one entry, added in review — this check's own test file, which has to hold the real shapes to test them.

`.github/workflows/hygiene.yml` (new, named `Hygiene`) runs the check and its tests on `ubuntu-latest` with a read-only token, pinned `actions/checkout` SHA matching the other four workflows, per-workflow-and-ref concurrency with `cancel-in-progress`, and **no path filter**, with the comment saying why the absent filter is the point and that it must not be added.

Documentation: `tools/path-hygiene-check/README.md`; the `tools/` layout row and a new bullet under *Rules that are easy to break* in `AGENTS.md`; and in WS12 of `docs/modernization-plan.md` a work-item row for this ticket plus two in-place corrections to the `hygiene-scrub-inherited-identifiers` row, whose "no tracked text file now contains a UNC path" claim had gone stale when the ClickOnce deployment work added three example addresses.

No migration note and no release-checklist entry: nothing here is observable by a D4 library, a form document, a deployment script or a custom extension, and section 2 of `docs/contributing/release-checklist.md` already opens with "CI is green on the commit being released … `gh run list`", which is this workflow too. Review checked that reasoning and agrees.

## Review findings

**The implementation shipped a red gate, and review's first command found it.** Everything else below is small.

### Major — the check failed on the commit that added it (fixed in this pass)

`python tools/path-hygiene-check/check_paths.py` over the tree reported **10 findings and exit 1**, all of them in `tools/path-hygiene-check/test_check_paths.py`, and `gh run list --branch modernization` confirmed the `Hygiene` workflow had already failed on `ticket(implement): debt-guard-internal-paths-in-tracked-files`.

The root cause is one sentence, and it is worth remembering for any future gate over `git ls-files`: **the implement stage's own new files were not tracked yet when it ran the gate.** The runner commits after the agent finishes, so the run that measured "4034 files scanned, 0 findings" could not see the four files the ticket was adding — including the one file in the repository that is guaranteed to contain the shapes being looked for. The handoff's "0 findings" was honestly reported and was never a measurement of the committed tree.

It is also the answer to the question the handoff asked for a second opinion on. For *prose* the angle-bracket convention is right and stays: the README, the `AGENTS.md` bullet and this ticket all talk about a share path by writing its parts in angle brackets, which the patterns cannot match. For a *test of the patterns* that convention cannot work — a fixture has to hold the real shape or it tests nothing. So `EXEMPT_PREFIXES` now holds exactly one entry, that one file, and the comment at the site says why. This keeps the fixtures readable as the literal shapes under test, and it incidentally closes a second gap the handoff declared: the `<prefix>: exempt (<reason>)` output line now has a live example and prints on every run.

The residual hole is stated rather than hidden, as a `NOTE:` at the exemption and a bullet in the README's *What this check cannot see*: that one file is the only tracked file the gate never reads, and it is the file most likely to be filled with host-name-shaped examples. Invent the names in its fixtures; never paste a real one.

The two patterns were **not touched**, so the tuning the handoff asked to be protected is intact: the whole tree is back to 0 findings and the naive eleven-match behaviour has not returned.

### Minor — fixed in this pass

- **The WiX sources were missing from the build-file set.** Every file in the install image is named by a `Source` attribute in one of `installer/msi/*.wxs`, which is exactly where a hand-edited absolute path would sit, and the arm's own stated scope is "build files". Added `.wxs` and `.wxi`, after measuring that the three tracked `.wxs` files hold no drive-letter path — so this adds coverage, not findings. The measurement is recorded at the site.
- **Dead code**: `Report.count(kind)` was copied from `check_size.py`, whose `main()` uses it to print a per-kind total. Nothing here calls it. Removed.
- **Stale figures and claims**, all introduced by the change itself and all now re-measured: the README's example output and its measured-tree paragraph (4,395 entries / 4,034 text files → **4,399 entries / 4,037 text files scanned, 360 binary, 1 gitlink, 1 exempt**, which adds up); the README table row and paragraph saying `EXEMPT_PREFIXES` is "empty, and meant to stay empty"; the plan row's "the path-prefix exemption list is empty and meant to stay so"; and the plan row's "the four things the check cannot see", which is now six.
- **One stated hole added** to the README: a share path written with forward slashes (`//<host>/<share>`), which Windows accepts in many places. Matching it means matching every URL and every C++ comment in the tree, so it is deliberately not looked for; the form a publishing wizard writes is the backslash one. Recorded rather than fixed.

### Checked and deliberately left alone

- **The patterns, against the fixtures and against the whole tree** — the focus the handoff asked for. Both arms of shape one and the single-letter rule of shape two behave as documented; the three live matches are the placeholder host, allowed by name rather than by a weakened pattern.
- **The workflow**: no path filter (the point, and the comment defends it), `permissions: contents: read`, no `pull_request_target`, checkout pinned to the same SHA as the other four workflows, 10-minute timeout, concurrency keyed on workflow and ref. The `NOTE:` on the redundant test step names `debt-tool-tests-not-run-by-ci`, which is on the board in `tickets/plan/`, so that step will be removed by a ticket that exists.
- **The declared gaps** — single-character host name, UTF-16 text file, path split across lines, commit message, symlink entries, scripts out of scope — are each stated in the README or at the code site, and each is the right trade. Nothing demoted from them.
- **Performance**: the whole file is read before the 8 KiB binary sniff. The largest tracked file is 445 KB (`docs/modernization-plan.md`) and the run is about a second, so reading in full is not worth complicating. Not a tripwire, just not a problem.
- **Unmerged index entries** (a merge conflict lists one path at stages 1, 2 and 3) would be scanned more than once and could report a finding three times. Local-only, cosmetic, and never reachable in CI, which only sees committed trees. Not worth code.

### Tests

**No new test.** The reproduction of the defect found here is the gate's own run over the real tree — `python tools/path-hygiene-check/check_paths.py` at exit 0 — which `.github/workflows/hygiene.yml` runs on every push and pull request with no path filter. A unit test asserting that the live `EXEMPT_PREFIXES` contains that one path would be a test of a constant, and the mechanism it uses is already covered by `test_exempt_prefix_suppresses_a_file_that_would_be_reported` in both directions.

The implementer's 15 cases were read as code under review. None restates the implementation and none verifies a mock: each one pins a rule that was arrived at by measurement (the single-separator rule, the two-character host rule, the single-letter rule) or a failure mode that must not report clean (unreadable file, gitlink, zero text files, git failing). Nothing cut.

## How this was validated

```
dotnet build Dataphor.slnx                                    # 0 errors, 203 warnings, 35 s
python tools/path-hygiene-check/check_paths.py                 # 4037 scanned, 360 binary, 0 findings, exit 0
python -m unittest discover -s tools/path-hygiene-check        # 15 tests, OK
python tools/docs-size-check/check_size.py                     # 56 files, 0 over
python tools/docs-migration-notes/check_notes.py               # 319 entries, 0 errors
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
                                                               # 4,246 links, 0 errors
```

No .NET test run: the diff touches no compiled code in either stage, so there is no fixture or coverage script whose behaviour could have changed. The build was run anyway, and the three documentation checks because WS12 of the plan was edited again.

`git diff --check` is clean and every edited file kept its CRLF line endings and its (absent) byte-order mark.
