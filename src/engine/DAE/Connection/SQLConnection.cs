/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

using Alphora.Dataphor;

namespace Alphora.Dataphor.DAE.Connection
{
	// Provides the behavior template for a connection to an SQL-based DBMS
	public abstract class SQLConnection : Disposable
	{
		protected abstract SQLCommand InternalCreateCommand();
		public SQLCommand CreateCommand(bool isCursor)
		{
			SQLCommand command = InternalCreateCommand();
			if (_defaultCommandTimeout >= 0)
				command.CommandTimeout = _defaultCommandTimeout;
			if (isCursor)
				command.UseParameters = _defaultUseParametersForCursors;
			command.ShouldNormalizeWhitespace = _defaultShouldNormalizeWhitespace;
			return command;
		}
		
		protected bool _supportsMARS;
		public bool SupportsMARS { get { return _supportsMARS; } }

		private SQLConnectionState _state;
		public SQLConnectionState State { get { return _state; } }
		protected void SetState(SQLConnectionState state)
		{
			_state = state;
		}
		
		private List<SQLCommand> _activeCommands = new List<SQLCommand>();
		private SQLCommand _activeCommand;
		public SQLCommand ActiveCommand { get { return _activeCommand; } }
		internal void SetActiveCommand(SQLCommand command)
		{
			if ((command != null) && (_activeCommand != null) && !_supportsMARS)
				throw new ConnectionException(ConnectionException.Codes.ConnectionBusy);
			if ((_activeCommand != null) && _activeCommands.Contains(_activeCommand))
				_activeCommands.Remove(_activeCommand);
			_activeCommand = command;
			if ((_activeCommand != null) && !_activeCommands.Contains(_activeCommand))
				_activeCommands.Add(_activeCommand);
			if (_activeCommands.Count > 0)
				_state = SQLConnectionState.Executing;
			else
				_state = SQLConnectionState.Idle;
		}
		
		private List<SQLCursor> _activeCursors = new List<SQLCursor>();
		private SQLCursor _activeCursor;
		public SQLCursor ActiveCursor { get { return _activeCursor; } }
		internal void SetActiveCursor(SQLCursor cursor)
		{
			if ((cursor != null) && (_activeCursor != null) && !_supportsMARS)
				throw new ConnectionException(ConnectionException.Codes.ConnectionBusy);
			if ((_activeCursor != null) && _activeCursors.Contains(_activeCursor))
				_activeCursors.Remove(_activeCursor);
			_activeCursor = cursor;
			if ((_activeCursor != null) && !_activeCursors.Contains(_activeCursor))
				_activeCursors.Add(_activeCursor);
			if (_activeCursors.Count > 0)
				_state = SQLConnectionState.Reading;
			else if (_activeCommands.Count > 0)
				_state = SQLConnectionState.Executing;
			else
				_state = SQLConnectionState.Idle;
		}
		
		public void Execute(string statement, SQLParameters parameters)
		{
			CheckConnectionValid();
			using (SQLCommand command = CreateCommand(false))
			{
				command.Statement = statement;
				command.Parameters.AddRange(parameters);
				command.Execute();
			}
		}
		
		public void Execute(string statement)
		{
			Execute(statement, new SQLParameters());
		}
		
		public SQLCursor Open(string statement, SQLParameters parameters, SQLCursorType cursorType, SQLIsolationLevel cursorIsolationLevel, SQLCommandBehavior behavior)
		{
			CheckConnectionValid();
			SQLCommand command = CreateCommand(true);
			try
			{
				command.Statement = statement;
				command.Parameters.AddRange(parameters);
				command.CommandBehavior = behavior;
				return command.Open(cursorType, cursorIsolationLevel);
			}
			catch
			{
				command.Dispose();
				throw;
			}
		}
		
		public SQLCursor Open(string statement)
		{
			return Open(statement, new SQLParameters(), SQLCursorType.Dynamic, SQLIsolationLevel.ReadUncommitted, SQLCommandBehavior.Default);
		}
		
		public void Close(SQLCursor cursor)
		{
			SQLCommand command = cursor.Command;
			try
			{
				cursor.Command.Close(cursor);
			}
			finally
			{
				command.Dispose();
			}
		}

		private bool _inTransaction;
		public bool InTransaction { get { return _inTransaction; } }

		protected void CheckNotInTransaction()
		{
			if (_inTransaction)
				throw new ConnectionException(ConnectionException.Codes.TransactionInProgress);
		}
		
		protected void CheckInTransaction()
		{
			if (!_inTransaction)
				throw new ConnectionException(ConnectionException.Codes.NoTransactionInProgress);
		}
		
		protected abstract void InternalBeginTransaction(SQLIsolationLevel isolationLevel);
		public void BeginTransaction(SQLIsolationLevel isolationLevel)
		{
			CheckConnectionValid();
			CheckNotInTransaction();
			try
			{
				InternalBeginTransaction(isolationLevel);
			}
			catch (Exception exception)
			{							
				WrapException(exception, "begin transaction", false);
			}
			_inTransaction = true;
			_transactionFailure = false;
			_savepointCount = 0;
		}

		protected abstract void InternalCommitTransaction();
		public void CommitTransaction()
		{
			CheckConnectionValid();
			CheckInTransaction();
			try
			{
				CheckNotDoomed();
				InternalCommitTransaction();
			}
			catch (Exception exception)
			{
				WrapException(exception, "commit transaction", false);
			}
			_inTransaction = false;
		}

		protected abstract void InternalRollbackTransaction();
		public void RollbackTransaction()
		{
			CheckConnectionValid();
			CheckInTransaction();
			try
			{
				InternalRollbackTransaction();
			}
			catch (Exception exception)
			{
				WrapException(exception, "rollback transaction", false);
			}
			_inTransaction = false;
		}

		/// <remarks>
		/// A target system may answer the commit of a transaction it has already discarded without an error, so asking it to is not a
		/// way to find out.
		/// </remarks>
		private void CheckNotDoomed()
		{
			if (TransactionFailure)
				throw new ConnectionException(ConnectionException.Codes.TransactionDoomed);
		}

		/// <summary>Whether the target system has discarded the transaction in progress, and would run a statement sent now outside it.</summary>
		/// <remarks>
		/// Narrower than <see cref="TransactionFailure"/>, and asked of the client library each time. A target system that aborts a
		/// transaction and refuses what follows, as PostgreSQL does, has not discarded it, and a savepoint may still give it back usable.
		/// False unless the connection class can tell.
		/// </remarks>
		protected virtual bool IsTransactionDiscarded { get { return false; } }

		/// <summary>Refuses a statement that would run outside the transaction it was meant for, and be kept by itself.</summary>
		/// <remarks>
		/// For a loss nobody above has noticed. It is also all that stands between one and the SQL Server catalog store, which has no
		/// device session above it to ask.
		/// </remarks>
		internal void CheckTransactionNotDiscarded()
		{
			if (InTransaction && IsTransactionDiscarded)
				throw new ConnectionException(ConnectionException.Codes.TransactionDoomed);
		}

		/// <summary>Whether part of the transaction in progress can be undone, by rolling back to a savepoint set in it.</summary>
		/// <remarks>False unless the connection class says otherwise, so a class that knows nothing of savepoints is never asked for one.</remarks>
		public virtual bool SupportsSavepoints { get { return false; } }

		private int _savepointCount;
		/// <summary>The number of savepoints set in the transaction in progress and neither released nor rolled back to since.</summary>
		public int SavepointCount { get { return _savepointCount; } }

		/// <summary>
		/// Whether a statement the target system refuses in a transaction should undo only itself, on a target system that would
		/// otherwise abort the transaction. Ignored by a connection class whose target system does that anyway, or cannot.
		/// </summary>
		public bool UseStatementSavepoints { get; set; }

		private static string SavepointName(int savepointNumber)
		{
			return "DAESavepoint" + savepointNumber.ToString();
		}

		protected virtual void InternalSetSavepoint(string name)
		{
			throw new NotSupportedException();
		}

		/// <summary>Sets a savepoint, inside the last one set if there is one.</summary>
		public void SetSavepoint()
		{
			CheckConnectionValid();
			CheckInTransaction();
			try
			{
				CheckNotDoomed();
				InternalSetSavepoint(SavepointName(_savepointCount + 1));
			}
			catch (Exception exception)
			{
				WrapException(exception, "set savepoint", true);
			}
			_savepointCount++;
		}

		protected virtual void InternalReleaseSavepoint(string name)
		{
			throw new NotSupportedException();
		}

		/// <summary>Forgets the last savepoint set and keeps the work done since.</summary>
		public void ReleaseSavepoint()
		{
			CheckConnectionValid();
			CheckInTransaction();
			try
			{
				CheckNotDoomed();
				InternalReleaseSavepoint(SavepointName(_savepointCount));
			}
			catch (Exception exception)
			{
				WrapException(exception, "release savepoint", true);
			}
			_savepointCount--;
		}

		/// <summary>Undoes the work done since the named savepoint, and removes it.</summary>
		protected virtual void InternalRollbackToSavepoint(string name)
		{
			throw new NotSupportedException();
		}

		/// <summary>Undoes the work done since the last savepoint set, and forgets it.</summary>
		/// <remarks>
		/// Tried even when the transaction is thought to have failed: a target system that aborts a transaction rather than discarding
		/// it gives it back usable here. One that fails has undone nothing, so the transaction can no longer be committed.
		/// </remarks>
		public void RollbackToSavepoint()
		{
			CheckConnectionValid();
			CheckInTransaction();
			try
			{
				InternalRollbackToSavepoint(SavepointName(_savepointCount));
			}
			catch (Exception exception)
			{
				_transactionFailure = true;
				WrapException(exception, "rollback to savepoint", true);
			}
			_savepointCount--;
			_transactionFailure = false;
		}

		public const int DefaultDefaultCommandTimeout = -1;
		private int _defaultCommandTimeout = DefaultDefaultCommandTimeout;
		/// <summary>The amount of time to wait before timing out when waiting for a command to execute, expressed in seconds.</summary>
		/// <remarks>The default value for this property is 30 seconds. A value of 0 indicates an infinite timeout.</remarks>
		public int DefaultCommandTimeout
		{
			get { return _defaultCommandTimeout; }
			set { _defaultCommandTimeout = value; }
		}
		
		private bool _defaultUseParametersForCursors = true;
		public bool DefaultUseParametersForCursors
		{
			get { return _defaultUseParametersForCursors; }
			set { _defaultUseParametersForCursors = value; }
		}
		
		private bool _defaultShouldNormalizeWhitespace = true;
		public bool DefaultShouldNormalizeWhitespace
		{
			get { return _defaultShouldNormalizeWhitespace; }
			set { _defaultShouldNormalizeWhitespace = value; }
		}

		protected virtual Exception InternalWrapException(Exception exception, string statement)
		{
			return new ConnectionException(ConnectionException.Codes.SQLException, ErrorSeverity.Application, exception, statement);
		}

		public void WrapException(Exception exception, string statement, bool mustThrow)
		{
            if (!IsConnectionValid())
			{
				if (InTransaction)
					_transactionFailure = true;
				
				_state = SQLConnectionState.Closed;
			}
			else
			{
				if (InTransaction && IsTransactionFailure(exception))
					_transactionFailure = true;
			}
			
			Exception localException = InternalWrapException(exception, statement);
			if (localException != null)
				throw localException;
				
			if (mustThrow)
				ExceptionDispatchInfo.Throw(exception);
		}

		/// <summary>Indicates whether the given exception indicates a transaction failure such as a deadlock or rollback on the target system.</summary>		
		protected virtual bool IsTransactionFailure(Exception exception)
		{
			return false;
		}
		
		/// <summary>Indicates whether or not this connection is still valid.</summary>		
		public abstract bool IsConnectionValid();
		
		public void CheckConnectionValid()
		{
			if (!IsConnectionValid())
			{
				if (InTransaction)
					_transactionFailure = true;
				
				_state = SQLConnectionState.Closed;
				
				throw new ConnectionException(ConnectionException.Codes.ConnectionClosed);
			}
		}

		protected bool _transactionFailure;		
		/// <summary>Indicates that the currently active transaction has been rolled back by the target system due to a deadlock, or connection failure.</summary>
		public bool TransactionFailure { get { return _transactionFailure || (InTransaction && IsTransactionDiscarded); } }
		
/*
		public void CleanupConnectionState(bool AShouldThrow)
		{
			if (!IsConnectionValid())
			{
				try
				{
					try
					{
						switch (FState)
						{
							case SQLConnectionState.Executing :
								ActiveCommand.Dispose();
							break;
							
							case SQLConnectionState.Reading :
								Close(ActiveCursor);
							break;
						}
					}
					finally
					{
						try
						{
							if (InTransaction)
								RollbackTransaction();
						}
						finally
						{
							SetState(SQLConnectionState.Closed);
						}
					}
				}
				catch
				{
					if (AShouldThrow)
						throw;
				}
			}
		}
*/
	}
}

