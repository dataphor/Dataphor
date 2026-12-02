description: Check the new build step that fails a build when any software package the product depends on has a published security advisory, and the dependency version bump that came with it.
architecture: docs/modernization-plan.md#ws11-security
files: .github/workflows/build.yml, Directory.Packages.props, AGENTS.md, docs/modernization-plan.md
difficulty: easy
----
## What landed

**The vulnerability gate.** `.github/workflows/build.yml` gained two steps between `Restore` and `Build`, both guarded by `if: matrix.configuration == 'Debug'` — the guard rather than hoisting to a separate job, because the matrix is one job and a second job would pay the checkout, SDK setup and restore again to learn nothing new; Debug-only because the restore graph does not differ between the configurations.

`Audit packages for known vulnerabilities` runs `dotnet list Dataphor.slnx package --vulnerable --include-transitive --format json --output-version 1` and decides for itself. The trap the ticket was written around is real and measured: the command exits 0 whether or not it finds anything (measured 2026-12-01 on the clean tree). So the step fails on three conditions, not one:

- any project in the JSON carrying a `frameworks` array (a project with nothing to report is an object holding only `path`);
- `$report.version` not being 1, so an SDK that changes the shape fails loudly rather than reporting nothing;
- nuget.org absent from the `sources` list the command echoes back, because without the advisory feed the command reports a clean tree rather than an error.

It prints each finding as a GitHub `::error::` annotation with the package, resolved version, severities and advisory URLs.

`Report deprecated packages` runs the deprecated report plainly, with `continue-on-error: true`. Deprecation is not vulnerability and this repository holds versions on purpose — the WiX 5.0.2 licensing hold is recorded in `Directory.Packages.props` and raising it is stated there to be an owner's decision, so a gate that failed on a deliberate hold would make that recorded decision un-buildable.

**CoreWCF 1.9.1 to 1.9.2**, both `CoreWCF.Primitives` and `CoreWCF.NetTcp` together, with the reason written beside them. It went the good way: the build is clean and the fixtures pass, so nothing was reverted. 1.9.1 was deprecated with reason `CriticalBugs`; after the bump the deprecated report shows only the test SDK's own `Microsoft.Testing.Extensions.*` and `Microsoft.Testing.Platform*` 2.4.1 (`Legacy`), which is what the workflow comment claims.

**Transitive pinning stays off.** The `CentralPackageTransitivePinningEnabled` comment's forward reference to this work item is replaced by the decision and its reason: the one transitive override that is actually needed is handled by the `FrameworkReference` in `src/engine/Server` and `src/engine/Server.Hosting`, and pinning would freeze a version of an assembly the shared framework already provides — the failure the Npgsql note in the same file describes.

**Documentation.** `AGENTS.md` gained the two local commands in its "Build and test" section, with the caveats a reader needs: neither command exits non-zero on a finding, and a machine with extra package sources configured can differ from CI, which restores only from nuget.org. The plan's WS11 `security-dependency-audit` row, its "dependencies with known vulnerabilities" finding bullet, and the `security-dependency-audit` hand-on bullet under WS5's hosting section all say what landed.

**No migration-notes entry.** Weighed against `tools/docs-migration-notes/README.md` and declined: a CI-only step changes nothing for somebody building from source, and the CoreWCF *version* is not a 3.1 to 4.0 difference — 3.1 had no CoreWCF at all, and the entries that record the move to it (`extensions-client-and-protocol.md`) name the types, not a package version. `check_notes.py` reports 247 entries, 0 errors.

## How this was verified

**Build.** `dotnet build Dataphor.slnx` — 0 errors, 204 warnings, and `grep -c "warning NU"` over the output is **0**: no `NU1902` reappeared on either project whose `FrameworkReference` substitutes the in-box ASP.NET Core assemblies, which was the thing most likely to behave differently on a new CoreWCF.

**Tests, targeted** (`dotnet test tests/DAE.Server.Tests --no-build`), the two filters run:

- `FullyQualifiedName~CoreWcfProtocolTest|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~HostBindingHookTest|FullyQualifiedName~OutOfProcessProtocolTest|FullyQualifiedName~AbandonedClientProcessTest` — 32 passed, 0 failed, 1 m 4 s.
- `FullyQualifiedName~OutOfProcessClientTest|FullyQualifiedName~ServerConnectionHostSeamTest|FullyQualifiedName~RemoteValidateTest|FullyQualifiedName~ServerLinkConnectionTest` — 20 passed, 0 failed, 54 s.

No pre-existing failure surfaced.

**No new test**, and that is the right call for the CI step: it is workflow wiring over a tool this repository does not own, there is no layer below the workflow file at which it could run, and the project's testing rule exempts wiring. The CoreWCF bump is covered by the fixtures above, which already own that surface.

**The gate was proved able to fail.** Its script was extracted from the YAML, its `dotnet list` line replaced by a read of a file, and run under PowerShell against four hand-written JSON documents held in the scratchpad (nothing written into the tree). Results:

| Document | Outcome |
|---|---|
| clean: `version` 1, nuget.org in sources, two projects each holding only `path` | printed `No vulnerable packages in any of 2 projects.`, exit 0 |
| a finding: one clean project plus one with `frameworks` holding a top-level Newtonsoft.Json 9.0.1 (High) and a transitive Microsoft.AspNetCore.WebUtilities 2.3.10 (Moderate), each with a `vulnerabilities` array | printed the `::error::` line, both packages with severity and advisory URL, then threw `1 project(s) reference a package with a known vulnerability.`, exit 1 |
| sources holding only a local folder | threw the nuget.org-missing message, exit 1 |
| `version` 2 | threw `Unexpected report shape: version 2, expected 1.`, exit 1 |

The finding document's shape, for anyone repeating this:

```json
{ "version": 1, "parameters": "the two vulnerable switches",
  "sources": [ "https://api.nuget.org/v3/index.json" ],
  "projects": [ { "path": "C:/x/Clean/Clean.csproj" },
    { "path": "C:/x/Server/Server.csproj",
      "frameworks": [ { "framework": "net10.0",
        "topLevelPackages": [ { "id": "Newtonsoft.Json", "requestedVersion": "9.0.1", "resolvedVersion": "9.0.1",
          "vulnerabilities": [ { "severity": "High", "advisoryurl": "https://github.com/advisories/GHSA-5crp-9r3c-p9vr" } ] } ],
        "transitivePackages": [ { "id": "Microsoft.AspNetCore.WebUtilities", "resolvedVersion": "2.3.10",
          "vulnerabilities": [ { "severity": "Moderate", "advisoryurl": "https://github.com/advisories/GHSA-4vmc-6jcg-jvr9" } ] } ] } ] } ] }
```

**Docs checks.** `python tools/docs-size-check/check_size.py` — 42 files, 0 over the limit. `python tools/docs-migration-notes/check_notes.py` — 247 entries, 0 errors. `python tools/docs-link-check/check_links.py` — 4,006 links, 0 errors.

## Known gaps, honestly

- **The step itself has never run on a GitHub runner.** The proof above exercised its logic, not its context, and two things differ there. The runner's default shell for `run:` is **PowerShell 7 (`pwsh`)**; this machine has no `pwsh`, so the proof ran under Windows PowerShell 5.1. The script deliberately uses only syntax both accept (no ternary, no null-coalescing, no `-AsHashtable`), so it should behave identically, but that is an argument rather than a measurement. The first CI run is the measurement; a reviewer may prefer to wait for it before trusting the step.
- **A clean local run proves less than it looks.** The machine this was measured on has two extra package sources configured beyond nuget.org, so some packages resolve from a source with no advisory data. That is why the step checks the sources list, and why `AGENTS.md` now says so. (No local source path is written into any tracked file — this repository is public.)
- **This is not a daily heartbeat.** `paths-ignore` skips `tickets/**` and `docs/**`, so an advisory published against an unchanged dependency is caught on the next *code* push, not the next day. Weighed and left as is; recorded as a `NOTE:` in the step's own comment.
- **The plan's CoreWCF-proof prose still says 1.9.1** in several places under WS5 (`docs/modernization-plan.md`, the *CoreWCF proof* and hosting subsections). Those are dated records of what was measured against 1.9.1 at the time, so they were left alone deliberately rather than rewritten to the current version. A reviewer who thinks a reader will take the **Packages.** paragraph there as a statement of the current version has a fair point; it is a judgement call, not an oversight.
- **One authoring trap met on the way, worth knowing:** a double dash cannot appear inside an XML comment, so a `Directory.Packages.props` comment quoting a `dotnet list package` command line silently makes the whole file unparseable, and every project then fails `NU1015` ("no version specified") with no hint about the comment. The comment was reworded; a reviewer adding prose to that file should keep command lines with double dashes out of it.

## What to look at

- The gate's three failure conditions, against the JSON shape — particularly whether `@($framework.topLevelPackages) + @($framework.transitivePackages)` is the right way to walk both arrays (the `$null` entry Windows PowerShell adds for an absent array is skipped by the guard immediately below it).
- Whether the Debug-only guard is the right call, or whether the audit belongs outside the matrix entirely.
- The two comments in `Directory.Packages.props` (CoreWCF and the pinning decision) for accuracy — both carry claims measured on 2026-12-01.
- The `AGENTS.md` paragraph: it is the thing a person will actually read, and the build workflow's header comment says to keep the two in step.
