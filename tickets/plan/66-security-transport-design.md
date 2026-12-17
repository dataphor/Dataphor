description: Dataphor has never been able to encrypt a network connection, and this proposes how it should — which certificate a server presents, what a client checks, what happens to a server that is told to require protection and cannot provide it — for the owner to accept or edit before any of it is built.
architecture: docs/modernization-plan.md#ws11-security
files: src/protocol/Common/Contracts/DataphorServiceUtility.cs, src/protocol/Common/WCF/EndpointDescriptor.cs, src/protocol/Common/WCF/ServiceClient.cs, src/protocol/Common/Listener/ListenerClient.cs, src/engine/Server.Hosting/DataphorServiceHostBinding.cs, src/engine/Server.Hosting/DataphorServiceHostHooks.cs, src/engine/Server.Hosting/DataphorServiceHost.cs, src/engine/Server.Hosting/ListenerServiceHost.cs, src/protocol/Client/Client/ClientServer.cs, src/protocol/NativeCLI/NativeCLI.cs, src/engine/Server/Server/ServerConfiguration.cs, src/engine/Server/Server/RemoteSessionImplementation.cs, src/engine/DAE/Schema/ServerLink.cs, src/client/DAE.Client/Alias.cs, tests/DAE.Server.Tests/ConnectionSecurityModeTest.cs, tests/DAE.Server.Tests/HostBindingHookTest.cs, tests/DAE.Server.Tests/CoreWcfProtocolTest.cs, docs/users-guide/security-posture.md, docs/users-guide/dataphor-service.md, docs/users-guide/aliases.md, docs/architecture/hosting-protocol-discovery.md
difficulty: hard
decision: other
decision-note: Owner, 2026-12-17: "we do not care about being able to upgrade an existing server and especially not an existing catalog." So question 1 is accepted without the upgrade safeguards the body builds around it: a configuration that asks for a protected connection and cannot get one refuses to start, from the first release that has the setting, with no release of warnings beforehand and no compatibility shim for a site hook installed against the old no-argument BuildEndpointIdentityCall. Questions 2 and 3 stand as recommended; the body itself says they need no signature. Cut the four implement tickets.
----
**Blocked on:** an owner decision. The design below is complete and measured; what needs a signature is that one part of it **stops an existing server from starting**. Everything else is additive and could be landed on a ticket's own judgement; that part cannot. **Unblocked by** accepting or editing the recommendation, after which it becomes the four implement tickets proposed at the end.

Nothing here needs more research. The five questions decision **D17** handed over are answered, and the four further ones the code forces are answered too. Where the answer rests on what the software can actually do, it was measured on this machine rather than read off documentation — the measurements are in their own section, with what was run.

## What the owner is being asked

Three things, in descending order of consequence.

1. **An instance that is configured to require a protected connection, and cannot provide one, should refuse to start.** Today it starts and writes a warning. Some deployment somewhere has that setting switched on by accident — it has never done anything, so nobody has had a reason to take it off — and on the release that lands this, that server stops coming up until somebody either removes the setting or gives it a certificate. That is the point of the setting, and it is also a server that was running yesterday. This is the signature that matters.
2. **Protection is by certificate, and only by certificate.** The alternative — using Windows accounts to protect the connection, which works today in four lines of code and needs nothing configured — is deliberately *not* offered as a product setting, because it only ever works where both machines are in the same Windows domain, and placing a client outside the domain is a stated goal. A site that wants it keeps the four lines.
3. **The server proves who it is to the client; the client does not prove who it is to the server.** Who is connecting stays the ordinary Dataphor login against the server's own list of users, unchanged. Making the connection itself carry the user's identity is a different and larger capability, and it is parked rather than folded in.

Everything below is the reasoning, the alternatives, and the shape of the work.

## Where this starts from

Nothing in Dataphor has ever encrypted a connection. The product offers three ways to ask for one, and since `protocol-transport-security` (decision **D17**) each gives the strongest honest answer it can rather than silently ignoring the request:

| Who asks | What they set | What happens today |
|---|---|---|
| A client connection — a connection alias, or a program using the client library | `SecurityMode`, `ListenerSecurityMode` | **Refused** before any unprotected call is made, with a message naming the setting and both ways out |
| A server instance | `requiresecureconnection`, `requiresecurelistenerconnection` | **Warned** once in that server's own log as it starts; the server starts anyway |
| A shared library's link to another Dataphor server | the tags `UseSecureConnection`, `UseSecureListenerConnection` | **Warned** once in the server's log per session; the link connects unprotected |

Each goes quiet where a site has supplied connection settings of its own, because the product must not describe a channel it did not build.

So the vocabulary exists, on two file formats, a public programming interface and two pieces of library metadata, and it was kept rather than removed precisely so that this work could give it a meaning instead of inventing a second one. What does not exist is anything to configure a protected connection *from*: no certificate setting, no store, nothing. That is what this adds.

Read `tickets/complete/protocol-transport-security.md` for the measured account of what each surface does and why nothing was invented there.

## What was measured

Run on this machine on 2026-12-02, against the real server host and the real client the product ships — `DataphorServiceHost` started over a configuration of its own, and a `ClientServer` assembled exactly as a connection alias assembles one — on the current server-side and client-side networking packages (CoreWCF 1.9.2, System.ServiceModel 10.1.0) on .NET 10. The proof was a temporary test fixture, run and then deleted; `protocol-corewcf-proof` is the precedent for measuring this way. Each line below is a thing that was observed, not inferred.

- **An encrypted connection with a server certificate works, end to end, through the extension points that already exist.** The server's connection settings gained one encryption element and the certificate was handed to the server through `DataphorServiceHostHooks.ServiceBuilderHook`; the client's gained the matching element and its certificate checking was configured through `DataphorServiceUtility.ServiceEndpointHook`. A session was established and released. **Both halves of the product's own implementation therefore go through the same two seams a site uses** — which is the strongest evidence that those seams are the right ones, and the reason a site's own settings must not be mixed with the product's (see *What happens to the hooks*).
- **Protection by Windows account works too, and with nothing configured at all** — no certificate, no settings, one element on each side. Measured between two halves on one machine under one account, which is the easiest possible case for it.
- **The client always checks the server's name, even when told not to check the certificate itself.** A certificate whose name was not the address the client dialled was refused with an identity-check failure naming both the expected and the presented name. Supplying the presented name through `DataphorServiceUtility.BuildEndpointIdentityCall` connected; supplying a third, wrong name failed again. So *the name on the certificate is a per-connection fact a client has to be able to state*, and there is an existing seam for it.
- **Requiring a certificate from the client works, and only when both halves require it.** With the server requiring one and the client's settings not, the connection failed whether or not the client had a certificate, and failed as a generic communication failure with nothing in it to say why. The client certificate's declared purpose made no difference (isolated by re-running with it changed).
- **An unprotected client cannot reach a protected server at all.** It fails as a communication failure. So the channel is already fail-closed by construction once a server is protected; the only thing left to decide about failing closed is whether the *server* refuses to start, and what a client is told.
- **The client's certificate-checking object starts out absent** and has to be replaced wholesale rather than adjusted, and the collection of client settings on a connection is indexed by type rather than searched. Small, but they are the two things a first attempt gets wrong.
- **The helper that used to construct a server name to check does not exist on this platform any more**; the concrete name types do. A hook that builds one constructs the type directly.

By reading the code rather than running it:

- **The client's one shared connection setting object is load-bearing, and not for the reason it looks like.** `Alphora.Common.WCF.EndpointDescriptor` compares two connection settings **by object identity**, and the client's cache of open connection factories is keyed on that comparison. So the single memoized settings object is what makes that cache hit at all. Every native-CLI client — and therefore every link to another Dataphor server — and every instance-discovery call goes through that cache; `ClientServer` builds its own factory and does not. **Replacing the memoized object with a freshly built one per connection would silently turn that cache off**: a connection factory built and opened per client, and per discovery call. Nothing would fail; it would just do that work again every time. This is the single most important fact for the first implement ticket and is why its replacement must be a small keyed cache rather than per-call construction.
- **Discovery and the instance connection share that one settings object today.** The discovery client is built the same way as every other, so a client that discovers through an unprotected listener and then connects to a protected instance needs two different sets of connection settings in one process. That is the mixed case a real deployment meets first, and it is the second reason the single shared object has to go.

## The design

### Which credential type

**Recommended: a server certificate, and that alone. Windows accounts are not offered as a product setting.**

The job is an encrypted channel for a deployment that needs one, where the client may be a Windows desktop outside the server's domain. Protection by Windows account only works where both ends share a domain or an explicit trust between domains; the Dataphor service normally runs as the computer itself, so its identity is the computer's account, which drags in a second naming question for the client. Offering both doubles the settings an operator can get wrong and doubles the test matrix, for a mechanism that covers strictly fewer deployments.

That it works with nothing configured is exactly why it needs no settings: a site that wants it has it already, in four lines through the existing extension points. **Recommendation: document it as a worked example in the operator's guide rather than as a setting.**

*Rejected:* supporting both. The argument for it is that a domain-joined site gets protection with no certificate to manage at all, which is genuinely easier for them. The argument against is that it is easier only for them, it cannot serve the off-domain client this work exists for, and it is already available. *Reversible:* adding it later is one new value in an existing list of settings and breaks nothing.

### Where a server's certificate comes from

**Recommended: the computer's own certificate store, named by store location, store name, and either a thumbprint or a subject name. No certificate-file-and-password option.**

A certificate file with a password puts a private-key password into a machine-readable configuration file, which is the precise weakness `security-password-storage-design` is working to remove; adding a second instance of it in the same release would be indefensible. The store also has the operational properties a certificate needs and a file does not: the private key is protected by the computer, readability is grantable per account, and a renewal replaces the certificate without editing any Dataphor configuration if it is named by subject. Thumbprint is the unambiguous way to name one; subject name is offered as well because a thumbprint changes at every renewal and a site that renews annually would otherwise edit its instance list every year.

Proposed new instance settings. Attribute names in that file are all lower case, which is part of the file format:

| Setting | Default | What it sets |
|---|---|---|
| `securetransport` | `False` | Whether this instance serves its connections encrypted |
| `certificatestorelocation` | `LocalMachine` | `LocalMachine` or `CurrentUser` |
| `certificatestorename` | `My` | Which store inside that location |
| `certificatethumbprint` | empty | The certificate, named exactly |
| `certificatesubjectname` | empty | Used when no thumbprint is given: the newest valid certificate whose subject matches |

**`requiresecureconnection` keeps the meaning it has always had on paper, and that is what makes failing closed coherent.** `securetransport` says *serve encrypted*; `requiresecureconnection` says *do not serve at all unless the connection is encrypted*. So an instance list written today is unaffected — `securetransport` is absent, so False, so the instance behaves exactly as it does now — and the only existing configuration whose behaviour changes is one that already has `requiresecureconnection` set, which is the decision in *What the owner is being asked*.

Each of these refuses the start, naming what to do:

- **Nothing matched** the thumbprint or subject in that store.
- **Matched, but the private key cannot be read by the account the service runs as.** This is the common failure in practice, because the service runs as the computer and a certificate an administrator imported by hand has permissions that do not include it. The message must say so in those words and name the certificate, or every site will read it as "the certificate is missing".
- **Expired, or not valid yet** — named with its dates. Also: a warning in the log on every start inside the last thirty days of validity, which is the only notice an operator gets before an expiry takes the instance down.
- **More than one subject match** — take the one that expires latest among those currently valid, and log which, with its thumbprint. Refusing would be unhelpful during the overlap that every certificate renewal creates.

### Whether a client's identity is checked

**Recommended: no. The connection authenticates the server to the client and encrypts what crosses it; who is connecting stays the ordinary Dataphor login, unchanged.**

Requiring a certificate from the client is measured to work, but what it authenticates is a machine or a deployment, not a Dataphor user — and the product has nowhere to put that. Nothing in the two services or in the engine's session setup reads any identity off the connection. So requiring one would buy a deployment a second, parallel notion of identity that is mapped to nothing and whose only effect is to refuse connections, which a firewall does better and more visibly.

Feeding a connection-level identity into the Dataphor login is **integrated authentication** — a real capability, with its own surface in the catalog (an account marked as standing for a Windows principal, or for a certificate subject) and its own questions about what happens when the mapping is missing. **Parked as `feat-integrated-authentication`**, not folded in. Requiring a client certificate stays available to a site through the connection-settings extension points, which is where it is today.

One consequence worth stating in the documentation: this does not fix the stored-password weakness and is not fixed by it. What it does fix is the *wire* exposure that [Security Posture](../../docs/users-guide/security-posture.md) describes — the login, the statements and the rows crossing the network in the clear — and that is the amendment that page is owed.

### What an off-domain client does

**It connects, and that is the main reason the recommendation is certificates.** What it has to be told: the host and port as always, that the connection is encrypted, and — when the address it dials is not the name on the server's certificate — what that name is. The last of those is measured to be *required*, not optional: the client checks the server's name on every encrypted connection, and getting it wrong fails as a name mismatch rather than as a trust problem.

So the client needs one new per-connection setting beside the two it already has:

| Setting | Default | What it sets |
|---|---|---|
| `SecurityMode` | `Default` | `Default` and `None` connect unencrypted, as now; `Transport` connects encrypted |
| `ListenerSecurityMode` | `Default` | The same, for the instance-discovery connection |
| `ServerCertificateName` | empty | The name on the server's certificate, when it is not the host name dialled |

The client must also trust whoever issued the certificate. **Recommended: no product setting for that.** The client checks the certificate the way everything else on that computer does, and a site with its own certificate authority installs its root the way it does for every other program. A "do not check the certificate" setting would be the first thing every deployment switched on, and it is available through the extension points for whoever genuinely needs it.

**`Default` keeps meaning unencrypted.** The tempting alternative is to make it mean "encrypted if the server offers it", and it should be rejected: every alias in existence says `Default`, so that reading would make each one's protection depend on the server it happens to reach, with no way for a client to say *I require this* — which is the one thing a client-side setting is for. And it would hide the change rather than surfacing it: because an unprotected client cannot reach a protected server at all, a site that protects its server has to touch its clients regardless.

### Whether an instance that requires protection refuses to start

**Recommended: yes, where its own configuration asks for it.** An instance with `requiresecureconnection` set refuses to start unless an encrypted connection is actually in force — meaning `securetransport` is set and a certificate was found and is usable, **or** the site has supplied connection settings of its own, in which case the product does not judge (unchanged from today, and for the same reason).

The same rule in its other direction: an instance that sets `securetransport` and whose certificate cannot be loaded also refuses to start. Serving unprotected connections from a configuration that asked for encryption is exactly the silent downgrade this work exists to end. So there is one rule with one shape: **a configuration that asks for a protected connection and cannot get one does not serve.**

What it does to a deployment with the setting on by accident: **that instance stops starting.** Three things make that an acceptable risk rather than a surprise, and all three should land with it:

- Since `protocol-transport-security`, such an instance **already warns on every start**, naming the setting and both ways out — so the condition is visible for at least one release before anything refuses.
- The refusal names the setting, the file it is in, and the two ways out, in the same words as the warning.
- A migration-notes entry whose *Look for* cell is `requiresecureconnection`, `requiresecurelistenerconnection`, so that an upgrade checklist finds it by searching the instance list rather than by reading prose.

*Rejected:* keeping the warning. It is the right answer only while there is nothing to move to, which is what D17 said at the time and what this work changes. A setting named "require" that does not require is worse than no setting.

### The listener, which is a second connection with its own setting

The instance-discovery service — the thing that answers "which port is instance X on" — runs on its own port and its own host, and every surface has a separate setting for it.

**Recommended: it is protected by the same instance configuration, under its own requirement switch. `securetransport` protects both; `requiresecurelistenerconnection` keeps its own meaning. There is no second certificate setting — one computer's listener and its instances are the same computer, and one certificate names it.**

Because they are separate hosts and, after the first implement ticket, separate client-side settings objects, **all four combinations of protected and unprotected are supported**, and the client's two settings say which it expects. The thing that must not happen — a client that asked for a protected instance connection getting an unprotected one because it found the instance through an unprotected listener — cannot: the instance connection is refused by the channel if the server is unprotected, and by the client's own setting if the client is.

One real wrinkle, and the one place where failing closed is deliberately *not* applied. **There is one listener per computer, shared by every instance on it,** so whichever server starts first decides what it serves. On a computer where one instance requires a protected listener and another does not, an instance that requires one and finds the port already taken **warns rather than refuses**: it cannot know what the running listener is serving, and refusing to start the second instance on a computer would be a worse failure than the one it guards against. This carve-out should be stated in the operator's guide in those terms, because it is the one case where a "require" setting does not refuse.

### A link to another Dataphor server

The tags `UseSecureConnection` and `UseSecureListenerConnection` are metadata on a catalog object, written in a customer's shared library, read into the catalog and written back out by the D4 emitter.

**Recommended: they keep their meaning and start working, and exactly one tag is added — `ServerCertificateName`, for the far server's certificate name, for the same reason the client alias needs one. No thumbprint in a tag:** trust is a question about the certificate store of the computer the link runs from, not about the link, which is also why there is nothing else to put in the catalog.

Not process-wide. A link already carries host, instance and port as metadata, so its protection belongs in the same place; and a server that links to two servers, one protected and one not, is an ordinary arrangement that a single process-wide answer cannot express. This falls out of the first implement ticket for free rather than needing anything of its own: the code stops passing `None` in place of the link's tags, and the warning it writes today becomes a refusal of *that link's* remote session where the link asks for protection the configuration cannot build — not a refusal of the server.

### The shape of the settings, as a compatibility matter

Additive throughout. The three-valued security setting keeps its three values, and `Transport` starts meaning what it says. No existing instance attribute, client property or library tag changes meaning. Every new setting is absent-means-off. The only behaviour change to a configuration that exists today is the refusal above.

### What happens to the hooks

They keep working, and they keep **taking precedence**. Where a site has supplied its own connection settings on either half, the product builds no protection of its own, reads none of the new certificate settings for that purpose, says nothing about the channel, and does not apply the refusal. A site that replaced those settings did so because the product could not do what it needed, and an upgrade must not start second-guessing it.

`HasCustomBinding` afterwards is exactly what it is now — the test for "a site owns this channel, do not judge it" — and it gains one more reader, the refusal check. The documentation should say that a site which has its own settings and now wants the product's configuration instead should **remove its hook rather than combining the two**, because the product cannot know what a replaced set of connection settings protects. The measurement that the product's own implementation installs its certificate and its checking through the very same two seams is what makes mixing them incoherent rather than merely unsupported.

### What replaces the one shared settings object

**Keyed by the connection's security mode, not by its address.** `DataphorServiceUtility.GetBinding()` becomes a call that takes the mode, and the client keeps a small table from mode to settings object, each built once and held for the life of the process exactly as the single one is today. There are two reachable values, so at most two live objects.

Keyed rather than per-call for the measured reason above: the cache of open connection factories compares settings objects by identity, so a fresh object per call turns that cache off. Keyed on mode, every connection of the same mode shares one object and the cache behaves exactly as it does now. **The plan's phrase "per-endpoint" should therefore be read as "per security configuration"**: the address is already part of the connection-factory cache key and does not need to be part of the settings object.

The server's certificate name is *not* part of those settings — it goes on the address, which is already per connection. So `BuildEndpointIdentityCall` has to become per connection as well: it must receive the connection's `ServerCertificateName` rather than being a process-wide function of nothing. That is a change to a public extension point a site may have installed, so it owes a migration-notes entry and should keep a no-argument hook working where one is set.

What it costs: the client's settings builder gains a parameter and a table; three client classes gain a mode to pass through; the call that puts the hooks back clears the table instead of one field. The server side needs no cache at all — it already builds one settings object per host and deliberately memoizes nothing, with a note at the site saying to keep it that way.

## If we do nothing

4.0's answer stands, and it is a real answer: a site that needs an encrypted channel supplies its own connection settings through the two extension points, which is the only route there has ever been, and every surface of the product says so rather than pretending otherwise. The costs are that the product ships settings documented as doing nothing; that a deployment holding medical data cannot encrypt a connection without writing and maintaining C# in a host program of its own; and that the start-up warning and the client refusal become permanent features rather than a transitional state.

## How reversible each part is

- **The keyed connection settings** — internal, except that the two members involved are public and an extension may call them. Reversible as code; owes a migration note either way.
- **The instance settings and the certificate plumbing** — fully reversible. Absent means off and nothing existing reads differently.
- **The client settings and the library tag** — additive. `Transport` going from refused to working is the substance of the whole work item and is what is being approved; nothing written today is read differently afterwards.
- **Refusing to start** — **the least reversible.** It is a few lines of code, but a release that stopped a deployment's server from starting and a later release that let it start again would have cost that deployment a release cycle. This is the part to decide knowingly.

## The proposed split

Four implement tickets, chained with `prereq:`, each a single coherent change with its own failure mode. The piece that *finishes* the work item keeps the slug `security-transport`.

- **`security-transport-per-endpoint-binding`** (hard). The client's connection settings become keyed by security mode and the server-name hook becomes per connection. No new setting is honoured and no behaviour changes, so the existing suite is the regression test; the one new test is that two modes get two settings objects and that one mode always gets the same one, which is what the connection-factory cache depends on. Owes the migration-notes entry for the two public members.
- **`security-transport-instance-configuration`** (hard, prereq: the above). The new instance settings, resolving the certificate from the store, the four refusals, and the protected server-side connection settings: an instance that sets `securetransport` serves encrypted. Refusing on `requiresecureconnection` is *not* here — but an instance that sets `securetransport` and cannot load its certificate does refuse, because serving unprotected from that configuration is the defect. Owes `docs/users-guide/dataphor-service.md` and the deployment-and-hosting migration note.
- **`security-transport-client`** (hard, prereq: the above). `Transport` stops being refused and starts connecting; the `ServerCertificateName` setting on the alias and in the client library; the library's link tags start being honoured and gain their own `ServerCertificateName`. Also: when a connection that asked for protection fails, say in the message that the server may not be serving a protected connection — measured, the failure is otherwise a bare communication failure. Owes `docs/users-guide/aliases.md` and the client-and-protocol and D4-language migration notes.
- **`security-transport`** (medium, prereq: the above). Refusing to start, the listener carve-out, the amendment [docs/users-guide/security-posture.md](../../docs/users-guide/security-posture.md) is owed by its *Connections are not encrypted or authenticated at the transport level* section, the architecture page, and the plan's rows.

**A measured constraint for that last ticket:** `docs/architecture/hosting-protocol-discovery.md` is **1,453 words against the 1,500-word cap** (`python tools/docs-size-check/check_size.py`, 2026-12-02), so the architecture text for this work does not fit there. That ticket splits the page or opens `docs/architecture/transport-security.md`; it does not raise the cap.

Tests owed are named per ticket above. The project's rule is that a change to a subsystem's behaviour owes a characterization test, and the behaviour nobody would guess — and so the one most worth pinning — is the server-name check: a certificate whose name is not the address fails *even with certificate checking off*, and connects once the name is supplied. Certificate-store tests write to `CurrentUser` only, never to the computer's store, and remove what they wrote.

## Adjacent work parked, not folded in

- **`feat-integrated-authentication`** in `backlog/`: making the connection's own identity decide which Dataphor account is logged in. The reason it is separate is in *Whether a client's identity is checked*.
- An arm was appended to `backlog/feat-tool-cli-instance-commands`, which would want command-line verbs for the new instance settings.

## TODO

This ticket is a proposal, not work. Accept or edit the three decisions under *What the owner is being asked*, then cut the four implement tickets above.
