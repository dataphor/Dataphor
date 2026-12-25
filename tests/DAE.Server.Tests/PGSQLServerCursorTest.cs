/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Connection;
using Alphora.Dataphor.DAE.Connection.PGSQL;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What a query costs that a PostgreSQL connection reads through a cursor on the server (SQLCursorLocation.Server), and what becomes of
	/// a cursor closed before its end. Driven through the connection class, because which statement closes such a cursor cannot be seen from D4.
	/// </summary>
	[TestFixture]
	public class PGSQLServerCursorTest
	{
		private PostgreSQLConnection _connection;

		[SetUp]
		public void Connect()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("read through server-side cursors on a PostgreSQL connection"));

			_connection = Open();
		}

		[TearDown]
		public void Disconnect()
		{
			_connection?.Dispose();
			_connection = null;
		}

		private static PostgreSQLConnection Open(string settings = "")
		{
			return new PostgreSQLConnection(TestEnvironment.PGSQLConnectionStringFor("postgres") + settings);
		}

		/// <summary>
		/// Every row arrives once and in order, on both sides of a batch's end and past the size the batches stop growing at, and asking again
		/// after the last one asks the server nothing.
		/// </summary>
		/// <param name="count">The first two batches are of 20 and 40 rows, so 20 and 60 end with a batch.</param>
		[Test]
		public void EveryRowIsReadOnce([Values(0, 1, 19, 20, 21, 60, 30000)] int count)
		{
			_connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
			object process = Evaluate(_connection, "select pg_backend_pid()");
			using (SQLCommand command = CreateCommand(_connection, "select n from generate_series(1, @P0) as n"))
			{
				command.Parameters.Add(new SQLParameter("P0", new SQLIntegerType(4), count, SQLDirection.In));
				SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadCommitted);
				Assert.That(cursor.ColumnCount, Is.EqualTo(1));
				int rows = 0;
				while (cursor.Next())
					if (!cursor[0].Equals(++rows))
						Assert.Fail(String.Format("row {0} is {1}", rows, cursor[0]));
				Assert.That(rows, Is.EqualTo(count));

				using (PostgreSQLConnection observer = Open())
				{
					string lastStatement = String.Format("select query_start from pg_stat_activity where pid = {0}", process);
					object before = Evaluate(observer, lastStatement);
					Assert.That(cursor.Next(), Is.False);
					Assert.That(Evaluate(observer, lastStatement), Is.EqualTo(before));
				}
				command.Close(cursor);
			}
		}

		/// <summary>
		/// Closing early does not wait for the rest of the result, which for a search by key was every row of the table after the key. The
		/// division by zero in the last row stands for that: the server reports it only if it gets that far.
		/// </summary>
		[Test]
		public void RowsPastTheBatchAreNeverReached()
		{
			_connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
			ReadPartOfACursor(_connection, "select 1 / (100000 - n) from generate_series(1, 100000) as n");
			_connection.CommitTransaction();
		}

		/// <summary>
		/// A deployment can have the driver prepare statements by itself, and it then remembers the columns that go with a statement's text.
		/// </summary>
		[Test]
		public void ADriverThatPreparesStatementsReadsEachQuerysOwnColumns()
		{
			using (PostgreSQLConnection connection = Open(";Max Auto Prepare=10;Auto Prepare Min Usages=1"))
			{
				connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
				ReadPartOfACursor(connection);
				ReadPartOfACursor(connection);
				ReadPartOfACursor(connection, "select 'a' as s, n from generate_series(1, 100) as n");
				connection.CommitTransaction();
			}
		}

		/// <summary>The catalog store's connections have no statement savepoints, and a cursor left open there is closed all the same.</summary>
		[Test]
		public void TheNextStatementClosesTheCursor([Values] bool useStatementSavepoints)
		{
			_connection.UseStatementSavepoints = useStatementSavepoints;
			_connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
			ReadPartOfACursor(_connection);

			Assert.That(Evaluate(_connection, "select count(*) from pg_cursors where name = 'daecursor'"), Is.EqualTo(0));
		}

		/// <summary>
		/// A caller's savepoint can end either way with a cursor left open before it was set, and with one left open since. A cursor the
		/// connection has lost track of fails the next open, and one it wrongly thinks is there fails the next statement.
		/// </summary>
		[Test, Combinatorial]
		public void ACallersSavepointLosesNoCursor([Values] bool useStatementSavepoints, [Values] bool rollBack)
		{
			_connection.UseStatementSavepoints = useStatementSavepoints;
			_connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
			foreach (bool readInside in new[] { false, true })
			{
				ReadPartOfACursor(_connection);
				_connection.SetSavepoint();
				if (readInside)
					ReadPartOfACursor(_connection);
				if (rollBack)
					_connection.RollbackToSavepoint();
				else
					_connection.ReleaseSavepoint();
			}
			ReadPartOfACursor(_connection);
			_connection.CommitTransaction();
		}

		internal static SQLCommand CreateCommand(SQLConnection connection, string statement)
		{
			SQLCommand command = connection.CreateCommand(true);
			command.CursorLocation = SQLCursorLocation.Server;
			command.Statement = statement;
			return command;
		}

		/// <summary>Reads one row of a server-side cursor and closes it, which leaves it open on the server until the next statement.</summary>
		internal static void ReadPartOfACursor(SQLConnection connection, string statement = "select n from generate_series(1, 100) as n")
		{
			using (SQLCommand command = CreateCommand(connection, statement))
			{
				SQLCursor cursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadCommitted);
				Assert.That(cursor.Next(), Is.True);
				command.Close(cursor);
			}
		}

		private static object Evaluate(SQLConnection connection, string statement)
		{
			using (SQLCommand command = connection.CreateCommand(false))
			{
				command.Statement = statement;
				return command.Evaluate();
			}
		}
	}
}
