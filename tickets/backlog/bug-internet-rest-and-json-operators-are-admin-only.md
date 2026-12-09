description: The internet library's web-request and JSON features can only be used by an administrator; an ordinary user is refused permission, because the people who added those features never granted the rights to use them the way the rest of the library does.
prereq: bug-system-internet-registration-needs-frontend
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/System.Internet/Documents/Register.d4
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: Granting rights to the built-in user role widens what every non-administrator account can do, so a deployment that has been running with these features administrator-only since 3.1 would see its own access surface change on an upgrade with no action of its own; a maintainer may well prefer that the deployment grant them deliberately.
----
## What happens

Twenty-two objects of the `System.Internet` library have no `grant usage ... to role User`, so an account that is not an administrator cannot use them at all. Every other object in that library grants. Verified on 2026-12-09 against the debug layout, from an ordinary account created with `CreateUser` and entered with `ExecuteAs`:

```
Runtime error: User "u1" does not have access to right "System.Internet.Dynamic0000002860Execute".
Runtime error: User "u1" does not have access to right "System.Internet.Get0000002837Execute".
```

The first is `Dynamic('{"a":5}')`, the JSON value selector. The second is `Get('NoSuchTable')`, the REST read operator - it is refused before any network request is attempted, so the right is checked at plan time and nothing leaves the machine.

## The twenty-two

Counted by reading the library's two scripts: of 41 created objects in `Documents/Register.d4`, 6 have no grant, and of 16 in `Documents/Dynamic.d4`, none do.

- From `Register.d4`, the REST block at the end of the file: `GetByKey(Name, String)`, `Get(Name)`, `Post(Name, row)`, `Put(Name, String, row)`, `Patch(Name, String, row)`, `Delete(Name, String)`.
- From `Dynamic.d4`, the whole file: the `Dynamic` type itself and its fifteen operators - `iEqual`, the `Dynamic(String)` selector, `Get`, `GetType`, `Set`, `ToList`, `ToBoolean`, `ToByte`, `ToShort`, `ToInteger`, `ToLong`, `ToDecimal`, `ToString`, `ToTimeSpan`, `ToDateTime`.

After `bug-system-internet-registration-needs-frontend` lands, both blocks live in `Documents/Register.d4` and `Dynamic.d4` is gone - hence the `prereq`. That ticket deliberately leaves the grants alone, because it is a text move that has to leave the catalog identical.

## What is unsettled

Whether these should be granted to role `User` at all. The argument for: every sibling in the same library does, including `SendEmail` and the FTP operators, which reach the network just as the REST operators do; the omission reads as something the FHIR-era additions simply never got, not as a decision. The argument against: a deployment upgrading from 3.1 would find its non-administrator accounts able to make arbitrary web requests and read JSON where before they could not, and nothing in the deployment asked for that.

The right to *use* these operators is not by itself a right to reach any particular address. Each REST operator takes a table name, resolves it to a table variable in the catalog (`RESTUtilities.ResolveTableVarName` in `libraries/System.Internet/Source/RESTNodes.cs`) and then evaluates a plain D4 statement against it on the same program - so what a user can read or write is bounded by the table variables the catalog holds and by that user's own rights on them. Whoever picks this up should confirm that reading of the code before treating the grants as harmless.

If the answer is "grant them", the change is one `grant usage on <signature> to role User;` line per object in `Documents/Register.d4`, matching the form the rest of the file uses, plus a migration-notes entry on `docs/migration-notes/d4-transactions.md` (that page owns rights) naming the operators and saying that a deployment wanting them administrator-only must now revoke. If the answer is "leave them", the decision belongs in a `NOTE:` at the site, in the accepted-tradeoff form, so the next reviewer does not re-file this.
