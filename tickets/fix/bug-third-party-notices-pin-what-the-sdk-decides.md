description: The installer still fails in CI, now one step later: the third-party notices file names exact versions of the .NET runtime and of a few packages, but which versions the product ships depends on which .NET SDK builds it, and the CI machine's SDK is newer than the one the file was written on.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: THIRD-PARTY-NOTICES.txt, tools/notices-check/check_notices.py, installer/image/InstallImage.csproj, global.json, .github/workflows/installer.yml
----
## What fails

`bug-installer-build-cannot-find-the-runtime-notice-in-ci` (complete) fixed the MSI build: the Installer workflow now gets past *Build the MSI*. It fails at the next step, **Third-party notices** (`python tools/notices-check/check_notices.py <image dir>`), on both of that ticket's commits - runs 49048026061 (`419d63f2`) and 49049557176 (`ef74ccde`). Ten findings:

```
add a component list entry for Microsoft.AspNetCore.App.Runtime.win-x64/10.0.16: D4Runner.deps.json names it
add a component list entry for Microsoft.NETCore.App.Runtime.win-x64/10.0.16: D4Runner.deps.json names it
add a component list entry for Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.16: DAEConfigUtil.deps.json names it
THIRD-PARTY-NOTICES.txt:64: remove ... nothing in the image ships Microsoft.AspNetCore.App.Runtime.win-x64/10.0.8
THIRD-PARTY-NOTICES.txt:76: remove ... Microsoft.Extensions.ObjectPool/10.0.13
THIRD-PARTY-NOTICES.txt:85: remove ... Microsoft.NETCore.App.Runtime.win-x64/10.0.8
THIRD-PARTY-NOTICES.txt:87: remove ... Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.8
THIRD-PARTY-NOTICES.txt:98: remove ... System.Diagnostics.EventLog/10.0.15
THIRD-PARTY-NOTICES.txt:103: remove ... System.Security.Cryptography.Pkcs/10.0.13
THIRD-PARTY-NOTICES.txt:105: remove ... System.Security.Cryptography.Xml/10.0.13
```

## Cause

`global.json` asks for SDK `10.0.100` with `rollForward: latestFeature`, and every workflow installs the SDK with `actions/setup-dotnet` from that file, so CI gets the newest 10.0 SDK available (its self-contained publish uses the **10.0.16** runtime packs). The machine the notices file was written on has SDK `10.0.204`, whose publish uses the **10.0.8** packs. Two things follow, both visible above:

1. The three runtime packs ship at whatever patch version the building SDK carries, so a component list that pins `.../10.0.8` is right on one machine and wrong on the other.
2. Four packages the image shipped on the older SDK (`Microsoft.Extensions.ObjectPool`, `System.Diagnostics.EventLog`, `System.Security.Cryptography.Pkcs`, `System.Security.Cryptography.Xml`) are not shipped at all with the newer one - presumably because a newer runtime supplies them and the SDK prunes the package - so the set of shipped components, not only their versions, depends on the SDK.

The same dependence will reach a release: the MSI built for a release carries whatever the release machine's SDK publishes.

## The choice the fix stage has to make

Either make the build reproducible or make the notices check tolerant of what legitimately varies:

- **Pin the SDK** (`global.json` to an exact version, `rollForward: latestPatch` or `disable`), so CI, release and developer machines publish the same runtime and package set. Cost: every developer needs that SDK; security patches arrive only when someone moves the pin, deliberately. The rest of the suite already depends on the SDK in ways a pin would also stabilise.
- **Version-tolerant notices**: list the runtime packs by id (their notice comes from the pack itself, which the image build now copies whatever its version), and let the checker accept an entry for a package the image does not ship when the SDK prunes it - or generate the component list at build time from the `.deps.json` files the image actually has. Cost: the checked-in file no longer says exactly what one build shipped.

If the fix stage judges this a decision the owner must make, route it to `blocked/` with the recommendation; the Installer workflow stays red meanwhile, which is acceptable for a short while because nothing releases from this branch yet. Either way, confirm on CI: the Installer workflow must go green through `InstallerPackageTest` and the installed-docs link check that follow this step.

Process note for the fix: the previous ticket's review completed before its CI run finished. Read the Installer workflow's result for this ticket's implement commit before review passes it.
