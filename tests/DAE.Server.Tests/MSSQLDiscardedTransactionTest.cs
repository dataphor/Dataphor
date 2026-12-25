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
	/// A SQL Server connection whose transaction the server has discarded refuses the next statement, through the connection class
	/// alone. The server would run it outside any transaction and keep it. The SQL Server catalog store depends on this: it has no
	/// device session above its connection to refuse the work.
	/// </summary>
	[TestFixture]
	public class MSSQLDiscardedTransactionTest
	{
		private const string LoseTheTransaction = "select cast(\"S\" as int) as \"Q\" from (select 'abc' as \"S\") as \"T\"";

		// Read by a statement that is executed and by one that is opened, the two ways a command reaches the server
		[TestCase(false)]
		[TestCase(true)]
		public void AStatementAfterTheLossIsRefusedAndStoresNothing(bool opened)
		{
			if (!TestEnvironment.MSSQLConfigured)
				Assert.Ignore(TestEnvironment.MSSQLNotConfigured("lose a transaction on a SQL Server connection"));

			using (MSSQLConnection connection = new MSSQLConnection(TestEnvironment.MSSQLConnectionString))
			{
				// Before the transaction, so that the table outlives it
				connection.Execute("create table #Discarded (\"ID\" int)");
				connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);

				// Client side, because the same conversion through a server-side cursor costs no transaction
				Assert.Catch((Action)(() => Read(connection, LoseTheTransaction)));
				Assert.That(connection.TransactionFailure, Is.True);

				Exception refused =
					Assert.Catch
					(
						(Action)
						(
							() =>
							{
								if (opened)
									Read(connection, "insert into #Discarded output inserted.\"ID\" values (1)");
								else
									connection.Execute("insert into #Discarded values (1)");
							}
						)
					);
				Assert.That(InProcessTestFixture.FindError(refused, (int)ConnectionException.Codes.TransactionDoomed), Is.Not.Null, refused.ToString());

				connection.RollbackTransaction();
				Assert.That(Read(connection, "select count(*) from #Discarded"), Is.EqualTo(0));
			}
		}

		private static object Read(MSSQLConnection connection, string statement)
		{
			using (SQLCommand command = connection.CreateCommand(true))
			{
				command.CursorLocation = SQLCursorLocation.Client;
				command.Statement = statement;
				return command.Evaluate();
			}
		}
	}
}
