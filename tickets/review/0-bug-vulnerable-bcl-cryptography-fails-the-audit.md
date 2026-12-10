description: A security advisory covering a Microsoft cryptography package that this build pulls in indirectly made the automated security check fail on every push. The package is now raised to the fixed version and the check passes again.
architecture: docs/modernization-plan.md#ws11-security
files: Directory.Packages.props, src/engine/Server/Server.csproj
difficulty: easy
----
# Review: Microsoft.Bcl.Cryptography pinned to 10.0.16

Two files changed, no code. CVE-2026-128145 (GHSA-jhxf-6qff-p2jg, High/7.5) covers `Microsoft.Bcl.Cryptography` 10.0.0 through 10.0.15; this build resolved 10.0.2 transitively in 32 of its 50 projects, and CI's *Audit packages for known vulnerabilities* step failed the Debug job on it. 10.0.16 is the first patched version.

## What changed

- `Directory.Packages.props`: a `PackageVersion` entry for `Microsoft.Bcl.Cryptography` at `10.0.16`, in alphabetical position between `ICSharpCode.TextEditorEx` and the Roslyn pair, with the comment block the file's conventions ask for - that the package is transitive through `Microsoft.Data.SqlClient` and through `CoreWCF.Primitives`' `Microsoft.IdentityModel.Tokens`; the advisory and affected range; that neither direct package has a release asking for a patched version (`Microsoft.Data.SqlClient` 8.0.0 asks for `[10.0.15, )`, which resolves to 10.0.15 and is still affected; `Microsoft.IdentityModel.Tokens` 8.25.0 still asks for 10.0.2); and that the version is forced through one direct `PackageReference` because `CentralPackageTransitivePinningEnabled` stays `false` for the reason given at the top of that file.
- `src/engine/Server/Server.csproj`: `<PackageReference Include="Microsoft.Bcl.Cryptography" />` added to the `ItemGroup` that holds `CoreWCF.Primitives` and `Microsoft.Data.SqlClient`, with a comment at the line saying it is there to force the version, that nothing in the assembly calls into it, and not to remove it as unused.

Both files kept their line endings and byte-order-mark state (`Directory.Packages.props`: CRLF, no BOM; `Server.csproj`: CRLF with BOM) - the edits were applied byte-wise through a script rather than by hand.

`CentralPackageTransitivePinningEnabled` was **not** touched, and nothing was added to `Directory.Build.props`. Both alternatives are argued against in the ticket and in the comments now in the tree.

## What was verified, 2026-12-09

Every number below was read from the command's output, not from its exit code.

- `dotnet restore Dataphor.slnx`: no `NU1xxx` warning, no error (grepped the full output for `NU[0-9]`, `warn`, `error` - nothing matched).
- `dotnet list Dataphor.slnx package --vulnerable --include-transitive`: **48 of 48 projects report "has no vulnerable packages"**, and the output contains no package line at all. Log kept at `tickets/.logs/bug-vulnerable-bcl-cryptography.vuln.log`.
- `dotnet list Dataphor.slnx package --deprecated --include-transitive`: the only entries are the pre-existing `Microsoft.Testing.*` 2.4.1 `Legacy` transitives under `Common.Tests`, `DAE.Server.Tests` and `UI.Tests`. Nothing gained; none of them is in this package's graph.
- `dotnet list Dataphor.slnx package --include-transitive`: `Microsoft.Bcl.Cryptography` resolves to `10.0.16` in **32 project/framework entries, all of them**, one as the direct reference (requested and resolved both 10.0.16) and 31 transitively. No entry anywhere is still on 10.0.2, so one `PackageReference` in the engine `Server` project does reach every project that needs it - including `libraries/Connection/Source/DAE.Connection.csproj`, which references `Microsoft.Data.SqlClient` itself.
- `dotnet build Dataphor.slnx`: **Build succeeded, 0 errors, 203 warnings**, all `CA1416` platform warnings in `OLEDBConnection.cs` and `Server/Server.cs` that are there at HEAD, and no NuGet warning.

### The assembly-identity question was answered live, not by reasoning

The fix ticket worried about `Microsoft.Data.SqlClient` 7.1.2 and `Microsoft.IdentityModel.Tokens` 8.19.1 binding to a higher `AssemblyVersion` (10.0.0.2 to 10.0.0.16) with no redirect. LocalDB is installed on this machine, so the SQL Server passes were run against a real server rather than left skipped:

```
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~MSSQLStoreConnectionStringTest"
```

**19 passed, 0 failed, 0 skipped** - so `Microsoft.Data.SqlClient` loads, connects, creates a database, and runs the whole store contract (cursors, nested rollback, string round-trips) bound against 10.0.16. That is the thing the reasoning in the fix ticket could only predict.

### Targeted tests, per the fix/implement rule

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~SQLiteStoreContractTests|FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~PGSQLStoreContractTests|FullyQualifiedName~ConnectionSecurityModeTest|FullyQualifiedName~MSSQLStoreConnectionStringTest"
```

**25 passed, 0 failed, 30 skipped.** The 25 are `SQLiteStoreContractTests` (no external server needed), `ConnectionSecurityModeTest` (the transport-security fixture) and `MSSQLStoreConnectionStringTest`. The 30 skips are the `MSSQLStoreContractTests` and `PGSQLStoreContractTests` passes, 15 each, skipped for want of a configured server - and the MSSQL half of that was then run green against LocalDB as shown above. **`PGSQLStoreContractTests` was not run**: no PostgreSQL server was configured for this ticket, and PostgreSQL's client (`Npgsql`) is not in this package's dependency graph, so it exercises nothing the change touches. That is the one gap in the verification.

No new test. This is a package-version change with no behaviour of its own, and the reproduction of the bug is the audit command, which is already a CI gate. The existing fixtures earn their place here by proving the new assembly loads, which they did.

## Migration note: decided against, deliberately

No entry. The rule covers a change an application, a deployment script or a custom C# extension could notice. Here: no Dataphor type, operator, D4 class name, error code, file format, contract shape, port or on-disk layout changes; `Microsoft.Bcl.Cryptography.dll` already ships in the install image's `bin` folder under the same file name, so the image gains and loses no file and the installer's bind-tracking input list is unchanged; and an extension compiled against 10.0.0.2 keeps loading, because .NET resolves by simple name through `deps.json` and there is exactly one copy in the flat library folder. The tree was grepped for `Microsoft.Bcl.Cryptography` to check nothing tracked pins its version: the only hits outside the two edited files are untracked `installer/msi/obj/` build outputs and ticket logs. The one observable left - the file version of a bundled third-party assembly - is not a Dataphor surface. If review disagrees, `docs/migration-notes/deployment-and-hosting.md` is the page that owns what ships in the image.

## What review should look at

- The two comment blocks: they are the durable record of why the pin exists and why it takes this form, and a future reader who deletes the `PackageReference` as unused puts the vulnerable version back in 32 projects. Judge whether they say that clearly enough.
- Whether the `PGSQLStoreContractTests` gap matters to you. One ring wider for this diff is thin by nature - nothing in `src/` or `libraries/` changed - so the regression ring worth running is the store and connection fixtures. A PostgreSQL server can be stood up locally if you want that half closed.
- The 10.0.16 version itself: read from nuget.org's package metadata as the first patched release in the 10.x line. CI's audit, which restores from nuget.org only, is the independent check - this machine has extra package sources configured, and the vulnerable finding was reproduced here with them in place, so the clean report is reliable for this package, but CI's run is the one that closes the ticket.
