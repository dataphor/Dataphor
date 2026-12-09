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
                return new NpgsqlConnection(connectionString);
			}
			catch (Exception exception)
			{
                WrapException(exception, string.Format("connect ({0})", connectionString), true);
				throw;
			}
		}
		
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
		}

		/// <summary>
		/// Any error the <em>server</em> reported leaves the transaction unusable, so every one of them is a transaction
		/// failure here: PostgreSQL puts a transaction into an aborted state after any failed statement, in which every later
		/// statement fails with <c>25P02: current transaction is aborted, commands ignored until end of transaction block</c>
		/// until the transaction ends. There is no SQL Server equivalent.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Why any <see cref="PostgresException"/> and not a table of SQLSTATE classes, which is the shape
		/// <c>MSSQLConnection</c> uses to read an error code: PostgreSQL aborts
		/// the transaction on <em>any</em> error unless a savepoint is in play, and none ever is - the SQL device reflects only
		/// the outermost transaction level at the database, so nothing emits one
		/// (bug-a-nested-transaction-is-not-reflected-at-the-database). A table of the transaction-shaped classes (25 invalid
		/// transaction state, 40 rollback, 08 connection exception) would miss what actually starts the cascade: in the
		/// device-coverage corpus the first server-side failure is 42883, an undefined operator. Measured 2026-12-08 against
		/// PostgreSQL 16.2 through <c>LivePGSQLDeviceTest</c>: without this override that one failure was followed by 59
		/// cascaded case failures, and a commit after such a failure was reported to the application as a success although the
		/// server had kept nothing; with it the corpus reports the 8 real 42883 cases and nothing else.
		/// <see cref="SQLConnection.WrapException"/> asks this only when <see cref="SQLConnection.InTransaction"/>, so this
		/// must not re-check that.
		/// </para>
		/// <para>
		/// Why a <see cref="PostgresException"/> rather than every exception: a <see cref="PostgresException"/> is an error the
		/// server reported. A client-side failure from the driver or from this class - an unknown SQL data type, a cast, a
		/// socket error - has aborted no server transaction, and a dead connection is already handled one layer up, where
		/// <see cref="SQLConnection.WrapException"/> raises the flag whenever <see cref="IsConnectionValid"/> is false, before
		/// it asks this.
		/// </para>
		/// <para>
		/// Why the SQL Server sibling's severity mapping is not mirrored: that class answers a second question from the error
		/// code, <c>IsUserCorrectableError</c>, and returns a <c>DataphorException</c> of severity <c>User</c> for a constraint
		/// violation. The equivalent here (<c>SqlState</c> beginning <c>23</c>, plus <c>22001</c>) was written and measured on
		/// the same date - a duplicate insert did produce a user-severity exception carrying <c>23505: duplicate key value
		/// violates unique constraint</c> - and nothing can see it: the device wraps any transaction failure, which every
		/// server error now is, in <c>DeviceException</c> 114112 of severity <c>Environment</c> (DAE/Schema/Device.cs), and
		/// the engine wraps every statement in an implicit transaction, so the severity an application reads is
		/// <c>Environment</c> either way. It is not free, either: returning something other than a
		/// <see cref="ConnectionException"/> costs the catalog store the rendered statement in
		/// <c>SQLStoreConnection.ExecuteWriteStatement</c>. The one configuration where the mapping would show is a device
		/// defined with <c>UseTransactions = "False"</c>, where no transaction is ever begun - which is where a later ticket
		/// wanting user severity on this device starts.
		/// </para>
		/// <para>
		/// This replaces an <c>InternalWrapException</c> override that wrapped the driver's exception in a bare
		/// <see cref="Exception"/> carrying only its message, so that it would cross a remoting boundary - which threw away
		/// <c>PostgresException.SqlState</c>, the only thing that says what kind of failure it was. The base class's wrapping
		/// keeps the driver's exception as the inner exception of the <see cref="ConnectionException"/>, which is where an
		/// application now finds the SQLSTATE.
		/// </para>
		/// </remarks>
		protected override bool IsTransactionFailure(Exception exception)
		{
			// NOTE: accepted tradeoff - no user-severity mapping for a constraint violation here, where the SQL Server sibling
			// has one. Written and measured 2026-12-08 and nothing could see it, for the reason the third paragraph above gives;
			// revisit if a device is defined with UseTransactions = "False", the one configuration where it would show.
			return exception is PostgresException;
		}
	}
}

