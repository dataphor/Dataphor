/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Data;
using Npgsql;

namespace Alphora.Dataphor.DAE.Connection.PGSQL
{

	
	public class PostgreSQLConnection : DotNetConnection
	{
        public PostgreSQLConnection(string connection) : base(connection) { }
		
		// NOTE: the current driver throws on a connection-string keyword it does not know, where 2.0.4 ignored one. Every
		// keyword the PostgreSQL device builds is still accepted, SearchPath included - measured on the pinned driver with
		// the six-keyword string PostgreSQLDeviceSession produces (Server, Port, Database, SearchPath, User Id, Password),
		// with the search path both empty and set - and an empty one is dropped rather than sent: with SearchPath= in the
		// string the driver's search-path property reads back null and the startup packet it writes carries no search_path
		// parameter at all, byte for byte what the keyword's absence produces (measured 2026-11-26 against a loopback
		// listener on the pinned driver), so the SearchPath= the device always emits for an unset search path is a no-op
		// rather than a request to empty the search path. The driver's canonical spelling is "Search Path" with a space, but its
		// keyword lookup ignores the spacing, so PostgreSQLConnectionStringBuilder's legend in PGSQLDevice is right as it
		// stands and must not be "corrected": those tag names are what a device's D4 definition writes. What is newly fatal
		// is an *extra* keyword - SQLDevice.GetConnectionParameters merges a deployment's ConnectionParameters tag into the
		// string verbatim, and one the driver does not recognise now fails the connection here instead of being ignored.
		// device-pgsql-port is the first ticket that connects a device and the place to record that for applications.
		protected override IDbConnection CreateDbConnection(string connectionString)
		{
			try
			{
				PreparesAutomatically = new NpgsqlConnectionStringBuilder(connectionString).MaxAutoPrepare > 0;
                return new NpgsqlConnection(connectionString);
			}
			catch (Exception exception)
			{
                WrapException(exception, string.Format("connect ({0})", connectionString), true);
				throw;
			}
		}
		
		/// <summary>Whether the driver prepares a statement by itself once it has seen its text often enough. Off unless the connection string sets Max Auto Prepare.</summary>
		internal bool PreparesAutomatically { get; private set; }
		
		protected override SQLCommand InternalCreateCommand()
		{
            return new PostgreSQLCommand(this, CreateDbCommand());
		}

		protected override void InternalBeginTransaction(SQLIsolationLevel isolationLevel)
		{
            _isolationLevel = System.Data.IsolationLevel.Unspecified;
			switch (isolationLevel)
			{
				case SQLIsolationLevel.ReadUncommitted : // all three will map to committed in this Optimisitc system
				case SQLIsolationLevel.RepeatableRead :
                case SQLIsolationLevel.ReadCommitted: _isolationLevel = System.Data.IsolationLevel.ReadCommitted; break;
                case SQLIsolationLevel.Serializable: _isolationLevel = System.Data.IsolationLevel.Serializable; break;
			}
			_transaction = _connection.BeginTransaction(_isolationLevel);
			_statementSavepointState = StatementSavepointState.None;
			_isServerCursorOpen = false;
		}

		// The savepoint in front of the statement being run, which is what lets a refused statement undo only itself. PostgreSQL aborts
		// the whole transaction on any failed statement, and every later one then fails with "25P02: current transaction is aborted,
		// commands ignored until end of transaction block".
		private const string StatementSavepoint = "DAEStatement";

		private enum StatementSavepointState
		{
			/// <summary>There is none, so an error the server reports costs the transaction.</summary>
			None,
			/// <summary>It is set, and nothing has failed since.</summary>
			Set,
			/// <summary>A statement has failed since it was set, and nothing has been rolled back to it yet.</summary>
			Aborted
		}

		private StatementSavepointState _statementSavepointState;

		// One name is enough: SetActiveCursor refuses a second active cursor, and nothing else runs while one is being read
		private const string ServerCursor = "DAECursor";

		// Set while the server still has a cursor whose reader may be closed. The close goes in front of the next statement, because sending
		// it as the reader closes would cost every small query a second trip. Once a statement has failed, rolling back to the statement
		// savepoint is what closes the cursor, which was always declared after it.
		private bool _isServerCursorOpen;

		/// <summary>Declares a server-side cursor for the select in the command's text, and opens a reader over its first rows.</summary>
		/// <param name="command">The driver's command, holding a single select and its parameters.</param>
		internal IDataReader OpenServerCursor(IDbCommand command, int fetchCount, CommandBehavior behavior)
		{
			command.CommandText = String.Format("declare {0} no scroll cursor for ", ServerCursor) + command.CommandText + ";" + FetchStatement(fetchCount);
			IDataReader reader = RunStatement(command, true, () => command.ExecuteReader(behavior));
			_isServerCursorOpen = true;
			return reader;
		}

		/// <summary>The statement that reads the next rows of the server-side cursor.</summary>
		internal static string FetchStatement(int fetchCount)
		{
			return String.Format("fetch forward {0} from {1}", fetchCount, ServerCursor);
		}

		/// <summary>Runs a statement so that, where <see cref="SQLConnection.UseStatementSavepoints"/> asks for it, the server refusing it undoes only it.</summary>
		/// <remarks>
		/// <para>
		/// The savepoint is moved by text put in front of the statement, so it costs no trip to the server of its own. A server-side cursor
		/// left open is closed the same way, savepoints or not. After a failure it is the next statement that rolls back to the savepoint: a
		/// fetch fails with its reader still open, and nothing can be sent until that is closed.
		/// </para>
		/// <para>
		/// The state changes only once the server has answered. A driver that fails before it sends anything - a value it cannot convert
		/// to the parameter's type - has not run the text in front of the statement either.
		/// </para>
		/// <para>
		/// NOTE: each statement that writes is a subtransaction of its own, and PostgreSQL documents a cost to other sessions once one
		/// transaction has more than 64 of them. Not measured; if a long transaction on a busy server ever shows it, a device
		/// setting to leave <see cref="SQLConnection.UseStatementSavepoints"/> off is the place to start.
		/// </para>
		/// </remarks>
		/// <param name="command">The driver's command, ready to run.</param>
		/// <param name="executes">False for a command the server only describes, along with everything in its text.</param>
		internal T RunStatement<T>(IDbCommand command, bool executes, Func<T> run)
		{
			if (!InTransaction || TransactionFailure)
				return run();

			string prefix = StatementPrefix();
			if (executes && (command.CommandType == CommandType.Text))
				command.CommandText = prefix + command.CommandText;
			else if (prefix != String.Empty)
			{
				ExecuteDirect(prefix);
				StatementPrefixHasRun();
			}

			try
			{
				T result = run();
				StatementPrefixHasRun();
				return result;
			}
			catch (Exception exception)
			{
				if (IsServerError(exception))
					StatementPrefixHasRun();
				throw;
			}
		}

		private string StatementPrefix()
		{
			if (_statementSavepointState == StatementSavepointState.Aborted)
				return String.Format("rollback to savepoint {0};", StatementSavepoint);

			string prefix = CloseServerCursorStatement();
			if (UseStatementSavepoints)
			{
				// Released first because setting a savepoint again under the same name keeps the earlier one too
				if (_statementSavepointState == StatementSavepointState.Set)
					prefix += String.Format("release savepoint {0};", StatementSavepoint);
				prefix += String.Format("savepoint {0};", StatementSavepoint);
			}
			return prefix;
		}

		private string CloseServerCursorStatement()
		{
			return _isServerCursorOpen ? String.Format("close {0};", ServerCursor) : String.Empty;
		}

		private void StatementPrefixHasRun()
		{
			_isServerCursorOpen = false;
			if (UseStatementSavepoints)
				_statementSavepointState = StatementSavepointState.Set;
		}

		private void ExecuteDirect(string statement)
		{
			using (IDbCommand command = CreateDbCommand())
			{
				command.CommandText = statement;
				command.ExecuteNonQuery();
			}
		}

		/// <summary>Leaves the transaction usable and without a statement savepoint, undoing a failed statement if there was one.</summary>
		/// <remarks>The state is cleared first, so that a failure in here is one with nothing to recover to.</remarks>
		/// <param name="release">Whether to leave nothing of this class's own on the server, neither the savepoint nor an open cursor.</param>
		private void EndStatementSavepoint(bool release)
		{
			StatementSavepointState state = _statementSavepointState;
			_statementSavepointState = StatementSavepointState.None;
			string statement = String.Empty;
			if (state == StatementSavepointState.Aborted)
			{
				statement = String.Format("rollback to savepoint {0};", StatementSavepoint);
				_isServerCursorOpen = false;
			}
			if (release)
			{
				statement += CloseServerCursorStatement();
				_isServerCursorOpen = false;
				if (state != StatementSavepointState.None)
					statement += String.Format("release savepoint {0};", StatementSavepoint);
			}
			if (statement != String.Empty)
				ExecuteDirect(statement);
		}

		/// <remarks>
		/// The statement savepoint is released because the new one would be nested in it and nothing would release it after that, so a loop of
		/// inner transactions would leave the server one savepoint deeper each time round. A cursor left open is closed for the same reason a
		/// rollback can forget one: every cursor is then later than every savepoint a caller has set, and goes with whichever is rolled back to.
		/// </remarks>
		protected override void InternalSetSavepoint(string name)
		{
			EndStatementSavepoint(true);
			base.InternalSetSavepoint(name);
		}

		/// <remarks>Releasing a savepoint releases every later one, and the statement savepoint is always later.</remarks>
		protected override void InternalReleaseSavepoint(string name)
		{
			EndStatementSavepoint(false);
			base.InternalReleaseSavepoint(name);
		}

		protected override void InternalRollbackToSavepoint(string name)
		{
			_statementSavepointState = StatementSavepointState.None;
			_isServerCursorOpen = false;
			base.InternalRollbackToSavepoint(name);
		}

		protected override void InternalCommitTransaction()
		{
			EndStatementSavepoint(false);
			_isServerCursorOpen = false;
			base.InternalCommitTransaction();
		}

		protected override void InternalRollbackTransaction()
		{
			_statementSavepointState = StatementSavepointState.None;
			_isServerCursorOpen = false;
			base.InternalRollbackTransaction();
		}

		/// <summary>Whether the server refused the statement, which aborts the transaction, rather than the driver refusing to send it.</summary>
		/// <remarks>
		/// A timeout is the server's too: the driver has it cancel the statement and reports its own exception in place of the
		/// server's (measured on Npgsql 10.0.4). A lost connection is not asked about here, because
		/// <see cref="SQLConnection.WrapException"/> finds that out first.
		/// </remarks>
		private static bool IsServerError(Exception exception)
		{
			return (exception is PostgresException) || ((exception is NpgsqlException) && (exception.InnerException is TimeoutException));
		}

		/// <summary>
		/// An error the server reported costs the transaction, unless a statement savepoint is there to roll back to
		/// (<see cref="RunStatement"/>) and the error is one that retrying the statement could get past.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Any server error rather than a table of SQLSTATE classes, which is the shape <c>MSSQLConnection</c> uses to read an error
		/// code, because PostgreSQL aborts the transaction on any of them. Class 40, a serialization failure or a deadlock, is the one
		/// exception to recovery: the server asks for the whole transaction to be run again, and running on from a savepoint would meet
		/// the same conflict.
		/// </para>
		/// <para>
		/// A failure from the driver or from this class - an unknown SQL data type, a cast - has aborted nothing.
		/// </para>
		/// <para>
		/// The driver's exception stays the inner exception of the <see cref="ConnectionException"/> the base class wraps it in, and that
		/// is where an application finds the SQLSTATE.
		/// </para>
		/// </remarks>
		protected override bool IsTransactionFailure(Exception exception)
		{
			// NOTE: a constraint violation (SQLSTATE class 23, and 22001) has no user-severity mapping here, where the SQL Server sibling has
			// one. feat-pgsql-constraint-violations-are-user-errors owns adding it. The mapping was written and measured 2026-12-08, and its
			// cost is that an error other than a ConnectionException loses the rendered statement that the catalog store reports
			// (SQLStoreConnection.ExecuteWriteStatement).
			if (!IsServerError(exception))
				return false;

			PostgresException serverException = exception as PostgresException;
			bool mustRetryTransaction = (serverException != null) && serverException.SqlState.StartsWith("40", StringComparison.Ordinal);
			if ((_statementSavepointState == StatementSavepointState.None) || mustRetryTransaction)
			{
				_statementSavepointState = StatementSavepointState.None;
				return true;
			}

			_statementSavepointState = StatementSavepointState.Aborted;
			return false;
		}
	}
}

