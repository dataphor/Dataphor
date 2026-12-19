/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.IO;
using System.Collections;
using System.Collections.Specialized;

using Alphora.Dataphor.BOP;
using Alphora.Dataphor.DAE.Schema;
using Alphora.Dataphor.DAE.Streams;
using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Compiling;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Runtime.Instructions;
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Device.Memory;
using Schema = Alphora.Dataphor.DAE.Schema;
using Alphora.Dataphor.Windows;

namespace Alphora.Dataphor.DAE.Device.Simple
{
	public class SaveTableNode : InstructionNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			SimpleDevice device = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[0], true) as SimpleDevice;
			if (device == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.SimpleDeviceExpected);
			Schema.TableVar tableVar = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[1], true) as Schema.TableVar;
			if (tableVar == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.TableVarExpected);
			device.SaveTable(program.ServerProcess, tableVar);
			return null;
		}
	}
	
	public class LoadTableNode : InstructionNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			SimpleDevice device = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[0], true) as SimpleDevice;
			if (device == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.SimpleDeviceExpected);
			Schema.TableVar tableVar = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[1], true) as Schema.TableVar;
			if (tableVar == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.TableVarExpected);
			device.LoadTable(program.ServerProcess, tableVar);
			return null;
		}
	}
	
	public class TruncateTableNode : InstructionNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			SimpleDevice device = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[0], true) as SimpleDevice;
			if (device == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.SimpleDeviceExpected);
			Schema.TableVar tableVar = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[1], true) as Schema.TableVar;
			if (tableVar == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.TableVarExpected);
			device.TruncateTable(program.ServerProcess, tableVar);
			return null;
		}
	}
	
	public class BeginUpdateNode : InstructionNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			SimpleDevice device = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[0], true) as SimpleDevice;
			if (device == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.SimpleDeviceExpected);
			Schema.TableVar tableVar = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[1], true) as Schema.TableVar;
			if (tableVar == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.TableVarExpected);
			device.BeginUpdate(program.ServerProcess, tableVar);
			return null;
		}
	}
	
	public class EndUpdateNode : InstructionNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			SimpleDevice device = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[0], true) as SimpleDevice;
			if (device == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.SimpleDeviceExpected);
			Schema.TableVar tableVar = Compiler.ResolveCatalogIdentifier(program.Plan, (string)arguments[1], true) as Schema.TableVar;
			if (tableVar == null)
				throw new SimpleDeviceException(SimpleDeviceException.Codes.TableVarExpected);
			device.EndUpdate(program.ServerProcess, tableVar);
			return null;
		}
	}
	
	public class SimpleDevice : MemoryDevice
	{
		public const string DataDirectoryName = "Data";
	
		public SimpleDevice(int iD, string name) : base(iD, name)
		{
		}
		
		protected override void InternalStart(ServerProcess process)
		{
			if (String.IsNullOrEmpty(_directoryName))
				_directoryName = DataDirectoryName;
			if (!Path.IsPathRooted(_directoryName))
				_directoryName = Path.Combine(((Server.Server)process.ServerSession.Server).InstanceDirectory, _directoryName);
			if (!Directory.Exists(_directoryName))
				Directory.CreateDirectory(_directoryName);
			
			base.InternalStart(process);
		}
		
		protected override void InternalStop(ServerProcess process)
		{
			foreach (SimpleDeviceHeader header in _headers.Values)
				if (header.TimeStamp > header.SaveTimeStamp)
					SaveTable(process, header.TableVar);
			base.InternalStop(process);
		}
		
		// Session
		protected override DeviceSession InternalConnect(ServerProcess serverProcess, DeviceSessionInfo deviceSessionInfo)
		{
			return new SimpleDeviceSession(this, serverProcess, deviceSessionInfo);
		}
		
		private SimpleDeviceHeaders _headers = new SimpleDeviceHeaders();
		public SimpleDeviceHeaders Headers { get { return _headers; } }

		private string _directoryName;
		public string DirectoryName
		{
			get { return _directoryName; }
			set 
			{
				CheckNotRunning();
				_directoryName = value;
			}
		}
		
		private bool _autoSave = true;
		public bool AutoSave
		{
			get { return _autoSave; }
			set { _autoSave = value; }
		}
		
		internal string GetTableVarFileName(Schema.TableVar tableVar)
		{
			return Path.Combine(_directoryName, String.Format("{0}.dat", tableVar.Name));
		}
		
		public void SaveTable(ServerProcess process, Schema.TableVar tableVar)
		{
			SimpleDeviceHeader header = _headers[tableVar];
			if ((header.UpdateCount == 0) && (header.TimeStamp > header.SaveTimeStamp))
			{
				Plan plan = new Plan(process);
				try
				{
					plan.PushSecurityContext(new SecurityContext(tableVar.Owner));
					try
					{
						plan.PushGlobalContext();
						try
						{
							Program program = new Program(process);
							program.Code = Compiler.Compile(plan, new IdentifierExpression(tableVar.Name), true).ExtractNode<BaseTableVarNode>();
							program.Start(null);
							try
							{
								ITable table = (ITable)program.Code.Execute(program);
								try
								{
									table.Open();
									Row row = new Row(program.ValueManager, tableVar.DataType.CreateRowType());
									try
									{
										string fileName = GetTableVarFileName(tableVar);
										FileUtility.EnsureWriteable(fileName);
										using (FileStream stream = new FileStream(fileName, FileMode.Create, FileAccess.Write))
										{
											while (table.Next())
											{
												table.Select(row);
												byte[] rowValue = row.AsPhysical;
												StreamUtility.WriteInteger(stream, rowValue.Length);
												stream.Write(rowValue, 0, rowValue.Length);
											}
										}
									}
									finally
									{
										row.Dispose();
									}
								}
								finally
								{
									table.Dispose();
								}
							}
							finally
							{
								program.Stop(null);
							}
						}
						finally
						{
							plan.PopGlobalContext();
						}
					}
					finally
					{
						plan.PopSecurityContext();
					}
				}
				finally
				{
					plan.Dispose();
				}
				header.SaveTimeStamp = header.TimeStamp;
			}
		}
		
		// Matched by name (Schema.Objects), so a table created under a dropped table's name shares the dropped table's mark.
		private Schema.Objects _loadedTables = new Schema.Objects();
		public bool IsLoaded(Schema.TableVar tableVar)
		{
			return _loadedTables.Contains(tableVar);
		}

		/// <summary>Takes off the table's name the mark that its file has been read, so that the next read of the table loads it.</summary>
		internal void ForgetLoaded(Schema.TableVar tableVar)
		{
			lock (_loadedTables)
				_loadedTables.SafeRemove(tableVar.Name);
		}

		public void LoadTable(ServerProcess process, Schema.TableVar tableVar)
		{
			lock (_loadedTables)
			{
				if (!IsLoaded(tableVar))
				{
					_loadedTables.Add(tableVar);
					if (File.Exists(GetTableVarFileName(tableVar)))				   
					{
						using (FileStream stream = new FileStream(GetTableVarFileName(tableVar), FileMode.Open, FileAccess.Read))
						{
							NativeTable nativeTable = Tables[tableVar];
							while (stream.Position < stream.Length)
							{
								int length = StreamUtility.ReadInteger(stream);
								byte[] rowValue = new byte[length];
								stream.Read(rowValue, 0, rowValue.Length);
								IRow row = (IRow)DataValue.FromPhysical(process.ValueManager, nativeTable.RowType, rowValue, 0);
								try
								{
									nativeTable.Insert(process.ValueManager, row);
								}
								finally
								{
									row.Dispose();
								}
							}
						}
					}
				}
			}
		}
		
		public void TruncateTable(ServerProcess process, Schema.TableVar tableVar)
		{
			string tableVarFileName = GetTableVarFileName(tableVar);
			if (File.Exists(tableVarFileName))
				File.Delete(tableVarFileName);
			Tables[tableVar].Truncate(process.ValueManager);
			SimpleDeviceHeader header = _headers[tableVar];
			header.TimeStamp += 1;
			header.SaveTimeStamp = header.TimeStamp;
		}
		
		public void BeginUpdate(ServerProcess process, Schema.TableVar tableVar)
		{
			SimpleDeviceHeader header = _headers[tableVar];
			header.UpdateCount++;
		}
		
		public void EndUpdate(ServerProcess process, Schema.TableVar tableVar)
		{
			SimpleDeviceHeader header = _headers[tableVar];
			if (header.UpdateCount > 0)
			{
				header.UpdateCount--;
				if (header.UpdateCount == 0)
					SaveTable(process, tableVar);
			}
		}
	}
	
	public class SimpleDeviceSession : MemoryDeviceSession
	{		
		protected internal SimpleDeviceSession(SimpleDevice device, ServerProcess serverProcess, DeviceSessionInfo deviceSessionInfo) : base(device, serverProcess, deviceSessionInfo){}
		
		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing);
		}		

		public new SimpleDevice Device { get { return (SimpleDevice)base.Device; } }
		
		protected override object InternalExecute(Program program, PlanNode planNode)
		{
			if ((planNode is BaseTableVarNode) || (planNode is OrderNode))
			{
				Schema.TableVar tableVar = null;
				if (planNode is BaseTableVarNode)
					tableVar = ((BaseTableVarNode)planNode).TableVar;
				else if (planNode is OrderNode)
					tableVar = ((BaseTableVarNode)planNode.Nodes[0]).TableVar;
				if (tableVar != null)
					Device.LoadTable(ServerProcess, tableVar);
			}
			object result = base.InternalExecute(program, planNode);
			if (planNode is CreateTableNode)
			{
				Schema.TableVar tableVar = ((CreateTableNode)planNode).Table;
				if (InProcessRollback)
				{
					// The catalog's undo of a drop. The table's file holds its rows - the only copy of them where the table was
					// never read before the drop, so the storage the memory device kept is none - and the header the drop took
					// says whether the rows in memory are the ones in the file. Deleting the file here, as this did until 4.0,
					// made a rolled-back drop lose the table's rows on disk as well (K67).
					DroppedHeader dropped = TakeDroppedHeader(tableVar);
					if (dropped == null)
						Device.Headers.Add(new SimpleDeviceHeader(tableVar, 0));
					else
						GiveBack(dropped);
				}
				else
				{
					SimpleDeviceHeader header = new SimpleDeviceHeader(tableVar, 0);
					Device.Headers.Add(header);
					if (!ServerProcess.IsLoading() && ((Device.ReconcileMode & ReconcileMode.Command) != 0))
						ClearFileFor(tableVar);
				}
			}
			else if (planNode is DropTableNode)
			{
				Schema.TableVar tableVar = ((DropTableNode)planNode).Table;
				SimpleDeviceHeader header;
				if (DefersDrop(tableVar) && Device.Headers.TryGetValue(tableVar, out header) && (header.TableVar == tableVar))
				{
					if (_droppedHeaders == null)
						_droppedHeaders = new System.Collections.Generic.List<DroppedHeader>();
					_droppedHeaders.Add(new DroppedHeader(header, Device.IsLoaded(tableVar)));
				}
				Device.Headers.Remove(tableVar);
			}
			return result;
		}

		// What this session keeps about each table it dropped while a transaction was open, which the catalog's undo of the drop
		// gives back. Kept for the same span as the storage the memory device keeps (MemoryDeviceSession.ReleaseDroppedTables).
		// The file is named after the table, so a table created under the dropped table's name in the same transaction would
		// read the dropped table's rows from it: that create sets the file aside under another name rather than deleting it,
		// the undo of the drop puts it back, and the release deletes it once the drop is final. The device marks a table as read
		// by name (SimpleDevice.IsLoaded), so a read of the new table marks the dropped one as well; where the dropped table had
		// not been read before the drop, its rows are only in the file, and the undo takes the mark off so that they are loaded.
		private System.Collections.Generic.List<DroppedHeader> _droppedHeaders;

		private sealed class DroppedHeader
		{
			public DroppedHeader(SimpleDeviceHeader header, bool wasLoaded)
			{
				Header = header;
				WasLoaded = wasLoaded;
			}

			public readonly SimpleDeviceHeader Header;

			// Whether the device had read the table's file by the time of the drop, and so holds its rows in the storage the
			// memory device kept.
			public readonly bool WasLoaded;

			// Whether a table created under the same file name has taken the file over, and where the file was set aside: null
			// where there was no file to set aside.
			public bool ClaimedFile;
			public string AsidePath;
		}

		private DroppedHeader TakeDroppedHeader(Schema.TableVar tableVar)
		{
			if (_droppedHeaders != null)
				for (int index = 0; index < _droppedHeaders.Count; index++)
					if (_droppedHeaders[index].Header.TableVar == tableVar)
					{
						DroppedHeader dropped = _droppedHeaders[index];
						_droppedHeaders.RemoveAt(index);
						return dropped;
					}
			return null;
		}

		/// <summary>
		/// Clears the file a table this session is creating will be saved in, so that the new table does not read the rows of an
		/// earlier table of the same name from it.
		/// </summary>
		/// <remarks>
		/// Where the file belongs to a table this session dropped in a transaction that can still be rolled back, it is set aside
		/// for the undo of the drop rather than deleted. The latest such drop is the one: with a drop and a create at one level
		/// and another drop and create of the same name at a nested one, the nested create takes over the file of the table the
		/// outer create made.
		/// </remarks>
		private void ClearFileFor(Schema.TableVar tableVar)
		{
			string fileName = Device.GetTableVarFileName(tableVar);
			DroppedHeader dropped = null;
			if (_droppedHeaders != null)
				for (int index = _droppedHeaders.Count - 1; index >= 0; index--)
					if (!_droppedHeaders[index].ClaimedFile && IsSameFile(Device.GetTableVarFileName(_droppedHeaders[index].Header.TableVar), fileName))
					{
						dropped = _droppedHeaders[index];
						break;
					}

			if (dropped == null)
			{
				if (File.Exists(fileName))
					File.Delete(fileName);
				return;
			}

			// NOTE: a server that stops abruptly before the transaction ends leaves the file under this name: the catalog never
			// recorded the drop, so the dropped table comes back at the next start without its rows, as it did when this deleted
			// the file, and the file stays beside the others unread. If that shows up, restoring the set-aside files at start
			// needs a record of which drop each belongs to.
			if (File.Exists(fileName))
			{
				string asidePath = fileName + "." + Guid.NewGuid().ToString("N") + ".dropped";
				File.Move(fileName, asidePath);
				dropped.AsidePath = asidePath;
			}
			dropped.ClaimedFile = true;
		}

		// Windows file names ignore case, so two table names that differ only in case share a file.
		private static bool IsSameFile(string fileName, string otherFileName)
		{
			return String.Equals(fileName, otherFileName, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>Puts back the header and the file of a table this session dropped, as the catalog's undo of the drop gives the table back.</summary>
		private void GiveBack(DroppedHeader dropped)
		{
			Device.Headers.Add(dropped.Header);
			if (dropped.ClaimedFile)
			{
				// The table created under the name meanwhile may have saved a file of its own there.
				// NOTE: a move refused here - the file held open by another program, say a backup or a virus scanner - fails the
				// catalog's undo of the drop, leaving the file aside. If that shows up, retry the move, or log it and leave the file for
				// an operator, since the rows the memory device kept are given back either way where the table had been read.
				string fileName = Device.GetTableVarFileName(dropped.Header.TableVar);
				if (dropped.AsidePath != null)
					File.Move(dropped.AsidePath, fileName, true);
				else if (File.Exists(fileName))
					File.Delete(fileName);
			}
			if (!dropped.WasLoaded)
				Device.ForgetLoaded(dropped.Header.TableVar);
		}

		/// <summary>
		/// The header of the given table: the device's, or the one this session took aside when it dropped the table, which is
		/// the one the undo of the rows reaches, because that runs before the catalog's undo puts the header back.
		/// </summary>
		private SimpleDeviceHeader HeaderFor(Schema.TableVar tableVar)
		{
			// The kept headers first, matched by reference: the device's are keyed by name, and a table created again under
			// the same name in the same transaction holds that name there.
			if (_droppedHeaders != null)
				foreach (DroppedHeader dropped in _droppedHeaders)
					if (dropped.Header.TableVar == tableVar)
						return dropped.Header;
			return Device.Headers[tableVar];
		}

		protected override void ReleaseDroppedTables()
		{
			base.ReleaseDroppedTables();
			System.Collections.Generic.List<DroppedHeader> droppedHeaders = _droppedHeaders;
			_droppedHeaders = null;
			if (droppedHeaders != null)
				foreach (DroppedHeader dropped in droppedHeaders)
					if (dropped.AsidePath != null)
						DeleteFileSetAside(dropped.AsidePath);
		}

		// Logged rather than thrown: this runs as a transaction begins and as the session closes, and a file left under a name
		// set aside is never read, since the device reads a table's file only by the table's own name.
		private void DeleteFileSetAside(string asidePath)
		{
			try
			{
				File.Delete(asidePath);
			}
			catch (Exception exception) when ((exception is IOException) || (exception is UnauthorizedAccessException))
			{
				ServerProcess.ServerSession.Server.LogError(exception);
			}
		}

		protected override void InternalInsertRow(Program program, Schema.TableVar tableVar, IRow row, BitArray valueFlags)
		{
			base.InternalInsertRow(program, tableVar, row, valueFlags);
			HeaderFor(tableVar).TimeStamp += 1;
		}
		
		protected override void InternalUpdateRow(Program program, Schema.TableVar tableVar, IRow oldRow, IRow newRow, BitArray valueFlags)
		{
			base.InternalUpdateRow(program, tableVar, oldRow, newRow, valueFlags);
			HeaderFor(tableVar).TimeStamp += 1;
		}
		
		protected override void InternalDeleteRow(Program program, Schema.TableVar tableVar, IRow row)
		{
			base.InternalDeleteRow(program, tableVar, row);
			HeaderFor(tableVar).TimeStamp += 1;
		}

		protected override void InternalCommitTransaction()
		{
			base.InternalCommitTransaction();
			if ((Transactions.Count == 1) && Device.AutoSave)
			{
				HybridDictionary tables = new HybridDictionary();
				Exception lastException = null;
				foreach (Operation operation in Transactions.CurrentTransaction().Operations)
				{
					if (!(tables.Contains(operation.TableVar)))
					{
						tables.Add(operation.TableVar, null);
						// A table the transaction dropped has no header and nothing to save; what was logged against it stays in
						// the log until the transaction ends (MemoryDeviceSession.KeepsUndoLogOfDroppedTable).
						if (!Device.Headers.ContainsKey(operation.TableVar))
							continue;
						try
						{
							Device.SaveTable(ServerProcess, operation.TableVar);
						}
						catch (Exception exception)
						{
							lastException = exception;
						}
					}
				}
				if (lastException != null)
					throw lastException;
			}
		}
	}

	public class SimpleDeviceHeader : System.Object
	{
		public SimpleDeviceHeader(Schema.TableVar tableVar, long timeStamp) : base()
		{
			_tableVar = tableVar;
			TimeStamp = timeStamp;
			SaveTimeStamp = timeStamp;
		}
		
		private Schema.TableVar _tableVar;
		public Schema.TableVar TableVar { get { return _tableVar; } }
		
		public long TimeStamp;
		
		public long SaveTimeStamp = Int64.MinValue;

		public int UpdateCount = 0;
	}
	
	public class SimpleDeviceHeaders : HashtableList<Schema.TableVar, SimpleDeviceHeader>
	{		
		public SimpleDeviceHeaders() : base(){}
		
		public override int Add(object tempValue)
		{
			if (tempValue is SimpleDeviceHeader)
				Add((SimpleDeviceHeader)tempValue);
			return IndexOf(tempValue);
		}
		
		public void Add(SimpleDeviceHeader header)
		{
			Add(header.TableVar, header);
		}
	}
}

