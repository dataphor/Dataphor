/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using NUnit.Framework;

using Alphora.Dataphor.DAE.Connection;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a text parameter carries to a SQL Server, on the server named by the environment variable DATAPHOR_TEST_MSSQL; the
	/// whole fixture is ignored where that is not set.
	/// </summary>
	/// <remarks>
	/// <para>
	/// MSSQLCommand describes its parameters to the server in two places that must agree, and the cursor location decides which
	/// one a statement goes through: PrepareParameters configures the provider's own SqlParameter objects for the client-side
	/// path, and GetParamTypeDescriptor writes a T-SQL type into the @paramdef string that sp_cursoropen is given for the
	/// server-side path. Nothing else in the suite reaches the second one - the only other live SQL Server pass is the catalog
	/// store contract, and a store only ever executes statements, which is the client-side path. The server-side path is what
	/// the catalog device's own reads take (CatalogDeviceTable.InternalOpen sets CursorLocation to Server and carries the
	/// restriction's value as an SQLStringType(200) parameter) and what every device read whose statement begins with "select"
	/// takes, but both of those need a running server with a device or a catalog on it.
	/// </para>
	/// <para>
	/// So this fixture drives both paths directly, through the connection class the device and the store share, by setting the
	/// cursor location rather than letting DetectCursorLocation choose. The statement selects the parameter straight back out,
	/// so what the assertion reads is what the server received; the dummy derived table is there because a cursor wants
	/// something to range over, and it is the shape the device's own key-check select already has
	/// (tests/goldens/devices/MSSQL/DML.Insert.sql), so it is known to be one this API opens.
	/// </para>
	/// <para>
	/// The connection is opened with exactly what the variable holds, as the store contract fixture's housekeeping statements
	/// are: nothing here goes through the store or the device, so neither one's connection-string defaults apply, and a server
	/// whose certificate this machine does not trust needs Encrypt=False said in the variable.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class MSSQLTextParameterTest
	{
		/// <summary>Whatever the variable holds: nothing here needs a database of its own, so the database the login defaults to serves.</summary>
		private static string ServerConnectionString => TestEnvironment.MSSQLConnectionString;

		[OneTimeSetUp]
		public void RequireServer()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("run the text parameter cases"));
		}

		/// <summary>
		/// A text parameter reaches the server with every character it was given, down either of the two paths and for either of
		/// the two SQL types that carry text. Reproduction of device-mssql-string-parameters: a string parameter was described as
		/// varchar and an SQLText parameter as text, and SQL Server converts a single-byte value to the database's collation code
		/// page on its way in, so every character that code page had no room for arrived as a question mark - silently, with
		/// nothing to read back afterwards but the question marks. In a write that is a value corrupted on the way into a column
		/// that could have held it; in the catalog device's reads and in a device restriction it is a comparison against a value
		/// that is not the one asked for, so the row is simply not found.
		/// </summary>
		/// <param name="location">Which of the two parameter descriptions the open goes through.</param>
		/// <param name="isText">True for an SQLTextType parameter (text/ntext), false for an SQLStringType one (varchar/nvarchar).</param>
		[TestCase(SQLCursorLocation.Client, false, TestName = "AStringParameterReachesTheServerIntact_ClientSideCursor")]
		[TestCase(SQLCursorLocation.Server, false, TestName = "AStringParameterReachesTheServerIntact_ServerSideCursor")]
		[TestCase(SQLCursorLocation.Client, true, TestName = "AnSQLTextParameterReachesTheServerIntact_ClientSideCursor")]
		[TestCase(SQLCursorLocation.Server, true, TestName = "AnSQLTextParameterReachesTheServerIntact_ServerSideCursor")]
		public void ANonASCIITextParameterReachesTheServerIntact(SQLCursorLocation location, bool isText)
		{
			// Chinese, Greek and Cyrillic beside a letter a Latin-1 code page does hold: a value that comes back with only the
			// accented letter intact was converted to a code page, rather than lost for some other reason.
			const string probe = "中文 αβγ Привет é";

			using (MSSQLConnection connection = new MSSQLConnection(ServerConnectionString))
			using (SQLCommand command = connection.CreateCommand(true))
			{
				command.CursorLocation = location;
				command.CommandType = SQLCommandType.Statement;
				command.LockType = SQLLockType.ReadOnly;
				command.Statement = "select @P1 as \"V\" from (select 0 as \"dummy1\") as \"dummy1\"";
				command.Parameters.Add(new SQLParameter("P1", isText ? (SQLType)new SQLTextType() : new SQLStringType(probe.Length), probe));

				using (SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted))
				{
					Assert.That(cursor.Next(), Is.True, "the cursor returned no row at all, so the statement rather than the parameter is what went wrong.");
					Assert.That(cursor[0], Is.EqualTo(probe), "the text parameter did not reach the server intact.");
				}
			}
		}

		/// <summary>
		/// A string parameter declared wider than nvarchar can be is still describable, and still carries its value. nvarchar
		/// counts characters to 4,000 where varchar counted bytes to 8,000, so a width that was a legal varchar(n) is not always a
		/// legal nvarchar(n): a D4 string column with a Storage.Length tag between those two limits used to produce a parameter
		/// descriptor of varchar(5000) and would produce nvarchar(5000), which SQL Server rejects outright. This pins the max
		/// descriptor that MSSQLCommand.NVarCharDescriptor substitutes instead, on the path where the descriptor is literal T-SQL
		/// and on the path where the provider builds it.
		/// </summary>
		[TestCase(SQLCursorLocation.Client, TestName = "AStringParameterTooWideForNVarCharStillReachesTheServer_ClientSideCursor")]
		[TestCase(SQLCursorLocation.Server, TestName = "AStringParameterTooWideForNVarCharStillReachesTheServer_ServerSideCursor")]
		public void AStringParameterTooWideForNVarCharStillReachesTheServer(SQLCursorLocation location)
		{
			// Between nvarchar's 4,000 and varchar's 8,000: the band where the old descriptor was legal and a length-for-length
			// translation would not be. The value itself is short; it is the declared width that is being tested.
			const int declaredLength = 5000;
			const string probe = "中文 αβγ Привет é";

			using (MSSQLConnection connection = new MSSQLConnection(ServerConnectionString))
			using (SQLCommand command = connection.CreateCommand(true))
			{
				command.CursorLocation = location;
				command.CommandType = SQLCommandType.Statement;
				command.LockType = SQLLockType.ReadOnly;
				command.Statement = "select @P1 as \"V\" from (select 0 as \"dummy1\") as \"dummy1\"";
				command.Parameters.Add(new SQLParameter("P1", new SQLStringType(declaredLength), probe));

				using (SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted))
				{
					Assert.That(cursor.Next(), Is.True, "the cursor returned no row at all; a width the server will not accept is the thing to look at.");
					Assert.That(cursor[0], Is.EqualTo(probe), "the string parameter did not reach the server intact.");
				}
			}
		}

		/// <summary>
		/// A string longer than the length its type declares reaches the server whole, through the type list sp_cursoropen is
		/// given. Reproduction of the string arm of bug-binary-parameter-trims-an-over-long-value: the server cuts a value down to
		/// the type that list names whatever the client sent, and the client-side path's own growth of the declared size
		/// (DotNetCommand.SetParameters) does not reach this one, so the two descriptions disagreed - exactly the disagreement the
		/// remarks on GetParamTypeDescriptor say must not exist. It is reached in ordinary use: a parameter of a pushed-down
		/// expression - a restriction, a join, a key lookup - is built from the scalar type with no column to read
		/// (SQLDevice.FromScalar), so every string parameter of a translated expression is declared at SQLString's default width of
		/// 20 characters whatever the column is, and a device read is a statement beginning with "select", which is the path this
		/// case takes. So a comparison against a name, a title or a description longer than 20 characters compared the first 20 -
		/// which can miss the row it names, and can match a different row whose value is exactly that prefix. What was affected is
		/// the comparison whose value arrives as a parameter, not every restriction: the same method writes a deterministic literal
		/// straight into the query instead, and no scalar type of either device that ships sets UseParametersForLiterals for a
		/// string, so what took this path is the key lookup, the join condition and the value from an enclosing query or a plan
		/// argument.
		/// </summary>
		[Test]
		public void AStringParameterLongerThanItsDeclaredLengthReachesTheServerIntact()
		{
			// Longer than the 20 characters a pushed-down expression's string parameter is declared at, and the declared width here
			// is narrower still: before the fix this came back as its first three characters.
			const int declaredLength = 3;
			const string probe = "a title rather longer than its declaration";

			using (MSSQLConnection connection = new MSSQLConnection(ServerConnectionString))
			using (SQLCommand command = connection.CreateCommand(true))
			{
				command.CursorLocation = SQLCursorLocation.Server;
				command.CommandType = SQLCommandType.Statement;
				command.LockType = SQLLockType.ReadOnly;
				command.Statement = "select @P1 as \"V\" from (select 0 as \"dummy1\") as \"dummy1\"";
				command.Parameters.Add(new SQLParameter("P1", new SQLStringType(declaredLength), probe));

				using (SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted))
				{
					Assert.That(cursor.Next(), Is.True, "the cursor returned no row at all, so the statement rather than the parameter is what went wrong.");
					Assert.That(cursor[0], Is.EqualTo(probe), "the string parameter was shortened to the length its type declares.");
				}
			}
		}

		/// <summary>
		/// A string longer than nvarchar(n) can name still reaches the server whole. The case above has the descriptor name the
		/// value's own length in place of a narrower declared one; where that length is past nvarchar's 4,000 characters it cannot
		/// be named at all, so the max escape has to be reached by the value and not only by the declaration - which is all the
		/// case above it pins, its own value being short. This is the string counterpart of
		/// MSSQLBinaryParameterTest.AByteArrayParameterPastWhatBinaryCanNameReachesTheServerIntact, and the declared width is the
		/// 20 characters a pushed-down expression's string parameter actually carries.
		/// </summary>
		[Test]
		public void AStringParameterPastWhatNVarCharCanNameReachesTheServerIntact()
		{
			const int declaredLength = 20;
			string probe = new string('x', 5000);

			using (MSSQLConnection connection = new MSSQLConnection(ServerConnectionString))
			using (SQLCommand command = connection.CreateCommand(true))
			{
				command.CursorLocation = SQLCursorLocation.Server;
				command.CommandType = SQLCommandType.Statement;
				command.LockType = SQLLockType.ReadOnly;
				command.Statement = "select @P1 as \"V\" from (select 0 as \"dummy1\") as \"dummy1\"";
				command.Parameters.Add(new SQLParameter("P1", new SQLStringType(declaredLength), probe));

				using (SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted))
				{
					Assert.That(cursor.Next(), Is.True, "the cursor returned no row at all, so the statement rather than the parameter is what went wrong.");
					Assert.That(cursor[0], Is.EqualTo(probe), "the string parameter did not reach the server intact.");
				}
			}
		}
	}
}
