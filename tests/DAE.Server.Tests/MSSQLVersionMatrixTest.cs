/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Runtime.Data;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	using D4 = Alphora.Dataphor.DAE.Language.D4;

	/// <summary>
	/// What the SQL Server device makes of the server it is pointed at, on the server named by the environment variable
	/// DATAPHOR_TEST_MSSQL; the whole fixture is ignored where that is not set.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is the fixture the supported-version matrix in docs/users-guide/dataphor-service.md is measured with: pointed at
	/// one SQL Server version after another it asks the questions that are version-sensitive and that no other pass asks.
	/// First, whether the device reads the server's version at all - DetermineVersion is the first statement the device
	/// issues and it parses the string serverproperty('productversion') returns, so an unexpected version string is the
	/// first thing that can fail against a server nobody has tried. Second, whether starting the device still creates its
	/// database, which goes through the sysdatabases compatibility view and is therefore one more thing a later SQL Server
	/// could take away. Third, what the device makes of a table that already exists on the server, which is how a
	/// deployment adopts a schema it did not create: SQL Server has had date, time, datetime2 and datetimeoffset since
	/// 2008 and the device's column filter accepts only the first two, so a schema using the other two loses columns, on
	/// every version in the matrix - as does one using hierarchyid, which the filter does not name either, where geography
	/// and geometry reconcile as the device's two opaque types. Fourth, what the device <em>creates</em> - the ordinary case, a D4 create table in a device - declares and
	/// can then hold, which is a question about the data definition the device emits and so about the server that has to
	/// accept it.
	/// </para>
	/// <para>
	/// Both devices this suite otherwise drives live are reconciliation masters that create their own tables
	/// (LiveDeviceTest); nothing before this fixture read an existing schema off a real server, so nothing exercised
	/// ShouldIncludeColumn, FindScalarType or the sys.columns query the device builds against anything but the golden files.
	/// </para>
	/// <para>
	/// The device is created in the MSSQLDevice library and the reconciled table variable therefore lands there too. A library
	/// of its own would be tidier, but an object in General - the session's default library - may not reference a device in a
	/// library General does not require, and MSSQLDevice requires itself trivially.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: it starts a server, and two engines in one process share the engine's static state (see the note
	// on TestServerInstance).
	[TestFixture]
	public class MSSQLVersionMatrixTest
	{
		/// <summary>The database this pass puts its device and its tables in, on the server DATAPHOR_TEST_MSSQL names.</summary>
		private const string DatabaseName = "DataphorVersionMatrix";

		/// <summary>The library the device and the reconciled table variable are created in; see the fixture's remarks.</summary>
		private const string LibraryName = "MSSQLDevice";

		private const string DeviceName = "MatrixDevice";
		private static string QualifiedDeviceName => LibraryName + "." + DeviceName;

		/// <summary>The table created on the server directly, for the device to find when it reconciles.</summary>
		private const string TableName = "MatrixTypes";

		/// <summary>
		/// What the reconciled table variable is called: the library it landed in, the SQL schema the table is in, and the
		/// table's own name.
		/// </summary>
		/// <remarks>
		/// The SQL schema is part of the D4 name because this device's Schema attribute is not set - SQLDevice.GetServerTableName
		/// leaves the schema out of the name only for the one schema that attribute names - so a deployment adopting a dbo
		/// schema gets table variables called Library.dbo.Table unless it sets Schema = "dbo" on the device.
		/// </remarks>
		private static string QualifiedTableName => LibraryName + ".dbo." + TableName;

		/// <summary>A second table, every column of which the device maps, for the nothing-was-excluded case.</summary>
		private const string MappedTableName = "MatrixMappedTypes";

		private static string QualifiedMappedTableName => LibraryName + ".dbo." + MappedTableName;

		/// <summary>
		/// A second device, whose reconciliation mode includes <c>command</c>, so that a D4 <c>create table</c> in it issues the
		/// data definition on the server. The fixture's first device is in mode <c>none</c>, which reconciles nothing and issues
		/// nothing (SQLDevice's DDL path tests the mode before it executes), so it cannot show what the device creates.
		/// </summary>
		private const string CreateDeviceName = "MatrixCreateDevice";

		/// <summary>The table the device itself creates, from a D4 definition, for the two cases that read what it declared.</summary>
		private const string CreatedTableName = "MatrixCreated";

		private static string QualifiedCreatedTableName => LibraryName + "." + CreatedTableName;

		/// <summary>
		/// Chinese, Greek and Cyrillic beside a letter a Latin-1 code page does hold, so that a value coming back with only the
		/// accented letter intact is recognisable as one converted to a code page rather than lost some other way. The same probe
		/// as StoreContractTests and MSSQLTextParameterTest use, which is what makes the three results comparable.
		/// </summary>
		private const string TextProbe = "中文 αβγ Привет é";

		/// <summary>
		/// The D4 that creates <see cref="CreatedTableName"/> in the command-mode device and puts the probe in both of its text
		/// columns. <c>Name</c> takes whatever the device declares a D4 string column; <c>Legacy</c> asks for a single-byte column
		/// by name, which is the documented per-column opt-out (<c>SQLScalarType.DomainName</c> reads the tag in front of the
		/// device's own type name).
		/// </summary>
		private static string CreateTheTableThroughTheDevice =>
			String.Format
			(
				@"create table {0} in {1}
	{{
		ID : Integer,
		Name : String tags {{ Storage.Length = ""40"" }},
		Legacy : String tags {{ Storage.Length = ""40"", Storage.DomainName = ""varchar(40)"" }},
		key {{ ID }}
	}};
insert table {{ row {{ 1 ID, ""{2}"" Name, ""{2}"" Legacy }} }} into {0};
",
				CreatedTableName,
				CreateDeviceName,
				TextProbe
			);

		/// <summary>The library folders the server carries: the device and the two libraries it requires.</summary>
		private static readonly string[] Libraries = ["Connection", "SQLDevice", "MSSQLDevice"];

		/// <summary>
		/// One column per SQL Server type whose reconciliation is in question, created on the server by this pass rather than
		/// by the device. Every type here has existed since SQL Server 2008, so every version in the matrix has all of them.
		/// </summary>
		/// <remarks>
		/// The last three are the server's own assembly-implemented types, and they are here because a column of one of them
		/// used not to reach the reconciliation at all rather than be excluded by it; the entry for each in
		/// <see cref="ExpectedColumns"/> says what that was and what each reconciles as now. They are nullable columns beside
		/// the key rather than part of it, so that this table keeps a key of its own and adopts whatever the device makes of
		/// them: a table with no key of its own holding a shape column is refused, which
		/// <see cref="TheDeviceRefusesAKeylessTableHoldingAShapeColumn"/> reads over a table of its own. Two of the three could
		/// not be key columns anyway: SQL Server refuses a geometry or a geography column as an index key column with error
		/// 1978. A hierarchyid column can be one, measured on the same server and date as the rest.
		/// </remarks>
		private const string CreateTheTable =
			"create table " + TableName + " (" +
				" Id int not null primary key," +
				" DateTimeColumn datetime null," +
				" DateColumn date null," +
				" TimeColumn time null," +
				" DateTime2Column datetime2 null," +
				" DateTimeOffsetColumn datetimeoffset null," +
				" VarcharColumn varchar(30) null," +
				" NVarcharColumn nvarchar(30) null," +
				" NCharColumn nchar(10) null," +
				" NVarcharMaxColumn nvarchar(max) null," +
				" GeographyColumn geography null," +
				" GeometryColumn geometry null," +
				" HierarchyIdColumn hierarchyid null" +
			");";

		/// <summary>
		/// A table of nothing but types the device maps, so that the device has one table to reconcile with no column left out:
		/// what ATableWithNothingExcludedCarriesNoReport reads.
		/// </summary>
		private const string CreateTheMappedTable =
			"create table " + MappedTableName + " (" +
				" Id int not null primary key," +
				" DateTimeColumn datetime null," +
				" VarcharColumn varchar(30) null" +
			");";

		/// <summary>A third table, with no unique index of its own and a geography column, which the device must refuse.</summary>
		private const string KeylessShapeTableName = "MatrixKeylessShape";

		private static string QualifiedKeylessShapeTableName => LibraryName + ".dbo." + KeylessShapeTableName;

		/// <summary>The geography column of that table, which is what the refusal has to name.</summary>
		private const string KeylessShapeColumnName = "Region";

		/// <summary>
		/// That table: an int and a geography column, no primary key and no unique index, so the reconciliation has to impose
		/// a key over both; what TheDeviceRefusesAKeylessTableHoldingAShapeColumn reads.
		/// </summary>
		private const string CreateTheKeylessShapeTable =
			"create table " + KeylessShapeTableName + " (" +
				" Id int not null," +
				" " + KeylessShapeColumnName + " geography null" +
			");";

		/// <summary>
		/// What the device is expected to make of each column of the table above: the D4 type it reconciles to and the
		/// Storage.Length tag it carries, or null for a column the device drops.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This is a characterization of what the device does today, not a statement of what it ought to do, and some of the
		/// entries record a limitation or a defect rather than a design.
		/// </para>
		/// <para>
		/// datetime2 and datetimeoffset are dropped, and that is a documented limitation rather than a defect waiting to be
		/// fixed. Neither type is mapped, and MSSQLDevice.ShouldIncludeColumn says why: a datetime2 column read through the
		/// device's one DateTime mapping would silently lose its sub-second part, and D4 has no time-zone-aware type to map
		/// datetimeoffset to at all. feat-mssql-datetime2-column-mapping is where a mapping would come from. What changed is
		/// that the exclusion is no longer silent: the device now logs a warning naming each column it left out and records
		/// them in the reconciled table variable's Storage.ExcludedColumns tag, which NamesTheColumnsItLeftOut asserts.
		/// The two entries below stay null while the types stay unmapped; a release that maps one changes its entry, and the
		/// failure message on that branch asks for what the device makes of it.
		/// </para>
		/// <para>
		/// NVarcharColumn's length is 30 for an nvarchar(30), and that is the entry worth watching. It used to be 60: the
		/// device's reconciliation query selected sys.columns.max_length, which is a count of bytes, and the length
		/// SQLDevice.GetDeviceTables reads is a count of characters - so every Unicode column reconciled twice as wide as it
		/// is, and the length constraint the engine compiled from it admitted strings the server would refuse on the write.
		/// The query now halves the byte count for an nchar or nvarchar column
		/// (bug-device-reconciled-length-is-not-a-character-count), which is what makes this entry equal to the width the
		/// column was declared with. NCharColumn is the fixed-length half of the same arm.
		/// </para>
		/// <para>
		/// NVarcharMaxColumn's length is -1, and that entry is the other end of the halving. SQL Server reports -1 for an
		/// (n)varchar(max) column, meaning it declared no bound at all, and the device passes that through untouched -
		/// T-SQL's -1 / 2 is 0, so halving it would give a column whose length constraint admits nothing but the empty
		/// string. AnUnboundedColumnTakesNoLengthConstraint below reads what GetDeviceTables then does with it.
		/// </para>
		/// <para>
		/// The three columns at the end - geography, geometry and hierarchyid - are SQL Server's assembly-implemented types,
		/// and their entries began as the reproduction of bug-a-spatial-column-vanishes-from-reconciliation. A column of one
		/// of those three used to be left out <em>without</em> being reported: the device's catalog query joined each column
		/// to the system type behind it with an inner join, and SQL Server gives all three the system type id 240, which is
		/// no type's own id - so the row was dropped before ShouldIncludeColumn ever saw it and the column was invisible
		/// rather than excluded. geography and geometry now reconcile, as SQLDevice.MSSQLGeography and
		/// SQLDevice.MSSQLGeometry with no Storage.Length (feat-sql-server-spatial-types): SQL Server's own serialization of
		/// the shape, carried unchanged. hierarchyid is still dropped for want of a mapping, like the datetime2 pair, and its
		/// entry is asserted twice over: ReconcilesAPreExistingSchema reads it as a column that must not reconcile, and
		/// NamesTheColumnsItLeftOut reads it through ColumnsExpectedToBeExcluded as a column the table variable must
		/// <em>name</em>, which is the half the vanishing column failed.
		/// </para>
		/// </remarks>
		private static readonly Dictionary<string, (string D4Type, string StorageLength)> ExpectedColumns =
			new Dictionary<string, (string, string)>
			{
				{ "Id", ("System.Integer", null) },
				{ "DateTimeColumn", ("System.DateTime", null) },
				{ "DateColumn", ("System.Date", null) },
				{ "TimeColumn", ("System.Time", null) },
				{ "DateTime2Column", (null, null) },
				{ "DateTimeOffsetColumn", (null, null) },
				{ "VarcharColumn", ("System.String", "30") },
				{ "NVarcharColumn", ("System.String", "30") },
				{ "NCharColumn", ("System.String", "10") },
				{ "NVarcharMaxColumn", ("System.String", "-1") },
				{ "GeographyColumn", ("SQLDevice.MSSQLGeography", null) },
				{ "GeometryColumn", ("SQLDevice.MSSQLGeometry", null) },
				{ "HierarchyIdColumn", (null, null) }
			};

		private TestServerInstance _instance;

		/// <summary>What the server says it is, recorded for the matrix row this run produces.</summary>
		private string _productVersion;
		private string _edition;
		private string _collation;

		/// <summary>Whatever Reconcile returned, one error per row, read once in the setup because reconciling twice is not the same act.</summary>
		private List<Exception> _reconciliationErrors;

		[OneTimeSetUp]
		public void BuildTheServerAndReconcile()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("measure what the SQL Server device makes of a SQL Server version"));

			string master = TestEnvironment.MSSQLConnectionStringFor("master");
			_productVersion = TestEnvironment.QueryMSSQL(master, "select cast(serverproperty('productversion') as nvarchar(128))");
			_edition = TestEnvironment.QueryMSSQL(master, "select cast(serverproperty('edition') as nvarchar(128))");

			// Dropped rather than emptied, so that starting the device below exercises ShouldEnsureDatabase - the device's
			// create-the-database-if-absent path, which reads the sysdatabases compatibility view and is therefore one more
			// thing a later SQL Server could take away. Single-user first because a connection left by an earlier run would
			// otherwise block the drop; this database is this pass's own, as the databases EmptyMSSQLDatabase prepares are.
			TestEnvironment.ExecuteOnMSSQL
			(
				master,
				String.Format
				(
					"if db_id('{0}') is not null begin alter database [{0}] set single_user with rollback immediate; drop database [{0}]; end",
					DatabaseName
				)
			);

			_instance = new TestServerInstance("VersionMatrix", Libraries);
			try
			{
				_instance.Server.Start();
				_instance.ExecuteScript
				(
					String.Format
					(
						"EnsureLibraryRegistered('{0}');\r\n" +
							"SetLibrary('{0}');\r\n" +
							"{2}" +
							"Diagnostics.EnsureDeviceStarted('{1}');\r\n",
						LibraryName,
						DeviceName,
						// Reconciliation mode none: this pass reconciles once, by the Reconcile call below, so that what the
						// device made of the schema is read at a point of this fixture's choosing rather than as a side effect.
						TestEnvironment.MSSQLDeviceDefinition(DeviceName, DatabaseName, "none")
					)
				);

				// After the device has started, because the device is what created the database. The collation recorded is the
				// database's rather than the server's: it is the database collation that decides what a varchar column holds.
				_collation = TestEnvironment.QueryMSSQL(master, String.Format("select cast(databasepropertyex('{0}', 'collation') as nvarchar(128))", DatabaseName));
				TestContext.Progress.WriteLine
				(
					"SQL Server {0}, {1}, database collation {2}",
					_productVersion,
					_edition,
					_collation ?? "(the device did not create the database)"
				);

				// The schema the device did not make, for the reconciliation cases to read.
				TestEnvironment.ExecuteOnMSSQL(TestEnvironment.MSSQLConnectionStringFor(DatabaseName), CreateTheTable + CreateTheMappedTable + CreateTheKeylessShapeTable);
				_reconciliationErrors = Reconcile();

				// The other half of the fixture, and deliberately after the reconciliation so that the table the device creates
				// is not among the ones it found. A second device because this one is in reconciliation mode none, and SQLDevice
				// tests the mode before it executes a data-definition statement - so a create table in this device would reach
				// the catalog and never reach the server.
				_instance.ExecuteScript
				(
					String.Format
					(
						"SetLibrary('{0}');\r\n" +
							"{1}" +
							"Diagnostics.EnsureDeviceStarted('{2}');\r\n" +
							"{3}",
						LibraryName,
						TestEnvironment.MSSQLDeviceDefinition(CreateDeviceName, DatabaseName, "command"),
						CreateDeviceName,
						CreateTheTableThroughTheDevice
					)
				);
			}
			catch
			{
				_instance.Dispose();
				_instance = null;
				throw;
			}
		}

		[OneTimeTearDown]
		public void StopTheServer()
		{
			if (_instance != null)
			{
				_instance.Dispose();
				_instance = null;
			}
		}

		private List<Exception> Reconcile()
		{
			List<Exception> errors = new List<Exception>();
			IServerSession session = _instance.Server.Connect(new SessionInfo("Admin", String.Empty, LibraryName));
			try
			{
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				try
				{
					// No transaction of this pass's own, which is how a deployment reconciles: the whole reconciliation runs in
					// SystemReconcileNode.InternalExecute while the cursor is opened, so it is the open call's own implicit
					// transaction that carries the table variables into the catalog, and ServerProcess.EndTransactionalCall
					// commits that at the end of the call.
					//
					// Reconcile returns its failures rather than raising them - one row per object it could not reconcile - so a
					// pass that only executed it would report a silent partial reconciliation as a success.
					IServerCursor cursor = process.OpenCursor(String.Format("Reconcile('{0}')", QualifiedDeviceName), null);
					try
					{
						while (cursor.Next())
							using (IRow row = cursor.Select())
								errors.Add((Exception)row["Error"]);
					}
					finally
					{
						process.CloseCursor(cursor);
					}
				}
				finally
				{
					session.StopProcess(process);
				}
			}
			finally
			{
				_instance.Server.Disconnect(session);
			}
			return errors;
		}

		/// <summary>
		/// The device reads the version of the server it is pointed at, and does not take it for SQL Server 7.0.
		/// DetermineVersion is the device's first statement and it takes the characters before the first dot of
		/// serverproperty('productversion') as an integer, so a server whose version string it cannot parse fails the device's
		/// start outright; MajorVersion then decides which catalog views the reconciliation queries use (sys.objects from 9,
		/// the sysobjects compatibility views below it) and IsMSSQL70 decides whether the device emits its support operators
		/// at all.
		/// </summary>
		/// <remarks>
		/// MajorVersion is read off the started device by reflection because the device assembly is loaded from the runtime
		/// layout at run time - that is what a library is - so this project cannot reference it. It is a device attribute like
		/// any other (a device definition may set "MajorVersion"), which is to say the engine sets it by reflection too.
		/// </remarks>
		[Test]
		public void TheDeviceReadsTheServerVersion()
		{
			// To this test's own output rather than only to the progress stream, so that the version a run was pointed at is in
			// the TRX a CI run uploads: CI supplies whatever LocalDB its image carries, and nothing else records which that was.
			TestContext.Out.WriteLine("SQL Server {0}, {1}, database collation {2}", _productVersion, _edition, _collation);

			Assert.That(_productVersion, Does.Match(@"^[0-9]+\."), "the server did not report a version of the shape the device parses, which is what DetermineVersion would fail on.");
			int reported = Int32.Parse(_productVersion.Substring(0, _productVersion.IndexOf('.')));

			Assert.That(DeviceProperty("MajorVersion"), Is.EqualTo(reported), "the device did not determine the server's major version.");
			Assert.That(DeviceProperty("IsMSSQL70"), Is.False, "the device took the server for SQL Server 7.0, which changes the SQL it emits.");
		}

		/// <summary>
		/// Starting the device created the database it was given, which is the device's ShouldEnsureDatabase path (on by
		/// default) and the normal one for a container or a fresh server. The setup dropped the database first, so the database
		/// existing now is the device's work.
		/// </summary>
		[Test]
		public void TheDeviceCreatesTheDatabaseItIsGiven()
		{
			Assert.That(_collation, Is.Not.Null, "the device did not create its database; EnsureDatabase reads the sysdatabases compatibility view, which this server may no longer have.");
		}

		/// <summary>
		/// What the device makes of a table that already existed on the server: which columns reach the reconciled table
		/// variable, as what D4 type, and with what Storage.Length, and what the table variable says about the columns the
		/// device left out. See ExpectedColumns for what is characterization and what is a recorded limitation.
		/// </summary>
		[Test]
		public void ReconcilesAPreExistingSchema()
		{
			// Every error but the one refusal TheDeviceRefusesAKeylessTableHoldingAShapeColumn asserts is exactly there.
			Assert.That(_reconciliationErrors.Where(error => !IsAbout(error, QualifiedKeylessShapeTableName)), Is.Empty, "Reconcile reported errors.");

			Schema.BaseTableVar tableVar = ReconciledTableVar(QualifiedTableName);

			Dictionary<string, (string, string)> reconciled = new Dictionary<string, (string, string)>();
			StringBuilder report = new StringBuilder();
			foreach (Schema.TableVarColumn column in tableVar.Columns)
			{
				string storageName = D4.MetaData.GetTag(column.MetaData, "Storage.Name", column.Name);
				string storageLength =
					column.MetaData == null || !column.MetaData.Tags.Contains("Storage.Length")
						? null
						: column.MetaData.Tags["Storage.Length"].Value;
				reconciled.Add(storageName, (column.DataType.Name, storageLength));
				report.AppendFormat("  {0} -> {1}{2}\r\n", storageName, column.DataType.Name, storageLength == null ? String.Empty : " Storage.Length " + storageLength);
			}
			TestContext.Progress.WriteLine("{0} reconciled on SQL Server {1} as:\r\n{2}", TableName, _productVersion, report);

			foreach (KeyValuePair<string, (string D4Type, string StorageLength)> expected in ExpectedColumns)
				if (expected.Value.D4Type == null)
					Assert.That(reconciled.ContainsKey(expected.Key), Is.False, String.Format("{0} now reconciles, which it did not before: record what the device makes of it.", expected.Key));
				else
					Assert.That(reconciled, Contains.Key(expected.Key).WithValue((expected.Value.D4Type, expected.Value.StorageLength)), String.Format("{0} did not reconcile as it did before.", expected.Key));

			Assert.That(reconciled.Keys, Is.SubsetOf(ExpectedColumns.Keys), "the device reconciled a column this fixture does not know about.");
		}

		/// <summary>
		/// A column the server declared with no length bound - <c>nvarchar(max)</c> - gets no length constraint and the wide
		/// end of the default field width, where a bounded column gets a constraint admitting its own width.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The three things SQLDevice.GetDeviceTables makes of the reported length, read together, because a number that is
		/// right for one of them and wrong for the others is what bug-device-reconciled-length-is-not-a-character-count was:
		/// the Storage.Length tag (ReconcilesAPreExistingSchema pins that one, for every column), the Frontend.Width tag a
		/// derived form sizes its field from, and the LengthValid constraint the engine enforces before a value reaches the
		/// server.
		/// </para>
		/// <para>
		/// Frontend.Width used to be 3 for an unbounded column - the clamp was written over the raw number, so a negative
		/// length came out at the narrow end of the range instead of the wide one, and a derived form showed a
		/// three-character field for a column that holds a string of any length.
		/// </para>
		/// </remarks>
		[Test]
		public void AnUnboundedColumnTakesNoLengthConstraint()
		{
			Schema.BaseTableVar tableVar = ReconciledTableVar(QualifiedTableName);

			Schema.TableVarColumn unbounded = ColumnByStorageName(tableVar, "NVarcharMaxColumn");
			Assert.That(ConstraintNames(unbounded), Is.Empty, "an nvarchar(max) column carries a length constraint, which can only have been compiled from a length the server did not declare.");
			Assert.That(D4.MetaData.GetTag(unbounded.MetaData, "Frontend.Width", null), Is.EqualTo("40"), "an nvarchar(max) column did not get the wide end of the default field width.");

			Schema.TableVarColumn bounded = ColumnByStorageName(tableVar, "NVarcharColumn");
			Assert.That(ConstraintNames(bounded), Is.EqualTo(new[] { "LengthValid" }), "an nvarchar(30) column did not get the one length constraint the reconciliation compiles.");
			Assert.That(D4.MetaData.GetTag(bounded.MetaData, "Frontend.Width", null), Is.EqualTo("30"), "an nvarchar(30) column did not get a field as wide as the column.");
		}

		/// <summary>The reconciled column whose Storage.Name tag is the given native column name.</summary>
		private static Schema.TableVarColumn ColumnByStorageName(Schema.BaseTableVar tableVar, string storageName)
		{
			foreach (Schema.TableVarColumn column in tableVar.Columns)
				if (D4.MetaData.GetTag(column.MetaData, "Storage.Name", column.Name) == storageName)
					return column;
			Assert.Fail(String.Format("{0} did not reconcile, so there is no column to read.", storageName));
			return null;
		}

		/// <summary>The names of the constraints on a column, for the two assertions above to compare whole.</summary>
		private static List<string> ConstraintNames(Schema.TableVarColumn column)
		{
			List<string> names = new List<string>();
			if (column.HasConstraints())
				foreach (Schema.TableVarColumnConstraint constraint in column.Constraints)
					names.Add(constraint.Name);
			return names;
		}

		/// <summary>
		/// The table variable says which columns the device left out of it, in a Storage.ExcludedColumns tag. That is the half of
		/// the report that is persisted with the catalog; the other half is a warning per column in the instance log, which
		/// nothing here can read.
		/// </summary>
		[Test]
		public void NamesTheColumnsItLeftOut()
		{
			Schema.BaseTableVar tableVar = ReconciledTableVar(QualifiedTableName);

			string excludedTag = D4.MetaData.GetTag(tableVar.MetaData, "Storage.ExcludedColumns", null);
			Assert.That(excludedTag, Is.Not.Null, "the reconciled table variable has no Storage.ExcludedColumns tag, so nothing on it says which columns the device left out.");
			TestContext.Progress.WriteLine("Storage.ExcludedColumns: {0}", excludedTag);

			// This is also what pins the fix to the sys.types join in MSSQLDevice.GetDeviceTablesExpression: before it, every
			// nvarchar column came back from the device's catalog query twice, and the second row appeared here as a column
			// called NVarcharColumn of native type sysname that the device had excluded - while the column itself reconciled.
			Assert.That(ExcludedColumnNames(excludedTag), Is.EquivalentTo(ColumnsExpectedToBeExcluded), String.Format("the tag does not name the columns the device left out; it reads \"{0}\".", excludedTag));
		}

		/// <summary>
		/// A table on the server with no unique index of its own and a geography column is refused, with the key-type error
		/// naming that column, while every other table of the same reconciliation adopts.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The reconciliation imposes a key over every column of a table that has none, and the geography column is on the
		/// table variable - mapped, neither excluded nor deferred - so the key covers it, and CheckSupported refuses a key over a
		/// type the device maps no comparison for (UnsupportedKeyType, 113221). That refusal is right: the imposed key reads the
		/// table with a distinct, and SQL Server cannot de-duplicate a geography column. Before feat-sql-server-spatial-types
		/// the column was excluded and the same table was refused earlier, with CannotAdoptKeylessTable naming the excluded
		/// column; the NOTE at SQLDevice.AnImposedKeyWouldCoverPartOfTheTable records why the predicate was not widened to keep
		/// that message. The remedy is the same either way: a unique index over the columns that identify a row.
		/// </para>
		/// <para>
		/// Read off the fixture's one reconciliation rather than a reconciliation of the one table, because the claim is half
		/// about the others: Device.Reconcile catches each table's failure and carries on, so the two keyed tables beside it -
		/// one of them holding a geography and a geometry column of its own - still adopt.
		/// </para>
		/// </remarks>
		[Test]
		public void TheDeviceRefusesAKeylessTableHoldingAShapeColumn()
		{
			List<Exception> refusals = _reconciliationErrors.Where(error => IsAbout(error, QualifiedKeylessShapeTableName)).ToList();
			Assert.That(refusals, Has.Count.EqualTo(1), String.Format("Reconcile did not report exactly one refusal of {0}.", KeylessShapeTableName));

			Assert.That
			(
				ErrorCodes(refusals[0]),
				Does.Contain(UnsupportedKeyTypeErrorCode),
				String.Format("the refusal is not the key-type error; it reads: {0}", refusals[0])
			);
			Assert.That(refusals[0].Message, Does.Contain("\"" + KeylessShapeColumnName + "\""), "the refusal does not name the geography column the imposed key could not hold.");

			Assert.That
			(
				_instance.Server.Catalog.IndexOfName(QualifiedKeylessShapeTableName),
				Is.LessThan(0),
				String.Format("the device adopted {0} anyway, with a key over a column it cannot compare.", KeylessShapeTableName)
			);

			ReconciledTableVar(QualifiedTableName);
			ReconciledTableVar(QualifiedMappedTableName);
		}

		/// <summary>
		/// SchemaException.Codes.UnsupportedKeyType, as the number: an error code is a compatibility surface, so the number is
		/// what a case should be asserting anyway.
		/// </summary>
		private const int UnsupportedKeyTypeErrorCode = 113221;

		/// <summary>Whether a reconciliation error is about the table variable of the given name, which its message names.</summary>
		private static bool IsAbout(Exception error, string qualifiedTableName)
		{
			return error.Message.Contains("\"" + qualifiedTableName + "\"", StringComparison.Ordinal);
		}

		/// <summary>The codes of every Dataphor error in the chain an error and its inner errors make.</summary>
		private static List<int> ErrorCodes(Exception error)
		{
			List<int> codes = new List<int>();
			for (Exception current = error; current != null; current = current.InnerException)
				if (current is DataphorException dataphorException)
					codes.Add(dataphorException.Code);
			return codes;
		}

		/// <summary>
		/// A table every column of which the device maps reconciles with no Storage.ExcludedColumns tag at all, rather than with
		/// an empty one: the report is added only where a column was actually excluded, so a deployment whose schema the device
		/// maps entirely gets exactly the table variable it got before the report existed.
		/// </summary>
		[Test]
		public void ATableWithNothingExcludedCarriesNoReport()
		{
			Schema.BaseTableVar tableVar = ReconciledTableVar(QualifiedMappedTableName);

			Assert.That(tableVar.Columns, Has.Count.EqualTo(3), "the device did not reconcile all three columns of a table whose every type it maps.");
			Assert.That
			(
				D4.MetaData.GetTag(tableVar.MetaData, "Storage.ExcludedColumns", null),
				Is.Null,
				String.Format("{0} has nothing but columns the device maps, so it should carry no Storage.ExcludedColumns tag.", MappedTableName)
			);
		}

		/// <summary>
		/// A table the device creates from a D4 definition keeps every character written to it: the device declares a D4 String
		/// column as a Unicode column, so the server has no code page to convert the value to on the way in.
		/// </summary>
		/// <remarks>
		/// The reproduction of bug-mssql-device-text-columns-lose-characters, and the Legacy column of the same table still shows
		/// what it was: the device declared both columns varchar(40), and on a SQL_Latin1_General_CP1_CI_AS database the probe's
		/// fifteen characters came back as the code points 63 63 32 97 223 63 32 63 63 63 63 63 63 32 233 - the Chinese pair and
		/// the whole Cyrillic word gone to question marks, Greek alpha and beta folded onto Latin a and sharp s, gamma lost, only
		/// the accented e surviving. Measured 2026-12-08 against SQL Server 2016 LocalDB, and character for character the loss K47
		/// recorded for the parameter half. The parameter already carried the characters by then (MSSQLTextParameterTest,
		/// device-mssql-string-parameters); it was the column that could not keep them - which is why this case reads the declared
		/// type as well as the value, a value surviving on a database whose code page happens to hold the probe saying nothing
		/// about the column.
		/// </remarks>
		[Test]
		public void ATableTheDeviceCreatesKeepsEveryCharacter()
		{
			Assert.That(NativeColumnType(CreatedTableName, "Name"), Is.EqualTo("nvarchar"), "the device did not declare a D4 String column as a Unicode column.");
			Assert.That
			(
				_instance.Evaluate(String.Format("Name from row from ({0} where ID = 1)", QualifiedCreatedTableName)),
				Is.EqualTo(TextProbe),
				"the value written to a column the device created did not come back intact."
			);
		}

		/// <summary>
		/// A restriction whose comparison value is a literal rather than a parameter finds the row it names, even where the value
		/// holds characters outside ASCII.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The reproduction of bug-mssql-device-sends-single-byte-string-literals, the third arm of K47: before the fix this
		/// counted 0 rows, not 1. The device pushes such a literal into the statement as its text between apostrophes, and T-SQL
		/// reads a literal written that way as a varchar - the server converts it to the database collation's code page while it
		/// parses the statement, so every character the code page has no room for became a question mark before the comparison
		/// happened. The column holds the probe (the case above) and the literal no longer did, so the two disagreed. The literal
		/// now carries T-SQL's N prefix where it holds a character outside ASCII (TSQLTextEmitter.EmitValueExpression), and the
		/// two translation goldens of Query.Restrict.NonASCIIStringLiteral are what pin that text.
		/// </para>
		/// <para>
		/// A count rather than a read of the value, so that the failure is the row not being found rather than an exception from
		/// an empty result - the value itself is what the case above reads. There is deliberately no case asserting that the
		/// single-byte Legacy column matches the same literal: it matched before only because both halves were mangled alike, and
		/// after the fix the column honestly does not contain that text. What must not rot about that column is the type it was
		/// declared, which AStorageDomainNameTagStillAsksForASingleByteColumn holds.
		/// </para>
		/// </remarks>
		[Test]
		public void ARestrictionOnANonASCIILiteralFindsItsRow()
		{
			Assert.That
			(
				_instance.Evaluate(String.Format("Count({0} where Name = \"{1}\")", QualifiedCreatedTableName, TextProbe)),
				Is.EqualTo(1),
				"a restriction comparing a column against a non-ASCII literal found no row of a table that holds the value."
			);
		}

		/// <summary>
		/// The per-column opt-out works: a Storage.DomainName tag naming a single-byte type is what the device declares, so a
		/// deployment that does not want its text storage to double can ask for the columns it had.
		/// </summary>
		/// <remarks>
		/// This is the remedy the migration notes give for the storage cost that comes with Unicode columns, so it should not be
		/// able to rot silently. Only the declared type is asserted: what such a column then holds is the database collation's
		/// business, and losing characters is the point of asking for it.
		/// </remarks>
		[Test]
		public void AStorageDomainNameTagStillAsksForASingleByteColumn()
		{
			Assert.That(NativeColumnType(CreatedTableName, "Legacy"), Is.EqualTo("varchar"), "a Storage.DomainName tag naming varchar(40) did not reach the server, so the documented opt-out from Unicode columns does not work.");
		}

		/// <summary>The SQL type of a column of a table in this pass's database, as the server itself reports it.</summary>
		/// <remarks>
		/// Read off sys.columns rather than inferred from what a value round-trips, so that the two cases above assert the data
		/// definition the device issued and not the database's collation.
		/// </remarks>
		private static string NativeColumnType(string tableName, string columnName)
		{
			return
				TestEnvironment.QueryMSSQL
				(
					TestEnvironment.MSSQLConnectionStringFor(DatabaseName),
					String.Format
					(
						"select cast(t.name as nvarchar(128)) from sys.columns c join sys.types t on t.user_type_id = c.user_type_id" +
							" where c.object_id = object_id('{0}') and c.name = '{1}'",
						tableName,
						columnName
					)
				);
		}

		/// <summary>
		/// The native column names the given Storage.ExcludedColumns value holds, asserting the shape of each entry on the way:
		/// the native column name and the native type it has, separated by a space. The names are what NamesTheColumnsItLeftOut pins; the
		/// native type is only checked to be there, so that the type spellings are stated once - in CreateTheTable - rather than
		/// twice.
		/// </summary>
		private static List<string> ExcludedColumnNames(string excludedTag)
		{
			List<string> names = new List<string>();
			foreach (string entry in excludedTag.Split(", "))
			{
				string[] parts = entry.Split(' ');
				Assert.That(parts.Length, Is.EqualTo(2), String.Format("\"{0}\" is not a column name followed by a native type; the whole tag reads \"{1}\".", entry, excludedTag));
				names.Add(parts[0]);
			}
			return names;
		}

		/// <summary>The columns of the table ExpectedColumns says the device does not reconcile, which are the ones it should report.</summary>
		private static List<string> ColumnsExpectedToBeExcluded
		{
			get
			{
				List<string> names = new List<string>();
				foreach (KeyValuePair<string, (string D4Type, string StorageLength)> expected in ExpectedColumns)
					if (expected.Value.D4Type == null)
						names.Add(expected.Key);
				return names;
			}
		}

		/// <summary>The table variable of the given name the setup's reconciliation left in the catalog.</summary>
		private Schema.BaseTableVar ReconciledTableVar(string qualifiedName)
		{
			int index = _instance.Server.Catalog.IndexOfName(qualifiedName);
			Assert.That
			(
				index,
				Is.GreaterThanOrEqualTo(0),
				String.Format("the device did not reconcile {0} into the catalog at all. Table variables in the catalog: {1}.", qualifiedName, TableVarNames())
			);
			return (Schema.BaseTableVar)_instance.Server.Catalog[index];
		}

		/// <summary>Every table variable the catalog holds, for the failure message when the one expected is not among them.</summary>
		private string TableVarNames()
		{
			List<string> names = new List<string>();
			foreach (Schema.Object objectValue in _instance.Server.Catalog)
				if (objectValue is Schema.BaseTableVar)
					names.Add(objectValue.Name);
			names.Sort();
			return names.Count == 0 ? "none" : String.Join(", ", names);
		}

		/// <summary>One property of the started device, by reflection; see TheDeviceReadsTheServerVersion.</summary>
		private object DeviceProperty(string name)
		{
			int index = _instance.Server.Catalog.IndexOfName(QualifiedDeviceName);
			Assert.That(index, Is.GreaterThanOrEqualTo(0), String.Format("{0} is not in the catalog.", QualifiedDeviceName));
			object device = _instance.Server.Catalog[index];
			PropertyInfo property = device.GetType().GetProperty(name);
			Assert.That(property, Is.Not.Null, String.Format("{0} has no property {1}; it has been renamed, and this fixture has to follow it.", device.GetType().Name, name));
			return property.GetValue(device);
		}
	}
}
