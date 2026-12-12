description: A deployment can tell Dataphor the exact name a table or column has in its SQL database. If that name contains a double-quote character, every query Dataphor writes about it comes out malformed and the database server rejects it with an error that says nothing about the real cause.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Language.SQL/Emitter.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/SQLTextEmitterTest.cs
repro: static
severity: edge-case
likelihood: contrived
tradeoffs: It needs a native table or column name with a double-quote character in it, which no deployment in evidence has, and the fix changes the text a device sends for such a name - so a maintainer may reasonably prefer to refuse the name outright, or to leave it alone until somebody meets it.
----
## What goes wrong

Dataphor writes a table or column name into SQL inside double quotes: `select "ID" from "Employee"`. A name that itself contains a double quote has to have that quote doubled - `Odd"Name` is written `"Odd""Name"` - and the emitter does not do it. It writes the name through untouched, so the statement comes out as

```
drop table "Odd"Name";
```

which a server reads as the identifier `Odd` followed by rubbish. Measured at the emitter on 2026-12-12 (`SQLTextEmitter.Emit` over a `DropTableStatement` whose `TableName` is `Odd"Name`): that is the text, character for character.

The same name with the device setting `UseQuotedIdentifiers` turned off comes out as a bare `Odd"Name`, which no server accepts either and which has no escape form to write, since nothing delimits it.

## How a deployment reaches it

A D4 table variable or column can carry a `Storage.Name` tag naming the table or column exactly as it exists in the SQL database - that is the supported way to point D4 at a schema somebody else created, and `docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md` is built around it. `SQLDevice.ToSQLIdentifier(string, MetaData)` returns the tag's value verbatim: unlike a name derived from D4, it never goes through `EnsureValidIdentifier`, and nothing checks it. Both SQL Server and PostgreSQL allow a double quote inside a quoted identifier, so such a table can really exist, and today it cannot be reached from Dataphor at all - every statement about it is malformed, and the server's complaint names a fragment of the name rather than the name.

That path is read from the code, not run. What would settle it: a case in `DeviceTranslationGoldenTests` creating a table variable whose `Storage.Name` tag holds a quote, which shows the generated text with no server at all.

A second shape is worth stating plainly so nobody overstates it: a tag value chosen on purpose, such as `A" ; drop table B --`, would put a second statement into what the device sends. That is not a security boundary - the only person who can write a tag is the person writing the D4, who can write `drop table` directly - but it is the reason the correct fix is to escape rather than to hope.

## What a reader should settle

Where the quoting rule belongs, which is one decision with two defensible answers:

- **Escape at the emitter.** `SQLTextEmitter.EmitIdentifier` doubles an embedded double quote when it is delimiting, which is what standard SQL, SQL Server with quoted identifiers on, and PostgreSQL all specify. One site, and every device inherits it. It leaves the unquoted mode with no answer, because there is nothing to escape into.
- **Refuse at the device.** `SQLDevice` validates a `Storage.Name` value the way it validates a name it derives, and raises a named error for one it cannot write. The deployment then gets a message about its tag instead of a server error about a fragment, and the unquoted mode is covered by the same refusal - but a name a quoted-identifier server would accept is then refused too.

They are not exclusive and the honest answer is probably both: escape where there is a delimiter, refuse where there is not.

Either way the change is to the text a device sends, which is a compatibility surface, and the reproduction is cheapest as a case in `tests/DAE.Server.Tests/SQLTextEmitterTest.cs` (added by `debt-sql-translation-coverage`, which deliberately leaves this behaviour unpinned rather than recording the broken text as correct); if that fixture is not in the tree yet, the device golden corpus will show it instead.
