/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Data;

namespace Alphora.Dataphor.DAE.Connection
{
	public abstract class DotNetCommand : SQLCommand
	{
		public DotNetCommand(DotNetConnection connection, IDbCommand command) : base(connection)
		{
			_command = command;
		}
		
		protected override void Dispose(bool disposing)
		{
			try
			{
				UnprepareCommand();
				
				if (_command != null)
				{
					_command.Dispose();
					_command = null;
				}
			}
			finally
			{
				base.Dispose(disposing);	
			}
		}
		
		public new DotNetConnection Connection { get { return (DotNetConnection)base.Connection; } }

		protected IDbCommand _command;
		
		protected void PrepareCommand(bool execute, SQLIsolationLevel isolationLevel)
		{
			_command.CommandText = PrepareStatement(Statement);
			if (CommandTimeout >= 0)
				_command.CommandTimeout = CommandTimeout;
			switch (CommandType)
			{
				case SQLCommandType.Statement : _command.CommandType = System.Data.CommandType.Text; break;
				case SQLCommandType.Table : _command.CommandType = System.Data.CommandType.TableDirect; break;
			}
			if (UseParameters)
				PrepareParameters();
			//FCommand.Prepare();//commented out because the MS Oracle Provider gets an iteration exception when prepared
			// Todo: put back in when MS Oracle can prepare
		}

		protected void UnprepareCommand()
		{
			ClearParameters();
		}
		
		protected override void InternalPrepare()
		{
		}
		
		protected override void InternalUnprepare()
		{
		}

		#region Parameters

		protected abstract void PrepareParameters();

		protected virtual void SetParameters()
		{
			if (UseParameters)
			{
				SQLParameter parameter;
				for (int index = 0; index < _parameterIndexes.Length; index++)
				{
					parameter = Parameters[_parameterIndexes[index]];
					if ((parameter.Direction == SQLDirection.In) || (parameter.Direction == SQLDirection.InOut))
						if (parameter.Value == null)
							ParameterByIndex(index).Value = DBNull.Value;
						else
						{
							// TODO: Better story for the length of string parameters.  This usage prevents the use of prepared commands in general
							IDbDataParameter dataParameter = (IDbDataParameter)ParameterByIndex(index);
							GrowDeclaredSizeToValue(dataParameter, parameter.Value);
							dataParameter.Value = parameter.Value;
						}
				}
			}
		}

		/// <summary>Widens a parameter's declared size to the length of the value it is about to carry, where the value overruns it.</summary>
		/// <remarks>
		/// <para>
		/// This growth is what stands between an over-long value and a silently shortened write: a provider trims a value to the
		/// bound it was given and lets the statement succeed, where an honest bound lets the database refuse it. Nothing above
		/// here caps a value at the width the parameter declares - Storage.Length is a storage hint the device reads, not a D4
		/// constraint - and a value longer than its declaration does reach here in ordinary use: an insert, update or delete
		/// declares the column's own width (GetSQLParameterType(column)), but a parameter of a pushed-down expression - a
		/// restriction, a join, a key lookup - is built from the scalar type with no column to read (SQLDevice.FromScalar), so
		/// it carries that type's default width whatever the column is.
		/// </para>
		/// <para>
		/// The bound is grown rather than cleared so that a value that fits keeps the declaration it had: the plan-cache cost of
		/// a length that varies per value is measured in the NOTE on SQLStoreConnection.NativeToParameter, which is where it
		/// arises. The SQL Server server-side cursor path has a second declaration of its own, which
		/// MSSQLCommand.DescribedLength grows the same way; the two have to agree.
		/// </para>
		/// </remarks>
		/// <param name="dataParameter">The provider's own parameter, whose Size the provider reads as the bound to trim to.</param>
		/// <param name="value">The value the parameter will carry. One with no length of its own - anything but a string or a byte array - leaves the declared size alone.</param>
		private static void GrowDeclaredSizeToValue(IDbDataParameter dataParameter, object value)
		{
			int valueLength;
			if (value is string)
				valueLength = ((string)value).Length;
			else if (value is byte[])
				valueLength = ((byte[])value).Length;
			else
				return;

			if (dataParameter.Size < valueLength)
				dataParameter.Size = valueLength;
		}

		protected virtual void GetParameters()
		{
			if (UseParameters)
			{
				SQLParameter parameter;
				for (int index = 0; index < _parameterIndexes.Length; index++)
				{
					parameter = Parameters[_parameterIndexes[index]];
					if ((parameter.Direction == SQLDirection.InOut) || (parameter.Direction == SQLDirection.Out) || (parameter.Direction == SQLDirection.Result))
					{
						if (ParameterByIndex(index).Value == DBNull.Value)
							parameter.Value = null;
						else
							parameter.Value = ParameterByIndex(index).Value;
					}
				}
			}
		}

		/// <summary> Access parameters by index through this routine to allow descendants to change the semantics. </summary>
		protected virtual IDataParameter ParameterByIndex(int index)
		{
			return (IDataParameter)_command.Parameters[index];
		}

		protected virtual void ClearParameters()
		{
			_command.Parameters.Clear();
		}

		#endregion

		/// <summary>Runs the prepared command. For a descendant that has something to do in the same trip to the server.</summary>
		protected virtual void ExecuteDbCommand()
		{
			_command.ExecuteNonQuery();
		}

		/// <summary>Opens a reader over the prepared command. For a descendant that has something to do in the same trip to the server.</summary>
		protected virtual IDataReader OpenDbCommand(CommandBehavior behavior)
		{
			return _command.ExecuteReader(behavior);
		}

		protected override void InternalExecute()
		{
			PrepareCommand(true, SQLIsolationLevel.Serializable);
			try
			{
				SetParameters();
				ExecuteDbCommand();
				GetParameters();
			}
			finally
			{
				UnprepareCommand();
			}
		}
		
		protected virtual CommandBehavior SQLCommandBehaviorToCommandBehavior(SQLCommandBehavior commandBehavior)
		{
			System.Data.CommandBehavior behavior = System.Data.CommandBehavior.Default | System.Data.CommandBehavior.SingleResult;
			
			if ((commandBehavior & SQLCommandBehavior.KeyInfo) != 0)
				behavior |= System.Data.CommandBehavior.KeyInfo;
				
			if ((commandBehavior & SQLCommandBehavior.SchemaOnly) != 0)
				behavior |= System.Data.CommandBehavior.SchemaOnly;
				
			return behavior;
		}
		
		protected override SQLCursor InternalOpen(SQLCursorType cursorType, SQLIsolationLevel isolationLevel)
		{
			PrepareCommand(false, isolationLevel);
			SetParameters();
			IDataReader cursor = OpenDbCommand(SQLCommandBehaviorToCommandBehavior(CommandBehavior));
			GetParameters();
			return new DotNetCursor(this, cursor);
		}
		
		protected override void InternalClose()
		{
			if (_command != null)
				UnprepareCommand();
		}
		
		public void Cancel()
		{
			if ((_command != null) && (Connection != null) && Connection.IsConnectionValid())
				_command.Cancel();
		}
	}
}
