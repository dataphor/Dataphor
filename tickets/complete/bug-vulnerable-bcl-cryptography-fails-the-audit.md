description: A security advisory covering a Microsoft cryptography package that this build pulls in indirectly made the automated security check fail on every push. The package is now raised to the fixed version and the check passes again.
architecture: docs/modernization-plan.md#ws11-security
files: Directory.Packages.props, src/engine/Server/Server.csproj
----
# Complete: Microsoft.Bcl.Cryptography raised to 10.0.16

`Microsoft.Bcl.Cryptography` arrives in this build only indirectly - through `Microsoft.Data.SqlClient`, and through `CoreWCF.Primitives`' `Microsoft.IdentityModel.Tokens`. Versions 10.0.0 through 10.0.15 are covered by CVE-2026-128145 (GHSA-jhxf-6qff-p2jg, High/7.5), and the build workflow's package audit failed on it. 10.0.16 is the first patched version.

The fix is two build-file edits and no code: a central `PackageVersion` entry at 10.0.16, plus one direct `PackageReference` in `src/engine/Server` to force that version, because central transitive pinning is off here deliberately. Neither direct package has a release that asks for a patched version, so raising them would not have helped. `CentralPackageTransitivePinningEnabled` was not touched and nothing was added to `Directory.Build.props`; both alternatives are argued against in the comments now in the tree.

Implemented in `ticket(implement): bug-vulnerable-bcl-cryptography-fails-the-audit`.

## Review findings

### Verified independently (not taken from the handoff)

- **The audit is clean.** `dotnet list Dataphor.slnx package --vulnerable --include-transitive`: 48 of 48 projects report "has no vulnerable packages", with no package line in the output. Re-run after the review's own edit: still 48.
- **The force actually reaches everywhere.** `dotnet list Dataphor.slnx package --include-transitive`: 32 project/framework entries resolve `Microsoft.Bcl.Cryptography`, every one of them at 10.0.16, one as the direct reference and 31 transitively. Nothing is left on 10.0.2.
- **Why that works, confirmed structurally rather than by luck.** `libraries/Connection/Source/DAE.Connection.csproj`, which references `Microsoft.Data.SqlClient` itself, has a `ProjectReference` to `src/engine/Server/Server.csproj`; so does `src/engine/Server.Hosting`, the other CoreWCF consumer. The handoff's claim that every project reaching the package reaches it through engine `Server` holds for a readable reason, not only because a measurement happened to agree.
- **"No dependencies of its own" is true.** The 10.0.16 nuspec's `net10.0` dependency group is empty, so the direct reference adds one assembly and no graph edges.
- **The assembly-identity worry from the fix stage is real but harmless.** `AssemblyVersion` does change across the patch: 10.0.0.2 to 10.0.0.16 (read from both packages' `lib/net10.0` assemblies). .NET resolves these by simple name through `deps.json` and rolls forward to the higher version, and the implement stage's live SQL Server run against LocalDB demonstrated it loading. Nothing further to do.
- **Nothing tracked pins the old version.** `git grep Bcl.Cryptography` finds only the two edited files and ticket prose (the handoff said the non-ticket hits were untracked installer build outputs, which is right; it missed that `tickets/.garden-report.md` is tracked - prose, not a pin).
- **Line endings and byte-order marks did not churn.** Measured on the index blobs before and after, byte-wise: `Directory.Packages.props` is LF with no BOM in the index both sides (the working tree is CRLF because `core.autocrlf` is true here), `src/engine/Server/Server.csproj` is CRLF with a BOM both sides. The handoff described both files as CRLF-in-the-index, which is loose for the first one, but the invariant that matters - no renormalization in the diff - holds for both.

### Fixed in this pass (minor)

- **Added a tripwire NOTE to `Directory.Packages.props`.** The pin depends on an invariant the comment stated as a present-tense fact ("every project that reaches this package reaches it through that one") without saying what happens when it stops being true. A project added later that pulls `Microsoft.Data.SqlClient` or CoreWCF without referencing engine `Server` would resolve the transitive version again. The NOTE records the measurement, names the detection path (the build workflow's package audit), and names the fix (a second `PackageReference` in the new project, not transitive pinning).
- **Caught while making that edit:** a doubled hyphen inside an XML comment is not well-formed, and MSBuild's restore fails outright on it - `dotnet restore` reported "Failed to restore" for every project reading the file. The first draft of the NOTE quoted the `dotnet list` switch literally; it now names the switch in words. Worth knowing for anyone writing a command line into a comment in these build files - the existing comments all use single hyphens, which is why the rule had not been met before.

### Checked and deliberately not changed

- **No migration-notes entry.** The implement stage's reasoning holds up: no Dataphor type, operator, D4 class name, error code, file format, contract shape, port or on-disk layout changes, and the install image's file set is computed from the publish output (`installer/image/InstallImage.csproj`), not from a checked-in list, so the image gains and loses no file name. The only observable is the file version of a bundled third-party assembly, which is not a Dataphor surface.
- **No entry in `docs/architecture/third-party-code.md`.** That page inventories the third-party libraries this product uses directly, with their licence and provenance; it lists no transitive dependency (not `Microsoft.IdentityModel.*`, not `System.Formats.Asn1`). This change adds no newly shipped component and no new API use - only a version floor on something already in the image - and the page is near its 1,500-word cap.
- **No new test.** A package-version change has no behaviour of its own, and the reproduction of this bug is the audit command, which is already a gate in the build workflow. The existing store and transport fixtures earn their place by proving the new assembly loads, which they do.

### Tests run (review ring, once)

```
dotnet build Dataphor.slnx
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' \
  dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter \
  "FullyQualifiedName~SQLiteStoreContractTests|FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~MSSQLStoreConnectionStringTest|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~ConnectionKeepAliveTest|FullyQualifiedName~CoreWcfProtocolTest|FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~ClientStack"
```

Build succeeded, 0 errors, 203 warnings - all of them the `CA1416` platform and WinForms obsoletion warnings already present at HEAD, and no NuGet warning. **87 passed, 0 failed, 0 skipped**, 2m30s.

That is one ring wider than the implement stage, chosen to cover both paths the package is reached by: the SQL Server client (store contract and connection-string fixtures, with LocalDB configured so the MSSQL passes ran rather than skipped) and CoreWCF (`CoreWcfProtocolTest`, `ConnectionSecurityModeTest`, `ConnectionKeepAliveTest`, `ClientStack*`), plus the catalog store. The part commands were not run: the diff is a package version, not build or test infrastructure.

**The PostgreSQL gap the handoff flagged is not a gap.** `Npgsql` 10.0.4's nuspec depends only on `Microsoft.Extensions.Logging.Abstractions`, so `PGSQLStoreContractTests` exercises nothing this change touches. No PostgreSQL server was stood up, and none was needed.

CI remains the independent confirmation: this machine has extra package sources configured, where CI restores from nuget.org only. The vulnerable finding was reproduced here with those sources in place and the clean report measured the same way, so the local result is trustworthy for this package.
