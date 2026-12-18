description: When someone upgrades one of the third-party components the product installs, nothing tells them to update the licence notice that lists it, and the only thing that catches the mismatch is a check that needs the whole installer to be built first. The same mistake has already turned the installer build red once, and the next package upgrade can repeat it.
architecture: docs/modernization-plan.md#ws12-repository-hygiene
files: tools/notices-check/check_notices.py, tools/notices-check/README.md, THIRD-PARTY-NOTICES.txt, Directory.Packages.props, .github/workflows/hygiene.yml
difficulty: easy
tradeoffs: The mistake is already caught - the installer build fails on it within about four minutes and nothing wrong can reach a user - and a second, partial check would cover only the 23 of 49 disclosed components whose version is pinned centrally, so a maintainer may reasonably say this buys earlier feedback on half the problem at the cost of another tool, another workflow step and another place the notice's format is parsed.
----

## What happens today

`THIRD-PARTY-NOTICES.txt` is written by hand, and `tools/notices-check` is what keeps it true: it compares the notice's component list against a built install image in both directions, and the *Third-party notices* step of `.github/workflows/installer.yml` runs it on every push. That check is sound - it is the only thing that can see the whole truth, because 26 of the 49 disclosed component ids are transitive or come from runtime packs and appear in no file a person edits.

What it cannot be is early. It needs an install image, which is a self-contained publish of seven programs, so it cannot run in a workflow that only builds and tests, and it cannot realistically be run by hand as part of an unrelated change. Someone changing a pinned package version therefore gets no signal at all at the moment they make the change - not from the build, not from the tests, not from a hygiene check - and learns about it when the installer job goes red some minutes later, by which time the commit has landed.

## That this is a real class, not one slip

It has happened once already and is queued to happen again.

`security-instance-key` moved `System.Security.Cryptography.ProtectedData` from 9.0.21 to 10.0.15 in `Directory.Packages.props` and left line 101 of the notice naming the old version. The `Installer` workflow then failed on that push and on the two after it - runs 50211231071, 50214490812 and 50217727430 - and stayed red until `bug-notices-name-the-old-protecteddata-version` corrected the one line. Three commits landed red, because the only thing saying anything was a job that reports after the fact.

`feat-sql-server-spatial-types` was the queued second instance: as it stood in `plan/`, it added a package to `Directory.Packages.props` and placed it in a library folder through `tools/layout/Layout.csproj`, and its `files:` list named neither `THIRD-PARTY-NOTICES.txt` nor the check - so unless whoever implemented it remembered the rule unprompted, it produced the same red run, this time for an undisclosed component rather than a stale version, which is the more serious half of the same mistake. **That particular instance is gone** (2026-12-18): its plan stage measured that the package is not needed at all and the ticket, now in `backlog/`, adds none. What it does not change is the shape of the hazard - a ticket whose `files:` list does not name the notice is one commit away from a red `Installer` run, and nothing before the push says so.

## What a cheap check could see

Most of this class is visible in two text files, with no build and no image. Measured 2026-12-17, after the one-line correction landed:

| | count |
|---|---|
| `PackageVersion` entries in `Directory.Packages.props` | 31 |
| distinct component ids in the notice's component list | 49 |
| ids in both | 23 |
| ids in both whose pinned version the notice does not list | 0 |

So for 23 of the 49 disclosed components, the version that ships is stated in a file a person edits, and the notice must agree with it. Before the correction, exactly one of the 23 disagreed, and it was that bug - the check would have failed on `3f7ad8c1` itself, in a second, with no image.

Two facts shape the rule and are the reason it is not simply equality:

- **A component may legitimately ship at two versions.** `Newtonsoft.Json` appears in the notice at both 13.0.1 and 13.0.4 while `Directory.Packages.props` pins 13.0.4. The rule is that the pinned version must be *among* the versions the notice lists for that id, not that it is the only one.
- **A pinned package need not be disclosed at all.** Eight of the 31 are absent from the notice and correctly so, because nothing they are referenced by ships: `BenchmarkDotNet`, `Microsoft.NET.Test.Sdk`, `NUnit`, `NUnit3TestAdapter` and the four `WixToolset.*` packages. A check that demanded every pinned package appear in the notice would be wrong on all eight, so it can only compare the ids present in both.

## What is wanted

Someone who changes a pinned package version should find out in the same push, from a check that needs no build, that the licence notice still names the old one. Equally, nothing about the existing check may weaken: the image-based check stays the authority, keeps running in the installer workflow, and keeps covering the transitive components and the shipped files and licence texts that no text comparison can see. This is an earlier, narrower net under part of the same rule, not a replacement for it.

Three decisions belong to whoever takes this and are deliberately not made here:

- **Where the check lives.** `tools/notices-check/check_notices.py` already parses the notice's component list and owns its marker contract, which argues for a second, image-free mode of that tool rather than a new one that parses the same format a second way. Against it: the tool's README defines it as *notice versus built image*, and a mode that reads neither an image nor a manifest widens what it is.
- **Which workflow gates it.** `hygiene.yml` is the natural home - it is the no-build workflow, it already runs `tools/path-hygiene-check` on every push with no path filter, and it is the one the project considers safe to require in branch protection. It runs on Ubuntu with no setup step, so the check must stay standard-library-only and platform-neutral, which a text comparison is. `build.yml` is the alternative if the check should sit beside the build it protects.
- **Whether it also reads the shipped-package manifest.** `artifacts/layout/<configuration>-shipped-packages.txt` names the packages that reach a library folder, which is where a new library dependency would show up. It is a build output, so using it would cost the check its no-build property - but it would widen coverage past the 23 centrally pinned ids. Taking it as an optional input, used when present, is a third shape.

Whatever shape it takes, it owes a unit test of its own in `tools/notices-check/test_check_notices.py` (or its new tool's equivalent): the `Tool unit tests` step of `hygiene.yml` discovers every `tools/*/test_*.py`, and the two rules above - several versions of one id, and a pinned package absent from the notice - are exactly the cases a naive equality check gets wrong.

## Related

- `bug-notices-name-the-old-protecteddata-version` is the instance this was filed from; it corrects the one line and explains why it does not also add a test.
- `debt-guard-internal-paths-in-tracked-files` is the precedent for the shape: a project rule that neither the build nor the tests could see, guarded by a standard-library Python check under `tools/` gated by `hygiene.yml`, with the things the check cannot see written down in its README.
- `tools/notices-check/README.md` explains why the notice is hand-written rather than generated, which is the reason a currency check is needed at all.
