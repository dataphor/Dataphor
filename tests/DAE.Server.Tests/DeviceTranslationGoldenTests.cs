/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>Where the SQL of a case comes from.</summary>
	public enum TranslationCaseKind
	{
		/// <summary>
		/// A D4 expression translated through the SQLDevice operator D4ToSQL, which compiles the expression, checks the
		/// device supports it and returns the device's emitted text without executing anything.
		/// </summary>
		Query,

		/// <summary>
		/// A D4 statement run against the device, whose SQL is whatever the recording connection was asked to run. This
		/// is how the data-definition half is reached: a create, alter or drop reaches the device as commands, not as a
		/// query whose text an operator can be asked for.
		/// </summary>
		Statement,

		/// <summary>
		/// Not SQL: the connection string the device built and handed its connection class, which the recorder records
		/// beside the statements. The device assembles it from its own settings through its connection-string builder's
		/// keyword legend, and both are what a device definition written for an earlier release depends on - so the
		/// string is pinned character for character, which is the only check on it that needs no database server.
		/// </summary>
		Connection
	}

	/// <summary>One case of the translation corpus: a name, where its SQL comes from, and the D4 that produces it.</summary>
	public sealed class TranslationCase
	{
		public TranslationCase(string name, TranslationCaseKind kind, string d4)
		{
			Name = name;
			Kind = kind;
			D4 = d4;
		}

		/// <summary>The case's name, which is also its golden file's name (without the extension).</summary>
		public string Name { get; }

		public TranslationCaseKind Kind { get; }

		/// <summary>The D4 expression (a query case) or statement (a statement case); empty for a connection case, which runs no D4 of its own.</summary>
		public string D4 { get; }

		/// <summary>The golden's name below this device's folder.</summary>
		public string GoldenFileName => Name + DeviceTranslationGoldenTests.GoldenExtension;

		public override string ToString() => String.Format("{0} ({1})", Name, Kind);
	}

	/// <summary>A piece of D4 the device must refuse, and the error code the refusal must carry.</summary>
	/// <remarks>
	/// A <see cref="TranslationCaseKind.Query"/> case is an expression the device cannot push down, refused while it is
	/// translated; a <see cref="TranslationCaseKind.Statement"/> case is a statement the device cannot store, refused while
	/// it is compiled. The two go through different code and are both part of what a device is: an expression it cannot
	/// translate must raise rather than come back half-translated, and a table it cannot hold must be refused rather than
	/// created and then unreadable.
	/// </remarks>
	public sealed class UnsupportedCase
	{
		public UnsupportedCase(string name, TranslationCaseKind kind, string d4, int errorCode)
		{
			Name = name;
			Kind = kind;
			D4 = d4;
			ErrorCode = errorCode;
		}

		public string Name { get; }

		public TranslationCaseKind Kind { get; }

		public string D4 { get; }

		/// <summary>The code of the error the refusal must carry; error codes are a compatibility surface, so the code is what is asserted rather than the message.</summary>
		public int ErrorCode { get; }

		public override string ToString() => String.Format("{0} ({1})", Name, ErrorCode);
	}

	/// <summary>
	/// The first half of L3 of the WS3 test layer: what a SQL device generates for a corpus of D4, compared character for
	/// character with checked-in files under tests/goldens/devices. A change in the translation - the SQL syntax tree
	/// SQLDevice builds, or the dialect emitter that writes it out - then shows up as a reviewable difference instead of
	/// as a wrong query reaching a customer's database server.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <b>The expected values may never be edited to make a change pass.</b> There is no reference runtime for this: the
	/// text a working system produces is the specification (decision D2 of the plan, and the project's ticket rules). A
	/// difference in these files is either a defect in the change that produced it or a deliberate, reviewed change to
	/// what the device sends - and in the second case the new text is read, line by line, before it is checked in.
	/// </para>
	/// <para>
	/// <b>No database server is needed, and none is contacted.</b> The device's connection class is the recording
	/// connection of the TestFramework.SQLRecorder library, which records what it is asked to run and opens nothing; the
	/// device's server name is deliberately unreachable. The recorder refuses every read it has not been told how to
	/// answer rather than returning an empty result, because a golden produced by a device whose read quietly returned
	/// nothing would pin a lie - <see cref="ReadingADeviceTableIsRefusedRatherThanAnsweredWithNothing"/> holds that.
	/// </para>
	/// <para>
	/// <b>What these goldens do not say.</b> The three device settings that make a SQL device connect when it starts -
	/// ShouldDetermineVersion, ShouldEnsureDatabase and ShouldEnsureOperators - are turned off by every subclass, so the
	/// device never learns which version of the server it is talking to and emits what its default version assumption
	/// produces (MSSQLDevice.IsMSSQL70 changes some operators' translation; PostgreSQLDevice.MajorVersion changes none of
	/// its own translation today). These files therefore pin the translation for one version assumption and say nothing
	/// about whether a real server accepts the text. That is what test-device-live and device-pgsql-port are for; this
	/// pass is the fast layer underneath them.
	/// </para>
	/// <para>
	/// The corpus and the machinery are here and a subclass supplies the device: its library, the create device
	/// statement, the folder its goldens live in and the expressions it refuses. The two subclasses are
	/// MSSQLDeviceTranslationGoldenTests and PGSQLDeviceTranslationGoldenTests, and the corpus is deliberately shared: a
	/// case one device covers and the other does not is how a device quietly ends up with less of a net than its sibling.
	/// The one exception is a case naming a type only one device has, which the other could not compile; a subclass adds
	/// those through <see cref="DeviceCases"/>.
	/// </para>
	/// <para>
	/// <b>Two cases here are about behaviour rather than translation</b>, and are here because both subclasses then hold the
	/// shared SQLDevice code to it on each device: the read the recorder refuses, above, and how a device session hands one
	/// connection from a query that is still reading to a statement that needs it
	/// (<see cref="TakingAConnectionBackFromAFailingReadDoesNotFailTheStatementThatWantedIt"/>). Connection management
	/// needs no database server to go wrong, and the recorder can choose which fetch fails, which a real server cannot be
	/// asked for.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: this fixture starts a server, and two engines in one process share the engine's static state
	// (see the note on TestServerInstance).
	public abstract class DeviceTranslationGoldenTests : InProcessTestFixture
	{
		/// <summary>Set to 1 to write the goldens instead of comparing them; see AGENTS.md "Build and test".</summary>
		public const string UpdateVariable = "DATAPHOR_UPDATE_DEVICE_GOLDENS";

		/// <summary>The extension a golden carries. The files hold SQL, and nothing in the suite walks the tree by extension.</summary>
		public const string GoldenExtension = ".sql";

		/// <summary>This pass's own tree below <see cref="TestEnvironment.GoldensDirectory"/>.</summary>
		public const string GoldensFolderName = "devices";

		/// <summary>The name every subclass's device is created under, so that the corpus below can name it.</summary>
		public const string DeviceName = "GoldenDevice";

		/// <summary>The test library whose connection class records instead of connecting.</summary>
		public const string RecorderLibraryName = "TestFramework.SQLRecorder";

		/// <summary>
		/// A table in the server's own default device rather than in the device under test, for the unsupported case that
		/// asks a SQL device to translate an expression whose plan lands somewhere else.
		/// </summary>
		public const string OtherDeviceTableName = "NotInDevice";

		/// <summary>The table outside the golden device that is keyed both over a column the device can compare and over one it cannot.</summary>
		public const string TwoKeySourceTableName = "TwoKeySource";

		/// <summary>The table in the golden device the cursor-switch case reads and writes; see <see cref="TakingAConnectionBackFromAFailingReadDoesNotFailTheStatementThatWantedIt"/>.</summary>
		public const string CursorSwitchTableName = "CursorSwitchRepro";

		/// <summary>
		/// SQLException.Codes.CursorFailed: a cursor the target system refused a fetch on cannot be read again. Written as
		/// the number because this project does not reference the SQLDevice library, and an error code is a compatibility
		/// surface, so the number is what a case should be asserting anyway.
		/// </summary>
		public const int CursorFailedErrorCode = 126127;

		/// <summary>The table in the golden device copied from <see cref="TwoKeySourceTableName"/>.</summary>
		public const string CopiedFromTwoKeysTableName = "CopiedFromTwoKeys";

		/// <summary>The D4 library the device's class comes from (MSSQLDevice), which is also the library the corpus is created in.</summary>
		protected abstract string DeviceLibraryName { get; }

		/// <summary>This device's folder below tests/goldens/devices.</summary>
		protected abstract string GoldensDeviceFolderName { get; }

		/// <summary>
		/// The create device statement, naming the recorder as its connection class and turning off every setting that
		/// would make the device connect when it starts.
		/// </summary>
		protected abstract string CreateDeviceStatement { get; }

		/// <summary>
		/// The server name the statement above configures: an unreachable placeholder, asserted to be what the device
		/// actually tried to connect to.
		/// </summary>
		protected abstract string UnreachableServerName { get; }

		/// <summary>The expressions this device refuses to translate, with the error code each refusal must carry.</summary>
		protected abstract UnsupportedCase[] UnsupportedCases { get; }

		/// <summary>What every SQL device refuses identically, which is therefore here rather than in the subclasses.</summary>
		/// <remarks>
		/// A key clause the writer wrote naming a column the device cannot compare is still refused, and that refusal is
		/// now the only way to reach the error: the key a declaration with no key clause infers is narrowed to the columns
		/// the device can compare instead of walking into it
		/// (bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device). Refusing is the right answer and not a gap -
		/// without it the table would be created and then raise "does not support retrieval" on every read, because a read
		/// of a device table is given an order over the clustering key that the device has to be able to write.
		/// </remarks>
		private static readonly UnsupportedCase[] SharedUnsupportedCases =
		[
			// Schema.SchemaException.Codes.UnsupportedKeyType
			new UnsupportedCase
			(
				"ExplicitKeyOverBinary",
				TranslationCaseKind.Statement,
				@"create table RefusedKeyOverBinary in " + DeviceName + @" { ID : Integer, Payload : Binary, key { Payload } };",
				113221
			),
			// Alphora.Dataphor.DAE.Runtime.RuntimeException.Codes.InsertConstraintViolation: the key a
			// create table ... from gets by narrowing what it copied is checked by the engine, not left to the storage.
			// The source has one Binary column, so the narrowed key has no columns and the table holds one row; the
			// recorder is armed to answer the engine's key check with 0 - "a row is already there" - so inserting the
			// source's single row has to be refused. Compile no constraint for the narrowed key and nothing asks the
			// question at all: the insert succeeds and this case fails, which is what it is here to catch. A key of no
			// columns is used deliberately - it is the shape a SQL device builds no unique index for, so the engine's own
			// check is the only thing standing between it and a stored table whose definition is false of its data.
			new UnsupportedCase
			(
				"DuplicateRowAgainstNarrowedKey",
				TranslationCaseKind.Statement,
				@"SQLRecorderArmCursor('case when not(exists(', 'dummy1', 0);
create table RefusedDuplicateAgainstNarrowedKey in " + DeviceName + @" from (table { row { Binary('AAEC') PPayload } });",
				104151
			),
		];

		/// <summary>
		/// Connection-string text every connection this device opens must carry, whatever the device definition asked for -
		/// a setting the device defaults because a definition written for an earlier release does not name it and would
		/// otherwise stop connecting. Empty for a device that defaults nothing.
		/// </summary>
		protected virtual string[] RequiredConnectionStringText => [];

		protected override string[] Libraries => ["Connection", "SQLDevice", DeviceLibraryName, RecorderLibraryName];

		// The device's library pulls SQLDevice and Connection in as requisites; the recorder is registered for its
		// connection class and its operators.
		protected override string[] LibrariesToRegister => [DeviceLibraryName, RecorderLibraryName];

		/// <summary>
		/// The statement cases, in the order they have to run in: the corpus's tables are created once, the scratch
		/// table is created, altered and dropped, and the row inserted into Ledger needs Ledger to exist. What a device
		/// issues the first time a table is created in it is as much of its translation as any query, and is what
		/// reaches a customer's database.
		/// </summary>
		/// <remarks>
		/// Only types every SQL device has appear, so that the corpus compiles on every device rather than naming one
		/// device's own types: the system scalar types, and SQLDevice.SQLText, which is a catalog type of the SQLDevice
		/// library that every case's libraries already include and that each device declares as its own unbounded
		/// character type. Employee.Name carries an explicit Storage.Length tag and Employee.Nickname carries none,
		/// so that the generated column list shows both the tag and the device's default string width - which is the
		/// device's documented mapping, not a defect.
		/// </remarks>
		private static readonly TranslationCase[] StatementCases =
		[
			new TranslationCase
			(
				"Table.Employee",
				TranslationCaseKind.Statement,
				@"create table Employee
	in " + DeviceName + @"
	{
		ID : Integer,
		Name : String tags { Storage.Length = ""40"" },
		Nickname : String,
		Salary : Money,
		HireDate : DateTime,
		Department_ID : Integer,
		key { ID }
	};"
			),
			new TranslationCase
			(
				"Table.Department",
				TranslationCaseKind.Statement,
				@"create table Department
	in " + DeviceName + @"
	{
		ID : Integer,
		Name : String,
		key { ID }
	};"
			),
			new TranslationCase
			(
				"Table.AllTypes",
				TranslationCaseKind.Statement,
				@"create table AllTypes
	in " + DeviceName + @"
	{
		ID : Integer,
		Flag : Boolean { nil },
		Amount : Decimal,
		Note : String tags { Storage.Length = ""8000"" },
		Stamp : DateTime,
		Calendar : Date,
		Clock : Time,
		Identifier : Guid,
		Payload : Binary,
		Price : Money,
		key { ID }
	};"
			),
			new TranslationCase
			(
				"Table.Ledger",
				TranslationCaseKind.Statement,
				@"create table Ledger
	in " + DeviceName + @"
	{
		ID : Integer,
		Note : String tags { Storage.Length = ""30"" },
		Amount : Money,
		key { ID }
	};"
			),
			// A string column the server declared with no bound at all, which reconciliation records as a negative
			// Storage.Length (SQLString.GetLength). Each device has to spell that as its own unbounded type - nvarchar(max),
			// a bare character varying - because the shared class renders the number and emits varchar(-1), which no server
			// accepts: the create fails, so a reconciled unbounded column could not be re-created from its own definition.
			new TranslationCase
			(
				"Table.Unbounded",
				TranslationCaseKind.Statement,
				@"create table Unbounded
	in " + DeviceName + @"
	{
		ID : Integer,
		Note : String tags { Storage.Length = ""-1"" },
		key { ID }
	};"
			),
			// A column of the device's own unbounded text type, which reaches D4 either by reconciliation of a PostgreSQL
			// text or a SQL Server ntext column or, as here, by name. It is in the corpus so that what each device declares
			// such a column as, and what it emits to read one as a String (Query.Extend.TextRead below), stop being
			// untested: the PostgreSQL device read one through a cast to varchar(8000) and so truncated every longer value
			// (bug-pgsql-device-truncates-a-text-column-on-read).
			// NOTE: the SQL Server golden for this case prints ntext, which is what MSSQLDevice.MSSQLText declares today.
			// That is current behaviour and deliberate, not a fresh defect: the type name is a compatibility surface, and
			// Microsoft deprecates ntext rather than removing it. Changing it would need its own ticket.
			new TranslationCase
			(
				"Table.TextColumn",
				TranslationCaseKind.Statement,
				@"create table TextColumn
	in " + DeviceName + @"
	{
		ID : Integer,
		Note : SQLDevice.SQLText,
		key { ID }
	};"
			),
			// The two keyless tables. A declaration with no key clause infers its key from the columns the device holding it
			// can compare, and a SQL device maps no comparison for Binary or Graphic - so the picture column is left out and
			// the SQL shows the narrowed key as the columns of the unique index. The first case indexes the Integer column
			// alone; the second infers a key of no columns at all and so gets no index, which is the table of one row that
			// feat-let-a-sql-device-key-a-binary-column owns. Both of these failed to compile between
			// bug-binary-comparison-needs-the-mssql-device and bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device,
			// which is what they are here for; what key was inferred is asserted by TheInferredKeyIsOverWhatTheDeviceCanCompare,
			// since SQL that omits a column cannot say whether the key or the index lost it.
			new TranslationCase
			(
				"Table.KeylessWithBinary",
				TranslationCaseKind.Statement,
				@"create table KeylessWithBinary in " + DeviceName + @" { ID : Integer, Payload : Binary };"
			),
			new TranslationCase
			(
				"Table.KeylessBinaryOnly",
				TranslationCaseKind.Statement,
				@"create table KeylessBinaryOnly in " + DeviceName + @" { Payload : Binary };"
			),
			// The three tables copied from an expression. That form infers no key: it copies the source expression's, which
			// are the engine's own inference and so can name the picture column a SQL device cannot compare - so the copy is
			// narrowed to the keys the device can hold, and the device-aware inference takes over when that leaves none. All
			// three failed to compile before bug-a-table-copied-from-a-query-cannot-be-created-in-a-device, with the device
			// refusing the copied key, which is what they are here for. The first two have a source of no rows, so nothing
			// asks the recorder to answer a read; what key each one ended up with is asserted by
			// TheKeyCopiedFromAnExpressionIsNarrowedToWhatTheDeviceCanHold, since SQL that omits a column cannot say whether
			// the key or the index lost it.
			new TranslationCase
			(
				"Table.CreateFromKeyless",
				TranslationCaseKind.Statement,
				@"create table CreateFromKeyless in " + DeviceName + @" from (table of { PID : Integer, PPayload : Binary } { });"
			),
			new TranslationCase
			(
				"Table.CreateFromBinaryOnly",
				TranslationCaseKind.Statement,
				@"create table CreateFromBinaryOnly in " + DeviceName + @" from (table of { PPayload : Binary } { });"
			),
			// The third has a row in it, which is what makes the narrowed key's *enforcement* visible rather than only its
			// shape: the engine checks the key it inferred before inserting that row, with the same generated select the
			// DML.Insert case arms the recorder for - so this golden carries that select, and a narrowing that compiled no
			// constraint would show the insert alone. Compiling the constraint is what makes substituting a narrower key
			// honest: a source whose rows the new key does not separate then fails on the key rather than landing rows the
			// stored definition says are one row.
			new TranslationCase
			(
				"Table.CreateFromKeylessWithRow",
				TranslationCaseKind.Statement,
				@"SQLRecorderArmCursor('case when not(exists(', 'dummy1', 1);
create table CreateFromKeylessWithRow in " + DeviceName + @" from (table { row { 1 PID, Binary('AAEC') PPayload } });"
			),
			// Inserting a row into a device table makes the engine check the key first, with a select the recorder has
			// to answer before the insert is issued - so the case arms it: the fragment is the shape of that generated
			// select, and 1 is the answer that means "this key is not already there". The knowledge of what the engine
			// asks for lives here rather than in the recorder, which refuses whatever it has not been told.
			// Insert is the only data-manipulation case: an update or a delete asks for the row itself, which a
			// recorder cannot answer - see the NOTE at RecordingCommand.InternalOpen - and belongs to test-device-live.
			new TranslationCase
			(
				"DML.Insert",
				TranslationCaseKind.Statement,
				@"SQLRecorderArmCursor('case when not(exists(', 'dummy1', 1);
insert table { row { 1 ID, ""first"" Note, $1.50 Amount } } into Ledger;"
			),
			// The same insert into a table whose one key is the key a reconciliation imposes - the key a SQL table with no
			// unique index of its own is given, because D4 has no table without one. The tag is declared by hand here, which
			// produces the same translation a reconciled table gets and needs no server: it makes the shared SQL layer read
			// the table with "select distinct", so that the key is true of what the engine sees. This is the only case in the
			// corpus whose select carries distinct, and the insert is what it used to break on the PostgreSQL device: the key
			// check nests that distinct select inside an exists, the device asked for "for update" on the same select, and
			// PostgreSQL refuses a locking clause beside distinct - so every write to an adopted keyless table failed outright
			// (bug-a-postgresql-table-with-no-key-of-its-own-cannot-be-written). The pair of goldens is what says the
			// correction belongs to the one device: the PostgreSQL one shows distinct with no locking clause, the SQL Server
			// one distinct beside (updlock), which SQL Server accepts. The create table is in the case rather than in the
			// set-up so that what a device does with such a key on the way in - the unique index it writes over the whole
			// table - is pinned beside the write.
			new TranslationCase
			(
				"DML.Insert.ImposedKey",
				TranslationCaseKind.Statement,
				@"create table ImposedKey in " + DeviceName + @" { ID : Integer, Note : String tags { Storage.Length = ""10"" }, key { ID, Note } tags { Storage.IsImposedKey = ""true"" } };
SQLRecorderArmCursor('case when not(exists(', 'dummy1', 1);
insert table { row { 1 ID, ""first"" Note } } into ImposedKey;"
			),
			// A type whose default sort is not the one the engine gave it, for Query.Order.ReplacedSort to read.
			new TranslationCase
			(
				"Table.ReplacedSort",
				TranslationCaseKind.Statement,
				@"create type ReversedInteger like Integer;
create sort ReversedInteger using right.value ?= left.value;
create table ReplacedSort in " + DeviceName + @" { K : ReversedInteger, V : Integer, key { K } };"
			),
			new TranslationCase
			(
				"Table.Scratch.Create",
				TranslationCaseKind.Statement,
				@"create table Scratch in " + DeviceName + @" { ID : Integer, key { ID } };"
			),
			new TranslationCase
			(
				"Table.Scratch.AlterAddColumn",
				TranslationCaseKind.Statement,
				@"alter table Scratch { create column Note : String { nil } };"
			),
			new TranslationCase
			(
				"Table.Scratch.Drop",
				TranslationCaseKind.Statement,
				@"drop table Scratch;"
			),
		];

		/// <summary>
		/// The query corpus: one case per behaviour, worst first by what a wrong answer would do to a real database -
		/// quoting and literal escaping, then the statement forms the device builds, then the places where SQL's
		/// precedence differs from the plan tree's shape, then order and the device's row-count hint.
		/// </summary>
		private static readonly TranslationCase[] QueryCases =
		[
			new TranslationCase("Query.Table", TranslationCaseKind.Query, "Employee"),
			new TranslationCase("Query.Restrict.StringLiteralWithQuote", TranslationCaseKind.Query, @"Employee where Name = ""O'Brien"""),
			// The two arms of the SQL Server device's Unicode literal condition, which only a pair of cases can state: the case
			// above holds an ASCII literal and its SQL Server golden must stay bare, and this one holds the same Chinese, Greek
			// and Cyrillic probe the live Unicode fixtures use and its SQL Server golden must carry T-SQL's N prefix. Without the
			// prefix the server reads the literal as a varchar and converts it to the database collation's code page while it
			// parses the statement, so the comparison is made against question marks and matches no row of the nvarchar column the
			// device now creates (bug-mssql-device-sends-single-byte-string-literals). The prefix is T-SQL's alone - PostgreSQL
			// literals are already Unicode - so the PostgreSQL goldens of both cases are bare, which is what pins the prefix to the
			// one device.
			new TranslationCase("Query.Restrict.NonASCIIStringLiteral", TranslationCaseKind.Query, @"Employee where Name = ""中文 αβγ Привет é"""),
			new TranslationCase("Query.Restrict.Comparison", TranslationCaseKind.Query, "Employee where Salary > $1000.00"),
			// A CompareText in a restriction, which is the shape that shows both whether the device pushes D4's
			// case-insensitive text comparison and what it pushes. The pair this makes with the live fixture's
			// TheDeviceComparesTextIgnoringCase is the guard rather than either half, for the reason Query.Extend.Guid
			// gives at its own site: without a golden saying the device really does push the comparison into the server,
			// a device that quietly left it to the engine would pass the live case against itself, because the engine's
			// answer is what that case compares against. The defect it was added for is the CompareText arm of
			// bug-pgsql-device-operator-coverage-failures - that device mapped CompareText onto SQLDevice.SQLCompare, the
			// plain comparison the server answers with its own collation, so what it pushed did not ignore case at all;
			// it folds both sides with lower() now. The SQL Server device had the same defect and the same shape, and
			// bug-mssql-device-comparetext-does-not-ignore-case corrected it with Upper() rather than lower() - the two
			// folds were measured to answer identically on PostgreSQL and not on SQL Server, and that map's own comment
			// carries the five pairs that tell them apart. Holding both devices' SQL for one case is what shows that one
			// defect needed two different corrections. Why a golden and not only a live case: this server's default
			// collation is case-insensitive, so the same map can look right on a casual test and still be wrong on a
			// case-sensitive deployment - the live fixture meets that by making a second database of its own.
			new TranslationCase("Query.Restrict.CompareText", TranslationCaseKind.Query, @"Employee where CompareText(Name, ""alphora"") = 0"),
			new TranslationCase("Query.Restrict.Precedence", TranslationCaseKind.Query, "Employee where (ID = 1) or ((ID = 2) and (Department_ID = 3))"),
			new TranslationCase("Query.Restrict.Nil", TranslationCaseKind.Query, "Employee where IsNil(Department_ID)"),
			// The same restriction over a nilable *Boolean* column, which is a different question and the one
			// bug-a-device-boolean-map-answers-false-over-a-nil-value was about. IsNil over an Integer column is a
			// condition the device emits directly, and the case above records that; a Boolean column has to be read as a
			// value before IsNil can be asked of it, and the conversion that does that used to be two-armed - so the
			// restriction reached the server as `case when (col = 1) then 1 else 0 end is null`, which is `0 is null` and
			// never true, and a query asking for the rows whose Boolean column is absent found none of them where the
			// engine finds all of them. What this golden pins is the third arm, on both devices: the else that answers
			// SQL null, without which there is nothing for `is null` to be true of. Flag is declared `{ nil }` in
			// Table.AllTypes above for this case's sake - a D4 column with no nil definition is not nilable, and the
			// device creates it `not null`.
			new TranslationCase("Query.Restrict.Nil.Boolean", TranslationCaseKind.Query, "AllTypes where IsNil(Flag)"),
			// The three current-time operators in one restriction, because what has to be pinned is that neither device
			// translates any of them: a translation would put the database server's clock into a pushed-down expression,
			// where D4 says these operators mean the Dataphor server's clock held still for the length of the transaction
			// (bug-device-current-time-comes-from-the-database-clock). Unmapped, the engine evaluates each one and the
			// value arrives as a parameter, so the golden shows a parameter marker per operator and the restriction still
			// goes to the device. The live fixtures are what prove the value itself; they need a server, this does not.
			new TranslationCase("Query.Restrict.CurrentTime", TranslationCaseKind.Query, "AllTypes where (Stamp = DateTime()) and (Calendar = Date()) and (Clock = Time())"),
			new TranslationCase("Query.Project", TranslationCaseKind.Query, "Employee over { ID, Name }"),
			new TranslationCase("Query.Rename", TranslationCaseKind.Query, "Employee rename { ID EmployeeID, Name EmployeeName }"),
			new TranslationCase("Query.Extend", TranslationCaseKind.Query, "Employee add { (Salary + $1.00) * 2 Adjusted }"),
			// The operator maps whose answer depends on counting the characters of a value, in one case because one defect ran
			// through all of them: bug-mssql-device-counts-bytes-where-d4-counts-characters. Each of these was written around a
			// byte count on the SQL Server device - T-SQL's DATALENGTH - which stopped being a character count when a D4 String
			// became an nvarchar column, so Length answered twice the characters, the pads padded to the wrong width, and
			// EndsWith answered false for every value. What this golden is for is the half the live fixture cannot prove: its
			// EveryCharacterCountingMapReturnsWhatTheEngineReturns reads its expectation from the engine, so a device that
			// quietly left one of these to the engine would pass there against itself. Upper rides along because it was here
			// first and is the cheapest reminder that a plain one-for-one call map still is one.
			// IndexOf and Pos are deliberately absent: the PostgreSQL device maps neither (its System.IndexOf line is commented
			// out), and this corpus is shared, so a case naming them would be a case that cannot be translated on one of the two
			// devices. The SQL Server device changed both, and what stands in for a golden there is the live fixture's record of
			// what each answered before and after.
			// SubString, Insert and Remove ride in this case for a second defect rather than for the character count:
			// bug-a-device-text-position-outside-the-value-answers-wrongly. Both devices handed the caller's position straight to
			// the server's own function, which has neither of the engine's two rules - a position below zero means the start of
			// the value and one past the end means the end, and nothing raises - so a position outside the value answered
			// something the engine does not, or failed the query. Each map clamps the position now, and what the golden holds is
			// the clamp in the SQL the device really sends: the live fixtures' EveryCharacterCountingMapReturnsWhatTheEngineReturns
			// reads its expectation from the engine, so a device that quietly left one of the three to the engine would pass there
			// against itself. Both devices map all three, so the shared corpus can carry them - unlike IndexOf and Pos above.
			new TranslationCase("Query.Extend.OperatorTranslation", TranslationCaseKind.Query, "Employee add { Length(Name) NameLength, Upper(Name) UpperName, PadLeft(Name, 10) Padded, PadRight(Name, 10) PaddedRight, PadLeft(Name, 10, \"x\") PaddedWith, PadRight(Name, 10, \"x\") PaddedRightWith, EndsWith(Name, \"a\") Ends, StartsWith(Name, \"A\") Starts, LastIndexOf(Name, \"a\") LastIndex, LastPos(\"a\", Name) LastPosition, SubString(Name, 1, 3) Middle, Insert(Name, 1, \"XY\") Inserted, Remove(Name, 1, 2) Removed }"),
			new TranslationCase("Query.Join.Inner", TranslationCaseKind.Query, "Employee join (Department rename { ID Department_ID, Name DepartmentName })"),
			new TranslationCase("Query.Join.Left", TranslationCaseKind.Query, "Employee left join (Department rename { ID Department_ID, Name DepartmentName })"),
			new TranslationCase("Query.Join.Right", TranslationCaseKind.Query, "Employee right join (Department rename { ID Department_ID, Name DepartmentName })"),
			// The shared column of a right join, read by an operator on top of the join: it is the right table's, because the left
			// table's is null in a row with no match. The case above has nothing on top of the join and so cannot show it (K80).
			new TranslationCase("Query.Join.Right.Restrict", TranslationCaseKind.Query, "(Employee right join (Department rename { ID Department_ID, Name DepartmentName })) where Department_ID = 1"),
			new TranslationCase("Query.Join.Right.Join", TranslationCaseKind.Query, "(Employee right join (Department rename { ID Department_ID, Name DepartmentName })) left join (Ledger rename { ID Department_ID, Note LedgerNote, Amount LedgerAmount })"),
			// The right operand is itself a right join, so the outer condition reads that join's second table: it has to be nested,
			// because the operand's own joins otherwise follow the condition that names their table and the server refuses it.
			new TranslationCase("Query.Join.Right.Nested", TranslationCaseKind.Query, "(Ledger rename { ID Department_ID, Note LedgerNote, Amount LedgerAmount }) right join (Employee right join (Department rename { ID Department_ID, Name DepartmentName }))"),
			new TranslationCase("Query.Aggregate", TranslationCaseKind.Query, "Employee group by { Department_ID } add { Sum(Salary) TotalSalary, Count() Headcount }"),
			new TranslationCase("Query.Union", TranslationCaseKind.Query, "(Employee over { ID }) union (Department over { ID })"),
			// An order by belongs to a select statement: D4ToSQL parses one statement, and without the select that statement ends
			// before the order by, which is then dropped without a word and the golden pins the key order instead.
			new TranslationCase("Query.Order", TranslationCaseKind.Query, "select Employee order by { Name }"),
			// The order holds K twice, by the sort the type was given and by its unique sort, and the SQL may name it once: SQL
			// Server refuses a column named twice in an order by, which failed every such order, browse and key search (K71).
			new TranslationCase("Query.Order.ReplacedSort", TranslationCaseKind.Query, "select ReplacedSort order by { K }"),
			new TranslationCase("Query.Exists", TranslationCaseKind.Query, "(Department rename D) where exists (Employee where Department_ID = D.ID)"),
			// The Time operator maps, in the two shapes that reach the parts of them a column read does not. A
			// restriction on a selector is where the defect this pair was added for showed: the device declares a D4
			// Time column as a PostgreSQL time, and every translation over it used to be written against a timestamp
			// on 1900-01-01, which PostgreSQL will not compare with a time at all
			// (bug-pgsql-device-time-is-timestamp). The extend covers the maps a restriction never reaches - a
			// component read, a write accessor, the Time part of a DateTime, the String conversion, and every map
			// that renders a date or a time of day as text - because what each one emits is the whole of what is
			// wrong or right about it, and no fixture without a database server could see it before. The SQL Server
			// side is pinned by the same two cases for the first time as well.
			// The eleven rendering columns - S, TC, RS, TS, RD, TD, RM, TM, RA, TA and TB, the ReadAsString and ToString
			// maps over each of Time, DateTime, Date, Money and Decimal and the ToString map over Boolean - are together
			// the whole of what bug-mssql-device-time-renders-as-wrong-text,
			// bug-pgsql-device-renders-dates-and-amounts-as-wrong-text,
			// bug-mssql-device-renders-values-as-text-the-engine-does-not and
			// bug-sql-devices-render-a-decimal-with-trailing-zeros were: five of the SQL Server device's six date-and-time
			// maps, five of the PostgreSQL device's eight, the SQL Server device's ToString over a Money, both devices'
			// ToString over a Boolean and both devices' ToString over a Decimal disagreed with the text the engine renders
			// for the same expression, so holding all eleven in one case is what keeps a rendering map and the engine from
			// drifting apart again. The Money, Decimal and Boolean columns ride in this case rather than in one of their own
			// because what guards a rendering map is the pair of this golden and the live fixture's
			// EveryRenderingMapReturnsTheTextTheEngineReturns, and that case covers all eleven: a map left out here could be
			// quietly dropped to the engine and the live case would then pass against itself. Money, Decimal and Boolean are
			// why the case covers more than its name says. The Decimal pair carries one thing the others do not: its two
			// halves are deliberately unlike each other - RA renders the column's full stored scale, which is what the
			// engine's accessor node does, and TA drops the trailing zeros, which is what its conversion node does - so a
			// change that collapsed the pair onto one rendering would move this file rather than passing unnoticed. There is
			// no ReadAsString column for Boolean because neither device maps System.Boolean.ReadAsString - the line is
			// commented out in both scripts - so the engine answers it and there is nothing pushed down to pin.
			new TranslationCase("Query.Restrict.Time", TranslationCaseKind.Query, "AllTypes where Clock = Time(11, 2, 1)"),
			// The DS column is the subtraction of two DateTimes, and it rides here for the same reason the rendering columns
			// do: what guards it is the pair of this golden and the live fixture's
			// TheDeviceSubtractsTwoFarApartDateTimes, and a map left out here could be dropped to the engine with that case
			// still passing against itself. The SQL Server device's map used to be DateDiff(s, ...) cast to a bigint, which
			// overflows on a span over about 68 years because DateDiff itself returns an int - the whole of
			// bug-mssql-device-operator-coverage-failures' first arm - so what this golden records is that the device emits
			// whole days and the seconds inside the last day instead. The right operand is a literal rather than a second
			// column because AllTypes has only one DateTime column, which also puts the DateTime selector's own map in the
			// recorded SQL.
			new TranslationCase("Query.Extend.Time", TranslationCaseKind.Query, "AllTypes add { ReadHour(Clock) H, ReadAsString(Clock) S, WriteHour(Clock, ID) W, TimePart(Stamp) T, ToTime(Note) V, ToString(Clock) TC, ReadAsString(Stamp) RS, ToString(Stamp) TS, ReadAsString(Calendar) RD, ToString(Calendar) TD, ReadAsString(Price) RM, ToString(Price) TM, ReadAsString(Amount) RA, ToString(Amount) TA, ToString(Flag) TB, (Stamp - DateTime(1901, 10, 3)) DS }"),
			// Reading an unbounded text column as a String, which is how an application gets a String out of one: the
			// representation's read accessor, in the only shape that reaches it - a plain select of the column emits the
			// column bare and the engine reads the value as a deferred stream, which is why the PostgreSQL device's
			// truncating cast went unnoticed for so long. The same map is what a restriction or a join over such a column
			// goes through, so this one case pins all of them.
			// SQLDevice.Length over the same column rides in this case rather than in one of its own, because the shape it
			// needs is this one and what it pins is one line: the length of an unbounded text column. On the SQL Server device
			// that column is an ntext, which T-SQL's LEN refuses and which cannot be concatenated, so the character count there
			// has to cast first - an arm of bug-mssql-device-counts-bytes-where-d4-counts-characters that the live fixture
			// cannot reach, a row extractor over a table holding such a column being a plan no SQL device supports.
			new TranslationCase("Query.Extend.TextRead", TranslationCaseKind.Query, "TextColumn add { (Note).ReadValue() S, SQLDevice.Length(Note) L }"),
			// Asking where one piece of text occurs inside an unbounded text column, both ways round: the two operators a SQL
			// device maps over that type rather than over a String. What this case can pin is only that the device really does
			// push both of them into the server - it cannot say the answer is right, the corpus being shared with the
			// PostgreSQL device, which maps these two onto position() where the SQL Server device maps them onto CharIndex. That
			// is the pairing Query.Extend.Time and Query.Extend.Guid already rely on: the live fixture's
			// EveryTextSearchOverAnUnboundedColumnReturnsWhatTheEngineReturns says the pushed-down expression answers what the
			// engine answers, and without this half a device that quietly left either operator to the engine would pass that case
			// against itself. The pattern carries an underscore because that is the defect it was added for
			// (bug-mssql-device-text-search-matches-wildcards): the SQL Server device used PATINDEX, to which _ means any one
			// character, so this file records whether a pattern reaches the server as a literal or as a pattern. Both names are
			// library-qualified, as SQLDevice.Length is on the case above: unqualified they would resolve to the System
			// signatures over String in any library that does not require SQLDevice, and the two signatures this case is about
			// would go unrecorded here while the live fixture, which qualifies them, went on measuring them.
			new TranslationCase("Query.Extend.TextSearch", TranslationCaseKind.Query, "TextColumn add { SQLDevice.Pos(\"x_y\", Note) P, SQLDevice.IndexOf(Note, \"x_y\") I }"),
			// All six maps a SQL device registers over a D4 Guid, in the one shape that reaches every one of them: the
			// three that render a Guid as text and the three that make a Guid out of text. The pair this makes with the
			// live fixture's EveryGuidMapAnswersWhatTheEngineAnswers is the guard rather than either half, for the reason
			// Query.Extend.Time states - without a golden saying the device really does push these six into the server, a
			// device that quietly left one to the engine would pass the live case against itself. The defect it was added
			// for is bug-pgsql-device-guid-maps-treat-a-uuid-as-text: a Guid is a PostgreSQL uuid and all six maps were
			// the shared SQLDevice ones, written for a char(36), so each crossed between a uuid and a character string
			// with no cast. The SQL Server device holds a Guid as a uniqueidentifier, which T-SQL does convert from a
			// character string implicitly, so the three maps that make a Guid out of text work there uncast: its GS, GA
			// and GW columns are the character column itself. Two of its three rendering maps were wrong the same way, and
			// bug-mssql-device-renders-values-as-text-the-engine-does-not corrected them: RV handed the engine the
			// uniqueidentifier where a String is expected, and NG omitted the Object_ prefix the engine's own
			// Schema.Object.NameFromGuid puts on every name it makes. Its RV and NG columns carry a cast and a Lower() now,
			// where the PostgreSQL device's carry a cast and no Lower() - T-SQL renders a uniqueidentifier in upper case
			// and PostgreSQL renders a uuid in lower, and the engine renders lower, so the two devices need different SQL
			// to give the one answer. Holding both devices' SQL for one case is what shows that.
			new TranslationCase("Query.Extend.Guid", TranslationCaseKind.Query, "AllTypes add { ReadValue(Identifier) RV, ToString(Identifier) TS, NameFromGuid(Identifier) NG, Guid(Note) GS, Guid.AsString(Note) GA, Guid.WriteValue(Identifier, Note) GW }"),
			new TranslationCase("Query.AllTypes", TranslationCaseKind.Query, "AllTypes"),
			// Reading the table whose inferred key has no columns, which is what makes narrowing a key to nothing safe
			// rather than a way to create a table that can never be read: the select carries no order by, so nothing asks
			// the device to sort the Binary column it cannot compare. Compiler.InferKey's remark is where the reasoning is.
			new TranslationCase("Query.KeylessBinaryOnly", TranslationCaseKind.Query, "KeylessBinaryOnly"),
		];

		/// <summary>
		/// The connection corpus: one case, the connection string the device handed its connection class while the
		/// statement cases above ran. No D4 of its own - the device built it when it opened a connection for the first
		/// create table.
		/// </summary>
		private static readonly TranslationCase[] ConnectionCases =
		[
			new TranslationCase("Connection", TranslationCaseKind.Connection, String.Empty),
		];

		/// <summary>
		/// This device's own cases, beyond the shared corpus, for a type only this device has: a case naming one cannot go
		/// into the shared corpus, because the other device would then have to compile it too. Statement and query cases may
		/// be mixed here; <see cref="Cases"/> puts each after the shared cases of its kind, so a device's statement cases run
		/// after the shared ones they may depend on.
		/// </summary>
		/// <remarks>
		/// Only for what the shared corpus cannot hold. A case both devices could translate belongs in the shared corpus, for
		/// the reason the class remarks give.
		/// </remarks>
		protected virtual TranslationCase[] DeviceCases => [];

		/// <summary>Every case this pass covers, in the order the statement cases have to run in.</summary>
		private IEnumerable<TranslationCase> Cases()
		{
			return
				StatementCases
					.Concat(DeviceCases.Where(translationCase => translationCase.Kind == TranslationCaseKind.Statement))
					.Concat(QueryCases)
					.Concat(DeviceCases.Where(translationCase => translationCase.Kind == TranslationCaseKind.Query))
					.Concat(ConnectionCases);
		}

		private static bool Updating => Environment.GetEnvironmentVariable(UpdateVariable) == "1";

		/// <summary>This pass's golden tree, tests/goldens/devices.</summary>
		private static string GoldensRootDirectory => Path.Combine(TestEnvironment.GoldensDirectory, GoldensFolderName);

		private string GoldensDirectory => Path.Combine(GoldensRootDirectory, GoldensDeviceFolderName);

		/// <summary>
		/// The session and process the whole fixture works on. One of each, because SetLibrary is session state that does
		/// not survive into the next session: the create device, the create tables and every query have to be compiled
		/// with the device's library current, so that an unqualified name in the corpus resolves to the corpus's table.
		/// </summary>
		/// <remarks>
		/// Deliberately not the per-test session the base fixture gives, which is a new one for every case and would
		/// have no current library.
		/// </remarks>
		private IServerSession _deviceSession;
		private IServerProcess _deviceProcess;

		/// <summary>What the recorder was asked to run while each statement case ran, keyed by the case's name.</summary>
		/// <remarks>
		/// Captured in the fixture's set-up rather than inside the test, because the tables the query cases read have to
		/// exist before any case runs and a table can only be created once.
		/// </remarks>
		private readonly Dictionary<string, string> _recordings = new Dictionary<string, string>(StringComparer.Ordinal);

		/// <summary>Every distinct connection string the device handed the recorder while the statement cases ran, in the order each was first seen.</summary>
		/// <remarks>
		/// Distinct rather than every occurrence: each data-definition statement opens its own connection (see the NOTE on
		/// <see cref="RecordedConnections"/>), so the same string is handed over once per statement and a list of them would
		/// pin the number of statements rather than the string. Two different strings would both be here, which is what the
		/// golden should show if a device ever built more than one.
		/// </remarks>
		private readonly List<string> _connections = new List<string>();

		[OneTimeSetUp]
		public void SetUpDevice()
		{
			_deviceSession = Instance.Connect();
			_deviceProcess = _deviceSession.StartProcess(new ProcessInfo(_deviceSession.SessionInfo));

			Execute(String.Format("SetLibrary('{0}');", DeviceLibraryName));
			Execute(CreateDeviceStatement);
			Execute(String.Format("create table {0} {{ ID : Integer, key {{ ID }} }};", OtherDeviceTableName));

			// The pair that shows a copied key being dropped whole rather than trimmed. The source is outside the golden
			// device, where a key over a picture column is legal, and carries two keys of which the device can hold only
			// one; TheKeyCopiedFromAnExpressionIsNarrowedToWhatTheDeviceCanHold reads what the copy kept. They are here
			// rather than in the corpus because the SQL is the same either way - a trimmed key would be a key of no
			// columns, which gets no index - so a golden of theirs would restate Table.CreateFromKeyless and show nothing.
			Execute(String.Format("create table {0} {{ TID : Integer, TPayload : Binary, key {{ TID }}, key {{ TPayload }} }};", TwoKeySourceTableName));
			Execute(String.Format("create table {0} in {1} from ({2});", CopiedFromTwoKeysTableName, DeviceName, TwoKeySourceTableName));

			foreach (TranslationCase statementCase in Cases().Where(translationCase => translationCase.Kind == TranslationCaseKind.Statement))
			{
				Execute("SQLRecorderClear();");
				Execute(statementCase.D4);
				_recordings.Add(statementCase.Name, Recorded());
				foreach (string connection in RecordedConnections())
					if (!_connections.Contains(connection, StringComparer.Ordinal))
						_connections.Add(connection);
			}
		}

		[OneTimeTearDown]
		public void TearDownDevice()
		{
			try
			{
				if (_deviceProcess != null)
				{
					_deviceSession.StopProcess(_deviceProcess);
					_deviceProcess = null;
				}
			}
			finally
			{
				if (_deviceSession != null)
				{
					Server.Disconnect(_deviceSession);
					_deviceSession = null;
				}
			}
		}

		/// <summary>Runs D4 on the fixture's own process, the one the device's library is current on.</summary>
		private void Execute(string script)
		{
			_deviceProcess.ExecuteScript(script);
		}

		/// <summary>Evaluates a D4 expression returning a String on the fixture's own process.</summary>
		private string EvaluateString(string expression, params (string Name, string Value)[] arguments)
		{
			DataParams parameters = null;
			if (arguments.Length > 0)
			{
				parameters = new DataParams();
				foreach ((string name, string value) in arguments)
					parameters.Add(DataParam.Create(_deviceProcess, name, value));
			}
			return (string)((ServerProcess)_deviceProcess).Evaluate(expression, parameters).AsNative;
		}

		/// <summary>What the recorder has been asked to run since the last clear.</summary>
		private string Recorded()
		{
			return EvaluateString("SQLRecorderStatements()");
		}

		/// <summary>The connection strings the device has opened through the recorder since the last clear, of which there is at least one.</summary>
		/// <remarks>
		/// The recording is cleared before each statement case of the set-up, so what is here is whatever the device has
		/// opened since the last one.
		/// NOTE: there is one only because SQLDeviceSession.ReleaseConnection disposes an execute-pool connection whenever
		/// no device transaction is open, so each data-definition statement opens a fresh one - which the fixture's set-up
		/// now asserts for every statement case, since that is where it collects the connection strings. If that pooling
		/// ever keeps a connection alive across statements, the set-up fails here rather than in a case that checks
		/// something else; clear the recording and open a connection deliberately at that point rather than relaxing it.
		/// </remarks>
		private string[] RecordedConnections()
		{
			string[] connections =
				EvaluateString("SQLRecorderConnections()")
					.Split('\n', StringSplitOptions.RemoveEmptyEntries);

			Assert.That(connections, Is.Not.Empty, "The device opened no connection through the recorder, so there is no connection string to read.");
			return connections;
		}

		/// <summary>
		/// The device's translation of a D4 expression, through the SQLDevice operator that compiles it and emits the
		/// device statement without executing anything. The expression goes in as a parameter rather than as a literal:
		/// the corpus holds quotes of both kinds.
		/// </summary>
		private string TranslateQuery(string expression)
		{
			return EvaluateString(String.Format("D4ToSQL('{0}', AQuery)", DeviceName), ("AQuery", expression));
		}

		private string Generate(TranslationCase translationCase)
		{
			switch (translationCase.Kind)
			{
				case TranslationCaseKind.Query:
					return TranslateQuery(translationCase.D4);

				case TranslationCaseKind.Statement:
					return _recordings[translationCase.Name];

				case TranslationCaseKind.Connection:
					return String.Join("\n", _connections);

				default:
					throw new InvalidOperationException(String.Format("Unknown translation case kind {0}.", translationCase.Kind));
			}
		}

		/// <summary>
		/// The stored form of a golden: the generated text with its line endings turned into newlines and one newline at
		/// the end.
		/// </summary>
		/// <remarks>
		/// Nothing else is normalized. The line endings are, because .gitattributes checks tests/goldens out with
		/// newlines - a golden written with the emitter's own endings would fail every comparison on a fresh checkout -
		/// and because nothing is lost by it: TextEmitter.NewLine writes a literal carriage return and line feed rather
		/// than the platform's, so the ending is a constant of the emitter and not something these files could pin
		/// anyway. Both sides of the comparison go through this method.
		/// </remarks>
		private static string Normalize(string generated)
		{
			string result = generated.Replace("\r\n", "\n").Replace('\r', '\n');
			return result.EndsWith("\n", StringComparison.Ordinal) || result.Length == 0 ? result : result + "\n";
		}

		private string GoldenPath(string fileName)
		{
			return Path.Combine(GoldensDirectory, fileName);
		}

		/// <summary>Reads a golden as text, or null if there is no such file.</summary>
		private string ReadGolden(string fileName)
		{
			string path = GoldenPath(fileName);
			return File.Exists(path) ? File.ReadAllText(path) : null;
		}

		/// <summary>Writes a golden: UTF-8 with no byte-order mark, carrying the newlines <see cref="Normalize"/> put in it.</summary>
		private void WriteGolden(string fileName, string text)
		{
			string path = GoldenPath(fileName);
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			File.WriteAllText(path, text, new UTF8Encoding(false));
		}

		/// <summary>
		/// Every file in this device's golden folder, relative to it. Every file, not only the ones with the golden
		/// extension, so that a stray file is reported rather than left to accumulate unnoticed.
		/// </summary>
		private List<string> ExistingGoldens()
		{
			if (!Directory.Exists(GoldensDirectory))
				return new List<string>();
			return
				Directory.EnumerateFiles(GoldensDirectory, "*", SearchOption.AllDirectories)
					.Select(path => Path.GetRelativePath(GoldensDirectory, path).Replace('\\', '/'))
					.OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
					.ToList();
		}

		/// <summary>
		/// The pass itself: every case translates and matches its golden, and the set of golden files is exactly the set
		/// the cases claim, so that neither a statement nobody looks at nor a file nothing produces can sit in the tree.
		/// </summary>
		/// <remarks>
		/// One case rather than one per corpus entry because the statement cases have to run in order (a table is
		/// created once, and the scratch table is created, altered and dropped), and because the set comparison needs
		/// every case's answer. A test that needed its siblings to have run first would give the wrong answer under the
		/// name filters AGENTS.md runs the suite with.
		/// </remarks>
		[Test]
		public void EveryGeneratedStatementMatchesItsGolden()
		{
			bool updating = Updating;
			List<string> problems = new List<string>();
			HashSet<string> claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			int written = 0;
			int deleted = 0;

			foreach (TranslationCase translationCase in Cases())
			{
				// Claimed before it is generated, not after: a golden belongs to the case named on it whether or not translating
				// that case worked. Claimed afterwards, a case that threw leaves its file unclaimed - reported a second time as a
				// golden nobody produces, and in an update run deleted outright, which is the one thing these files may never
				// lose: there is no reference runtime to regenerate them from.
				claimed.Add(translationCase.GoldenFileName);

				string generated;
				try
				{
					generated = Generate(translationCase);
				}
				catch (Exception exception)
				{
					problems.Add(String.Format("{0}: translating failed: {1}", translationCase, FrontendFixture.FlattenMessages(exception)));
					continue;
				}

				string normalized = Normalize(generated);

				if (String.IsNullOrEmpty(normalized))
				{
					problems.Add(String.Format("{0}: the device generated nothing. A case that pins an empty translation pins nothing; find out what stopped generating.", translationCase));
					continue;
				}

				if (updating)
				{
					WriteGolden(translationCase.GoldenFileName, normalized);
					written++;
					continue;
				}

				string golden = ReadGolden(translationCase.GoldenFileName);
				if (golden == null)
					problems.Add(String.Format("{0}: no golden file. Create \"{1}\" by running with {2}=1.", translationCase, translationCase.GoldenFileName, UpdateVariable));
				else if (golden != normalized)
					problems.Add(String.Format("{0}: the generated SQL no longer matches \"{1}\". {2}", translationCase, translationCase.GoldenFileName, FirstDifference(golden, normalized)));
			}

			foreach (string existing in ExistingGoldens())
			{
				if (claimed.Contains(existing))
					continue;
				if (updating)
				{
					File.Delete(GoldenPath(existing));
					deleted++;
				}
				else
					problems.Add(String.Format("\"{0}\" is a golden no case produces. Delete it, or find out which case stopped being translated.", existing));
			}

			if (updating)
				Assert.Fail(String.Format("{0}=1: wrote {1} golden file(s) and deleted {2}. An update run always fails, so that it cannot be mistaken for a passing one - the diff is the review, so read it before committing it.{3}", UpdateVariable, written, deleted, Report(problems)));

			if (problems.Count > 0)
				Assert.Fail(String.Format("{0} generated statement(s) or golden file(s) do not agree with the checked-in set. The expected values may never be edited to make a change pass - see the remarks on this class. Run with {1}=1 to rewrite them, then read every difference.{2}", problems.Count, UpdateVariable, Report(problems)));
		}

		/// <summary>
		/// What the device refuses, which is as much a part of its behaviour as the text it produces: an expression it
		/// cannot push down must raise rather than silently come back translated or half-translated, and a table it cannot
		/// hold must be refused while it is compiled rather than created and then unreadable.
		/// </summary>
		[Test]
		public void TheDeviceRefusesWhatItCannotTranslate()
		{
			List<string> problems = new List<string>();
			foreach (UnsupportedCase unsupported in SharedUnsupportedCases.Concat(UnsupportedCases))
			{
				try
				{
					if (unsupported.Kind == TranslationCaseKind.Statement)
					{
						Execute(unsupported.D4);
						problems.Add(String.Format("{0}: expected error {1}, but the statement ran.", unsupported.Name, unsupported.ErrorCode));
					}
					else
					{
						string translated = TranslateQuery(unsupported.D4);
						problems.Add(String.Format("{0}: expected error {1}, but the expression translated to: {2}", unsupported.Name, unsupported.ErrorCode, translated));
					}
				}
				catch (Exception exception)
				{
					if (FindError(exception, unsupported.ErrorCode) == null)
						problems.Add(String.Format("{0}: expected error {1}, but the failure was: {2}", unsupported.Name, unsupported.ErrorCode, FrontendFixture.FlattenMessages(exception)));
				}
			}

			Assert.That(problems, Is.Empty, String.Join("\n  ", problems));
		}

		/// <summary>
		/// The key a declaration with no key clause infers, which the generated SQL cannot show: a device table whose
		/// every column is a picture gets a key of no columns and so no index at all, and SQL with no index in it says
		/// nothing about whether a key was inferred. The catalog is asked instead, through the script the engine writes for
		/// the table.
		/// </summary>
		/// <remarks>
		/// The two tables are the corpus's own, created by the statement cases in the fixture's set-up. The in-memory
		/// device infers a wider key for the same declaration - it compares Binary and Graphic, and the key-inference
		/// probes of the coverage script BinaryComparison.d4 hold that - so this is the device half of one principle and
		/// not a contradiction of it.
		/// </remarks>
		[Test]
		public void TheInferredKeyIsOverWhatTheDeviceCanCompare()
		{
			Assert.That
			(
				EvaluateString("Script(ObjectName('KeylessWithBinary'))"),
				Does.Contain("key { .ID }"),
				"A keyless table of an Integer and a Binary column in a SQL device must infer its key over the Integer column alone: the device maps no comparison for Binary, and a key over a column it cannot compare is one it would refuse."
			);

			Assert.That
			(
				EvaluateString("Script(ObjectName('KeylessBinaryOnly'))"),
				Does.Contain("key {  }"),
				"A keyless table of nothing but a Binary column in a SQL device must infer a key of no columns, which is a table of one row - what the engine did before Binary became an orderable type, and what feat-let-a-sql-device-key-a-binary-column owns."
			);
		}
		
		/// <summary>
		/// The key a table copied from an expression ends up with. That form copies the expression's keys rather than
		/// inferring any, and the engine's inference over a keyless expression includes a picture column, so the copy is
		/// narrowed to the keys the device can hold - and when that leaves none, the same device-aware inference the
		/// column-naming form uses supplies one. The generated SQL cannot show this either: a key of no columns gets no
		/// index, and an index over one column says nothing about which key lost the other.
		/// </summary>
		/// <remarks>
		/// A whole key is dropped rather than trimmed, because trimming would be a stronger constraint than the source's
		/// and could displace a sibling key the device can hold; Compiler.NarrowCopiedKeysToWhatTheDeviceCanHold's remark
		/// is where that reasoning is. The first three tables are the corpus's own, created by the statement cases in the
		/// fixture's set-up, and the key of the third one is also the key whose enforcement its golden shows. The fourth
		/// is the one pair the set-up creates outside the corpus, and it is the only one of the four that tells dropping a
		/// key from trimming it: the other three end up with the same key either way.
		/// </remarks>
		[Test]
		public void TheKeyCopiedFromAnExpressionIsNarrowedToWhatTheDeviceCanHold()
		{
			Assert.That
			(
				EvaluateString("Script(ObjectName('CreateFromKeyless'))"),
				Does.Contain("key { .PID }"),
				"A table copied from a keyless expression of an Integer and a Binary column must be keyed over the Integer column alone: the key the expression carried names the Binary column, which the device cannot compare and so would refuse."
			);

			Assert.That
			(
				EvaluateString("Script(ObjectName('CreateFromBinaryOnly'))"),
				Does.Contain("key {  }"),
				"A table copied from an expression of nothing but a Binary column must be keyed over no columns, which is the table of one row the column-naming form gets for the same columns - not the copied key over the Binary column, which the device would refuse."
			);

			Assert.That
			(
				EvaluateString("Script(ObjectName('CreateFromKeylessWithRow'))"),
				Does.Contain("key { .PID }"),
				"The table whose golden shows the key being checked before its row was inserted must be the one keyed over the Integer column, or that golden pins the enforcement of some other key."
			);

			string copiedFromTwoKeys = EvaluateString(String.Format("Script(ObjectName('{0}'))", CopiedFromTwoKeysTableName));

			Assert.That
			(
				copiedFromTwoKeys,
				Does.Contain("key { .TID }"),
				"A table copied from a source keyed both over an Integer column and over a Binary one must keep the Integer key: it is the one key of the two the device can hold."
			);

			Assert.That
			(
				copiedFromTwoKeys,
				Does.Not.Contain("key {  }"),
				"The key the device cannot hold must be dropped whole, not trimmed to the columns it can: trimming the Binary column out of it leaves a key of no columns, which says the table holds one row, beside a perfectly good key over the Integer column."
			);
		}

		/// <summary>
		/// A read the recorder has no answer for fails rather than coming back empty, and the statement it refused is the one
		/// the corresponding query golden holds. The first half is what makes every golden above trustworthy: a recording
		/// connection that quietly answered nothing would let a device that generated nothing look like a device that
		/// generated the right thing.
		/// </summary>
		/// <remarks>
		/// The second half holds the two emitting paths together, and is the only case that reaches the second one. A query
		/// golden comes from D4ToSQL, which emits the device plan node's statement as the compiler left it. A real read does
		/// not go that way: SQLDeviceSession.InternalExecute builds an SQLTable, which <i>rebuilds</i> the statement before
		/// emitting it and can change it on the way - a deferred column becomes a case expression and a cursor restart
		/// appends a key condition (SQLTable's constructor and its GetMainCursor, in libraries/SQLDevice/Source/SQLDevice.cs).
		/// Nothing else here goes down that path, so without this a change that touched only it would leave every query
		/// golden green while what a database server actually receives had moved. Reading a device table is also the shape
		/// that asks for a cursor and that no case arms, which is why the two halves are one test.
		/// </remarks>
		[Test]
		public void ReadingADeviceTableIsRefusedRatherThanAnsweredWithNothing()
		{
			// The Query.Table case's expression, read through the engine for real. A foreach rather than exists: an exists
			// reaches the device as a scalar select, which is emitted on the same path D4ToSQL uses and would hold nothing
			// together.
			const string tableRead = "Employee";

			Exception failure = Assert.Catch(() => Execute(String.Format("foreach row in {0} do begin end;", tableRead)));

			Assert.That
			(
				FrontendFixture.FlattenMessages(failure),
				Does.Contain("has no answer for this cursor"),
				"Reading a device table through the recording connection must fail, because the recorder has no row to answer with and will not pretend the table is empty."
			);

			Assert.That
			(
				Recorded(),
				Does.Contain(TranslateQuery(tableRead)),
				"The statement the device handed the connection for a real read is not the text D4ToSQL emits, so the query goldens pin text no database server is sent. Read both before touching a golden."
			);
		}

		/// <summary>
		/// A device session holds one connection for the statements of the transaction it is in, so a statement issued while
		/// a query is still reading makes the session take the connection back - and taking it back must never fail the
		/// statement that wanted it. The query being set aside here is read through a static cursor, whose remaining rows the
		/// device buffers before it gives the connection up, and the fetch that buffering needs is refused: the statement
		/// being served has nothing to do with that, and the failure belongs to the query that was set aside, where the next
		/// read of it finds it.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This is the cursor switch at SQLDeviceSession.RequestConnection in libraries/SQLDevice/Source/SQLDevice.cs.
		/// Before bug-freeing-a-connection-destroys-the-statement-that-needed-it the refused fetch came out of the switch and
		/// landed on the inner statement, which had not reached the database at all - so the recording is the sharper half of
		/// what is asserted here: the statement reported a key-constraint failure while the connection had been asked to run
		/// nothing whatever on its behalf. bug-a-failed-device-query-breaks-the-next-statement closed the other way of
		/// failing, where the query holding the connection had already been refused.
		/// </para>
		/// <para>
		/// A static cursor needs no one to write <c>type static</c> in ordinary use - an insert, an update, a delete and a
		/// <c>var</c> operand all push a static cursor context over their target - but a cursor definition that does not say
		/// which type it wants is dynamic, so this one says it. Twelve rows against a buffer of ten
		/// (SQLDeviceCursor.DefaultBufferSize) put the refused fetch past the first buffer fill, which is what makes the
		/// switch read at all.
		/// </para>
		/// <para>
		/// The key check is armed on its where clause rather than on the <c>case when not(exists(</c> shape the corpus's
		/// cases use, because an arming outlives the case that made it: a fragment naming this table's own key condition
		/// cannot answer another case's key check, and the table read falls through it to the refusing arming, which is what
		/// the order of the two depends on.
		/// </para>
		/// </remarks>
		[Test]
		public void TakingAConnectionBackFromAFailingReadDoesNotFailTheStatementThatWantedIt()
		{
			// The key check the engine makes before an insert into this table, which has to be answered for the insert to be
			// issued at all; 1 means "this key is not already there".
			const string keyCheckFragment = @"where (""T1"".""ID"" = @P1)";

			// Enough rows to outlast the device cursor's first buffer fill, so that the rest of them are still unread when
			// the connection is taken back.
			const int rowsBeforeTheRefusal = 12;

			Execute(String.Format("create table {0} in {1} {{ ID : Integer, key {{ ID }} }};", CursorSwitchTableName, DeviceName));
			Execute("SQLRecorderClear();");
			// A D4 string is delimited by whichever quote opened it, so the double quotes of the fragment need no escaping.
			Execute(String.Format("SQLRecorderArmCursor('{0}', 'dummy1', 1);", keyCheckFragment));
			Execute(String.Format(@"SQLRecorderArmRefusingCursor('""{0}""', 'ID', {1});", CursorSwitchTableName, rowsBeforeTheRefusal));

			Exception failure = Assert.Catch
			(
				() => Execute
				(
					String.Format
					(
						@"foreach var LRow in {0} capabilities {{ navigable }} isolation none type static do
	insert table {{ row {{ LRow.ID + 100 ID }} }} into {0};",
						CursorSwitchTableName
					)
				)
			);

			string recorded = Recorded();

			Assert.That
			(
				recorded,
				Does.Contain(keyCheckFragment),
				String.Format
				(
					"The insert's key check never reached the connection. Either taking the connection back from the read failed and that failure was reported as the insert's own, before the insert had asked the connection for anything - which is the defect this case is about - or the device's emitted key check has changed and the arming no longer matches it. What the connection was asked to run was:\n{0}",
					recorded
				)
			);

			Assert.That
			(
				recorded,
				Does.Contain(String.Format(@"insert into ""{0}""", CursorSwitchTableName)),
				String.Format
				(
					"The insert's key check reached the connection and the insert itself did not, so the key check must have been answered as though the key were already there. What the connection was asked to run was:\n{0}",
					recorded
				)
			);

			Assert.That
			(
				FindError(failure, CursorFailedErrorCode),
				Is.Not.Null,
				String.Format
				(
					"The refused fetch must be reported against the query that was set aside, on the next read of it, as error {0} - not against the statement the connection was taken back for. The failure was: {1}",
					CursorFailedErrorCode,
					FrontendFixture.FlattenMessages(failure)
				)
			);
		}

		/// <summary>
		/// An operator the device has no map for is evaluated by the engine and sent as a parameter where its operands come from
		/// outside the query. The device compiles it again from its text to do that, and a name in it has to mean what it meant
		/// in the statement: a variable, although a row variable declared after it has a column of that name, and a column of the
		/// row an enclosing foreach is on. The first was read as the column, a wrong answer with no error, and the second
		/// failed with <i>Unknown identifier</i>.
		/// </summary>
		/// <remarks>
		/// The operator raises its operand as an error, because the recorder records what type a parameter has and not its value.
		/// </remarks>
		[TestCase("LID", TestName = "AVariableInAnUnmappedOperatorKeepsItsMeaning")]
		[TestCase("LoopID", TestName = "AForeachColumnInAnUnmappedOperatorKeepsItsMeaning")]
		public void ANameInAnUnmappedOperatorKeepsItsMeaning(string name)
		{
			Execute("create session operator RaiseOperand(const AValue : Integer) : Integer begin raise Error('The operand is ' + AValue.ToString()); end;");
			try
			{
				Exception failure = Assert.Catch
				(
					() => Execute
					(
						String.Format
						(
							@"begin
	var LID := 2;
	var LRow : row {{ LID : Integer }} := row {{ 99 LID }};
	var LCount : Integer;
	foreach row in table {{ row {{ 2 LoopID }} }} do
		LCount := Count(Employee where ID >= RaiseOperand({0}));
end;",
							name
						)
					)
				);

				Assert.That(FrontendFixture.FlattenMessages(failure), Does.Contain("The operand is 2"));
			}
			finally
			{
				Execute("drop operator RaiseOperand(const Integer);");
			}
		}

		/// <summary>
		/// The device opened its connections through the recorder, at the unreachable server the create device statement
		/// names - which is the evidence that these goldens were produced without a database server anywhere.
		/// </summary>
		[Test]
		public void TheDeviceConnectedOnlyThroughTheRecorder()
		{
			foreach (string connection in RecordedConnections())
				Assert.That(connection, Does.Contain(UnreachableServerName), String.Format("The device opened a connection to something other than the unreachable placeholder server: {0}", connection));
		}

		/// <summary>
		/// Every connection string the device built carries the settings it defaults for compatibility with the release
		/// before this one. The create device statement names a server, a database and integrated security and nothing
		/// else - the shape of nearly every device definition a customer has - so whatever a default has to supply for
		/// such a definition to keep connecting has to be in the string the device handed its connection class.
		/// </summary>
		/// <remarks>
		/// The device's own ConnectionParameters setting still overrides these: SQLDevice.GetConnectionParameters applies
		/// it after the connection-string builder has run. That precedence is not asserted here because this fixture's
		/// device is created once and shared by every case; it is stated where the default is set.
		/// </remarks>
		[Test]
		public void EveryConnectionCarriesTheDevicesCompatibilityDefaults()
		{
			if (RequiredConnectionStringText.Length == 0)
				Assert.Pass("This device defaults nothing into the connection strings it builds.");

			foreach (string connection in RecordedConnections())
				foreach (string required in RequiredConnectionStringText)
					Assert.That
					(
						connection,
						Does.Contain(required),
						String.Format("A device definition that names nothing but its server, database and security must still get {0}, and this connection string has not got it: {1}", required, connection)
					);
		}

		/// <summary>At most this many of the problems are listed; a failure that names every file of the corpus is unreadable.</summary>
		private const int ReportLimit = 25;

		private static string Report(List<string> problems)
		{
			if (problems.Count == 0)
				return String.Empty;
			StringBuilder result = new StringBuilder();
			foreach (string problem in problems.Take(ReportLimit))
				result.Append("\n  ").Append(problem);
			if (problems.Count > ReportLimit)
				result.Append(String.Format("\n  ... and {0} more.", problems.Count - ReportLimit));
			return result.ToString();
		}

		/// <summary>Where two texts first differ, as a line number and the two lines, so that a failure says what changed.</summary>
		private static string FirstDifference(string expected, string actual)
		{
			string[] expectedLines = expected.Split('\n');
			string[] actualLines = actual.Split('\n');
			for (int index = 0; index < Math.Max(expectedLines.Length, actualLines.Length); index++)
			{
				string expectedLine = index < expectedLines.Length ? expectedLines[index] : "<end of file>";
				string actualLine = index < actualLines.Length ? actualLines[index] : "<end of file>";
				if (expectedLine != actualLine)
					return String.Format("First difference at line {0}:\n    golden:    {1}\n    generated: {2}", index + 1, Excerpt(expectedLine), Excerpt(actualLine));
			}
			return "The two texts differ although no line does, so the difference is in the line endings.";
		}

		private const int ExcerptLength = 160;

		private static string Excerpt(string line)
		{
			return line.Length <= ExcerptLength ? line : line.Substring(0, ExcerptLength) + "...";
		}
	}
}
