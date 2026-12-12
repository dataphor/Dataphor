# Security Posture

## Summary

What a Dataphor Server does and does not protect — where its trust boundaries are, what release 4.0 leaves open, what an administrator can do about each, and what the product leaves to the environment around it. It is the chapter to read when deciding what kind of data an instance may hold.

The right system itself — users, rights, roles, ownership — is [Security](security.md), and the shape of the processes and the protocol is [Architectural Overview](architectural-overview.md); this chapter links to both rather than repeating them. (The repository also carries a developer-facing account of the same shape in `docs/architecture.md`.) Every statement here describes release 4.0 as it ships, measured against it. Three of the weaknesses below are the subject of work for a later release; each says so, and none of them promises a date.

## Where the boundaries are

**What authenticates.** A user ID and a password, checked against the users the instance's own catalog holds: the server resolves the user, compares the stored password, and refuses a mismatch with *Invalid password*. There is no other credential — not the Windows account of the person connecting, not a certificate, not a token — and both of an instance's service endpoints, the main protocol and the native call-level interface, take credentials the same way.

**What does not authenticate.** The *listener*, the service that answers "which instances are on this machine, and at what address", takes no credentials at all: anything that can reach the listener port (8060 by default) can list the instance names on the machine and get the address of each. It discloses names and addresses only, and every instance it points at still has to be logged in to. Neither does the transport, in either direction — see the first weakness below.

**What runs with whose rights.** All D4 runs inside the server process, under the account the server runs as, against the server's own file system: an operator that writes a file writes it where the *server* is, not where the client is. [`System.Platform`](../reference/libraries/System.Platform.md) says that of itself, and it is true of every library, the ones an application brings with it included. A device reaches its back end as the *device user* mapped for the connecting user, or as the device itself where none is mapped, or — where the device has no credentials either — with the connecting user's own Dataphor user ID and password. Inside the server process there is no second sandbox: what keeps an ordinary account away from the machine is the right system and nothing else.

**What is above the right system.** Two accounts: `System`, which only the server itself can log in as, and `Admin`, the built-in administrator. No right can be revoked from either — a right check answers *granted* for both whatever the grants say — so guarding access to `Admin` matters more than any individual grant does.

## What is not protected, as of 4.0

### Connections are not encrypted or authenticated at the transport level

This is settled and on the record. The product has settings that *ask* for a secured connection — a client alias's security modes, an instance's `requiresecureconnection` and `requiresecurelistenerconnection`, a D4 server link's `UseSecureConnection` tags — and none of them has ever reached a connection. What 4.0 changed is that a request for one is reported rather than ignored: a client asking for transport security is refused with a message naming the setting, and an instance or a server link asking for one connects unsecured and the server warns in its log. Both are described under [the instance settings](dataphor-service.md#the-settings) and [Out-of-process aliases](aliases.md#out-of-process-aliases).

So everything a session carries crosses the network unprotected — the statements sent, the rows returned, and the login. The password is not sent as plain text, but it is sent encrypted with the key described in the next section, the same key in every copy of the product, so treat it as readable by anyone who can read the traffic. Nothing checks that the server a client reached is the server it meant to reach.

**What to do.** Protect the channel outside Dataphor — a network segment you trust, a virtual private network, an encrypted tunnel — or have both halves hosted by programs of your own that supply a connection with transport security of their own: `DataphorServiceUtility.BuildBindingCall` on the client side, `DataphorServiceHostHooks.BuildBindingCall` on the server side. Those hooks are the only way to encrypt a Dataphor connection in this release; transport security as a capability of the product is being designed separately and is not part of 4.0.

### Stored passwords are recoverable by anyone who has the product

Every password an instance stores — the users' own, and the device-user and server-link passwords with which the server logs in to a back end — is encrypted with a single key compiled into the product, the same key in every copy of it. So the encryption protects a catalog against somebody who has the catalog and not the product, and against nothing else. Because the key is fixed, a given password also has the same stored form on every installation, and that stored form is accepted as a credential exactly as stored: it is the password, not a protected version of it.

Two things limit how far that reaches. No catalog table exposes a stored password — `System.Users` carries an ID and a name, `System.DeviceUsers` no password column — and the operators that script a server's state are granted to no role, so an ordinary account cannot reach one through D4; and reading them directly means reading the catalog store itself, by default the `DAECatalog.sqlite` file in the `Catalog` folder of the instance directory, otherwise the database named in the instance's `catalogstoreconnectionstring`.

**A catalog rebuild script carries them too.** Rebuilding a catalog from a script is how an instance's state is moved rather than migrated, and the scripts that do it carry the passwords in the same stored form. A script of a server's state carries each account's password and each device user's, as `CreateUserWithEncryptedPassword`, `SetEncryptedPassword` and `CreateDeviceUserWithEncryptedPassword` statements (measured 2026-12-02); a script of the catalog carries each server-link user's, as `CreateServerLinkUserWithEncryptedPassword`. Only an administrator can produce either, but each is an ordinary text file once produced, and it is the copy most likely to end up in source control or on a share.

**A device's own password is not in the catalog at all.** A device can carry credentials of its own, used to reach its back end for any account that has no device user mapped. Those are not kept in the instance's bookkeeping with the others: the password is part of the text of the statement that defined the device, which is ordinarily a line in the registration script in that library's folder — so it sits in a file under the instance's library directory, readable in the clear by anyone who can read that folder, and an administrator who sets it instead as a device setting in the instance's configuration file has put it in the clear there. A script of the server's state repeats each device's settings exactly as the statement that defined it gave them, so a rebuild script carries such a password as written (read from the 4.0 sources 2026-12-12). The server encrypts it once it is in memory, which changes nothing about either file.

**Passwords are also matched without regard to case.** One stored as `MixedCase` is accepted when typed `MIXEDCASE` (measured 2026-12-01 against a server started from the 4.0 sources), so a mixed-case password is no stronger than its lower-case form and length is the only thing that makes a Dataphor password hard to guess.

**The server's own string encryption protects nothing from an account that can log in.** The D4 operators `EncryptString` and `DecryptString` use a second key of the same kind, built into the product in the same place, and `DecryptString` is granted to the role every account joins as it is created — so any logged-in account can decrypt whatever `EncryptString` produced (measured 2026-12-02). An application that keeps a value through that pair is hiding it from a reader of the store underneath, not from the instance's own users.

**What to do.** Treat the catalog store, and every backup and copy of it, as holding the password of every account on the instance and the credentials of every back end it federates, and restrict the instance directory accordingly; treat a catalog rebuild script the same way, and keep one out of a repository or share that more people can read than administer the instance. Do not give a Dataphor account or a device user a password that is used elsewhere, and do not rely on `EncryptString` to keep a value from the instance's own accounts. Restrict the library directory the same way where any device there is defined with credentials of its own — a registration script is an ordinary text file and holds them in the clear. Prefer giving each account a device user of its own, which at least keeps the back-end password in the catalog rather than in a file an application's deployment copies around. How passwords are stored is being redesigned separately and is unchanged in 4.0.

### The built-in `Admin` account is created with no password

When an instance's catalog is first created, `Admin` is created with an empty password — and no right can be revoked from `Admin`. An instance nobody has given it a password therefore accepts a full-rights login from anyone who can reach its port. Nothing is refused in the meantime: a blank-password `Admin` login keeps working exactly as it did, deliberately, so that no upgrade takes a running instance down over this.

A server put on the network says so. An instance whose `Admin` account still has no password writes a warning to its own log every time it starts, naming the account and both ways to set a password; see [the instance settings](dataphor-service.md#the-settings). Once the account has one, the warning stops at the next start.

**What to do.** Set it on every instance, before the instance holds anything worth protecting: execute `SetPassword('Admin', '<the password>')` against it, or edit the `Admin` user in Dataphoria's [Manage Users](dataphoria-security.md#users) form. Whether a *new* instance should be required to have one is an open question for a later release.

### Default rights are not uniform across the shipped libraries

The shipped libraries do not agree on how open to be, and the asymmetry runs the way one would not guess. The file, drive and child-process surface — all of `System.Platform`, process execution with a user name and password included — is granted to a role that nothing in the product ever puts an account in, so it is **closed** to every ordinary account until an administrator opens it. The outbound-network surface — `System.Internet`'s mail, HTTP and FTP operators — is granted to the role every account joins as it is created, so it is **open** to every account. Neither was changed: a shipped library's grants are replayed by catalog rebuild and library upgrade, so revoking one would stop an application that uses the operator today with no warning an administrator could act on.

The measurement behind that, and how to ask a server what one account can actually do, are in [Who a grant to a role reaches](security.md#who-a-grant-to-a-role-reaches) and [Default rights in the libraries that reach outside the server](security.md#default-rights-in-the-libraries-that-reach-outside-the-server); each library's reference page carries its own table ([System.Platform](../reference/libraries/System.Platform.md#default-rights), [System.Internet](../reference/libraries/System.Internet.md#default-rights), [System.Integration](../reference/libraries/System.Integration.md#default-rights)).

**What to do.** Decide these grants rather than inherit them: revoke the network ones where the accounts on an instance have no business sending mail or making the server fetch a URL, once you have established what uses them, and put in `System.Platform.PlatformUser` only the accounts that need the file and process library.

### Two statements that were open to every account

`create server`, which defines a link to another Dataphor server, and `create right` are checked against the rights `System.CreateServer` and `System.CreateRight`. Until this release no catalog contained either — and a right that is not in the catalog is treated as granted — so both statements were open to every account with no right object to revoke. A new catalog now creates both rights and grants both to `System.User`, the role every account is in. **They are therefore still open to every account by default**, deliberately, so that nothing an application does today stops working; what has changed is that an administrator can now take either away. `System.CreateServer` is the one that reaches the network: an account that can define a server link can make the server open an outbound connection to a host and port of its choosing.

A catalog created before this release has neither right, and nothing on a later start adds them, so both statements are still unclosable on an upgraded instance until an administrator creates the two rights by hand. [The two rights that used to be missing](security.md#the-two-rights-that-used-to-be-missing) carries the measurement and both scripts.

**What to do.** Revoke `System.CreateServer` from `System.User` where an ordinary account must not be able to define a server link, and `System.CreateRight` where it must not be able to define a right — after establishing what revoking each would stop, since every account has both today. On a catalog created before this release, create the two rights first.

## What an administrator can do today

- **Set an administrator password** on every instance, and read the instance's log at start-up, which says so while one is missing.
- **Restrict the instance directory, the catalog store, their backups and any catalog rebuild script** to the account the server runs as and the people who administer the instance, and the library directory with them. They hold recoverable passwords, and a registration script that defines a device with credentials of its own holds that one in the clear.
- **Give each person an account of their own** rather than sharing one, so that rights, ownership and the server's logs can tell people apart.
- **Decide the grants.** Do not leave `System.Internet`'s network operators open to every account if nothing uses them, and do not put an account in `System.Platform.PlatformUser`, `Security.SecurityUser` or `System.CatalogUser` without deciding to.
- **Leave `System.HostImplementation` granted to nobody,** as it is on a catalog as shipped. It is what keeps an ordinary account from reaching a class a library's assembly registers but no shipped operator exposes.
- **Put the server on a network segment you trust,** or supply your own secured connection. Expose neither an instance's port nor the listener port to a network you do not trust.
- **Choose long passwords.** Case does not count towards one.
- **Revoke `System.CreateServer` from `System.User`** where an ordinary account must not be able to define a server link — it is granted to every account on a new catalog, so that nothing an application does today stops working, and a catalog created before this release needs the right created by hand before there is anything to revoke.

## What is out of scope for the product

- **Operating-system account security.** The account the server runs as is the account every library's file and process operators run as, and the server does not reduce its own privileges; give it no more than the instance needs.
- **The back-end databases a device federates.** Each has its own account model and its own credentials, which Dataphor keeps as device users; a right in Dataphor is not a permission in SQL Server or PostgreSQL. Whether a device's or the catalog store's own connection is encrypted is that back end's setting, given in the device's connection parameters or the catalog store's connection string — see [Dataphor Service](dataphor-service.md).
- **Physical and backup security**, which is where the catalog store's contents actually land.
- **The security of application D4 code.** An application's own libraries run inside the server with the same reach the shipped ones have: they can define rights and grant them, read and write the server's file system where the grants allow it, and reach the network. Installing a library is installing code on the server, not loading data into it.
