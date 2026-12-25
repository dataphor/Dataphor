/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Data;
using Microsoft.Data.SqlClient;
using System.Data.Common;

/*
	MSSQLConnection - implements client or server-side SQL Server cursors

		SQL Server Server-Side Cursor API Notes:
			-When using forward-only, beware of implicit conversion to "static" cursors (though never in MSSQL2005).  These cursors entail a copy of the data to a tempdb table.
			 (See "Implicit Cursor Conversions" in the SQL Server 2000 docs: 
			  mk:@MSITStore:C:\Program%20Files\Microsoft%20SQL%20Server\80\Tools\Books\acdata.chm::/ac_8_con_07_66sz.htm)
			-SQL Server Server Side Cursor API Documentation:
			 http://jtds.sourceforge.net/apiCursors.html#_sp_cursoropen
			-The "declare cursor" TSQL system lacks several things provided by the unsupported sp_cursor api; Specifically: 
				parameterization, auto-open, auto-fetch, and fetch next of more than one row.
			 Additionally, the declare cursor API requires that "globally named" cursors be given a unique name (rather than
			  providing a mechanism for getting a handle from the server.
			-An attempt to simulate ADO recordsets using "declare cursor" server side cursors:
			 http://www.codeproject.com/vb/net/SimulatingRecordsets.asp
			-Some in-depth detail about the SQL Server 7 query processor:
			 http://msdn.microsoft.com/library/default.asp?url=/library/en-us/dnsql7/html/sqlquerproc.asp
			-sp_cursorXXX function notes (assuming auto-fetch and auto-close):
				-If the set contains fewer rows that are requested to fetch, the result of open or fetch is 16 and the cursor is closed
				-If the set contains exactly the number requested to fetch, the result is 0 and the cursor remains open; the subsequent fetch will result in 0 rows.
*/

namespace Alphora.Dataphor.DAE.Connection
{
	public class MSSQLConnection : DotNetConnection
	{
		public MSSQLConnection(string connectionString) : base(connectionString) 
		{ 
			DbConnectionStringBuilder builder = new DbConnectionStringBuilder();
			builder.ConnectionString = connectionString;
			if (builder.ContainsKey("MultipleActiveResultSets"))
			{
				_supportsMARS = "True" == ((string)builder["MultipleActiveResultSets"]);
			}
		}

		protected override IDbConnection CreateDbConnection(string connectionString)
		{
			SqlConnection connection = new SqlConnection(connectionString);
			//connection.InfoMessage += Connection_InfoMessage;
			return connection;
		}

		//private void Connection_InfoMessage(object sender, SqlInfoMessageEventArgs e)
		//{
		//	foreach (SqlError error in e.Errors)
		//	{
		//		if (IsTransactionFailure(error.Number))
		//		{
		//			_transactionFailure = true;
		//		}
		//	}
		//}

		//protected override void Dispose(bool disposing)
		//{
		//	if (_connection != null)
		//	{
		//		((SqlConnection)_connection).InfoMessage -= Connection_InfoMessage;
		//	}

		//	base.Dispose(disposing);
		//}

		protected override SQLCommand InternalCreateCommand()
		{
			return new MSSQLCommand(this, CreateDbCommand());
		}

		/// <summary>The name of the client's own flag for a transaction the server has doomed; see the comment under Exception Wrapping below for why it has to be asked.</summary>
		private const string IsZombiedPropertyName = "IsZombied";

		/// <summary>
		/// SqlTransaction.IsZombied, which no release of either SQL Server client has ever made public, so reflection is the
		/// only way to read it. Looked up once here rather than per call, and checked rather than dereferenced: a client release
		/// that renames or drops the member must fail with a message naming what it looked for, not with a NullReferenceException
		/// on every commit and rollback. Present as an internal instance Boolean property on Microsoft.Data.SqlClient 7.1.2,
		/// verified by reflection over the pinned package (device-mssql-port); the documented fallback, had it been absent, is
		/// that a zombied transaction reports a null Connection.
		/// NOTE: CI reaches this only while the runner image still has SQL Server Express LocalDB. test-device-live put a
		/// step in .github/workflows/build.yml that starts it and sets DATAPHOR_TEST_MSSQL, but deliberately lets the job
		/// stay green if the image has dropped it - and then nothing CI runs commits or rolls back through this class, so a
		/// client upgrade that drops the member would build and pass and the throw below would first be seen on a
		/// developer's live run. The cases that reach it are MSSQLStoreContractTests and, since test-device-live, the live
		/// device passes; all are skipped where the variable is unset.
		/// </summary>
		private static readonly PropertyInfo _isZombiedProperty =
			typeof(SqlTransaction).GetProperty(IsZombiedPropertyName, BindingFlags.Instance | BindingFlags.NonPublic);

		/// <summary>Whether <see cref="IsZombied"/> can answer for the given transaction at all, rather than raising because it cannot read the flag.</summary>
		/// <remarks>
		/// Asked separately because one caller cannot afford the raise: IsTransactionFailure runs inside a catch block, so an
		/// exception thrown from there replaces the failure the caller was reporting. The two questions must stay one
		/// expression, or a caller that checks this and a check inside IsZombied could disagree.
		/// </remarks>
		private static bool CanReadIsZombied(IDbTransaction transaction)
		{
			return (_isZombiedProperty != null) && (transaction is SqlTransaction);
		}

		/// <remarks>
		/// The argument is the base class's transaction field, so its static type is IDbTransaction; it is a SqlTransaction
		/// because this connection's CreateDbConnection makes a SqlConnection. Both ways that can stop being true - a missing
		/// member, a transaction from some other client - say so here rather than failing as a null dereference or as
		/// reflection's own "object does not match target type", neither of which names this connection class.
		/// </remarks>
		protected bool IsZombied(IDbTransaction transaction)
		{
			if (!CanReadIsZombied(transaction))
				throw new DataphorException
				(
					ErrorSeverity.System,
					DataphorException.ApplicationError,
					String.Format
					(
						"The SQL Server device cannot tell whether a transaction has been doomed by the server. It reads the non-public instance property {0} of {1}, as supplied by {2}; this transaction is a {3} and that property is {4}.",
						IsZombiedPropertyName,
						typeof(SqlTransaction).FullName,
						typeof(SqlTransaction).Assembly.GetName().Name,
						transaction == null ? "nil" : transaction.GetType().FullName,
						_isZombiedProperty == null ? "not there" : "there"
					)
				);
			return (bool)_isZombiedProperty.GetValue(transaction, null);
		}

		/// <remarks>
		/// <para>
		/// A transaction the server has doomed cannot be committed, and - the point of this arm - must not be reported as
		/// committed. SQL Server discarded the transaction's work when the statement that doomed it failed, and nothing later
		/// in the transaction says so, there being no equivalent of PostgreSQL's "current transaction is aborted, commands
		/// ignored". So skipping the commit silently, which is what this method used to do, told the engine and through it the
		/// application that the work had been kept. That is the shape of the PostgreSQL defect
		/// bug-pgsql-connection-discards-the-error-code: there the connection reported nothing, the engine issued COMMIT on a
		/// doomed transaction, the server turned it into a rollback and answered without an error, and the application was told
		/// it had committed.
		/// </para>
		/// <para>
		/// Raising here is enough to recover: SQLConnection.CommitTransaction routes this through WrapException, which throws
		/// before _inTransaction is cleared, so the engine's own rollback finds InTransaction true, rolls back - a no-op on a
		/// doomed transaction, which is why the arm below leaves its guard in place - and disposes the connection out of the
		/// execute pool.
		/// </para>
		/// <para>
		/// NOTE: this path leaves _transaction holding the completed transaction object, because base.InternalCommitTransaction
		/// - the one site that clears the field - is never reached, and the rollback arm below leaves it the same way. A command
		/// given that object runs outside any transaction, and the server keeps what it did (measured 2026-12-24), which is why
		/// SQLCommand asks CheckTransactionNotDiscarded first. A fresh BeginTransaction on the same connection succeeds and
		/// overwrites the field.
		/// </para>
		/// </remarks>
		protected override void InternalCommitTransaction()
		{
			CheckNotZombied();
			base.InternalCommitTransaction();
		}

		/// <remarks>
		/// The client sets the flag when the error reaches it in ExecuteNonQuery, but for one that reaches it in a reader's Read only
		/// when that reader is disposed (measured 2026-12-24 on Microsoft.Data.SqlClient 7.1.2). So the answer to a failed fetch is
		/// not known until the cursor has been released. Asked in catch blocks, so it answers no where the flag cannot be read.
		/// </remarks>
		protected override bool IsTransactionDiscarded { get { return CanReadIsZombied(_transaction) && IsZombied(_transaction); } }

		private void CheckNotZombied()
		{
			if (IsZombied(_transaction))
				throw new ConnectionException(ConnectionException.Codes.TransactionDoomed);
		}

		/// <remarks>
		/// Asked of this class rather than of the driver: SqlTransaction has savepoints, but as members of its own, and answers false
		/// through DbTransaction (measured on Microsoft.Data.SqlClient 7.1.2).
		/// </remarks>
		public override bool SupportsSavepoints { get { return _transaction is SqlTransaction; } }

		protected override void InternalSetSavepoint(string name)
		{
			CheckNotZombied();
			((SqlTransaction)_transaction).Save(name);
		}

		/// <remarks>SQL Server has no statement for this: a savepoint nobody rolls back to costs nothing and goes with the transaction.</remarks>
		protected override void InternalReleaseSavepoint(string name)
		{
			CheckNotZombied();
		}

		/// <remarks>SQL Server removes the savepoint it rolls back to. It cannot roll back part of a transaction it has doomed.</remarks>
		protected override void InternalRollbackToSavepoint(string name)
		{
			CheckNotZombied();
			((SqlTransaction)_transaction).Rollback(name);
		}

		protected override void InternalRollbackTransaction()
		{
			// If it's zombied, don't do anything, otherwise, rollback. Belt and braces rather than measured necessity: measured
			// 2026-12-12 on SQL Server 2016 LocalDB through Microsoft.Data.SqlClient 7.1.2, Rollback() on a doomed transaction
			// returns without throwing, so on that client and that server this guard changes nothing. It is one client and one
			// server, the guard costs nothing, and removing it would turn a recovery path into a possible error, so it stays.
			if (!IsZombied(_transaction))
			{
				base.InternalRollbackTransaction();
			}
		}

		#region Exception Wrapping

		// There is in general no way to know just based on the error severity whether or not a given error will result in the transaction being rolled back
		// We could make the determination exhaustive in the below list, but that would be fragile.
		// There is apparently some way to know because the underlying transaction indicates it is "Zombied", but according to this blog post:
		// https://blogs.msdn.microsoft.com/sqlserverfaq/2011/05/11/errors-raised-with-severitylevel-16-may-cause-transactions-into-doomed-state/
		// And this documentation article:
		// https://msdn.microsoft.com/en-us/library/ms189797.aspx
		// The only way to know reliably is to test the XACT_STATE() function after the call. We're already chatty enough, so I don't want to do that,
		// and based on the profile, that's not what's happening in the underlying SqlConnection either. Maybe they've cataloged the set and marked it zombied, or 
		// maybe they have some undocumented way of getting that information.
		// I've tried listening to the InfoMessage for 3998 too, which is the message the server is supposed to send back whenever it does this, but it doesn't work, don't know why.
		// So... the solution is to test the IsZombied flag of the transaction prior to a commit or rollback. On a commit, that should produce a failure, on a rollback, it should just ignore it.
		//
		// That much is settled, and the flag is asked at the point of *failure* as well now, in IsTransactionFailure below -
		// because asking it only at the commit is asking it where nothing can be told any more: by then the statement that
		// doomed the transaction has been reported as successful and the application has carried on
		// (bug-a-doomed-sql-server-transaction-goes-unnoticed). The measurement that settles it, taken 2026-12-12 through
		// Microsoft.Data.SqlClient 7.1.2 against SQL Server 2016 LocalDB over ten different statement failures: the client's
		// IsZombied flag was true for exactly the one failure that doomed the transaction and agreed with the server's own
		// XACT_STATE() in every one of the ten, and a doomed transaction's Connection was null in exactly the same case. So
		// the flag answers reliably what the error-number list cannot, and costs no round trip at all - the objection the
		// paragraph above raises against XACT_STATE() does not apply to it.

		/// <remarks>
		/// The error-number list below cannot answer this on its own and no list can, which is why this also asks the client's
		/// own flag for the transaction the failure happened in; the measurement is in the region comment above.
		/// </remarks>
		protected override bool IsTransactionFailure(Exception exception)
		{
			SqlException localException = exception as SqlException;
			if (localException != null)
				foreach (SqlError error in localException.Errors)
					if (IsTransactionFailure(error.Number))
						return true;

			// The guard is required rather than defensive, and both halves of it matter here where they do not at the commit and
			// the rollback: this method runs inside a catch block, so anything it raises replaces the failure the caller was
			// reporting with a complaint of its own. A null _transaction is reachable - SQLConnection.WrapException asks this
			// whenever InTransaction is true, and DotNetConnection.InternalRollbackTransaction clears the field in a finally, so
			// a Rollback() that throws reaches WrapException with the field gone and _inTransaction not yet false - and a client
			// release that renamed or dropped the flag would otherwise put IsZombied's "cannot tell whether a transaction has
			// been doomed" message over every statement failure made inside a transaction, hiding all of them. Answering "not a
			// transaction failure" where the flag cannot be read loses nothing that is not reported elsewhere: the next commit
			// or rollback on the connection reads the same flag where its raise is the primary error, and every transaction ends
			// in one of the two.
			return IsTransactionDiscarded;
		}

		/// <remarks>
		/// <b>Do not add an error number to this list to make a doomed transaction be noticed.</b> Whether a failure dooms the
		/// transaction is not a property of its error number: measured 2026-12-12, 245 (a string that will not convert to int)
		/// dooms it and 220 (a value that overflows a tinyint) does not, and both are severity 16 - and the same conversion
		/// driven through sp_cursoropen came back as 16955 then 16945 and doomed nothing, so the path the statement took decides
		/// it as well as the failure. The numbers below are the ones whose own documented effect is to roll the transaction
		/// back; the doomed case is the caller's business, through the flag.
		/// </remarks>
		protected bool IsTransactionFailure(int errorCode)
		{
			switch (errorCode)
			{
				case 1205:
					return true; // Transaction was deadlocked
				case 1211:
					return true; // Process was chosen as deadlock victim
				case 3928:
					return true; // The marked transaction failed
				case 3998:
					return true; // Uncommittable transaction is detected at the end of the batch. The transaction is rolled back.
				case 8650:
					return true; // Intra-query parallelism caused server command to deadlock
				case 8901:
					return true; // Deadlock detected during DBCC
			}

			return false;
		}

		protected bool IsUserCorrectableError(int errorCode)
		{
			if (errorCode >= 50000)
				return true;

			switch (errorCode)
			{
				case 3621:
					return true; // The statement has been terminated.
				case 2601:
					return true; // Cannot insert duplicate key row...
				case 2627:
					return true; // Violation of %ls constraint...
				case 10055:
					return true; // The data violated the integrity constraint...
				case 10065:
					return true; // The data violated the integrity constraint...
				case 11011:
					return true; // The data violated the integrity constraint...
				case 11012:
					return true; // The data violated the schema...
				case 11040:
					return true; // Deleting the row violated...
				case 547:
					return true; // %ls statement conflicted with...
				case 8152:
					return true; // String or binary data would be truncated.
				default:
					return false;
			}
		}

		protected override Exception InternalWrapException(Exception exception, string statement)
		{
			ErrorSeverity severity = GetExceptionSeverity(exception);
			if (severity == ErrorSeverity.User)
				return new DataphorException(ErrorSeverity.User, DataphorException.ApplicationError, exception.Message);
			return base.InternalWrapException(exception, statement);
		}

		private ErrorSeverity GetExceptionSeverity(Exception exception)
		{
			// If the error code indicates an integrity constraint violation or other user-correctable message, severity is user, otherwise, severity is application
			SqlException localException = exception as SqlException;
			if (localException != null)
			{
				foreach (SqlError error in localException.Errors)
					if (!IsUserCorrectableError(error.Number))
						return ErrorSeverity.Application;
				return ErrorSeverity.User;
			}
			return ErrorSeverity.Application;
		}
		
		#endregion
	}
	
}

/*
	Server side cursor test case:

		use pubs

		declare @HC int
		declare @retval int
		declare @SO int
		set @SO = 24592
		declare @CO int
		set @CO = 8193
		declare @RC int
		set @RC = 4	-- adjust this
		exec @retval = sp_cursoropen @HC out, N'select * from discounts', @SO out, @CO out, @RC out
		select @retval Result, @RC TheRowCount, @HC Handle

		if @retval = 0
		begin
			exec @retval = sp_cursorfetch @HC, 2, 0, @RC
			select @retval Result, @RC TheRowCount

			if @retval = 0
				exec sp_cursorclose @HC
		end

*/