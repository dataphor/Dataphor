description: Adds a quick check, needing no build, that fails the same push in which someone changes the version of a third-party package the product ships without updating the licence notice that names it. Before this, only the full installer build noticed, after the change had landed.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: tools/notices-check/check_notices.py, tools/notices-check/test_check_notices.py, tools/notices-check/README.md, .github/workflows/hygiene.yml, AGENTS.md, docs/architecture/third-party-code.md, docs/architecture/third-party-code/shipped-dotnet-runtime.md, docs/contributing/release-checklist.md
difficulty: easy
----

## What landed

`python tools/notices-check/check_notices.py --pinned` is a second mode of the existing notices tool. It reads every `<PackageVersion>` item in `Directory.Packages.props` (through `xml.etree.ElementTree`, with namespaces stripped, so the XML comments that mention `PackageVersion` are not read as items) and `DataphorDotnetVersion` in `Directory.Build.targets`, which pins the three .NET runtime packs (`DOTNET_RUNTIME_PACKS`). It uses the existing `read_notice` to parse the component list. For each pinned id that the component list names at all, the pinned version must be among the listed versions. Ids are compared case-insensitively, and versions after a light NuGet normalisation (`normalise_version`). A pinned id the list does not name produces no finding. Anything the check cannot evaluate is a finding that says the check has to be extended: a conditioned pin or `ItemGroup`, a property-reference, range or floating version, a missing `Include` or `Version`, no items at all, or a `DataphorDotnetVersion` that is missing, defined twice, conditioned or not a plain version.

- `check_pinned(notice_path, packages_props_path, build_targets_path)` returns the same `Report` that `check()` returns, with two new counters, `pinned` and `pinned_named`.
- `main`: `IMAGE` is now optional. Exactly one of `IMAGE` or `--pinned` must be given, and `--packages` is refused with `--pinned`; both are argument errors (exit 2). The image mode's output and behaviour are unchanged. The summary-line formatting moved into a small `_findings` helper that both modes use.
- `.github/workflows/hygiene.yml`: a new step, *Third-party notices name the pinned versions*, after *Tracked-file path hygiene*. `installer.yml` is unchanged.
- The `VersionOverride` blind spot is recorded as a `NOTE:` in `check_pinned`'s docstring. The rejected option of reading the layout manifest when it is present is a `NOTE:` in the README.
- Docs: the README gains a two-check opening, a *The pinned-version check* section, the new command and two new rows in *When it fails*. AGENTS.md's `notices-check/` entry is updated. `third-party-code.md` line 7 was reworded to make room: the page sat at 1,498 of its 1,500 words, so the paragraph was compressed rather than only appended to. Please read that paragraph to confirm nothing it needed was lost. `shipped-dotnet-runtime.md` and `release-checklist.md` now say that raising `DataphorDotnetVersion` without updating the notice is caught. They still say that nothing notices when a newer release exists.

## Validation run

- `python -m unittest discover -s tools/notices-check`: 25 tests, OK (the 20 existing tests plus 5 new ones).
- `python tools/notices-check/check_notices.py --pinned` on the real tree prints `34 pinned packages, 26 named in the component list, 0 findings` and exits 0, as the ticket predicted.
- Temporary-edit check: line 169 of `Directory.Packages.props` (`ProtectedData`) was set to 9.0.21, and the check printed `THIRD-PARTY-NOTICES.txt:101: Directory.Packages.props pins System.Security.Cryptography.ProtectedData at 9.0.21, and the component list names it only at 10.0.15; …` and exited 1. The file was then restored from a copy, and `git status` shows it unchanged.
- Argument errors: no arguments, and `--pinned` together with an image, both exit 2 with a usage message.
- The image check, `check_notices.py artifacts/image/release`, against the image already on disk: 0 findings. That image was **not rebuilt** for this ticket. `check()` is untouched, so this only shows that the shared code still parses.
- `check_size.py` (0 over the limit), the *Documentation links* command (0 errors) and `check_paths.py` (0 findings).
- No `dotnet` build or test: nothing under `src/` or `tests/` changed.

## Tests added (`PinnedVersionCheckTest` in `test_check_notices.py`)

- `test_a_pinned_package_listed_at_two_versions_passes_when_the_pin_is_one`: an id listed at two versions passes when the pin is one of them (the `Newtonsoft.Json` case). The same fixture also pins an id the notice does not name, and checks the counters (6 pinned, 3 named).
- `test_a_pinned_package_the_notice_does_not_name_is_not_a_finding`: a pinned id the notice does not name produces no finding.
- `test_a_pin_the_notice_does_not_list_fails`: the `ProtectedData` incident. The test checks the exact finding text and the notice line it points at.
- `test_a_raised_dotnet_version_fails`: `DataphorDotnetVersion` drift is reported against the runtime pack the fixture notice lists.
- `test_a_conditioned_pin_is_a_finding_and_not_a_silent_pass`: the conditioned-pin arm of the cannot-evaluate findings.

## Known gaps and points for the reviewer

- The other cannot-evaluate arms were checked by reading the code only, as the ticket allowed: a property-reference version, a missing `Include`, no items, and the `DataphorDotnetVersion` cases. So was the case-insensitive id match.
- `read_dotnet_version` looks for the property in any `PropertyGroup` anywhere in the file, including inside a `<Target>`. Today there is exactly one definition. If a target ever sets the property, the check reports two definitions rather than choosing one. That is deliberate.
- Findings about the props and targets files name the file only, with no line number: ElementTree does not record line numbers.
- When `DataphorDotnetVersion` drifts, the check gives one finding per runtime pack the notice lists, so three on the real tree.
