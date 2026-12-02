description: Design how a Dataphor client and server should be able to talk over an encrypted, authenticated network connection — the product has settings that ask for one but has never had anything that provides it, so the whole capability has to be designed before any of it can be built.
architecture: docs/modernization-plan.md#ws11-security
files: src/protocol/Common/Contracts/DataphorServiceUtility.cs, src/engine/Server.Hosting/DataphorServiceHostBinding.cs, src/engine/Server.Hosting/DataphorServiceHostHooks.cs, src/engine/Server.Hosting/DataphorServiceHost.cs, src/engine/Server.Hosting/ListenerServiceHost.cs, src/protocol/Client/Client/ClientServer.cs, src/protocol/NativeCLI/NativeCLI.cs, src/engine/Server/Server/ServerConfiguration.cs, src/engine/DAE/Schema/ServerLink.cs, tests/DAE.Server.Tests/ConnectionSecurityModeTest.cs, tests/DAE.Server.Tests/HostBindingHookTest.cs, tests/DAE.Server.Tests/CoreWcfProtocolTest.cs
difficulty: hard
----
**This is a design pass, and it ends in `blocked/` with the design as the proposal for owner sign-off** — which is what decision **D17** in the plan hands to this item, naming the five questions it has to answer. Once signed off, the implementation is filed as `security-transport`.

Its prerequisite, `protocol-transport-security`, has landed. Read `tickets/complete/protocol-transport-security.md` before anything else: it is the measured account of what the vocabulary is, what each surface does with it today and why nothing was invented there.

## Where this starts from

4.0 provides no transport security, deliberately and on the record (decision **D17**). The product offers three ways to ask for a secured connection, none of which has ever reached a binding, and as of `protocol-transport-security` each one gives the strongest honest answer available at its own surface rather than silently ignoring the request:

| Surface | Setting | What it does today |
|---|---|---|
| A client connection — a connection alias, or an extension building `ClientServer` / `NativeCLIClient` | `SecurityMode`, `ListenerSecurityMode` | **Refused** with a `NotSupportedException` naming the setting and both remedies, before any unsecured call is made |
| A hosted instance | `requiresecureconnection`, `requiresecurelistenerconnection` | **Warned** once in the instance's own log as it starts; the server starts anyway |
| A D4 server link | the tags `UseSecureConnection`, `UseSecureListenerConnection` | **Warned** once in the server's log per remote session; the link connects unsecured |

Each of those responses goes quiet where a site has replaced the relevant binding hook, because the product must not report a channel it did not build.

So the vocabulary already exists on three compatibility surfaces — two file formats, a public C# API and two D4 metadata tags — and it was kept rather than removed precisely so that this work can give it a meaning instead of inventing it again. What does not exist is anything to configure a secured binding *from*: there is no certificate setting, no credential-type setting, no store location, nothing. That is what this design adds.

## What the current binding is

One `CustomBinding` of two elements, declared twice because the two stacks have unrelated `Binding` types: `DataphorServiceUtility.DefaultBuildBinding` on the client and `DataphorServiceHostBinding.Build` on the host. A `BinaryMessageEncodingBindingElement` and a `TcpTransportBindingElement`, with the message-size quotas and infinite send/receive time-outs; no security binding element on either side, which is what "no transport security" means concretely. `CoreWcfProtocolTest.TestHostBindingMatchesTheClientBinding` holds the two copies to each other, and that test is the thing that keeps them from drifting — any design here has to keep it meaningful.

The hooks a site uses today, and the seams this design will be built on:

- Client: `DataphorServiceUtility.BuildBindingCall` (the binding), `BuildEndpointIdentityCall` (an `EndpointIdentity` for the endpoint, defaulting to none — so the seam for *checking the server's identity* already exists), `ServiceEndpointHook` (a last look at each endpoint), and `HasCustomBinding`.
- Host: `DataphorServiceHostHooks.BuildBindingCall` (the binding both hosts serve on), `ServiceBuilderHook` (a last look at each host's CoreWCF service builder, **which is where a server certificate's credentials are installed** — measured, not inferred), and `HasCustomBinding`.
- `RevertHooksToDefault` on both, and on the client it now also clears the memoized binding.

**The memoization is the architectural obstacle, and the plan already names it:** the binding "stops being one process-wide singleton and becomes per-endpoint on both sides". `DataphorServiceUtility.GetBinding()` memoizes one `Binding` for the life of the process, so today every client connection in a process shares one binding and therefore one security configuration. The moment security is a per-alias setting, a process that holds a secured connection to one instance and an unsecured one to another needs two bindings, and the client's memo has to go or become keyed. The same question applies on the host: each host builds one binding and uses it for all of its endpoints. Settling this is probably the single largest piece of the implementation and it should be sized as its own ticket.

## The five questions D17 hands over

Each needs a recommendation with its reasoning, not a menu:

- **Which credential type.** The two that a NetTCP-shaped binding supports are Windows (negotiated, i.e. a `WindowsStreamSecurityBindingElement`) and certificate-based TLS (an `SslStreamSecurityBindingElement` with a server certificate). Windows needs nothing configured and works only where both ends share a domain or a trust; TLS works anywhere and needs a certificate story. Recommend one as the default and say whether the other is also supported or deliberately not — supporting both doubles the settings and the test matrix, and "both" should be argued for, not assumed.
- **Where a server's certificate comes from.** A certificate store location plus a thumbprint or subject name, read from the instance configuration (`ServerConfiguration`, which is the file `host-instance-configuration` documents and whose serialized attribute names are a file format), or a file plus a password, which puts a secret back in a machine-readable file and runs into the same problem `security-password-storage-design` is working on. State what happens when the certificate is missing, expired, or not readable by the service account — that last one is the common failure in practice, because the service runs as LocalSystem.
- **Whether a client's identity is checked.** Mutual authentication, in other words: does the server require a client certificate or a Windows identity, and what does it do with it — is it only a channel-level check, or does it feed the login the server already does against its own `Users` table? This is where transport security meets the product's own authentication model, and the honest answer may be "channel only, the catalog login is unchanged", which is a smaller and safer change. If it feeds the login, that is a second capability (integrated authentication) and should be split out rather than smuggled in.
- **What an off-domain client does.** The question that decides the previous three in practice. If Windows credentials are the default, an off-domain client cannot connect securely at all; if TLS is, it can, provided it trusts the server's certificate. Say what the supported configuration is for a client outside the server's domain, including what it has to be told about the server's identity (this is what `BuildEndpointIdentityCall` exists for).
- **Fail-closed.** Whether an instance whose configuration requires a secured connection, and which cannot build one, refuses to start. D17 says fail-closed "goes with" this work. Today it warns and starts. Recommend the behaviour and state what it does to a deployment that has the setting on by accident — it currently has no effect, so turning it into a refusal will stop some instance somewhere from starting, and that is a thing the owner should decide knowingly.

## Further questions the code forces, which D17 does not list

- **The listener is a second channel with its own setting.** `ListenerServiceHost` serves instance discovery on its own port (8060 by default), and the vocabulary has a separate mode for it on every surface. Decide whether it is secured by the same configuration, by its own, or not at all — and what a client does when the listener is unsecured but the instance it discovers is secured, which is the mixed case a real deployment will hit first.
- **A D4 server link's tags are the one surface with no configuration behind it.** `UseSecureConnection` and `UseSecureListenerConnection` are metadata tags on a catalog object, read by `Schema.ServerLink`, round-tripped through the catalog and the D4 emitter. A link that asks for a secured connection to another Dataphor server needs to know *that* server's identity, and a metadata tag is a poor place for a thumbprint. Decide where a link's security configuration comes from, and say explicitly if the answer is that a server link can only use whatever the client half is configured with process-wide.
- **The shape of the settings is a compatibility decision in itself.** `ServerConfiguration`'s serialized attribute names are a file format; the `ConnectionSecurityMode` enumeration (`Default`, `None`, `Transport`) is a public type a custom extension sets; the tag names are in customers' D4. Adding settings is safe; changing the meaning of `Transport` from "refused" to "works" is the change this whole item is, and the design should say what `Default` means afterwards — today it means unsecured, and a reader may reasonably expect it to start meaning "secured if configured".
- **What happens to the hooks.** A site that supplies its own binding today is the only kind of deployment that has ever had a secured channel, and both halves currently go quiet for it. After this lands, the hooks must keep working and must keep taking precedence over the product's own configuration — a site that replaced the binding did so because the product could not do what it needed, and an upgrade must not start second-guessing it. Say so in the design, and say what `HasCustomBinding` is for afterwards.
- **Documentation and migration notes owed.** `docs/users-guide/dataphor-service.md` (the operator's view of the instance settings), `docs/users-guide/aliases.md` (the client's), `docs/architecture.md` and the architecture page that owns hosting, the posture page `security-threat-model-doc` adds, and entries under `docs/migration-notes/` per surface — `protocol-transport-security` filed five, which is the model for which page each belongs on and what its `Look for` cell names.

## What the proposal must carry into `blocked/`

The recommended design as text the owner can accept or edit; the alternatives rejected and why; what happens if we do nothing (4.0's answer stands: a site that needs an encrypted channel supplies its own binding, which is the only route there has ever been, and the product says so at every surface); and how reversible each part is. Fail-closed is the least reversible piece, because it stops an existing instance from starting; a new optional setting that is off by default is the most.

Propose the split into implement tickets too — at minimum the per-endpoint binding (removing the process-wide memo on both sides), the configuration and certificate plumbing, and fail-closed are three changes with three different failure modes. The piece that *finishes* the work item keeps the slug `security-transport`.

## TODO

- Read `tickets/complete/protocol-transport-security.md` and decision **D17** in full. Do not re-open what they settled: this ticket designs the capability, it does not revisit whether 4.0 should have shipped one.
- Read both halves of the binding (`DataphorServiceUtility.DefaultBuildBinding`, `DataphorServiceHostBinding.Build`), both hook classes, and `CoreWcfProtocolTest.TestHostBindingMatchesTheClientBinding`, and write down exactly what a secured binding would have to add on each side.
- Establish what CoreWCF 1.9.x actually supports for a NetTCP-shaped transport on .NET 10 — which stream-security binding elements exist, how a server certificate is installed through `IServiceBuilder`, and what the client's `System.ServiceModel.NetTcp` 10.1.0 half can negotiate with it. Measure it with a small proof if the documentation is not decisive; `protocol-corewcf-proof` is the precedent for how that was done before, and the measurement is what makes the recommendation worth signing.
- Settle the memoization question: what keys a client binding, what a process holding connections of differing security does, and what that costs.
- Answer D17's five questions and the further ones above, each with its reasoning.
- Propose the implement split, the `prereq:` chain, and which piece keeps the slug.
- Write the result as `tickets/blocked/security-transport-design.md` — recommendation as proposed text, rejected alternatives, do-nothing, reversibility — and delete this file, keeping every anchor field.
- Park adjacent work in `backlog/` with a `feat-` or `debt-` prefix rather than growing the design. Integrated authentication (feeding a channel-level client identity into the catalog login) is the likeliest candidate and should be parked rather than folded in.
