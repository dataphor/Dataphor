/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Globalization;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Connection;
using Alphora.Dataphor.DAE.Connection.ODBC;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a parameter carries to a database over an ODBC connection, to the data source the whole connection string in the
	/// environment variable DATAPHOR_TEST_ODBC names; the whole fixture is ignored where that is not set.
	/// </summary>
	/// <remarks>
	/// <para>
	/// ODBCCommand.PrepareParameters is the one place that tells an ODBC driver what each parameter of a statement is, and
	/// this fixture drives it directly, which is the lowest layer that shows what it describes. A D4 test through an
	/// ODBC-connected device is not available: the SQL Server device can name ODBCConnection.ODBCConnection as its connection
	/// class, but the connection-string builder it pairs with maps the device's ServerName onto the ODBC keyword DSN, and a
	/// string carrying both DSN= and Driver= fails with IM002 - the driver manager takes the data source name and ignores the
	/// driver - so the D4 route needs a data source registered in the machine's registry, which no CI runner has and which a
	/// test should not be writing.
	/// </para>
	/// <para>
	/// Hence also the shape of the gating variable. DATAPHOR_TEST_MSSQL and DATAPHOR_TEST_PGSQL name a server and leave the
	/// harness to build each pass's connection string around it; an ODBC connection string has to name a driver or a
	/// registered data source as well, and what is behind it need not be a SQL Server at all, so DATAPHOR_TEST_ODBC holds the
	/// whole string and is opened as it stands (TestEnvironment.ODBCConnectionString). The statements below are a SQL Server
	/// data source's, which is what the example in the skip message points at; a case run against another kind of data source
	/// would fail on the statement rather than on the parameter.
	/// </para>
	/// <para>
	/// Each case selects its parameter straight back out, so what the assertion reads is what the data source received.
	/// ODBCCommand binds its parameters by ordinal, so the @P1 written here reaches the driver as the ? marker ODBC wants
	/// (SQLCommand.PrepareStatement rewrites it). One parameter description is all this class has - there is no second
	/// server-side descriptor as MSSQLCommand has - so there is nothing to run each case twice over.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class ODBCParameterTest
	{
		[OneTimeSetUp]
		public void RequireDataSource()
		{
			if (!TestEnvironment.ODBCConfigured)
				Assert.Ignore(TestEnvironment.ODBCNotConfigured("run the ODBC parameter cases"));
		}

		/// <summary>
		/// A money parameter reaches the data source with the amount it was given. Reproduction of
		/// bug-odbc-money-parameter-precision: the parameter was described with its precision and scale transposed - a number
		/// of eight digits of which twenty-eight were after the point, which is no number at all - and the SQL Server driver
		/// takes precision as a hard limit on the digits of the value, so every amount needing more than eight digits was
		/// refused before it left the client, with SQLSTATE 22003, numeric value out of range. That is most of the range of
		/// D4's Money: a million was the first amount it rejected, and the pre-fix failures of the cases below are the
		/// reproduction.
		/// </summary>
		/// <param name="value">The amount, written out because an attribute argument cannot be a decimal.</param>
		[TestCase("1.00", TestName = "AMoneyParameterReachesTheDataSourceIntact_OneUnit")]
		[TestCase("999999.99", TestName = "AMoneyParameterReachesTheDataSourceIntact_TheLargestThatUsedToWork")]
		[TestCase("1000000.00", TestName = "AMoneyParameterReachesTheDataSourceIntact_AMillion")]
		[TestCase("-1000000.00", TestName = "AMoneyParameterReachesTheDataSourceIntact_MinusAMillion")]
		[TestCase("1234.5678", TestName = "AMoneyParameterReachesTheDataSourceIntact_FourDecimalPlaces")]
		[TestCase("922337203685477.5807", TestName = "AMoneyParameterReachesTheDataSourceIntact_TheLargestMoneyValue")]
		public void AMoneyParameterReachesTheDataSourceIntact(string value)
		{
			// The last case is the largest value SQL Server's money type holds, so a description that carries it is carrying
			// the whole of what the column can hold. Four decimal places is as many as money has, which is why no case asks
			// for more: an amount with more is rounded by the column rather than by the parameter, as it is on every other
			// connection class.
			decimal probe = Decimal.Parse(value, CultureInfo.InvariantCulture);

			object result = Evaluate("select cast(@P1 as money)", new SQLParameter("P1", new SQLMoneyType(), probe));

			Assert.That(result, Is.EqualTo(probe), "the money parameter did not reach the data source intact.");
		}

		/// <summary>
		/// A fixed-length binary parameter can be described at all, and carries its bytes. Reproduction of the second half of
		/// bug-odbc-money-parameter-precision: the method had no arm for this type, so such a parameter fell through to its
		/// unknown-type throw and the statement never ran. This is the type a column of the shared D4 type
		/// SQLDevice.MSSQLBinary binds, so over an ODBC connection such a column could be created and then never written to.
		/// </summary>
		[Test]
		public void AByteArrayParameterReachesTheDataSourceIntact()
		{
			byte[] probe = new byte[] { 1, 2, 3 };

			object result = Evaluate("select cast(@P1 as binary(3))", new SQLParameter("P1", new SQLByteArrayType(probe.Length), probe));

			Assert.That(result, Is.EqualTo(probe), "the byte array parameter did not reach the data source intact.");
		}

		/// <summary>
		/// A byte array longer than the length its type declares is not quietly shortened to it. Found reviewing
		/// bug-odbc-money-parameter-precision: the arm as first written bounded the parameter at the declared length, the way
		/// the SQL Server and OLE DB connection classes bound theirs, and the driver then trims the value to that bound and
		/// lets the statement succeed - so a write of an over-long value into a binary(n) column stored a shortened value
		/// instead of being refused by the server. Nothing upstream caps a value at a column's declared length, so whether
		/// the parameter is bounded is the whole of the difference.
		/// </summary>
		[Test]
		public void AByteArrayParameterLongerThanItsDeclaredLengthIsNotTrimmed()
		{
			// The declared length and the value disagree on purpose, and the cast is wide enough to hold every byte: a fourth
			// byte that comes back as zero was dropped by the parameter description rather than by the statement.
			byte[] probe = new byte[] { 1, 2, 3, 9 };

			object result = Evaluate("select cast(@P1 as binary(4))", new SQLParameter("P1", new SQLByteArrayType(3), probe));

			Assert.That(result, Is.EqualTo(probe), "the byte array parameter was shortened to the length its type declares.");
		}

		/// <summary>
		/// The one value <paramref name="statement"/> selects, over a connection of the case's own: nothing here goes through a
		/// device or a catalog store, so neither one's connection-string defaults apply and the variable is opened as it is set.
		/// </summary>
		private static object Evaluate(string statement, SQLParameter parameter)
		{
			using (ODBCConnection connection = new ODBCConnection(TestEnvironment.ODBCConnectionString))
			using (SQLCommand command = connection.CreateCommand(true))
			{
				command.CommandType = SQLCommandType.Statement;
				command.LockType = SQLLockType.ReadOnly;
				command.Statement = statement;
				command.Parameters.Add(parameter);
				return command.Evaluate();
			}
		}
	}
}
