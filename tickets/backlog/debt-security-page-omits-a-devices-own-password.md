description: The security chapter lists every place a Dataphor server keeps a password that someone could read, but it leaves out one — the password a server uses to log in to a back-end database is written in plain text in the setup script of the library that defines that database, where anyone who can read the library's files can see it.
architecture: docs/modernization-plan.md#ws11-security
files: docs/users-guide/security-posture.md
severity: cosmetic
likelihood: normal-use
tradeoffs: The page already tells an administrator to treat the catalog store and every rebuild script as holding every credential on the instance, so someone following its advice is already protecting the right things; this adds a place to look rather than a new thing to do, and the page is near the point where adding a paragraph means weighing what to cut.
----
## What the page leaves out

[docs/users-guide/security-posture.md](../../docs/users-guide/security-posture.md), section *Stored passwords are recoverable by anyone who has the product*, lists what an instance holds and where: the accounts' own passwords, the credentials it uses to log in to a back-end database on an account's behalf, the credentials it uses to log in to another Dataphor server, and the fact that a rebuild script carries all three in the same recoverable form.

There is a fourth, and it is the only one that is plain text everywhere rather than recoverable. A *device* — the product's name for a connection to a back-end database — can carry credentials of its own, used when no per-account ones are configured. Unlike the other three, those are not kept in the server's own bookkeeping at all: they are part of the text of the statement that defined the device, which is ordinarily a line in the setup script of the library that ships the device. So the password sits in a file in that library's folder, readable by anyone who can read the installed product's library directory, and it is copied verbatim into a rebuild script. The server encrypts it only while it is held in memory, which protects nothing that matters.

Found while reading every password path for the password-storage design pass ([tickets/blocked/65-security-password-storage-design.md](../blocked/65-security-password-storage-design.md), 2026-12-02), which records the mechanism. It is not a new exposure and nothing about it is changing — it is a gap in the page that exists to list exactly this kind of thing.

## What the page should say

A sentence or two in that section, in the same shape as the paragraphs beside it: where such a password lives, who can read it, that it reaches a rebuild script as written, and that encrypting it in memory does not change any of that. And one line in the section's **What to do**: the library directory of an installed product holds back-end credentials for any device defined with its own, so it belongs in the same list of things to restrict as the instance directory — and prefer per-account device credentials, which are at least kept in the bookkeeping rather than in a file.

Check the word count before adding: the page was 2,462 words on 2026-12-02 and there is no cap on a User's Guide page, but three other work items each owe the same section a paragraph when they land, and the section is already the longest on the page.
