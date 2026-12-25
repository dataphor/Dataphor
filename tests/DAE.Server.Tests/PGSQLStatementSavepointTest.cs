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
	/// What a statement that goes wrong costs the transaction it is in, on a PostgreSQL connection that is asked to undo such a
	/// statement alone (SQLConnection.UseStatementSavepoints). Driven through the connection class because most of these cannot be
	/// produced at will from D4: they differ in whether the statement, and the savepoint sent in front of it, ever reached the server.
	/// </summary>
	[TestFixture]
	public class PGSQLStatementSavepointTest
	{
		private const string TableName = "dataphorstatementsavepointtest";

		private PostgreSQLConnection _connection;

		[SetUp]
		public void Connect()
		{
			if (!TestEnvironment.PGSQLConfigured)
				Assert.Ignore(TestEnvironment.PGSQLNotConfigured("fail statements inside a transaction on a PostgreSQL connection"));

			// The server's own database, because the table is temporary and goes with the connection
			_connection = new PostgreSQLConnection(TestEnvironment.PGSQLConnectionStringFor("postgres"));
			_connection.Execute(String.Format("create temporary table {0} (id integer not null primary key)", TableName));
			_connection.UseStatementSavepoints = true;
		}

		[TearDown]
		public void Disconnect()
		{
			_connection?.Dispose();
			_connection = null;
		}

		public enum Mishap
		{
			/// <summary>The server refuses the statement.</summary>
			Refused,
			/// <summary>The driver cannot convert a parameter's value, and sends nothing.</summary>
			NeverSent,
			/// <summary>The driver gives up waiting, and has the server cancel the statement.</summary>
			TimedOut,
			/// <summary>The server refuses to describe a query it is not asked to run.</summary>
			SchemaRefused,
			/// <summary>Nothing goes wrong, but the server only describes what it is sent, a savepoint in the text included.</summary>
			SchemaOnly,
			/// <summary>The server fails on a row the caller closed the cursor without reading.</summary>
			FailedAfterTheLastRowRead,
			/// <summary>The server declares a server-side cursor and fails on a row of its first batch, which is fetched in the same text.</summary>
			FailedInTheFirstBatch,
			/// <summary>The server fails on a row of a server-side cursor's second batch, which is fetched by a statement of its own.</summary>
			FailedInALaterBatch
		}

		public enum Before
		{
			Nothing,
			AnotherStatement,
			/// <summary>A server-side cursor closed before its end, which the server still has open.</summary>
			APartReadCursor
		}

		/// <remarks>
		/// The cursor opened between the last two statements fails if the mishap left an earlier one open and forgot it, and the statement
		/// before it fails if the mishap left none and did not notice.
		/// </remarks>
		[Test, Combinatorial]
		public void AMishapUndoesOnlyItsOwnStatement([Values] Mishap mishap, [Values] Before before)
		{
			_connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
			if (before == Before.AnotherStatement)
				Insert(1);
			else if (before == Before.APartReadCursor)
				PGSQLServerCursorTest.ReadPartOfACursor(_connection);
			Cause(mishap);
			Insert(2);
			PGSQLServerCursorTest.ReadPartOfACursor(_connection);
			Insert(3);
			_connection.CommitTransaction();

			Assert.That(Rows(), Is.EqualTo(before == Before.AnotherStatement ? 3 : 2));
		}

		/// <summary>The savepoint a caller sets is not disturbed by the ones set for statements inside it, whichever way it ends.</summary>
		[Test]
		public void ACallersSavepointOutlivesARefusedStatement([Values] bool rollBack)
		{
			_connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
			Insert(1);
			_connection.SetSavepoint();
			Insert(2);
			Cause(Mishap.Refused);
			if (rollBack)
				_connection.RollbackToSavepoint();
			else
				_connection.ReleaseSavepoint();
			Insert(3);
			Assert.That(_connection.SavepointCount, Is.EqualTo(0));
			_connection.CommitTransaction();

			Assert.That(Rows(), Is.EqualTo(rollBack ? 2 : 3));
		}

		/// <summary>A commit straight after a refused statement keeps what came before it.</summary>
		[Test]
		public void ACommitAfterARefusedStatementKeepsTheRest()
		{
			_connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
			Insert(1);
			Cause(Mishap.Refused);
			_connection.CommitTransaction();

			Assert.That(Rows(), Is.EqualTo(1));
		}

		/// <summary>
		/// Without a statement savepoint a refused statement costs the transaction, and the commit has to say so, because PostgreSQL
		/// answers one by rolling back without an error.
		/// </summary>
		[Test]
		public void WithoutTheSavepointTheCommitIsRefused()
		{
			_connection.UseStatementSavepoints = false;
			_connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
			Insert(1);
			Cause(Mishap.Refused);

			Exception failure = Assert.Catch(() => _connection.CommitTransaction());
			Assert.That(InProcessTestFixture.FindError(failure, (int)ConnectionException.Codes.TransactionDoomed), Is.Not.Null, failure.ToString());
		}

		/// <summary>A deadlock or a serialization failure asks for the whole transaction to be run again, so it is not recovered from.</summary>
		[Test]
		public void AnErrorThatAsksForARetryCostsTheTransaction()
		{
			_connection.BeginTransaction(SQLIsolationLevel.ReadCommitted);
			Insert(1);
			Assert.Catch(() => _connection.Execute("do $$ begin raise exception 'deadlock' using errcode = '40P01'; end $$"));

			Assert.That(_connection.TransactionFailure, Is.True);
		}

		private void Insert(int iD)
		{
			_connection.Execute(String.Format("insert into {0} (id) values ({1})", TableName, iD));
		}

		private int Rows()
		{
			using (SQLCommand command = _connection.CreateCommand(false))
			{
				command.Statement = String.Format("select count(*) from {0}", TableName);
				return Convert.ToInt32(command.Evaluate());
			}
		}

		private void Cause(Mishap mishap)
		{
			switch (mishap)
			{
				case Mishap.Refused :
					Assert.Catch(() => _connection.Execute("select no_such_function()"));
				break;

				case Mishap.NeverSent :
					SQLParameters parameters = new SQLParameters();
					parameters.Add(new SQLParameter("P0", new SQLIntegerType(4), "not a number", SQLDirection.In));
					Assert.Catch(() => _connection.Execute(String.Format("insert into {0} (id) values (@P0)", TableName), parameters));
				break;

				case Mishap.TimedOut :
					using (SQLCommand command = _connection.CreateCommand(false))
					{
						command.CommandTimeout = 1;
						command.Statement = "select pg_sleep(30)";
						Assert.Catch(() => command.Execute());
					}
				break;

				case Mishap.SchemaRefused :
					Assert.Catch(() => OpenSchema("select no_such_function()"));
				break;

				case Mishap.SchemaOnly :
					_connection.Close(OpenSchema(String.Format("select id from {0}", TableName)));
				break;

				case Mishap.FailedAfterTheLastRowRead :
					// Enough rows that the driver has not already been sent the failing one by the time the first is read
					SQLCursor cursor = _connection.Open("select 1 / (100000 - n) from generate_series(1, 100000) as n");
					Assert.That(cursor.Next(), Is.True);
					Assert.Catch(() => _connection.Close(cursor));
				break;

				case Mishap.FailedInTheFirstBatch :
					using (SQLCommand command = PGSQLServerCursorTest.CreateCommand(_connection, "select 1 / (10 - n) from generate_series(1, 100) as n"))
						Assert.Catch(() => command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadCommitted));
				break;

				case Mishap.FailedInALaterBatch :
					using (SQLCommand command = PGSQLServerCursorTest.CreateCommand(_connection, "select 1 / (30 - n) from generate_series(1, 100) as n"))
					{
						SQLCursor laterCursor = command.Open(SQLCursorType.Dynamic, SQLIsolationLevel.ReadCommitted);
						// The server computes a batch whole before it sends any of it, so row 30 fails row 21
						for (int row = 1; row <= 20; row++)
							Assert.That(laterCursor.Next(), Is.True);
						Assert.Catch(() => laterCursor.Next());
						command.Close(laterCursor);
					}
				break;
			}
			Assert.That(_connection.TransactionFailure, Is.EqualTo(!_connection.UseStatementSavepoints), mishap.ToString());
		}

		private SQLCursor OpenSchema(string statement)
		{
			return _connection.Open(statement, new SQLParameters(), SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted, SQLCommandBehavior.SchemaOnly | SQLCommandBehavior.KeyInfo);
		}
	}
}
