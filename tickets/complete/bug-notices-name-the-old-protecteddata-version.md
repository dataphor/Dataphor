description: The licence notice the product installs listed an old version of one of the third-party components it ships, which failed the check that holds the notice to what is actually installed; the version number is now correct and installer builds pass that check again.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: THIRD-PARTY-NOTICES.txt
difficulty: easy
----

## What landed

One line of `THIRD-PARTY-NOTICES.txt` (line 101, in the component list):

```
-System.Security.Cryptography.ProtectedData/9.0.21       MIT                   © Microsoft Corporation. All rights reserved.
+System.Security.Cryptography.ProtectedData/10.0.15      MIT                   © Microsoft Corporation. All rights reserved.
```

`security-instance-key` moved this package from 9.0.21 to 10.0.15 in `Directory.Packages.props` for `InstanceSecretProtector`, and the hand-written notice was not updated with it. `tools/notices-check` holds the notice to the built image in both directions, so the single stale version produced two findings on every `Installer` workflow run since `3f7ad8c1`: the shipped version was undisclosed, and the disclosed version did not ship. The licence itself is unchanged (MIT, same copyright line), so only the version token moved.

The entry loses one pad space because `/10.0.15` is a character longer than `/9.0.21`; the licence column stays at offset 56, where its neighbours have it.

## Byte preservation

The replacement was done as an in-place byte substitution of the unique string, not a rewrite of the file. Verified after the edit: byte-order mark present, 486 CRLF line endings, zero bare line feeds, and `git diff` shows exactly one changed line (`@@ -101 +101 @@`).

## Testing

No new test. The reproduction of this bug is `tools/notices-check` itself, which `installer.yml` already runs on every push; it fails before the change and passes after it, at the lowest layer that shows the behaviour. A unit test asserting the notice names 10.0.15 would pin a constant that the next upgrade of this package has to edit anyway, and would not catch the same mistake in a different entry — that generalization is `debt-notices-check-catches-pinned-version-drift`, filed from the originating ticket.

Validation run on this working tree:

- `dotnet build installer/image/InstallImage.csproj -c Release` — 48 s, 0 errors (223 pre-existing warnings, unchanged).
- `python tools/notices-check/check_notices.py <DataphorImageDir>` — `51 components, 2 shipped files, 6 licence texts, 999 image files accounted for, 0 findings`, exit 0. Before the change the same command reproduced both CI findings.

The image must be rebuilt before the check is meaningful: a stale image still carries the old version in its `.deps.json` files and reports the findings whatever the notice says. Take the folder from MSBuild rather than spelling it:

```
$image = dotnet msbuild installer/image/InstallImage.csproj -p:Configuration=Release -getProperty:DataphorImageDir
python tools/notices-check/check_notices.py $image.Trim()
```

No migration note: the change corrects a disclosure to match what already ships, so no application, deployment script or extension can observe a difference in behaviour, and the component itself was introduced by `security-instance-key`.

## Gaps

None in the change. The underlying class of mistake — a version bump in `Directory.Packages.props` that does not reach the hand-written notice — is still only caught after the fact, by the `Installer` workflow on push; `debt-notices-check-catches-pinned-version-drift` covers making the check catch it earlier.
