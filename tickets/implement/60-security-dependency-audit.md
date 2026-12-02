description: Make every build check automatically whether any software package the product depends on has a published security advisory, so a vulnerable dependency is caught the day it is announced rather than whenever somebody remembers to look.
architecture: docs/modernization-plan.md#ws11-security
files: .github/workflows/build.yml, Directory.Packages.props, src/engine/Server/Server.csproj, src/engine/Server.Hosting/Server.Hosting.csproj, AGENTS.md
difficulty: easy
----
## What this is for

The plan's WS11 findings list "dependencies with known vulnerabilities (Newtonsoft.Json 9.0.1, Npgsql 2.0.4)" and its target asks for a "package vulnerability audit in CI". Both named packages have already been replaced in the course of the port — `Directory.Packages.props` holds Newtonsoft.Json 13.0.4 and Npgsql 10.0.4 — so what is left is the standing check, which is the part that keeps the finding from coming back.

**Measured 2026-12-01, on this branch.** `dotnet list package --vulnerable --include-transitive` reports no vulnerable package in any project of `Dataphor.slnx`, direct or transitive. So this ticket starts from a clean tree: it is adding a gate, not fixing a dependency. One thing it does find is next to it: `dotnet list package --deprecated` reports `CoreWCF.Primitives 1.9.1` deprecated with reason `CriticalBugs` (in `src/engine/Server/Server.csproj`, which references it directly). 1.9.2 is published for both `CoreWCF.Primitives` and `CoreWCF.NetTcp`; that bump is the second arm below.

## The trap this ticket exists to avoid

`dotnet list package --vulnerable` **exits 0 whether or not it finds anything** (measured: exit 0 on the clean tree; the command is a report, not a check). A CI step that merely runs it is a step that can never fail, which is worse than no step at all, because it reads as a gate. Two ways to make it a real gate, and the second is the one to use:

- Grep the console output for the absence of "has no vulnerable packages" — brittle, and that phrasing is not a contract.
- Use `--format json` (available on this SDK; `--output-version` pins the machine-readable shape) and fail when any project in the result carries a framework entry. In that JSON a project with nothing to report is an object with only a `path`; a project with a finding gains a `frameworks` array holding `topLevelPackages` and/or `transitivePackages`. That is the condition to test.

## What to build

**A CI step that fails the run on a vulnerable package.** In `.github/workflows/build.yml`, after `Restore` and before `Build` — a vulnerability is worth knowing about even if the build then fails for another reason, and the step needs the restore's assets. Run the audit over `Dataphor.slnx` with `--vulnerable --include-transitive --format json`, print what it found in a form a person can read, and exit non-zero when any project reports a package. Transitive is not optional: the one historical finding in this tree arrived through `CoreWCF.NetTcp`'s own dependency chain, not as a direct reference.

Put the step in the `build` job rather than a job of its own, and run it in **one** configuration, not both — the restore graph does not differ between Debug and Release, so running it in both doubles the noise and the API calls for no extra coverage. Guard it with a configuration condition, or hoist it, whichever reads better in that file; say which you chose and why in the handoff.

**The deprecated-package report, which does not fail the run.** Also run `--deprecated --include-transitive` and print the result, without failing the step. Deprecation is not a vulnerability, and this repository deliberately holds packages that a stricter gate would reject: the four WiX 5.0.2 packages are held at 5.x for a licensing reason recorded in `Directory.Packages.props`, and raising them is stated there to be an owner's decision. A gate that failed on deprecation would make that recorded decision un-buildable. A visible report nobody has to act on immediately is the right strength here.

**Raise CoreWCF to 1.9.2.** Both `CoreWCF.Primitives` and `CoreWCF.NetTcp` in `Directory.Packages.props`, together — `CoreWCF.NetTcp` depends on `CoreWCF.Primitives`, and a flat library folder cannot load two versions of the same assembly, which is the reason already written beside the Roslyn pair in that file. 1.9.1 being deprecated for critical bugs is reason enough on its own; the point of the bump is to stop shipping a version its own authors have withdrawn.

This is the one arm of the ticket that can break something, so it has an explicit fall-back. Build, then run the protocol and hosting fixtures named under *How each case is verified*. If 1.9.2 regresses any of them, **revert the two version lines**, leave a `NOTE:` in `Directory.Packages.props` saying 1.9.2 was tried on this date and what failed, and finish the rest of the ticket. Do not chase a CoreWCF regression inside this ticket — that is a separate change against a different compatibility surface. Say in the handoff which way it went.

**Decide transitive pinning, and record the decision.** `Directory.Packages.props` sets `CentralPackageTransitivePinningEnabled` to `false` with the comment "nothing needs pinning yet; security-dependency-audit decides that later". This ticket is that later. The recommendation is **leave it off**, and replace that comment with the reason rather than another forward reference: the one place a transitive version actually had to be overridden is handled by a better mechanism — `Server.csproj` and `Server.Hosting.csproj` substitute the in-box ASP.NET Core 10 assemblies for CoreWCF's 2.3.10 package dependencies through a `FrameworkReference`, and that is what clears NU1902 there. Pinning would instead freeze a version of an assembly the shared framework already provides, which is the exact failure the Npgsql note in that file describes, and it would make every transitive bump a repository-wide edit. If a measurement contradicts this, take the measurement and say so; otherwise write the decision down in place and move on.

**Document the gate.** Add the two commands to the "Build and test" section of `AGENTS.md`, so a person can run locally what CI runs.

## Edge cases & interactions

- **The audit needs network access to nuget.org.** On a runner that cannot reach it, the command reports nothing found rather than erroring, so the gate silently passes. Make the step fail when the JSON's `sources` list does not include nuget.org, and when the command itself fails. Verified by inspection of the step.
- **A developer machine can have extra local package sources configured**, in which case a locally-sourced package has no advisory data and the local run differs from CI's. Not a defect and nothing to handle; mention it in the `AGENTS.md` lines so nobody reads a clean local run as a clean CI run. Do not write any local source path into a tracked file — this repository is public.
- **The JSON shape is versioned.** Pass `--output-version` so a future SDK that changes the shape fails loudly instead of silently reporting nothing. Verified by inspection.
- **`paths-ignore` already excludes `tickets/**` and `docs/**` from this workflow**, so a push that only moves tickets does not run the audit. That is correct and deliberate — it is the same filter the build and test steps live under — but it means the audit is not a daily heartbeat: an advisory published against an unchanged dependency is caught on the next code push, not the next day. A scheduled run is a separate ticket, not this one; record the gap in the step's comment so the next reader knows it was weighed.
- **Both configurations in the matrix.** If the step is not guarded by configuration, the audit runs twice per push and its findings appear twice. Verified by inspection of the workflow.
- **The CoreWCF bump reaches both halves of the protocol.** `Server.csproj` carries `CoreWCF.Primitives` for the service implementations' `ServiceBehavior` and `FaultException<T>`; `Server.Hosting.csproj` carries `CoreWCF.NetTcp` for the two hosts. A version skew between them is the failure mode to watch for, and the `FrameworkReference` package-override in each project is the thing most likely to behave differently on a new version — a restore that starts reporting NU1902 is the signal. Verified by the build warning count (0 warnings is the standing bar) plus the fixtures below.

## How each case is verified

**No new test for the CI step.** It is workflow wiring over a tool this repository does not own, there is no layer below the workflow file at which it could be exercised, and the project's testing rule exempts wiring. The gate is verified by construction instead: run both commands locally from the repository root, confirm the clean tree reports nothing, and — this is the part worth doing — confirm the gate *can* fail, by feeding the step's condition a hand-written JSON document that carries a finding. Keep that document out of the tree: paste its shape into the handoff.

**The CoreWCF bump is verified by existing tests**, which already cover the surface it could break. Build first (`dotnet build Dataphor.slnx`), then run, with `--filter`, the fixtures in `tests/DAE.Server.Tests` that exercise the protocol and the hosts: `CoreWcfProtocolTest`, `ConnectionSecurityModeTest`, `HostBindingHookTest`, and the client–server fixture. Name the exact filters you used in the handoff. That is the targeted set the project's stage rule asks for; the full suite is CI's job.

## TODO

- Read `Directory.Packages.props`, `.github/workflows/build.yml`, `src/engine/Server/Server.csproj` and `src/engine/Server.Hosting/Server.Hosting.csproj` before editing anything, and confirm the measurements above still hold by running both audit commands.
- Add the vulnerability gate to `build.yml`: `--vulnerable --include-transitive --format json --output-version <pinned>`, over `Dataphor.slnx`, in one configuration, failing the run on any project entry that carries a `frameworks` array, and failing if the sources list does not include nuget.org.
- Add the non-failing deprecated-package report beside it.
- Prove the gate can fail, against a hand-written JSON document held outside the tree.
- Raise `CoreWCF.Primitives` and `CoreWCF.NetTcp` to 1.9.2 together, with the reason written beside them; rebuild and run the protocol and hosting fixtures. On a regression, revert both lines, record the attempt as a `NOTE:` in that file, and continue.
- Replace the `CentralPackageTransitivePinningEnabled` comment's forward reference with the decision and its reason.
- Add the local-run commands to the "Build and test" section of `AGENTS.md`, including the note about extra local package sources.
- Decide against `tools/docs-migration-notes/README.md` whether a migration-notes entry is owed — a CI-only step that changes nothing for somebody building from source owes none; a changed CoreWCF version that a custom extension compiles against does. Add it in the same commit if so, and run `python tools/docs-migration-notes/check_notes.py`.
- Update the `security-dependency-audit` row in the plan's WS11 table to say what landed, as every other landed row in that document does.
- Handoff: the filters you ran, which way the CoreWCF bump went, and how you proved the gate can fail.
