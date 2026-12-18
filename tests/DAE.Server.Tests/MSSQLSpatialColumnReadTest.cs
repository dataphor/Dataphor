/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Connection;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What the SQL Server connection class reads out of a geography or geometry column, on the server named by the
	/// environment variable DATAPHOR_TEST_MSSQL; the whole fixture is ignored where that is not set.
	/// </summary>
	/// <remarks>
	/// <para>
	/// SQL Server implements both types as .NET objects, and Microsoft.Data.SqlClient can turn such a column into an object only
	/// through the Microsoft.SqlServer.Types assembly, which Dataphor does not ship. Without it the reader's GetValue throws
	/// FileNotFoundException - for a null value too - and its GetFieldType answers null, which SQLDevice.FindScalarType then
	/// dereferences when SQLQuery is given no result type. MSSQLCursor reads these columns as the bytes SQL Server stores
	/// instead, and describes them as byte[]. Every case here is a reproduction: each failed, in one of those two ways, before
	/// that class existed.
	/// </para>
	/// <para>
	/// Like MSSQLBinaryParameterTest this drives MSSQLConnection directly with the variable's connection string and needs no
	/// database of its own: a select of expressions is all it reads.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class MSSQLSpatialColumnReadTest
	{
		/// <summary>Whatever the variable holds: nothing here needs a database of its own, so the database the login defaults to serves.</summary>
		private static string ServerConnectionString => TestEnvironment.MSSQLConnectionString;

		/// <summary>
		/// One geography value, one geometry value and a null geography. The dummy derived table is there because a server-side
		/// cursor wants something to range over; it is the shape MSSQLBinaryParameterTest's select already has.
		/// </summary>
		private const string SelectTheShapes =
			"select geography::Point(47.62, -122.35, 4326) as \"G\", geometry::Point(1, 2, 0) as \"M\", cast(null as geography) as \"N\" "
				+ "from (select 0 as \"dummy1\") as \"dummy1\"";

		/// <summary>SQL Server's serialization of geography::Point(47.62, -122.35, 4326): the coordinate system id, little-endian, in the first four bytes. Read off SQL Server 2016 with cast(... as varbinary(max)).</summary>
		private static readonly byte[] GeographyPoint = Convert.FromHexString("E6100000010C8FC2F5285CCF47406666666666965EC0");

		/// <summary>SQL Server's serialization of geometry::Point(1, 2, 0), read the same way.</summary>
		private static readonly byte[] GeometryPoint = Convert.FromHexString("00000000010C000000000000F03F0000000000000040");

		[OneTimeSetUp]
		public void RequireServer()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("run the spatial column read cases"));
		}

		/// <summary>
		/// A geography or geometry value reads as SQL Server's own serialization of it, and a null one as the DBNull any other
		/// column's null reads as, down both cursor locations: MSSQLCommand picks the location from the statement's text, so a
		/// query over these columns can take either.
		/// </summary>
		/// <param name="location">Which of the two cursor classes the open produces.</param>
		[TestCase(SQLCursorLocation.Client, TestName = "AShapeColumnReadsAsItsSerialization_ClientSideCursor")]
		[TestCase(SQLCursorLocation.Server, TestName = "AShapeColumnReadsAsItsSerialization_ServerSideCursor")]
		public void AShapeColumnReadsAsItsSerialization(SQLCursorLocation location)
		{
			using (MSSQLConnection connection = new MSSQLConnection(ServerConnectionString))
			using (SQLCommand command = Prepare(connection, location))
			using (SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted))
			{
				Assert.That(cursor.Next(), Is.True, "the cursor returned no row at all, so the statement rather than the column is what went wrong.");
				Assert.That(cursor[0], Is.EqualTo(GeographyPoint), "the geography column did not read as its serialization.");
				Assert.That(cursor[1], Is.EqualTo(GeometryPoint), "the geometry column did not read as its serialization.");
				Assert.That(cursor.IsNull(2), Is.True, "the null geography column did not report itself null.");
				Assert.That(cursor[2], Is.SameAs(DBNull.Value), "the null geography column did not read as DBNull.");
			}
		}

		/// <summary>
		/// The cursor's schema describes a geography or geometry column as byte[], which SQLDevice.FindScalarType maps to
		/// System.Binary. One location is enough: the server-side cursor inherits GetSchema from the client-side one.
		/// </summary>
		[Test]
		public void AShapeColumnIsDescribedAsBytes()
		{
			using (MSSQLConnection connection = new MSSQLConnection(ServerConnectionString))
			using (SQLCommand command = Prepare(connection, SQLCursorLocation.Client))
			using (SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted))
			{
				SQLTableSchema schema = cursor.Schema;
				Assert.That(schema.Columns[schema.Columns.IndexOf("G")].Domain.Type, Is.EqualTo(typeof(byte[])), "the geography column is not described as bytes.");
				Assert.That(schema.Columns[schema.Columns.IndexOf("M")].Domain.Type, Is.EqualTo(typeof(byte[])), "the geometry column is not described as bytes.");
			}
		}

		/// <summary>A read-only command over <see cref="SelectTheShapes"/> whose cursor location is said rather than detected.</summary>
		private static SQLCommand Prepare(MSSQLConnection connection, SQLCursorLocation location)
		{
			SQLCommand command = connection.CreateCommand(true);
			command.CursorLocation = location;
			command.CommandType = SQLCommandType.Statement;
			command.LockType = SQLLockType.ReadOnly;
			command.Statement = SelectTheShapes;
			return command;
		}
	}
}
