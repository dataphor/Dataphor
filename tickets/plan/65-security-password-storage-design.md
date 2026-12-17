description: Every password the product keeps is scrambled with one key built into the software itself, so anyone holding a copy of the software can read them all — and this proposes how to fix that without breaking the scripts customers use to rebuild a database, which depend on exactly that key.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Schema/Security.cs, src/protocol/NativeCLI/SecurityUtility.cs, src/engine/DAE/SessionInfo.cs, src/engine/Server/Server/Server.cs, src/engine/DAE/Server/Engine.cs, src/engine/Server/Runtime.Instructions/SecurityNodes.cs, src/engine/DAE/Runtime.Instructions/SystemNodes.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Schema/ServerLink.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Schema/SystemCatalog.d4, src/engine/Store.SQLite/SystemStoreCatalog.sql, tests/DAE.Server.Tests/StoreRebuildWorkflowTest.cs, tests/DAE.Server.Tests/ServerLinkUserRollbackTest.cs, docs/users-guide/security-posture.md
difficulty: hard
decision: let's go with 210,000
decision-note: Owner, 2026-12-17: "we do not care about being able to upgrade an existing server and especially not an existing catalog." Added after the iteration count was chosen, and it wins over the body: anything this design keeps only so an existing catalog or server goes on working is not wanted - the legacy read path of section 2 and its transparent upgrade at login, keeping it for the whole 4.x line, and rebuild scripts carrying the old built-in-key form staying loadable. Re-derive what those removals change - case-sensitive verification, for one, no longer has a legacy row to compare insensitively - before cutting the implement tickets.
----
**Blocked on:** an owner decision. The specification is silent on the one question every option turns on — whether a catalog rebuild script must stay usable on a machine other than the one it came from — and answering it either keeps a known weakness or changes a compatibility surface customers hold copies of. **Unblocked by** accepting or editing the recommendation below, after which it becomes the five implement tickets proposed at the end.

Nothing here needs more research. Every question the plan ticket raised is answered, with the measurement or the argument behind it; what is left is a judgement a ticket should not make on its own, because a changed stored format is written into customers' catalogs and their rebuild scripts and cannot be un-shipped.

## The weakness, confirmed

Read in full, 2026-12-02. Both files are exactly as the plan ticket described: `src/engine/DAE/Schema/Security.cs` holds a 32-byte AES key and a 16-byte initialisation vector as literal byte arrays with a comment saying the obfuscation is pointless because the source is public, and a `TODO` saying the keys should move into the catalog to be unique per instance; `src/protocol/NativeCLI/SecurityUtility.cs` holds byte-for-byte the same pair. The same file holds a *second* such pair used by the D4 operators `EncryptString` and `DecryptString`, and `src/engine/DAE/Schema/SystemCatalog.d4` grants `DecryptString(String)` to the role `User`, which every account joins as it is created — so that pair hides nothing from anyone who can log in.

Two live behaviours re-measured for this design with `dataphor d4` in process against a catalog the same build created (2026-12-02):

- An account created with the password `MixedCase` logs in when it is typed `MIXEDCASE`, and is refused for `NotTheSame`. Every comparison in the product is case-insensitive: `Server.ValidateLogin` and the three `Change*Password` nodes all use `String.Compare(…, true)` or `StringComparison.OrdinalIgnoreCase`.
- The stored form of a password is pure base64 and grows with the password: 24 characters for anything up to 15 bytes, 196 for a 143-character password, 216 for a 144-character one, and a 255-character password raises `Encrypted data exceeds maximum length (255)`.

## Five kinds of secret, not four

The plan ticket's table had four rows. Re-derived from every call site of `EncryptPassword`, `DecryptPassword`, `EncryptString` and `DecryptString` in `src/`, `libraries/` and `tests/`, there are five, and the fifth is the one that matters most to this design because it is already plaintext:

| What | Where it is stored | What it needs | How it reaches a rebuild script |
|---|---|---|---|
| A user's login password | `DAEUsers.Data` | **Verifiable only.** The one reader is `Engine.ConnectAs`, dealt with below | `CreateUserWithEncryptedPassword` / `SetEncryptedPassword`, carrying the stored form |
| A device user's password | `DAEDeviceUsers.Data` | **Recoverable.** Handed to a back-end driver on every device connection (`Schema.Device.GetDeviceSessionInfo`) | `CreateDeviceUserWithEncryptedPassword`, carrying the stored form |
| A server-link user's password | the catalog's server-link rows | **Recoverable.** Logs this server into a remote Dataphor server (`RemoteSessionImplementation`) | `CreateServerLinkUserWithEncryptedPassword`, carrying the stored form |
| **A device's own password** (`Schema.Device.Password`) | **the catalog store, in the clear** — it is a class-definition attribute, and the persisted `create device` DDL text carries it (see the correction below) | **Recoverable** | `Server.SaveSecurity`'s sibling `SaveSystemDeviceSettings` emits the device's class-definition attributes verbatim, so this one is **plaintext in the script** |
| A login password in flight | `SessionInfo.UnstructuredData` and `NativeSessionInfo.UnstructuredData`, both `[DataMember]` | **Symmetric between client and server.** Not storage at all | never |

The fourth row is new and it changes the shape of the argument. `Schema.Device.Password`'s setter encrypts whatever it is assigned, its getter returns the encrypted form, and the value is assigned by name out of a `create device` class definition through `ClassLoader.SetProperty` — so the password a device uses for its own back-end login is written in a library's registration script in the clear, travels in the clear in a rebuild script, and is encrypted only while it sits in memory. Whatever else this design does, it cannot claim to have protected the credentials of a federated back end while that is true, and it has to say so.

**Correction to that row, measured 2026-12-12** (found while reviewing `debt-security-page-omits-a-devices-own-password`, which had inherited the "stored nowhere" reading from this table). The row said the value is stored *nowhere*. It is in fact **in the catalog store, in the clear**, and this design has to account for it. `Schema.Device.EmitStatement` clones the whole `ClassDefinition` into a `CreateDeviceStatement` for every emit mode, `ServerCatalogDeviceSession.ScriptPersistentObject` emits that as D4 text, and `InternalInsertPersistentObject` writes the text into the catalog store for any device that is not an application-transaction object (`ShouldSerializeCatalogObject`). Measured by creating `create device … class "System.MemoryDevice" attributes { "Password" = "<literal>" }` through `dataphor d4 run --in-process` and finding the literal in the instance's `Catalog/DAECatalog.sqlite`, inside the stored statement text; an account's own password and a device user's were *not* findable in that file, confirming the contrast. `ScriptServerState()` emitted `alter device … alter class { alter "Password" = "<literal>" }` with the value as written, while the user and device-user passwords in the same script appeared only in their encrypted form.

Three consequences for this design, none of them resolved here:

- The sealing seam as drafted is the **catalog-write seam** (`InsertDeviceUser`, `SetDeviceUserPassword` and the server-link equivalents). A device's own password does not pass through any of those — it reaches the store as DDL text through the persistent-object path — so making `Schema.Device.Password` a plain pass-through, as the design proposes, leaves that value plaintext in the catalog store rather than sealing it. Whatever protects it has to sit on the persistent-object emit/load path or on the class definition itself.
- **A rebuild in place does not help here.** The design's reassurance that an in-place rebuild works as it does now holds for the three stored forms; for this one, both the source catalog and the script hold the plaintext either way.
- The **200-character column constraint does not bind** this value, since it is not in `DAEUsers.Data` or `DAEDeviceUsers.Data` at all — which means it is also not protected by anything that only changes those columns.

The posture page now documents the measured behaviour (the registration script, the catalog store and a state script each hold it in the clear, while a device setting in the instance configuration file keeps it out of the latter two). No source behaviour changed.

**A defect found at that same site.** `CatalogDeviceSession.AlterClassDefinitionInstruction` records a class attribute's value before an alteration with `ClassLoader.TryGetProperty` and restores it with `ClassLoader.SetProperty`. Because `Device.Password`'s getter and setter are asymmetric, that pair double-encrypts: a rolled-back `alter device … alter class { Password = … }` leaves the device holding `Encrypt(Encrypt(password))` and unable to log in to its back end until an administrator sets the password again. Static (read from code, not run). The `NOTE:` at that site records a check made on 2026-11-23 for write-only properties and for property types that do not round-trip through a string; an asymmetric getter/setter is a third case that check did not look for, so this is a gap in it rather than an accepted tradeoff. Its fix is the same representation change this design needs anyway, and it is carried as an arm of the ticket that makes it.

## The constraint that decides the design: the column is 200 characters

`DAEUsers.Data` and `DAEDeviceUsers.Data` are `nvarchar(200)` in all three catalog stores (`src/engine/Store.SQLite`, `Store.MSSQL`, `Store.PGSQL`), and **the product has no mechanism for upgrading a catalog store's schema** — there is no `alter table` anywhere in the store code and no schema-version column. So a column cannot be widened for a catalog that already exists. Whatever replaces the current stored form has to fit in 200 characters.

That one fact rules out the mechanism the plan's target names. **Measured 2026-12-02:** a Windows DPAPI blob is 230 bytes for a secret of 0, 1 or 12 bytes and 294 bytes for a 64-byte secret — 308 and 392 base64 characters. Sealing a device-user password *directly* with DPAPI does not fit the column it has to go in, by a factor of one and a half, for every password length. So DPAPI cannot be the thing that protects each value; it has to be the thing that protects a **key**, and the key encrypts the values.

The same arithmetic also sets the new length limits, and they are tighter than today's. The current effective limit is 143 characters (a 144-character password produces a 216-character stored form, which overflows the column and survives only because SQLite does not enforce a declared length — measured: such an account is created and logs in). The new formats below are specified to fit, and to refuse rather than overflow.

## The recommendation

### 1. Login passwords: PBKDF2-HMAC-SHA256, 600,000 iterations, recorded in the value

In-box (`Rfc2898DeriveBytes.Pbkdf2`), so no package. Nothing better is in the box — .NET 10 has no Argon2 or scrypt — and a password-hashing package is not worth the argument in `Directory.Packages.props` for a product whose login rate is one per client session.

Stored form: `$D4P1$<iterations>$<base64 of a 16-byte salt>$<base64 of the 32-byte derived key>`, 82 characters at 600,000 iterations. The iteration count is *in* the value, so a later build raises it for new values and every old value keeps verifying — no migration, ever, for this parameter. Verification uses `CryptographicOperations.FixedTimeEquals`.

Why `$`: the legacy form is pure base64 (`A–Za–z0–9+/=`), so a leading `$` is an unambiguous, cheap discriminator between the two, and the empty string is neither.

**Iteration count, measured.** On .NET 10, Release, an Intel Xeon E3-1505M v6 at 3.00 GHz (2026-12-02): 100,000 iterations take 87 ms, 210,000 take 164 ms, 600,000 take 474 ms and 1,000,000 take 776 ms. 600,000 is OWASP's current figure for PBKDF2-HMAC-SHA256 and is the recommendation. The cost it buys is visible in exactly one place: the coverage scripts contain 82 `ExecuteAs`/`NegativeTestAs` calls (51 of them in `SecurityLibrary.d4`), each of which is a full login through `Connect` → `ValidateLogin`, so the coverage run grows by roughly 39 seconds. That is the number to weigh; if the owner would rather not pay it, 210,000 costs 164 ms and about 13 seconds, and because the count is in the value the choice is not permanent for rows already written.

**Case.** Hash the password exactly as typed — case-sensitive from then on. What makes that safe is the upgrade path in §2: a legacy row is still compared case-insensitively, and the hash that replaces it is of the string the user actually typed at that login. So nobody is locked out by the change; what changes is that after a user's first login the case they used is the only one that works. The people who notice are those who have been typing a password inconsistently across sessions — two people sharing an account, say. That is the honest cost of making a mixed-case password worth more than its lower-case form, and there is no third option: folding the case before hashing throws the entropy away again.

**The empty password must stay the empty string.** `HashPassword("")` returns `""`, and a stored `""` verifies the empty password and nothing else. Two live checks depend on it: `Server.SaveSecurity` decides whether to emit `SetEncryptedPassword` for `Admin` by testing `_adminUser.Password != String.Empty`, and `DataphorServiceHost`'s blank-administrator warning — the thing `security-admin-password-warning` just built — tests `_server.AdminUser.Password != String.Empty`. Hashing the empty password into a `$D4P1$` value would silently switch that warning off.

### 2. The upgrade: the built-in key stays, as a read-only legacy path

`DecryptPassword` stays in the product for ever as far as this release is concerned; what goes is any *writing* of the legacy form for a login password.

**A third writer of the legacy form landed on 2026-12-17** (`security-admin-password-on-first-run`, reviewed the same day): `Server.InternalRegisterCoreSystemObjects` now calls `catalogSession.SetUserPassword(AdminUserID, Schema.SecurityUtility.EncryptPassword(<supplied password>))` when a host supplied an administrator password for a first run, so a brand-new instance's `Admin` row is written in the legacy recoverable form. It is the same two-call shape as `SystemSetPasswordNode`, so the `EncryptPassword` grep that finds that site finds this one too; the point of recording it here is that it writes a *new* row rather than upgrading an old one, so leaving it on the legacy path would mean every instance 4.0 creates starts out needing the §2 upgrade. It becomes `HashPassword` with the rest.

- `ValidateLogin`: a stored value beginning with `$` is verified as a hash, case-sensitively, in fixed time. Anything else is legacy — decrypt with the built-in key and compare case-insensitively, exactly as today. On success, replace the row with the hash of the password just offered. That write happens on the system process, and **a failure to write it must not fail the login**: log a warning and let the user in, or an unwritable catalog turns a weakness into an outage.
- `CreateUserWithEncryptedPassword` and `SetEncryptedPassword` keep their signatures and their meaning — "take the stored form, whatever form that is" — and accept both. **This is what keeps every rebuild script customers already hold working unchanged**, and it is the single most important compatibility property of the whole design. A legacy value handed to them is stored as a legacy value and upgraded at that account's next successful login, like any other.
- An account that never logs in again keeps its legacy row for ever. That is accepted deliberately: a deadline would lock people out, which is the thing being avoided. Instead the server counts the accounts still on the legacy form and logs that count at every start, alongside the blank-administrator warning it already writes, naming `SetPassword` as the way to clear them. That makes "we did nothing about those rows" visible instead of silent.
- How long the legacy read path stays: the whole 4.x line. Removing it is a later release's decision and owes its own migration note, because removing it locks out exactly the accounts described above.

**A new operator, `HashPassword(const APassword : String) : String`,** so a script can produce the new form. `EncryptPassword` is *not* changed and *not* deprecated, and the reason is the device path: `EncryptPassword` is also how a script produces a device-user or server-link password (`SecurityLibrary.d4:885`, `:893`, `ServerLink.d4:169`), and those must stay recoverable, so it cannot be turned into a one-way hash. `HashPassword` is granted to no role, matching `CreateUserWithEncryptedPassword`. The reference and the migration note say which to use for which.

### 3. Recoverable secrets: one per-instance key, protected by DPAPI, in a file beside the catalog

- **The key.** 32 random bytes, in `<instance directory>\Catalog\SecretKey.dat`, DPAPI-protected at `LocalMachine` scope, created on demand with a file ACL granting only the account the server runs as and the machine's administrators. It sits beside the catalog it protects so that it travels with the instance directory and `DATAPHOR_INSTANCE_DIRECTORY` redirects it for free — `Server.InstanceDirectory` already resolves relative to the redirected instance folder, so nothing new has to understand that variable.
- **`LocalMachine`, not `CurrentUser`.** The service account and an interactive administrator running `dataphor catalog export` both have to read it; `CurrentUser` scope would make a catalog unreadable by any other account on the machine, which is a worse failure than the one being fixed. The honest statement of what this buys: the key is no longer in the binaries and no longer in the catalog, and reading it needs an account that can read that folder on that machine. It is not protection against a local administrator, and the posture page must say so rather than imply otherwise.
- **The stored form.** `$D4S1$` followed by base64 of a 12-byte nonce, the AES-GCM ciphertext and the 16-byte tag (`AesGcm`, in box). The prefix is 6 characters, so 192 base64 characters fit the 200-character column, which is 144 bytes, which leaves **116 bytes of secret**. That is the limit, it is stated rather than inherited, and a longer secret is refused with an error naming the limit — not written, because the MSSQL and PostgreSQL stores would reject it and SQLite would silently keep it. It is a tightening from today's unenforced 143. The alternative is widening the three `Data` columns, which needs a store-schema upgrade mechanism the product does not have and WS4 would have to build; recommended only if the owner knows of a back end that wants a password longer than 116 bytes.
- **An empty secret stays the empty string**, as today, so `ServerLink.GetUser`'s default link user (`Admin` with a blank password) keeps working.
- **Accepting the legacy form.** `CreateDeviceUserWithEncryptedPassword` and `CreateServerLinkUserWithEncryptedPassword` accept a legacy value, decrypt it with the built-in key and reseal it under the instance key as they store it. That is what keeps the coverage scripts and existing rebuild scripts working. A `$D4S1$` value is stored as-is if it unseals under this instance's key, and **refused with an error that says it was sealed by a different instance** if it does not — the GCM tag check catches it, and the message must say that rather than report a generic cryptographic failure, because that error is the one an operator doing a cross-machine rebuild will actually hit.
- **Platform.** The engine stays `net10.0`. The protection seam is an interface in `src/engine/DAE`; its DPAPI implementation is `[SupportedOSPlatform("windows")]` and is selected behind `OperatingSystem.IsWindows()` — the pattern `src/hosts/Cli/CommandLine.cs:35` already uses and comments, and the one the project rule about never suppressing a platform or obsolescence warning implies. Off Windows there is no implementation and sealing is refused with a message saying so, which is honest for a Windows-only product. The implementation goes in `src/engine/Server`, next to the instance-directory knowledge it needs, **not** in `src/engine/Base.Windows`: that assembly targets plain `net10.0` and contains no Windows-only API at all (checked 2026-12-02 — it is `FileUtility`, `PathUtility`, `AssemblyUtility` and a library assembly resolver), so it is a Windows helper by name only and putting DPAPI there would gain nothing. This corrects the plan ticket, which assumed otherwise.
- **The package.** `System.Security.Cryptography.ProtectedData` is not in `Directory.Packages.props`. Pin **10.0.15**, matching `System.Data.Odbc`, `System.Data.OleDb`, `System.ServiceProcess.ServiceController` and `Microsoft.Extensions.Hosting.WindowsServices`, which are all held at the .NET 10 servicing version for the reason that file already records for Npgsql: 11.0.0 exists but a 11.x assembly whose name the shared framework provides at 10.0.x cannot load from a flat library folder.
- **Where the seam is reached from.** `Device.GetDeviceSessionInfo` already takes a `ServerProcess`, so the decrypt sites have a session to resolve the protector from. The encrypt sites are the awkward ones and they move: `Schema.Device.Password` becomes a plain pass-through that neither encrypts nor decrypts, the `DeviceUser(…, bool encryptPassword, …)` constructors lose that parameter, and sealing happens at the catalog-write seam (`ServerCatalogDeviceSession.InsertDeviceUser`, `SetDeviceUserPassword` and the server-link equivalents), which has a session. That is rung one of the architecture ladder — it makes the double-encrypted state from the defect above unrepresentable rather than guarding against it — and it is why that defect is fixed here rather than on its own.

### 4. Rebuild scripts: sealed by default, plaintext only when asked for

This is the question the specification is silent on and the reason this ticket is a proposal rather than a plan.

- `ScriptServerState()` keeps emitting the **stored** form, which after the change means: the hash for a user (portable, and no longer a credential that logs in as that user — a straight improvement on what the posture page documents today), and the instance-sealed form for a device user and a server-link user. A rebuild **in place** — the common case, and the one `store-rebuild-workflow` exists for — works exactly as it does now.
- A rebuild **on another machine** does not, for the recoverable half: the sealed values will not unseal, and §3 requires that to fail with an error saying why. The escape hatch is explicit: a new `--include-secrets` switch on `dataphor catalog export --server-state`, which emits the recoverable secrets in the clear, refuses unless the operator passes it, and warns on the console that the file it just wrote holds working back-end credentials.
- **Why plaintext is defensible there.** Today's script is already that. The posture page states, measured, that the stored form in a rebuild script is accepted as a credential exactly as stored — it *is* the password. So `--include-secrets` is not a new exposure; it is the same exposure made opt-in and visible, while the default stops carrying one. The alternative — sealing to a passphrase the operator supplies at both ends — is a better artifact and a worse design to ship now: it needs a prompt on export and on import, a key-derivation format of its own, and a story for an unattended rebuild, and it can be added later over `--include-secrets` without changing anything this proposes.
- The documented route for *moving* an instance becomes "copy the instance directory, key file included", which is what `docs/architecture/on-disk.md` and the deployment migration note have to say.

### 5. The wire: leave it alone, and comment both halves

`SessionInfo.UnstructuredData` and `NativeSessionInfo.UnstructuredData` keep the built-in key and the current format. Three reasons, and they are not close:

- It is not storage. It is symmetric by construction — the client has to produce what the server consumes — so neither a hash nor a per-instance key can serve it. There is no replacement that is both secure and compatible.
- Obfuscating a password with a published key on an unencrypted channel protects nothing. The fix for that is transport security, which is decision **D17** and the sibling ticket `security-transport-design`; doing anything here would be mistaken for having addressed it.
- Both are `[DataMember]`s on serialized contracts. Changing the format breaks client/server version mixing in both directions — a 4.0 client against a patched server, and the reverse — for no security gain.

Hashing needs no wire change at all: the password arrives at the server as plaintext in `SessionInfo.Password` after the setter decrypts it, which is exactly what verification needs.

So the duplicate key in `src/protocol/NativeCLI/SecurityUtility.cs` stays, and both files get a `NOTE:` saying that the two copies are one protocol and must move together, that what they provide is obfuscation and not confidentiality, and where the real fix lives. That comment is the thing that should have been there all along — the plan ticket is right about that.

### 6. `EncryptString` / `DecryptString`: leave them, document them, decided once

In scope and settled: **no key change, no revocation, no removal.**

- Giving them the per-instance key makes every value an application has already stored through them unreadable, silently. The engine cannot find those values — they are in application tables of a shape it does not know — so there is no migration anyone could write. That is a data-loss change wearing a security fix's clothes.
- Revoking `DecryptString` from `System.User` would close the hole, and it is also replayed by catalog rebuild and library upgrade, so it would come back; and it breaks any application that decrypts a value it encrypted, which cannot be known because the grant reaches every account. This is the same reasoning the plan already accepted for `System.Internet`'s default grants.
- Removing or refusing them breaks the same unknown set.

What the work does owe at that site: a `NOTE:` saying the pair is obfuscation against a reader of the store underneath and nothing against the instance's own accounts, that it was deliberately not given the per-instance key and why; the replacement of `RNGCryptoServiceProvider` with `RandomNumberGenerator.Fill` on line 135 of `Security.cs`, which is obsolete (`SYSLIB0023`) in a file being edited anyway and which the project's rules say not to suppress; and an amendment to the posture page's paragraph about it, which currently ends by implying the question is open.

### 7. `Engine.ConnectAs`: a trusted connect, not a recovered password

`Engine.ConnectAs` reads a user's plaintext password out of the catalog and then logs in with it. Its only caller is `LibraryNodes.UpgradeLibrary`, through `Server.ConnectAs`, which runs a library's upgrade scripts as the library's owner. A hash cannot serve it, so it becomes a trusted internal connect that resolves the user and builds the session without going through password validation. Neither member is public — `protected internal` on `Engine`, `internal` on `Server` — and the repository has no `InternalsVisibleTo`, so no extension can reach either and this is not a compatibility surface. It is small, contained, and has to land **before** the hash does, or library upgrade breaks for every account; hence its own ticket at the head of the chain.

## What this does to the tests

- `tests/DAE.Server.Tests/StoreRebuildWorkflowTest.cs` — **no change.** It asserts only that both `Data` columns are non-empty after a restart, and its own remark already says the form will change and that this design owns changing it.
- `tests/libraries/TestFramework.Coverage.Scripts/Documents/SecurityLibrary.d4` and `ServerLink.d4` — **no change.** Checked line by line: the five live calls (`SecurityLibrary.d4:49`, `:94`, `:885`, `:893`, `ServerLink.d4:169`; lines 62, 828 and 842 are inside block comments) all feed `EncryptPassword(...)` into a `*WithEncryptedPassword` operator and then log in with the plaintext. No assertion anywhere reads a stored form. Because §2 keeps the legacy login form verifiable and §3 accepts and reseals a legacy recoverable value, every one of them passes unedited. That is deliberate: there is no reference runtime, so those assertions are the record of correct behaviour and a design that needed them edited would be the wrong design.
- `tests/DAE.Server.Tests/ServerLinkUserRollbackTest.cs:162` — **one helper changes.** `LinkPassword` calls `Schema.SecurityUtility.DecryptPassword` directly on the stored value, which under §3 becomes a `$D4S1$` value the legacy reader cannot read. The assertion's intent — the link's password came back from the catalog as `"secret"` — is preserved; the helper goes through the instance's protector instead. A C# test helper reading a changed API, not an expected value in a D4 script.

## New tests the work owes

Per this project's testing rule, each piece that changes a subsystem's behaviour owes a characterization test at the lowest layer that shows it, and each defect owes its reproduction. Named here so the implement tickets inherit them rather than invent them:

- A legacy stored value logs in, and the row is a `$D4P1$` value afterwards; a second login with the same password still works. One test, at the engine level.
- A password set after the change is matched case-sensitively, and a legacy row is matched case-insensitively until its first login.
- A rebuild script taken before the change (a literal legacy value through `CreateUserWithEncryptedPassword`) produces an account that logs in.
- `HashPassword`'s output through `CreateUserWithEncryptedPassword` produces an account that logs in, and two calls for the same password differ.
- The empty password stays the empty stored value, and the blank-administrator warning still fires. This is the cross-subsystem one and it is the test most worth having.
- A device user's password round-trips through seal and unseal and reaches `GetDeviceSessionInfo` as plaintext; a `$D4S1$` value sealed under a different key is refused with the "sealed by a different instance" error.
- A secret of 117 bytes is refused naming the limit; one of 116 is stored and recovered.
- The reproduction of the double-encrypt defect: a rolled-back `alter device … alter class { Password = … }` leaves the device able to connect.

Everything else is verified by inspection or by a type: the operator registrations, the grants, the package reference, the platform guard (the compiler's own CA1416), and the format discrimination (one `StartsWith`).

## Edge cases and interactions the implementer must cover

- **The empty password**, in both formats, at the two sites named in §1. Getting it wrong disables a warning another ticket just built.
- **A `$` in a D4 string literal and through a rebuild script.** The new forms introduce a character the stored form has never contained, and it travels through `String.Format("'{2}'")` in `SaveSecurity`, through the D4 lexer when the script runs, and through `D4TextEmitter` for the server-link statement. Round-trip a hashed and a sealed value through `ScriptServerState()` and back in.
- **Login write-back failures.** A read-only or contended catalog must not turn a successful login into a failure.
- **Concurrent logins of the same account** against a legacy row: two sessions may both decide to upgrade. Both must succeed and the row must end up a valid hash of the same password — a last-writer-wins row write is fine, a partially written one is not.
- **A sealed value from another instance**, which is the cross-machine rebuild, and the error it must produce.
- **A missing or unreadable key file** on a catalog that holds sealed values: refuse to start the devices that need it with a message naming the file, rather than failing at the first back-end connection with a cryptographic error.
- **The key file and a copied instance directory**: copying without it leaves a catalog that cannot unseal; copying with it is the documented route.
- **`DATAPHOR_INSTANCE_DIRECTORY` and `--instance-directory`** both have to land the key file in the same place the catalog went, including for the in-process engine and every test fixture, which create an instance per run.
- **The in-process engine and the fixtures** must need no DPAPI call at all where nothing seals anything, so that a test run on a machine with a restricted DPAPI store still works.
- **`alter device` rollback**, as above.
- **`Device.Password` as a class attribute** is read back by `TryGetProperty` for the rollback recording and emitted verbatim by `SaveSystemDeviceSettings`; changing the property's behaviour touches both.
- **The coverage run's wall clock**, which §1 measures at about 39 seconds longer. The runner's idle timeout is ten minutes and the suite is already run in parts; the ticket that lands the hash should say what the security part of the run cost before and after.

## The alternatives, and why they were rejected

**Per-value DPAPI, which is what the plan's target reads as.** Rejected on measurement: 308 base64 characters minimum into a 200-character column, with no way to widen it for an existing catalog.

**Peppering the login hash with the per-instance key.** Rejected because it would break rebuild-script portability for the half of the problem that currently has it for free. A hash with no instance-specific input means a script taken from instance A recreates its accounts on instance B and they log in — exactly as today, and with the stored form no longer being a usable credential. Peppering trades that away for protection against an attacker who has the catalog *and* can run offline guesses but cannot read a file next to it, which is a narrow attacker to buy with a compatibility surface.

**Changing `EncryptPassword` to produce the hash**, so no new operator is needed. Rejected once the device path was followed: the same operator is how a script produces a device-user and a server-link password, which must stay recoverable, so one operator cannot serve both. A `$D4P1$` value stored as a device-user password would be handed to a back-end driver as a login secret and could never be recovered.

**Deprecating `EncryptPassword` with `DAE.IsDeprecated = "True"`.** Rejected for the same reason: it is still the right operator for two of the five kinds of secret. (It would also have been the first live deprecation warning in the coverage run — nothing live uses a deprecated operator today.)

**Widening the `Data` columns.** Rejected as the default: it needs a catalog-store schema upgrade mechanism that does not exist and that WS4 would have to design, for a limit nobody has reported hitting. Named as the thing to do if the owner knows of a back end wanting a password longer than 116 bytes.

**A deadline on legacy rows** — refuse a legacy login after some date or version. Rejected: it locks out exactly the dormant accounts it is aimed at, and the whole point of the transparent upgrade is that nobody is locked out. Replaced by the start-up count, so the residue is visible.

**Making the iteration count a configuration setting.** Rejected for now: it is a new compatibility surface for a parameter the stored value already carries. Recorded as a tripwire instead — if a deployment's login rate ever makes 474 ms per login hurt, a setting is the answer, and old values keep verifying either way.

**Changing the wire format**, and **re-keying or revoking `EncryptString`/`DecryptString`** — argued in §5 and §6.

## What happens if we do nothing

Every password an instance holds stays readable by anyone with a copy of the product and a copy of the catalog, which includes every backup and every rebuild script; mixed-case passwords stay worth no more than their lower-case form; and `EncryptString` keeps offering an application a confidentiality it does not provide. None of that is silent any more — `security-threat-model-doc` landed [docs/users-guide/security-posture.md](../../docs/users-guide/security-posture.md), which states all three, measured, with what an administrator can do instead. So doing nothing is now a documented posture rather than an unknown one, which is why this can wait for a decision without the decision being urgent.

## How reversible each part is

- **The login hash (§1, §2) is the one to be sure about.** Once a release writes `$D4P1$` values into customers' catalogs, a rollback to an earlier build cannot read them: that build sees a value that is not valid base64 and the account cannot log in. Backing the change out means an administrator resetting every upgraded account's password. The mitigating design choice is that the legacy *read* path never leaves, so moving forward is always safe and only moving backwards is not — and that is worth stating in the migration note in those words.
- **The case change** is reversible in code but not in effect: once a user's row is a hash of what they typed, the case they typed is pinned. Reverting to case-insensitive comparison afterwards is not possible for a hashed row, by construction.
- **The per-instance key (§3) is reversible with the key in hand** — a build that wanted to go back could unseal every value and rewrite it in the legacy form — and not reversible without it. The failure mode is a lost key file, which loses every back-end credential in the catalog; recovery is an administrator re-entering them, which is why the key file's place in a backup has to be documented, not just mentioned.
- **The rebuild-script default (§4) is cheap to reverse**: it is a switch on an export command and a choice of which form to emit, with nothing written in a new format anywhere.
- **The wire decision (§5) and the `EncryptString` decision (§6) cost nothing to reverse**, being a comment, a documentation paragraph and an obsolete-API swap. They are also the two most likely to be revisited, which is why they are recorded as `NOTE:`s at the code sites rather than only in a document.
- **`ConnectAs` (§7)** changes no stored data and no public API; reversible at will.

## Documentation the work owes

**Migration notes**, with word counts measured 2026-12-02 against the 4,000-word cap, because two of these pages are close to it:

| Page | Entry | `Look for` | Headroom |
|---|---|---|---|
| `docs/migration-notes/d4-language.md` | `HashPassword` is new; `EncryptPassword` is unchanged and is now for recoverable secrets only; the `*WithEncryptedPassword` operators accept both stored forms; a password is matched case-sensitively once upgraded | `HashPassword`, `EncryptPassword`, `CreateUserWithEncryptedPassword`, `SetEncryptedPassword`, `ChangePassword` | 3,597 of 4,000 — **403 words.** Likely needs the entry in a new page under the existing `docs/migration-notes/d4-language/` folder |
| `docs/migration-notes/catalog-and-libraries.md` | What the catalog and a rebuild script now hold for each kind of secret; that an old script still works; that a new script's user half is no longer a working credential; `--include-secrets` | `CreateUserWithEncryptedPassword`, `SetEncryptedPassword`, `CreateDeviceUserWithEncryptedPassword`, `CreateServerLinkUserWithEncryptedPassword`, `ScriptServerState`, `--include-secrets` | 2,466 of 4,000 |
| `docs/migration-notes/deployment-and-hosting.md` | The key file: where it is, that copying an instance must include it, that losing it loses the back-end credentials, and the start-up count of accounts still on the old form | `SecretKey.dat` | 3,051 of 4,000 |
| `docs/migration-notes/devices-and-connections.md` | A device user's and a device's own password: the 116-byte limit and its error, and the cross-instance refusal | `CreateDeviceUserWithEncryptedPassword`, `ChangeDeviceUserPassword` | 1,723 of 4,000 |
| `docs/migration-notes/extensions-engine.md` | `Schema.SecurityUtility` loses the storage-writing statics and gains a protector seam; `Schema.Device.Password` stops encrypting on assignment; the `DeviceUser` constructors lose `encryptPassword` | `SecurityUtility`, `EncryptPassword`, `DecryptPassword`, `DeviceUser` | 1,454 of 4,000 |

**Architecture.** The key file and what a copied instance directory must include belong in `docs/architecture/on-disk.md` (373 of 1,500 words — room). **Not** `docs/architecture/catalog-and-store.md`: it is at 1,451 of 1,500 words, so a paragraph there overflows the cap and would need the page split first.

**Users' guide.** [docs/users-guide/security-posture.md](../../docs/users-guide/security-posture.md) owes an amendment to its *Stored passwords are recoverable by anyone who has the product* section in the same commits — and it owes four, not one, which is why the split below gives each piece its own paragraph: the stored-password claim (§1–2), the case-insensitivity claim (§1), the rebuild-script claim (§4) and the `EncryptString` claim (§6). The page was written so that each is a paragraph rather than a rewrite.

## Proposed split, once a decision lands

Five tickets. The one that *finishes* the work item keeps the slug `security-password-storage`, as the project's rules require, and the earlier pieces get new slugs chained to it.

| Sequence | Slug | What | `prereq:` |
|---|---|---|---|
| 65.1 | `security-connect-as-trusted` | §7. The trusted internal connect, with a test that library upgrade still runs as the library's owner. Small and contained. | — |
| 65.2 | `security-stored-secret-notes` | §5 and §6. The paired `NOTE:`s at both halves of the wire protocol, the `EncryptString`/`DecryptString` decision recorded at its site, `RNGCryptoServiceProvider` → `RandomNumberGenerator.Fill`, and the two posture-page paragraphs those settle. Independent of everything else; lands first because it is cheap and because it stops the next reader re-opening two settled questions. | — |
| 65.3 | `security-password-hash` | §1 and §2. PBKDF2 storage, the `$D4P1$` format, case-sensitive verification, the transparent upgrade with its write-back rules, `HashPassword`, the start-up count of legacy accounts, the empty-password invariant and its two sites, the d4-language and extensions-engine migration notes, and the posture page's stored-password and case paragraphs. | `security-connect-as-trusted` |
| 65.4 | `security-instance-key` | §3. The protector seam and its DPAPI implementation behind the platform guard, the package pin, the key file and its ACL, the `$D4S1$` format and the 116-byte limit, sealing the three recoverable kinds, the cross-instance and missing-key errors, `Device.Password` as a pass-through with the double-encrypt reproduction, the `ServerLinkUserRollbackTest` helper, and the devices-and-connections, deployment-and-hosting and `on-disk.md` text. | `security-password-hash` |
| 65.5 | `security-password-storage` | §4. `ScriptServerState()`'s emission, `--include-secrets` with its refusal and its warning, the `$`-through-a-rebuild-script round trip, the catalog-and-libraries migration note, the posture page's rebuild-script paragraph, and the plan's own WS11 rows. Finishes the work item. | `security-instance-key` |

65.3 and 65.4 are chained rather than parallel for two reasons beyond the file conflict in `Security.cs`: 65.3 establishes the `$`-prefix discrimination convention that 65.4 reuses, and a reviewer reading 65.4 wants 65.3's upgrade rules already settled in the tree.

## Proposed text, if the recommendation is accepted

Replace the WS11 target's password clause — "user passwords stored as salted, iterated hashes, upgraded transparently at next successful login; device-user passwords (which must be recoverable) protected by a per-instance key held outside the catalog (Windows DPAPI)" — with:

> user passwords stored as PBKDF2-HMAC-SHA256 hashes whose salt and iteration count travel in the stored value, verified case-sensitively, and upgraded transparently at the next successful login from a legacy value that stays readable for the whole 4.x line; the recoverable secrets — a device user's password, a device's own and a server-link user's — encrypted under one 32-byte key per instance, held in a DPAPI-protected file beside that instance's catalog, because a DPAPI blob is a third again too large for the 200-character column the catalog has and no mechanism exists to widen it; a catalog rebuild script therefore stays portable for accounts and stops being portable for the recoverable secrets unless the operator asks for them in the clear, and the in-flight login password keeps the built-in key deliberately, transport security being the answer to that and D17's

and add to the `security-password-storage` row: the five-ticket chain above, and that the stored-form length limits are 200 characters for the whole value and 116 bytes for a recoverable secret, both set by the catalog column rather than chosen.

## What to do once a decision lands

File the five tickets above into `tickets/implement/` with the sequences, slugs and `prereq:` chain as given, each carrying its own `## Edge cases & interactions` drawn from the list in this file, the tests it owes from the list above, and `docs/users-guide/security-posture.md` in its `files:`. Then delete this file. If the owner edits the recommendation, the sections are written to be editable one at a time: §1–2, §3, §4, §5, §6 and §7 are independent decisions and each maps to one ticket.
