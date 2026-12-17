description: The plan says the installer should ask for an administrator password when a new Dataphor server is set up, but the installer never creates the thing that holds the password, and four of the five ways a server comes into existence do not involve the installer at all — so this needs a decision about which of them must demand a password and what happens when one is not given.
prereq: security-admin-password-warning
architecture: docs/modernization-plan.md#ws11-security
files: src/engine/DAE/Server/Engine.cs, src/engine/Server/Server/Server.cs, src/engine/Server.Hosting/DataphorServiceHost.cs, src/hosts/Cli/ServerCommands.cs, installer/msi/Service.wxs, src/windows/Dataphoria/Dataphoria.cs, tests/TestFixtures/HostedInstance.cs, docs/users-guide/security-posture.md
decision: Option A
----
**Blocked on:** an owner decision. The specification names a mechanism the architecture cannot deliver, and the question underneath it is a change to login behaviour. **Unblocked by** choosing one of the three options below (A is recommended) — after which this becomes an ordinary implement ticket.

## The specification, and why it does not fit

The plan's WS11 target says: "installer prompts for an administrator password for a new instance". The WS11 table's own row for this item says: "New instances require an administrator password; existing instances warned."

The warning half is not in question and is being built now, with no decision needed: `security-admin-password-warning` makes a network-reachable instance say, in its own log, every time it starts, that its `Admin` account has no password and how to set one. This ticket is only about the requiring half.

Two facts make the installer the wrong place for it.

**The installer never creates a catalog.** The MSI installs files and registers the Windows service. The `Admin` account is created inside the catalog, and the catalog is created the first time a server starts against an empty store — `Engine.InternalRegisterCoreSystemObjects`, reached only when `DetermineFirstRun` is true. That happens after the install has finished, under the service's account, possibly days later. For the installer to set the password it would have to hand a secret forward to a process that does not exist yet, which means inventing a place to keep it: either plaintext in the machine's instance list (a public, world-readable XML file — trading one weak default for another) or a protected one-shot file, which needs a custom action and so a managed custom-action project this repository does not have.

**An instance is created five ways, and only one of them is the installer.** Measured in the current tree: the Windows service's first start adds an unknown instance to the machine's list with `ServerConfiguration.DefaultInstance` and then creates its catalog; `dataphor server install` plus a service start does the same; `dataphor server run --instance <name>` does it in-process; the tray Service Configuration Utility writes entries; and Dataphoria creates `LocalInstance` on port 8062 whenever it finds the list empty. On top of that, the in-process test harness and every server fixture create a catalog each time they run, and a custom host application can create one through `DataphorServiceHost` with no Dataphor-supplied program involved at all. An installer prompt covers one path in five and none of the automated ones.

So "new instances require an administrator password" can only be made true at the point every one of those paths passes through — first run inside the engine — and the moment it is made true there, it has to answer what happens to the paths that cannot prompt anybody. That is the decision.

## The three options

### Option A — recommended: the server requires it, with one explicit, documented way to say "no password"

First run of a server that is **not** an in-process engine takes an administrator password from its start-up configuration and, if none is supplied, creates the catalog with a blank `Admin` password **and** writes the warning `security-admin-password-warning` adds. In other words: nothing is refused, but every program that creates an instance for a person gains a way to supply the password, and every program that creates one unattended keeps working unchanged.

Concretely, what each path would do:

| Path | Behaviour under A |
|---|---|
| `dataphor server run`, and a new `dataphor server set-admin-password` verb | Prompts on a terminal when creating a new instance; `--admin-password` and `--no-admin-password` for scripts |
| Windows service first start | Cannot prompt; creates blank and warns, as today |
| MSI | Does not prompt; its exit material and `docs/users-guide/dataphor-service.md` say to run the new CLI verb |
| Service Configuration Utility, Dataphoria `LocalInstance` | Offers the field when it creates an instance |
| Test harness, fixtures, custom hosts | Unchanged: in-process engines and anything that supplies nothing get a blank password and no prompt |

**Why this is the recommendation.** It needs no new file format, no secret written to disk between install and first start, and no custom action. It changes no login behaviour, so no existing application, script or deployment breaks. It puts the requirement where all five paths actually meet. And it is honest about what it does not achieve: an unattended install still produces a blank-password administrator, and the thing that stops that being invisible is the warning, not a refusal.

### Option B — the specification read literally: the installer prompts

The MSI gains a password dialog and a custom action that writes the value, protected to the machine, into a one-shot file in the new instance's directory; first run reads it, sets the `Admin` password and deletes it.

Rejected as the recommendation because: it needs a managed custom-action project that does not exist here and is awkward to build for .NET 10; it puts a recoverable secret on disk for the window between install and first start; and it still covers only the one path, leaving the other four to Option A's mechanism anyway. It is worth doing *only* if the owner wants the installed-by-MSI case specifically to be unable to produce a blank administrator — in which case it is Option A plus this, not instead of it.

### Option C — fail closed: refuse the login, not just the creation

As Option A, plus: a server with a blank `Admin` password refuses an `Admin` login that arrives over the network, while still allowing one in-process.

Rejected as the recommendation because it is a change to login behaviour on a compatibility surface, and the first thing it breaks is this product's own tools: Dataphoria's default connection to a freshly created `LocalInstance` logs in as `Admin` with a blank password, and so does `dataphor` with no credentials given. An existing deployment that has never set an administrator password — which, on the evidence of the default, is the expected state — would stop being reachable on upgrade with no action by the operator. If the owner wants this, it belongs in a release that announces it, with a migration note and an instance setting to opt out, and it should be its own ticket rather than a rider on this one.

## What happens if we do nothing

The `Admin` account keeps being created with no password, and the only thing standing between a reachable instance and an unauthenticated full-rights login stays the operator noticing. After `security-admin-password-warning` lands, that at least becomes a warning in the instance's own log on every start, so "we did nothing" is not silent any more — which is exactly why that half was separated out and is not waiting on this decision.

## How reversible the call is

**Option A is cheap to reverse and cheap to extend.** It adds CLI options and a start-up value; nothing is written to disk in a new format, and no login behaviour changes, so backing it out or later adding B or C on top of it costs nothing already shipped.

**Option B is not easily reversed**: a one-shot secret file is a new on-disk artifact for deployments to know about, and a custom action is a new piece of installer machinery to maintain.

**Option C is the one to be sure about.** Once a release refuses blank-password administrator logins, every site that had one has to act before it can connect, and an upgrade cannot undo that for them.

## Proposed text for the plan, if Option A is accepted

Replace the WS11 target clause "installer prompts for an administrator password for a new instance" with:

> every program that creates an instance for a person offers to set an administrator password as it creates it, and a hosted instance whose administrator password is empty warns in its own log at every start, naming the remedy; an instance created unattended is not refused, because the paths that create one cannot prompt anybody

and the `security-admin-default` row's scope with:

> First run of a server that is not an in-process engine takes an administrator password from its start-up configuration; `dataphor server` prompts for one when it creates a new instance and takes `--admin-password` / `--no-admin-password` for scripts; the Service Configuration Utility and Dataphoria offer the field; a new `dataphor server set-admin-password` verb sets one on an existing instance. No login behaviour changes.

## What to do once a decision lands

Move this file to `tickets/implement/`, keeping the slug, and rewrite the body as the chosen option's implementation, with its own edge cases. The ones already known and worth carrying over whichever option is chosen: a password must never be echoed or logged (the warning this builds on names the account, never a password); `--admin-password` on a command line is visible in process listings, so the prompt is the documented route and the switch the scripted compromise; the in-process engine and every fixture must stay on today's behaviour exactly; and `Engine.ConnectAs` recovers a user's plaintext password from the catalog to run a library upgrade as the library's owner, so anything that changes how an administrator password is stored has to be sequenced against `security-password-storage-design` rather than guessed at here.

One documentation obligation is already known: [docs/users-guide/security-posture.md](../../docs/users-guide/security-posture.md) has a *The built-in `Admin` account is created with no password* section stating the 4.0 behaviour, which ends by saying that whether a new instance must have one is an open question for a later release. Whichever option is chosen, that section owes an amendment in the same commit.
