/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Compiling;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	using D4 = Alphora.Dataphor.DAE.Language.D4;

	/// <summary>One case of a device's column-type table: a SQL type name as a database server reports it, and what the device must make of a column of that type.</summary>
	public sealed class ColumnTypeCase
	{
		private ColumnTypeCase(string sqlTypeName, string d4TypeName, bool carriesStorageLength)
		{
			SqlTypeName = sqlTypeName;
			D4TypeName = d4TypeName;
			CarriesStorageLength = carriesStorageLength;
		}

		/// <summary>A column of this SQL type reaches the table variable as the given D4 type, with no Storage.Length tag.</summary>
		public static ColumnTypeCase Mapped(string sqlTypeName, string d4TypeName)
		{
			return new ColumnTypeCase(sqlTypeName, d4TypeName, false);
		}

		/// <summary>A column of this SQL type reaches the table variable as the given D4 type, carrying the length the device was handed as its Storage.Length tag.</summary>
		public static ColumnTypeCase Sized(string sqlTypeName, string d4TypeName)
		{
			return new ColumnTypeCase(sqlTypeName, d4TypeName, true);
		}

		/// <summary>A column of this SQL type is left out of the table variable, and the device has no mapping for it either.</summary>
		public static ColumnTypeCase Excluded(string sqlTypeName)
		{
			return new ColumnTypeCase(sqlTypeName, null, false);
		}

		/// <summary>The type name as a server's catalog reports it, which is what both of the device's switches are keyed on.</summary>
		public string SqlTypeName { get; }

		/// <summary>The D4 type a column of this type must arrive as, or null for one the device leaves out.</summary>
		public string D4TypeName { get; }

		/// <summary>Whether the mapping puts the length it was handed on the column as a Storage.Length tag.</summary>
		public bool CarriesStorageLength { get; }

		public override string ToString()
		{
			return SqlTypeName + " -> " + (D4TypeName ?? "excluded") + (CarriesStorageLength ? " + Storage.Length" : String.Empty);
		}
	}

	/// <summary>
	/// What each SQL device makes of one column of a database schema it did not create, for every SQL type name its two
	/// column switches name and for the types each deliberately leaves out: whether the column is taken at all
	/// (ShouldIncludeColumn) and which D4 type it becomes (FindScalarType), asserted together, for both the SQL Server
	/// and the PostgreSQL device, with no database server.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Reconciliation with the device as master - how a deployment adopts a schema it did not create - asks a device
	/// those two questions about every column it finds, and each is answered by a switch on the column's SQL type name.
	/// The two switches are written out separately, so they can disagree, and either way of disagreeing is a defect: a
	/// name the filter accepts and the mapping has no arm for makes the reconciliation raise an unsupported-import error
	/// instead of building a column, and a name the filter rejects is dropped whatever the mapping would have made of
	/// it. So each case here asserts both answers, which is the pairing this fixture exists for. The drift is not
	/// hypothetical: the PostgreSQL device's binary and timestamp arms resolved SQLDevice.PostgreSQLBinary, a D4 type no
	/// library has ever declared, and its filter was missing the names PostgreSQL reports for three of the types the
	/// device itself creates - bug-pgsql-device-drops-its-own-column-types, which added this fixture.
	/// </para>
	/// <para>
	/// <b>What this fixture does not know.</b> It asserts what a device makes of a type <i>name</i>, and says nothing
	/// about whether a server reports that name. The spellings come from each server's documentation, and only a
	/// reconciliation against a real server confirms them: MSSQLVersionMatrixTest does that for the SQL Server device
	/// where DATAPHOR_TEST_MSSQL names a server, and LivePGSQLDeviceTest is where the PostgreSQL half belongs when one
	/// is to hand. Nor does it say what a reconciled table variable ends up looking like - SQLDevice.GetDeviceTables
	/// builds that from these two answers and much else, and reaching it with no server needs a canned catalog result
	/// the recording connection cannot produce yet, which is debt-offline-device-reconciliation-tests.
	/// </para>
	/// <para>
	/// <b>No server is needed and none is contacted.</b> Neither method connects - each reads nothing but its arguments -
	/// so the devices below are created and never started. Their definitions are the translation goldens' own all the
	/// same, recording connection class and all three connect-on-start settings off, so that a change making either
	/// method need a started device fails against a server name no machine resolves rather than reaching something real.
	/// </para>
	/// <para>
	/// Both methods are called by reflection because a device library's assembly is loaded from the runtime layout at run
	/// time - that is what a library is - so this project cannot reference either device type; it is the same reason
	/// MSSQLVersionMatrixTest reads MajorVersion that way. Every parameter and return type involved is the engine's own,
	/// which this project does reference.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: this fixture starts a server, and two engines in one process share the engine's static state
	// (see the note on TestServerInstance).
	[TestFixture]
	public class DeviceColumnTypeMappingTests : InProcessTestFixture
	{
		private const string MSSQLLibraryName = "MSSQLDevice";
		private const string PGSQLLibraryName = "PGSQLDevice";

		/// <summary>The test library whose connection class records instead of connecting; see the remarks.</summary>
		private const string RecorderLibraryName = "TestFramework.SQLRecorder";

		/// <summary>The name each device is created under, in its own library.</summary>
		private const string DeviceName = "MappingDevice";

		/// <summary>A server name no machine resolves, so that a device that connected for real would fail rather than reach something.</summary>
		private const string UnreachableServerName = "no.such.server.invalid";

		/// <summary>The table and column the device is asked about. Neither switch of either device reads either name, both keying on the type name alone.</summary>
		private const string TableName = "AnExistingTable";
		private const string ColumnName = "AnExistingColumn";

		/// <summary>
		/// The length handed to FindScalarType, which an arm that carries a length must write into a Storage.Length tag.
		/// </summary>
		/// <remarks>
		/// A number of this fixture's own choosing, so that nothing here records where the number comes from in a real
		/// reconciliation: the device is handed it off the server's catalog, and whether the number it reads is right for
		/// a Unicode column is the fourth arm of bug-mssql-device-text-columns-lose-characters rather than this
		/// fixture's business.
		/// </remarks>
		private const int Length = 37;

		/// <summary>
		/// SQLException.Codes.UnsupportedImportType, the error a device raises for a type name it has no mapping for.
		/// Spelled as a number because the SQLDevice library's assembly cannot be referenced from here, and because an
		/// error code is a compatibility surface in its own right.
		/// </summary>
		private const int UnsupportedImportType = 126103;

		/// <summary>
		/// The SQL Server device's table: every name in its two switches, in the order they appear there, and then the
		/// types it deliberately does not map.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This is a characterization of what the device does today rather than a statement of what it ought to do.
		/// binary and timestamp becoming the device's own SQLDevice.MSSQLBinary rather than System.Binary is its
		/// documented mapping; datetime2 and datetimeoffset are excluded on purpose, and the comment in
		/// MSSQLDevice.ShouldIncludeColumn says why, with feat-mssql-datetime2-column-mapping where a mapping would come
		/// from. xml stands for the rest of the types no list names - a column of one is left out, not mapped wrongly.
		/// </para>
		/// <para>
		/// geography, geometry and hierarchyid are left out for want of a mapping, and they are recorded here because for
		/// a long time that exclusion never happened: a column of one of the three reached neither switch at all. The
		/// device's catalog query joined each column to the system type behind it with an inner join, and SQL Server gives
		/// all three of those assembly-implemented types the system type id 240, which is no type's own id - so the row was
		/// dropped and the column was neither taken nor reported as left out
		/// (bug-a-spatial-column-vanishes-from-reconciliation). These three cases pass before that query was fixed as well
		/// as after, and that is what they are for: they pin the half of the contract that has no server in it - the device
		/// has no mapping for the three names and takes no column of them - which is the record
		/// feat-sql-server-spatial-types later flips for geography and geometry. The half the fix was needed for is a
		/// reconciliation against a real server, in MSSQLVersionMatrixTest.
		/// </para>
		/// </remarks>
		private static readonly ColumnTypeCase[] MSSQLCases =
		[
			ColumnTypeCase.Mapped("bit", "System.Boolean"),
			ColumnTypeCase.Mapped("tinyint", "System.Byte"),
			ColumnTypeCase.Mapped("smallint", "System.Short"),
			ColumnTypeCase.Mapped("int", "System.Integer"),
			ColumnTypeCase.Mapped("integer", "System.Integer"),
			ColumnTypeCase.Mapped("bigint", "System.Long"),
			ColumnTypeCase.Mapped("decimal", "System.Decimal"),
			ColumnTypeCase.Mapped("numeric", "System.Decimal"),
			ColumnTypeCase.Mapped("float", "System.Decimal"),
			ColumnTypeCase.Mapped("real", "System.Decimal"),
			ColumnTypeCase.Mapped("date", "System.Date"),
			ColumnTypeCase.Mapped("time", "System.Time"),
			ColumnTypeCase.Mapped("datetime", "System.DateTime"),
			ColumnTypeCase.Mapped("smalldatetime", "System.DateTime"),
			ColumnTypeCase.Mapped("money", "System.Money"),
			ColumnTypeCase.Mapped("smallmoney", "System.Money"),
			ColumnTypeCase.Mapped("uniqueidentifier", "System.Guid"),
			ColumnTypeCase.Sized("char", "System.String"),
			ColumnTypeCase.Sized("varchar", "System.String"),
			ColumnTypeCase.Sized("nchar", "System.String"),
			ColumnTypeCase.Sized("nvarchar", "System.String"),
			ColumnTypeCase.Mapped("text", "SQLDevice.SQLText"),
			ColumnTypeCase.Mapped("ntext", "SQLDevice.SQLText"),
			ColumnTypeCase.Sized("binary", "SQLDevice.MSSQLBinary"),
			ColumnTypeCase.Sized("timestamp", "SQLDevice.MSSQLBinary"),
			ColumnTypeCase.Sized("varbinary", "System.Binary"),
			ColumnTypeCase.Mapped("image", "System.Binary"),
			ColumnTypeCase.Excluded("datetime2"),
			ColumnTypeCase.Excluded("datetimeoffset"),
			ColumnTypeCase.Excluded("geography"),
			ColumnTypeCase.Excluded("geometry"),
			ColumnTypeCase.Excluded("hierarchyid"),
			ColumnTypeCase.Excluded("xml"),
		];

		/// <summary>
		/// The PostgreSQL device's table: every name in its two switches, in the order they appear there, and then the
		/// types it leaves out.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Four of these are the names PostgreSQL's information_schema reports for ordinary types, three of which the
		/// device itself creates - bytea for a D4 Binary, uuid for a Guid, and character for a VersionNumber, which
		/// SQLDevice.SQLVersionNumber declares char(40) and PostgreSQL reports as character - with double precision
		/// the fourth. A device pointed at a table it had created itself used to reconcile back fewer columns than it
		/// wrote because the filter named none of them.
		/// </para>
		/// <para>
		/// The names a PostgreSQL server never reports - the types it does not have (datetime, smalldatetime,
		/// smallmoney, uniqueidentifier, nchar, nvarchar, ntext, image, varbinary) and the spellings it normalizes to
		/// a canonical name instead (int, decimal, float, char, varchar, timestamp, time) - are recorded here as what
		/// they are: still accepted, still mapped, harmless because the two switches agree about them.
		/// </para>
		/// <para>
		/// boolean is excluded, and that is a limitation the device chooses rather than a name it overlooked: a
		/// PostgreSQL server does report boolean, and System.Boolean on this device is SQLDevice.SQLBoolean, whose
		/// native type is integer. The shared SQL layer writes a D4 Boolean as the integer 0 or 1 - a Boolean used as a
		/// truth value becomes <c>&lt;column&gt; = 1</c> - and PostgreSQL converts between boolean and integer in
		/// neither direction, so a column adopted from a server's boolean could be read and ordered by and nothing
		/// else. The integer column this device creates for a D4 Boolean is a compatibility surface and stays an
		/// integer, which docs/architecture/devices/postgresql-device.md records, so the adopted column is left out and
		/// named in the reconciled table variable's Storage.ExcludedColumns tag instead - LivePGSQLDeviceTest has that
		/// half, against a real server. feat-pgsql-device-native-boolean-columns is where taking the column would come
		/// from.
		/// </para>
		/// <para>
		/// binary is excluded, which is the correction of a defect rather than a limitation: its arm resolved the D4
		/// type SQLDevice.PostgreSQLBinary, which no library declares, so a column a server reported that way raised an
		/// identifier error instead of mapping. time without time zone maps to System.Time, which it did not until
		/// bug-pgsql-device-time-is-timestamp rewrote this device's Time operator translations against PostgreSQL
		/// time: before that a reconciled time column would have arrived as a D4 Time the device then compared as a
		/// timestamp, which PostgreSQL refuses. The two with time zone types are left out because D4 has no
		/// time-zone-aware type at all. json stands for the rest of PostgreSQL's own types that no list names.
		/// </para>
		/// </remarks>
		private static readonly ColumnTypeCase[] PGSQLCases =
		[
			ColumnTypeCase.Mapped("smallint", "System.Short"),
			ColumnTypeCase.Mapped("int", "System.Integer"),
			ColumnTypeCase.Mapped("integer", "System.Integer"),
			ColumnTypeCase.Mapped("bigint", "System.Long"),
			ColumnTypeCase.Mapped("decimal", "System.Decimal"),
			ColumnTypeCase.Mapped("numeric", "System.Decimal"),
			ColumnTypeCase.Mapped("float", "System.Decimal"),
			ColumnTypeCase.Mapped("real", "System.Decimal"),
			ColumnTypeCase.Mapped("double precision", "System.Decimal"),
			ColumnTypeCase.Mapped("date", "System.Date"),
			ColumnTypeCase.Mapped("datetime", "System.DateTime"),
			ColumnTypeCase.Mapped("smalldatetime", "System.DateTime"),
			ColumnTypeCase.Mapped("timestamp", "System.DateTime"),
			ColumnTypeCase.Mapped("timestamp without time zone", "System.DateTime"),
			ColumnTypeCase.Mapped("time", "System.Time"),
			ColumnTypeCase.Mapped("time without time zone", "System.Time"),
			ColumnTypeCase.Mapped("money", "System.Money"),
			ColumnTypeCase.Mapped("smallmoney", "System.Money"),
			ColumnTypeCase.Mapped("uniqueidentifier", "System.Guid"),
			ColumnTypeCase.Mapped("uuid", "System.Guid"),
			ColumnTypeCase.Sized("char", "System.String"),
			ColumnTypeCase.Sized("character", "System.String"),
			ColumnTypeCase.Sized("varchar", "System.String"),
			ColumnTypeCase.Sized("character varying", "System.String"),
			ColumnTypeCase.Sized("nchar", "System.String"),
			ColumnTypeCase.Sized("nvarchar", "System.String"),
			ColumnTypeCase.Mapped("text", "SQLDevice.SQLText"),
			ColumnTypeCase.Mapped("ntext", "SQLDevice.SQLText"),
			ColumnTypeCase.Mapped("bytea", "System.Binary"),
			ColumnTypeCase.Sized("varbinary", "System.Binary"),
			ColumnTypeCase.Mapped("image", "System.Binary"),
			ColumnTypeCase.Excluded("binary"),
			ColumnTypeCase.Excluded("time with time zone"),
			ColumnTypeCase.Excluded("timestamp with time zone"),
			ColumnTypeCase.Excluded("boolean"),
			ColumnTypeCase.Excluded("json"),
		];

		/// <summary>One created device, with the session its two methods are asked their questions on.</summary>
		private sealed class DeviceUnderTest
		{
			public DeviceUnderTest(string libraryName, object device, IServerSession session, IServerProcess process)
			{
				LibraryName = libraryName;
				Device = device;
				Session = session;
				Process = process;
			}

			public string LibraryName { get; }

			/// <summary>The device object the create device statement left in the catalog, which is an instance of the device's own class.</summary>
			public object Device { get; }

			public IServerSession Session { get; }

			public IServerProcess Process { get; }

			/// <summary>The class the device library implements, for a failure message that says which device is wrong.</summary>
			public string DeviceClassName => Device.GetType().Name;
		}

		private readonly Dictionary<string, DeviceUnderTest> _devices = new Dictionary<string, DeviceUnderTest>(StringComparer.Ordinal);

		protected override string[] Libraries => ["Connection", "SQLDevice", MSSQLLibraryName, "PGSQLConnection", PGSQLLibraryName, RecorderLibraryName];

		/// <summary>
		/// Both device libraries in one server, which LivePGSQLDeviceTest already does: each pulls SQLDevice and
		/// Connection in as requisites, and the recorder is registered for the connection class the definitions name.
		/// </summary>
		protected override string[] LibrariesToRegister => [MSSQLLibraryName, PGSQLLibraryName, RecorderLibraryName];

		/// <summary>
		/// One device per device library, each created in that library - a device's name is qualified with the current
		/// library, and the D4 class the definition names does not exist until that library is registered.
		/// </summary>
		/// <remarks>
		/// The session each device's questions are asked on has that library current as well, because FindScalarType
		/// resolves the device-level D4 types (SQLDevice.SQLText, SQLDevice.MSSQLBinary) through the plan's name
		/// resolution path, which is the current library's.
		/// </remarks>
		[OneTimeSetUp]
		public void CreateTheDevices()
		{
			foreach (string libraryName in new string[] { MSSQLLibraryName, PGSQLLibraryName })
			{
				Instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\n{1}", libraryName, CreateDeviceStatement(libraryName)));

				IServerSession session = Server.Connect(new SessionInfo("Admin", String.Empty, libraryName));
				IServerProcess process = session.StartProcess(new ProcessInfo(session.SessionInfo));
				_devices.Add(libraryName, new DeviceUnderTest(libraryName, DeviceObject(libraryName), session, process));
			}
		}

		[OneTimeTearDown]
		public void ReleaseTheDeviceSessions()
		{
			foreach (DeviceUnderTest device in _devices.Values)
			{
				device.Session.StopProcess(device.Process);
				Server.Disconnect(device.Session);
			}
			_devices.Clear();
		}

		/// <summary>
		/// What the SQL Server device makes of each SQL type name: the column filter and the type mapping agree, and the
		/// mapping gives the D4 type and the Storage.Length tag the table above records.
		/// </summary>
		[TestCaseSource(nameof(MSSQLCases))]
		public void TheSQLServerDeviceTakesAndMapsTheSameColumnTypes(ColumnTypeCase columnCase)
		{
			AssertTheDeviceAgreesWith(MSSQLLibraryName, columnCase);
		}

		/// <summary>
		/// What the PostgreSQL device makes of each SQL type name, the same way. The four names PostgreSQL reports for
		/// types this device creates or ordinarily meets - bytea, uuid, character, double precision - are here because
		/// the filter named none of them, so a device reconciling a table it had created itself lost three of its
		/// columns.
		/// </summary>
		[TestCaseSource(nameof(PGSQLCases))]
		public void ThePostgreSQLDeviceTakesAndMapsTheSameColumnTypes(ColumnTypeCase columnCase)
		{
			AssertTheDeviceAgreesWith(PGSQLLibraryName, columnCase);
		}

		/// <summary>Asserts one case against one device: the filter's answer, and then the mapping's.</summary>
		private void AssertTheDeviceAgreesWith(string libraryName, ColumnTypeCase columnCase)
		{
			DeviceUnderTest device = _devices[libraryName];
			using (Plan plan = new Plan((ServerProcess)device.Process))
			{
				bool included = ShouldIncludeColumn(device, plan, columnCase.SqlTypeName);
				Assert.That
				(
					included,
					Is.EqualTo(columnCase.D4TypeName != null),
					String.Format
					(
						included
							? "{0} takes a {1} column, which this fixture records as one it leaves out."
							: "{0} leaves a {1} column out, so such a column does not reach the table variable at all.",
						device.DeviceClassName,
						columnCase.SqlTypeName
					)
				);

				// A fresh one per case: FindScalarType adds the length tag to whatever it is handed, so a shared one
				// would carry the previous case's tag into this one.
				D4.MetaData metaData = new D4.MetaData();

				if (columnCase.D4TypeName == null)
				{
					// The other way the two switches can disagree: a type the filter rejects must have no mapping
					// either, so that a column of it is left out rather than mapped by a path nothing reaches.
					Exception thrown = Assert.Catch(() => FindScalarType(device, plan, columnCase.SqlTypeName, metaData));
					Assert.That
					(
						FindError(thrown, UnsupportedImportType),
						Is.Not.Null,
						String.Format
						(
							"{0} refused to map a {1} column with something other than error {2}: {3}",
							device.DeviceClassName,
							columnCase.SqlTypeName,
							UnsupportedImportType,
							thrown.Message
						)
					);
				}
				else
				{
					Schema.ScalarType scalarType;
					try
					{
						scalarType = FindScalarType(device, plan, columnCase.SqlTypeName, metaData);
					}
					catch (Exception exception)
					{
						Assert.Fail
						(
							String.Format
							(
								"{0} takes a {1} column but has no mapping for it, so reconciling one raises an error instead of building a column: {2}",
								device.DeviceClassName,
								columnCase.SqlTypeName,
								exception.Message
							)
						);
						throw;
					}

					Assert.That(scalarType, Is.Not.Null, String.Format("{0} mapped a {1} column to no type at all.", device.DeviceClassName, columnCase.SqlTypeName));
					Assert.That
					(
						scalarType.Name,
						Is.EqualTo(columnCase.D4TypeName),
						String.Format("{0} did not map a {1} column to the D4 type it did before.", device.DeviceClassName, columnCase.SqlTypeName)
					);
					Assert.That
					(
						D4.MetaData.GetTag(metaData, "Storage.Length", null),
						Is.EqualTo(columnCase.CarriesStorageLength ? Length.ToString() : null),
						String.Format
						(
							columnCase.CarriesStorageLength
								? "{0} did not carry the length it was handed onto a {1} column, which the length constraint the engine compiles comes from."
								: "{0} put a length on a {1} column, which carried none before.",
							device.DeviceClassName,
							columnCase.SqlTypeName
						)
					);
				}
			}
		}

		/// <summary>The device object the setup's create device statement left in the catalog.</summary>
		private object DeviceObject(string libraryName)
		{
			string qualifiedName = libraryName + "." + DeviceName;
			int index = Instance.Server.Catalog.IndexOfName(qualifiedName);
			Assert.That(index, Is.GreaterThanOrEqualTo(0), String.Format("{0} is not in the catalog.", qualifiedName));
			return Instance.Server.Catalog[index];
		}

		private static bool ShouldIncludeColumn(DeviceUnderTest device, Plan plan, string sqlTypeName)
		{
			return
				(bool)Invoke
				(
					device,
					"ShouldIncludeColumn",
					[typeof(Plan), typeof(string), typeof(string), typeof(string)],
					[plan, TableName, ColumnName, sqlTypeName]
				);
		}

		private static Schema.ScalarType FindScalarType(DeviceUnderTest device, Plan plan, string sqlTypeName, D4.MetaData metaData)
		{
			return
				(Schema.ScalarType)Invoke
				(
					device,
					"FindScalarType",
					[typeof(Plan), typeof(string), typeof(int), typeof(D4.MetaData)],
					[plan, sqlTypeName, Length, metaData]
				);
		}

		/// <summary>
		/// Calls one of the device's two methods by reflection, with whatever it raised unwrapped from the
		/// TargetInvocationException reflection puts around it and rethrown with its own stack, so that a case asserting
		/// the refusal sees the device's error rather than reflection's.
		/// </summary>
		/// <remarks>
		/// The signature is given rather than looked up by name alone: FindScalarType is overloaded, the other overload
		/// taking a type this project cannot name.
		/// </remarks>
		private static object Invoke(DeviceUnderTest device, string methodName, Type[] signature, object[] arguments)
		{
			MethodInfo method = device.Device.GetType().GetMethod(methodName, signature);
			Assert.That
			(
				method,
				Is.Not.Null,
				String.Format("{0} has no {1} of the signature this fixture calls; it has been changed, and this fixture has to follow it.", device.DeviceClassName, methodName)
			);

			try
			{
				return method.Invoke(device.Device, arguments);
			}
			catch (TargetInvocationException exception) when (exception.InnerException != null)
			{
				ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
				throw;
			}
		}

		/// <summary>
		/// The create device statement for one of the two device libraries: the translation goldens' own definition, with
		/// the recording connection class and every connect-on-start setting off.
		/// </summary>
		/// <remarks>
		/// Copied rather than shared because those fixtures build their definitions out of members of a class hierarchy
		/// this fixture is deliberately not part of - DeviceTranslationGoldenTests runs the whole translation corpus in
		/// its setup, which has nothing to do with these two questions. The settings are the devices' own rather than
		/// test-only switches, and PGSQLDeviceTranslationGoldenTests says what each one connects for.
		/// </remarks>
		private static string CreateDeviceStatement(string libraryName)
		{
			switch (libraryName)
			{
				case MSSQLLibraryName:
					return
						@"create device " + DeviceName + @"
	reconciliation { mode = { command }, master = device }
	class ""MSSQLDevice.MSSQLDevice""
	attributes
	{
		""ServerName"" = """ + UnreachableServerName + @""",
		""DatabaseName"" = ""DataphorColumnTypes"",
		""ConnectionClass"" = ""SQLRecorder.RecordingConnection"",
		""ShouldDetermineVersion"" = ""False"",
		""ShouldEnsureDatabase"" = ""False"",
		""ShouldEnsureOperators"" = ""False"",
		""UseIntegratedSecurity"" = ""True""
	};";

				case PGSQLLibraryName:
					return
						@"create device " + DeviceName + @"
	reconciliation { mode = { command }, master = device }
	class ""PostgreSQLDevice.PostgreSQLDevice""
	attributes
	{
		""Server"" = """ + UnreachableServerName + @""",
		""Database"" = ""dataphorcolumntypes"",
		""ConnectionClass"" = ""SQLRecorder.RecordingConnection"",
		""ShouldDetermineVersion"" = ""False"",
		""ShouldEnsureDatabase"" = ""False"",
		""ShouldEnsureOperators"" = ""False""
	};";

				default:
					throw new InvalidOperationException(String.Format("No create device statement for the library {0}.", libraryName));
			}
		}
	}
}
