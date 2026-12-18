description: Let a Dataphor account be logged in by whoever the network connection already proved the person to be — their Windows account, say — instead of making them type a Dataphor password that the server stores in a form anyone holding the software can read.
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Server/Engine.cs, src/engine/DAE/SessionInfo.cs, src/engine/Server/Server/Server.cs, src/engine/DAE/Schema/Security.cs, src/protocol/Common/Contracts/DataphorServiceUtility.cs, src/engine/Server.Hosting/DataphorServiceHostHooks.cs
tradeoffs: It only helps a deployment whose clients and server share one Windows domain, it needs a new piece of per-account configuration in every catalog that uses it, and the password weakness it is meant to route around is being fixed directly by other work — so a maintainer may reasonably say the direct fix is enough.
----
## Where this comes from

Parked by `security-transport-design`, which deliberately did **not** fold it in; that design was signed off by the owner on 2026-12-17 and is being built as the `security-transport` chain in `tickets/implement/`. That design makes a connection encrypted and makes the server prove who it is to the client. What it leaves alone is *who is connecting*: that stays the ordinary Dataphor login against the server's own list of accounts and passwords, exactly as it is today.

The design measured that requiring a certificate from the client works, and recommended against offering it, for one reason: what a connection can prove is that a particular machine or deployment is at the other end, and the product has nowhere to put that fact. Nothing in the two network services or in the engine's session setup reads any identity off the connection. So a requirement like that would refuse connections and nothing else, which a firewall does more visibly.

Making that identity *mean* something is this ticket.

## What it would be

An account in a Dataphor catalog could be marked as standing for an outside identity — a Windows user or group, or the subject of a client certificate — rather than carrying a password of its own. A session established over a connection that proved such an identity would then be logged in as that account without a password being sent at all.

What a deployment gets:

- **No Dataphor password for those accounts.** The stored-password weakness that [Security Posture](../../docs/users-guide/security-posture.md) describes does not apply to an account that has no password to store.
- **One place to disable a person.** Disabling the Windows account disables their Dataphor access, which is what an administrator expects and today is two separate acts.
- **No password typed into a form.** For the Windows desktop client on a domain-joined machine, signing in becomes nothing the person does.

## The questions it has to answer, none of them settled here

- **What the mapping looks like in the catalog**, and therefore in a catalog rebuild script. That is a compatibility surface: rebuild scripts are how a deployment's state moves between machines, so whatever this adds has to be writable and readable by them.
- **What happens when the mapping is missing** — a connection arrives with a proven identity that no account claims. Refuse, or fall through to the ordinary password login? Both are defensible and they are different products.
- **Whether the two kinds of login can coexist on one instance.** They nearly have to, because the administrator account and the automated connections cannot all be domain accounts.
- **Whether a group can be mapped, not just a user**, which is what makes it administrable at all and also what makes "which rights does this session have" a question with more than one answer.
- **What it does for a client outside the domain**, which is the deployment shape `security-transport-design` chose certificates for. A certificate subject can be mapped the same way in principle, but a certificate identifies a machine or a deployment far more often than it identifies a person, so the same mapping may be the wrong idea there.
- **Where the identity is read.** The services and the engine's session establishment read nothing off the connection today, so this needs a path from the connection to the login that does not exist, on both halves of the protocol.

## Why it is parked rather than queued

It only helps where client and server share a Windows domain, which is a strictly smaller set of deployments than the encrypted connection `security-transport` serves; the weakness it routes around is being addressed head-on by `security-password-storage`, which has landed; and it adds a per-account configuration surface to every catalog that uses it. So the honest case for it is convenience and single-point-of-disablement, not security that nothing else can provide — worth doing, after the two designs it sits behind have landed and a deployment has asked for it.
