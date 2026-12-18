description: When the server writes out a script that recreates a database's structure, the password it uses to log in to another Dataphor server is written into that script along with the structure, which both puts a credential in a file that is not meant to hold one and stops the script being replayed on a different machine.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Schema/ServerLink.cs, src/engine/DAE/Server/Engine.cs, src/engine/Server/Server/Server.cs, src/engine/DAE/Compiling/Compiler.cs, docs/users-guide/security-posture.md
tradeoffs: It changes what a documented operator emits, and a deployment whose rebuild replays only the library scripts and not the state script would lose its server-link passwords without being told - so a maintainer may well decide that one documented manual step after a cross-machine rebuild is cheaper than the change and its migration note.
----
An instance can hold a **server link** - a definition of another Dataphor server it logs in to - and each account that uses the link has a *link user*, which carries the user name and password this server presents to that other server. That password has to be recoverable, because the server has to present it.

Of the three kinds of credential an instance holds, two live in the script of the server's own state (`ScriptServerState()`) and one lives in the structural script of whichever library the link belongs to (`ScriptLibrary('General')` for a link an ordinary script created):

| Credential | Which script carries it |
|---|---|
| An account's own password | the server-state script |
| A device user's password | the server-state script |
| **A server-link user's password** | **the owning library's script** |

The odd one out is an accident of how a server link is written down: `Schema.ServerLink.EmitStatement` ([src/engine/DAE/Schema/ServerLink.cs:135](../../src/engine/DAE/Schema/ServerLink.cs)) emits one `CreateServerLinkUserWithEncryptedPassword` call per link user inside the link's own create script, and that one method serves both the structural script (`EmitMode.ForCopy`) and the copy the catalog store keeps of the object (`EmitMode.ForStorage`). So the credential goes wherever the structure goes - and the structure goes out with its library, because a server link is an ordinary catalog object of the library it was created in.

Two consequences, both worth fixing together:

- **A library's structural script is treated as a structural artifact and is not.** It is the file a deployment is most likely to keep in source control or on a share, and the security posture page already records, as a current and accepted state, that it carries each server-link user's password.
- **A cross-machine rebuild stops at it.** Once `security-instance-key` has sealed the recoverable secrets under a key held per instance, the sealed value in a library script taken from one machine is refused on another, by design and with a message naming the instance that sealed it. `security-password-storage` gave an operator `dataphor catalog export --server-state --include-secrets` for exactly this case, and it cannot cover a server-link user, because that secret is not in the script the switch applies to. The documented remedy today is that the operator recreates each link user by hand on the target with `CreateServerLinkUser`.

## What a fix would look like

Move a link's users out of the structural script and into the server-state script, so that every credential an instance holds is in one place and `--include-secrets` covers all of them. `EmitStatement` already takes the `EmitMode` that distinguishes the two callers - `ForStorage` for the copy the catalog store keeps on the same instance, `ForCopy` for the script - so the distinction needs no new plumbing: the stored copy keeps the password, the script does not, and `Server.SaveSecurity` grows a section for link users beside the one it already has for device users.

Two things any fix has to answer, and they are why this was not done inside `security-password-storage`:

- **A deployment whose rebuild replays only the library scripts would lose its link passwords.** Failing loudly is worth designing for, rather than leaving the link user created with a blank password and the failure arriving at the first use of the link.
- **The rebuild's script order.** The server-state script would then have to run after the library script that creates the link, because a link user cannot be created before its link. `dataphor catalog rebuild` takes `--script` repeatably and in order, so this is the operator's to get right and the User's Guide's to say.

Also check `Compiler.cs:9682`, which attaches a dependency on `CreateServerLinkUserWithEncryptedPassword` because that operator appears in the link's create script: whichever operator each emit mode produces has to stay resolvable.

Measured 2026-12-17 by reading `ServerLink.EmitStatement`, `Engine.ScriptCatalog` and `Server.SaveSecurity`, and re-measured the same day by running it: a link created by `dataphor catalog rebuild --script` and given a link user came out of `dataphor catalog export --library General` carrying `CreateServerLinkUserWithEncryptedPassword(... '$D4S1$...')`, and out of the no-selection export carrying nothing at all. **This ticket and four documents previously said the no-selection catalog export (`ScriptCatalog()`) was the one that carried it**, which is wrong for the reason above - `Catalog.EmitStatement` with no library name emits the library loads and the objects of no library - and `security-password-storage`'s review corrected all of them. Nothing about the mechanism or the fix changes; only which export command an operator has to look in. One consequence for the fix: the User's Guide's script order note below is about the *library* exports rather than the no-selection one.
