description: The installer packages whichever .NET maintenance release happens to be on the machine that built it, so two people building the same source ship different runtimes - and the licence-notice check, which names one exact version, fails on every machine but the one the notice was written on.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: global.json, THIRD-PARTY-NOTICES.txt, tools/notices-check/check_notices.py, tools/notices-check/README.md, Directory.Build.props, .github/workflows/installer.yml
repro: verified
----
## What happens

The product installs a copy of the .NET runtime, so the version of that runtime is part of what ships. Nothing in the repository says which version. It is whichever one came with the .NET build tools installed on the machine doing the build, and the two machines in play today disagree:

| | build tools | runtime it ships |
|---|---|---|
| the automated build (GitHub Actions) | 10.0.405 | 10.0.16 |
| the development machine this was found on | 10.0.204 | 10.0.8 |

`global.json` asks for build tools "10.0.100 or the newest of this kind", so a hosted runner installs the newest there is on the day and a developer keeps whatever they installed. Neither is wrong; they are just different, and the difference reaches the installed product.

`THIRD-PARTY-NOTICES.txt` at the repository root is the licence notice the product installs, and it names every third-party component with its exact version - the runtime among them, at 10.0.8. `tools/notices-check` holds that file to what an install image actually carries, requiring the two sets of `<id>/<version>` to be equal in both directions. So the check can only pass on a machine whose build tools carry 10.0.8. It passes here and fails on the automated build, which is where it matters.

**Reproduction.** Installer workflow run 49048026061 (the first run ever to get this far - the step before it was failing until `bug-installer-build-cannot-find-the-runtime-notice-in-ci`). Its *Third-party notices* step reports 10 findings: three runtime components to add at 10.0.16, three to remove at 10.0.8, and four more to remove that the newer runtime made redundant - `Microsoft.Extensions.ObjectPool`, `System.Diagnostics.EventLog`, `System.Security.Cryptography.Pkcs` and `System.Security.Cryptography.Xml`, each named in the notice and shipped by no file in the image the newer tools built. Locally the same check reports 0 findings on an image built the same way.

That last group is the part worth noticing: the image built with newer tools does not merely carry the same components at later versions, it carries **four fewer components**, and one file fewer overall (1001 accounted for against 1002). The likely mechanism - to confirm, not assumed - is that a newer runtime already contains those assemblies at a version at least as new as the separately-packaged copy, so the build stops copying the package's copy. Which components the product ships therefore also follows the build machine, and the licence notice is the only thing in the repository that notices.

## Why this is more than a stale file

Hand-editing the notice to 10.0.16 would turn the automated build green and break every developer's, and would have to be redone at every maintenance release of .NET - a few times a year, by whoever next pushes. The thing to settle is where the shipped runtime version is decided, and there are three places it could be, with real costs on each:

- **Pin the build tools** (`global.json`): everything becomes reproducible at once, and every contributor then has to install one exact version and upgrade in step with the repository.
- **Pin the runtime the programs ship** (a property in `Directory.Build.props`; the build tools can fetch any version as a package, independently of which ones are installed): the shipped runtime becomes a deliberate choice recorded in the repository and the build tools stay free to float. Somebody then has to bump it, and until they do the product ships a runtime older than the newest available - which for a product that installs a runtime may be the honest answer rather than a cost, since the alternative is not knowing what it ships.
- **Let the notice tolerate it**: have the check compare the runtime components by name and not by version. The notice then stops naming what version of the runtime a given install carries. Note that the *installed* runtime notices are never stale either way - they are copied out of the runtime being installed - so this is about the component list in the product's own notice file, not about the text a user reads.

The decision is which of those three the project wants; this ticket is the research that recommends one. If it turns out to need the owner (shipping a runtime deliberately older than the newest available is a release-policy call), route it to `blocked/` with the proposed text rather than choosing quietly.

## What finishing it looks like

- One place in the repository decides which runtime the installer ships, or the check is made version-tolerant on purpose and says so.
- The *Third-party notices* step of the Installer workflow passes on a hosted runner, and the same check still passes on a developer machine whose build tools differ.
- `tools/notices-check/README.md` says which of the two it now is, since its "equal in both directions" rule is what this ticket either keeps or narrows.

## Not in scope

The runtime notice files the image installs (`THIRD-PARTY-NOTICES-dotnet-runtime.txt` and the ASP.NET Core one) are read out of the runtime being installed and are correct at any version - `bug-installer-build-cannot-find-the-runtime-notice-in-ci` saw to that, and run 49048026061 proves it at 10.0.16. Nothing here needs to change in `installer/image/InstallImage.csproj`.
