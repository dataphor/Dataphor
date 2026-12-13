/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Reflection;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Connection;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a byte-array parameter carries to a SQL Server, on the server named by the environment variable
	/// DATAPHOR_TEST_MSSQL; the whole fixture is ignored where that is not set.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A fixture of its own rather than cases inside MSSQLTextParameterTest, whose name, remarks and citing documents are all
	/// about text; the two describe the same pair of parameter descriptions, and that pair is set out on the text one. In
	/// short: MSSQLCommand says what each parameter is in two places that must agree, and the cursor location decides which a
	/// statement goes through - PrepareParameters configures the provider's own SqlParameter for the client-side path, and
	/// GetParamTypeDescriptor writes a T-SQL type into the @paramdef string sp_cursoropen is given for the server-side path.
	/// Each case here says which of the two it wants rather than letting DetectCursorLocation choose, and selects its parameter
	/// straight back out, so what the assertion reads is what the server received.
	/// </para>
	/// <para>
	/// The type under test is the parameter a column of the shared D4 type SQLDevice.MSSQLBinary binds, which the SQL Server
	/// device declares binary(Storage.Length) - 30 bytes where that tag does not say otherwise. Nothing between a D4 value and
	/// the parameter caps the value at that width: Storage.Length is a storage hint the device reads when it declares the
	/// column and when it builds the parameter's type, and the D4 value itself is unbounded. So an over-long value is what an
	/// application writing more data than the column was declared to hold produces.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class MSSQLBinaryParameterTest
	{
		/// <summary>Whatever the variable holds: nothing here needs a database of its own, so the database the login defaults to serves.</summary>
		private static string ServerConnectionString => TestEnvironment.MSSQLConnectionString;

		/// <summary>
		/// Selects the one parameter straight back out. The dummy derived table is there because a cursor wants something to
		/// range over, and it is the shape the device's own key-check select already has
		/// (tests/goldens/devices/MSSQL/DML.Insert.sql), so it is known to be one this API opens.
		/// </summary>
		private const string SelectTheParameter = "select @P1 as \"V\" from (select 0 as \"dummy1\") as \"dummy1\"";

		/// <summary>The width the SQL Server device declares for an SQLDevice.MSSQLBinary column where Storage.Length does not say otherwise.</summary>
		private const int DeviceDeclaredLength = 30;

		[OneTimeSetUp]
		public void RequireServer()
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("run the binary parameter cases"));
		}

		/// <summary>
		/// A byte array longer than the length its type declares reaches the server whole, down either of the two paths.
		/// Reproduction of bug-binary-parameter-trims-an-over-long-value: both descriptions bounded the parameter at the
		/// declared length and the extra bytes were dropped before the statement ran, so a write of an over-long value into a
		/// binary(n) column stored a shortened value and reported success where an honest description has the server refuse it,
		/// and a read restricted on an over-long value compared the shortened value, so it found a row that does not hold what
		/// was asked for. Described honestly the value reaches the server, and what to make of it is the database's business.
		/// </summary>
		/// <param name="location">Which of the two parameter descriptions the open goes through.</param>
		[TestCase(SQLCursorLocation.Client, TestName = "AByteArrayParameterLongerThanItsDeclaredLengthReachesTheServerIntact_ClientSideCursor")]
		[TestCase(SQLCursorLocation.Server, TestName = "AByteArrayParameterLongerThanItsDeclaredLengthReachesTheServerIntact_ServerSideCursor")]
		public void AByteArrayParameterLongerThanItsDeclaredLengthReachesTheServerIntact(SQLCursorLocation location)
		{
			// The declared length and the value disagree on purpose: every byte past the first thirty is one the shipped
			// description dropped, and no two bytes of the value are the same, so a value shortened and then padded back out to
			// the declared width is not mistaken for the value that was sent.
			byte[] probe = Probe(40);

			Assert.That(Evaluate(location, new SQLParameter("P1", new SQLByteArrayType(DeviceDeclaredLength), probe)), Is.EqualTo(probe), "the byte array parameter did not reach the server intact.");
		}

		/// <summary>
		/// A byte array longer than binary(n) can name is still describable, and still carries its bytes. binary and varbinary
		/// both count bytes to 8,000 and SQL Server refuses a declaration past that outright - <i>The size (9000) given to the
		/// type 'binary' exceeds the maximum allowed for any data type (8000)</i> - so growing the declaration to the value's
		/// own length needs the same max escape the nvarchar descriptor already has for strings. This pins it on the path where
		/// the descriptor is literal T-SQL and on the path where the provider builds it.
		/// </summary>
		[TestCase(SQLCursorLocation.Client, TestName = "AByteArrayParameterPastWhatBinaryCanNameReachesTheServerIntact_ClientSideCursor")]
		[TestCase(SQLCursorLocation.Server, TestName = "AByteArrayParameterPastWhatBinaryCanNameReachesTheServerIntact_ServerSideCursor")]
		public void AByteArrayParameterPastWhatBinaryCanNameReachesTheServerIntact(SQLCursorLocation location)
		{
			byte[] probe = Probe(9000);

			Assert.That(Evaluate(location, new SQLParameter("P1", new SQLByteArrayType(DeviceDeclaredLength), probe)), Is.EqualTo(probe), "the byte array parameter did not reach the server intact.");
		}

		/// <summary>
		/// The T-SQL type sp_cursoropen is given for a byte-array parameter: the declared length where the value fits it, the
		/// value's own length where it does not, and varbinary(max) where that length is one binary cannot name. The two cases
		/// above read the result; this reads the description itself, which is what holds the widening to the one direction it is
		/// for. A value that fits has to be described exactly as it was before this ticket, because the declaration is part of
		/// the cache key of the plan the server builds, and a length that varied per value would give a column's every value a
		/// plan of its own.
		/// </summary>
		/// <param name="declaredLength">The length the parameter's type declares.</param>
		/// <param name="valueLength">The length of the value it carries.</param>
		/// <param name="expected">The whole @paramdef string the open should have been given. The name carries a second P because ConvertParameterName escapes a name of the form Pnnn, which would otherwise collide with the provider's own automatic parameter names.</param>
		[TestCase(DeviceDeclaredLength, 24, "@PP1 binary(30)", TestName = "TheTypeDescriptorNamesTheDeclaredLengthWhereTheValueFits")]
		[TestCase(DeviceDeclaredLength, 40, "@PP1 binary(40)", TestName = "TheTypeDescriptorNamesTheValuesLengthWhereTheValueOverrunsIt")]
		[TestCase(DeviceDeclaredLength, 9000, "@PP1 varbinary(max)", TestName = "TheTypeDescriptorSaysMaxWhereTheValuesLengthCannotBeNamed")]
		public void TheTypeDescriptorTheServerIsGiven(int declaredLength, int valueLength, string expected)
		{
			Assert.That(ParameterDefinitionOf(new SQLParameter("P1", new SQLByteArrayType(declaredLength), Probe(valueLength))), Is.EqualTo(expected), "the type descriptor sp_cursoropen was given is not the one this pair of lengths should produce.");
		}

		/// <summary>
		/// A value of <paramref name="length"/> bytes: the low byte of each index, counting from one, so the bytes are distinct
		/// over the first 256 and the pattern repeats every 256 after that. Distinctness is what the over-long case asks of this,
		/// and its value is 40 bytes, within the first run. The 9,000-byte value does repeat, which costs it nothing: it is
		/// compared whole against a value of its own length, so a shortening shows up as a length that disagrees.
		/// </summary>
		private static byte[] Probe(int length)
		{
			byte[] result = new byte[length];
			for (int index = 0; index < length; index++)
				result[index] = (byte)(index + 1);
			return result;
		}

		/// <summary>
		/// The one value <see cref="SelectTheParameter"/> returns, over a connection of the case's own: nothing here goes
		/// through a device or a catalog store, so neither one's connection-string defaults apply and the variable is opened as
		/// it is set - a server whose certificate this machine does not trust needs Encrypt=False said in it.
		/// </summary>
		private static object Evaluate(SQLCursorLocation location, SQLParameter parameter)
		{
			using (MSSQLConnection connection = new MSSQLConnection(ServerConnectionString))
			using (SQLCommand command = Prepare(connection, location, parameter))
			using (SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted))
			{
				Assert.That(cursor.Next(), Is.True, "the cursor returned no row at all, so the statement rather than the parameter is what went wrong.");
				return cursor[0];
			}
		}

		/// <summary>
		/// The @paramdef string sp_cursoropen was given for <paramref name="parameter"/>, read off the command after a real
		/// open - so a descriptor the server will not accept fails the case by raising rather than by comparing unequal.
		/// </summary>
		/// <remarks>
		/// MSSQLCommand exposes a parameter's value to its own cursor class as an internal member, and the repository has no
		/// InternalsVisibleTo convention to use instead, so reflection is what reads it from here - the precedent
		/// CompiledScalarExpressionTest and ClientFileNamesTest both cite. It has to be read before the cursor is disposed:
		/// disposing it closes the server cursor, which clears the command's parameters.
		/// </remarks>
		private static string ParameterDefinitionOf(SQLParameter parameter)
		{
			using (MSSQLConnection connection = new MSSQLConnection(ServerConnectionString))
			using (SQLCommand command = Prepare(connection, SQLCursorLocation.Server, parameter))
			using (SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted))
			{
				MethodInfo getParameterValue = typeof(MSSQLCommand).GetMethod("GetParameterValue", BindingFlags.Instance | BindingFlags.NonPublic);
				Assert.That(getParameterValue, Is.Not.Null, "MSSQLCommand.GetParameterValue is gone or has been renamed, so this case is reading nothing.");
				return (string)getParameterValue.Invoke(command, new object[] { "@paramdef" });
			}
		}

		/// <summary>A read-only command over <paramref name="parameter"/> whose cursor location is said rather than detected.</summary>
		private static SQLCommand Prepare(MSSQLConnection connection, SQLCursorLocation location, SQLParameter parameter)
		{
			SQLCommand command = connection.CreateCommand(true);
			command.CursorLocation = location;
			command.CommandType = SQLCommandType.Statement;
			command.LockType = SQLLockType.ReadOnly;
			command.Statement = SelectTheParameter;
			command.Parameters.Add(parameter);
			return command;
		}
	}
}
