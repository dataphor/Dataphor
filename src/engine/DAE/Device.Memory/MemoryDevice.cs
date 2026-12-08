/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Collections;
	
namespace Alphora.Dataphor.DAE.Device.Memory
{
	using Alphora.Dataphor.DAE.Language;
	using Alphora.Dataphor.DAE.Language.D4;
	using Schema = Alphora.Dataphor.DAE.Schema;
	using Alphora.Dataphor.DAE.Compiling;
	using Alphora.Dataphor.DAE.Server;
	using Alphora.Dataphor.DAE.Streams;
	using Alphora.Dataphor.DAE.Runtime;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using Alphora.Dataphor.DAE.Runtime.Instructions;

	/// <summary> In-memory storage device. </summary>
	public class MemoryDevice : Schema.Device
	{
		public MemoryDevice(int iD, string name) : base(iD, name) 
		{
			IgnoreUnsupported = true;
			RequiresAuthentication = false;
		}
		
		protected override Schema.DeviceSession InternalConnect(ServerProcess serverProcess, Schema.DeviceSessionInfo deviceSessionInfo)
		{
			return new MemoryDeviceSession(this, serverProcess, deviceSessionInfo);
		}
		
		public override Schema.DeviceCapability Capabilities 
		{ 
			get 
			{ 
				return 
					Schema.DeviceCapability.RowLevelInsert | 
					Schema.DeviceCapability.RowLevelUpdate | 
					Schema.DeviceCapability.RowLevelDelete | 
					Schema.DeviceCapability.NonLoggedOperations;
			}
		}
		
		// MaxRowCount
		private int _maxRowCount = -1;
		public int MaxRowCount
		{
			get { return _maxRowCount; }
			set { _maxRowCount = value; }
		}

		protected void PrepareTableNode(Schema.DevicePlan plan, TableNode node)
		{
			node.CursorType = CursorType.Dynamic;
			node.RequestedCursorType = plan.Plan.CursorContext.CursorType;
			node.CursorCapabilities =
				CursorCapability.Navigable |
				CursorCapability.BackwardsNavigable |
				CursorCapability.Bookmarkable |
				CursorCapability.Searchable |
				(plan.Plan.CursorContext.CursorCapabilities & CursorCapability.Updateable);
			node.CursorIsolation = plan.Plan.CursorContext.CursorIsolation;
		}

		protected override DevicePlanNode InternalPrepare(Schema.DevicePlan plan, PlanNode planNode)
		{
			if (planNode is BaseTableVarNode)
			{
				BaseTableVarNode node = (BaseTableVarNode)planNode;
				PrepareTableNode(plan, node);
				node.Order = Compiler.OrderFromKey(plan.Plan, Compiler.FindClusteringKey(plan.Plan, node.TableVar));
				return new DevicePlanNode(node);
			}
			// The ordered scan is offered whatever cursor type the requesting plan asked for. The device knows what it can serve
			// from an index it already maintains; the requested cursor type says what the consumer needs and nothing about what
			// sits in between, and declining a static request only moved the work to the engine's OrderTable, which materializes
			// and sorts every row of the table - once per statement, since every data-modification statement binds its target in
			// a static context. Where a static cursor is really required the engine makes it itself, with Compiler.EmitCopyNode
			// above whatever has already narrowed the row count (InsertNode, UpdateNode, DeleteNode, CursorNode), so "delete T
			// return 1 by { ID }" now copies the one row the quota keeps instead of sorting all of them.
			else if ((planNode is OrderNode) && (planNode.Nodes[0] is BaseTableVarNode))
			{
				OrderNode node = (OrderNode)planNode;
				BaseTableVarNode tableVarNode = (BaseTableVarNode)planNode.Nodes[0];

				if (ChooseAccessPath(plan, node, tableVarNode.TableVar))
				{
					// The node advertises the access path itself, read in the scan's direction, and not the columns the expression
					// named: those are only a prefix of it, and the rest is the order two rows they cannot separate come back in,
					// which is part of the answer. Claiming the named columns alone was half of this defect - the sequence the scan
					// gave was then nobody's statement, and the tie-break it used was a random value no row carried.
					node.Order = new Schema.Order(plan.Plan.GetNextObjectID());
					node.Order.MergeMetaData(node.RequestedOrder.MetaData);
					node.Order.IsInherited = false;
					Schema.OrderColumn orderColumn;
					Schema.OrderColumn newOrderColumn;
					for (int index = 0; index < node.PhysicalOrder.Columns.Count; index++)
					{
						orderColumn = node.PhysicalOrder.Columns[index];
						newOrderColumn = 
							new Schema.OrderColumn
							(
								node.TableVar.Columns[orderColumn.Column], 
								node.ScanDirection == ScanDirection.Forward ? 
									orderColumn.Ascending : 
									!orderColumn.Ascending
							);
						newOrderColumn.Sort = orderColumn.Sort;
						newOrderColumn.IsDefaultSort = orderColumn.IsDefaultSort;
						Error.AssertWarn(newOrderColumn.Sort != null, "Sort is null");
						node.Order.Columns.Add(newOrderColumn);
					}
					if (!node.TableVar.Orders.Contains(node.Order))
						node.TableVar.Orders.Add(node.Order);

					PrepareTableNode(plan, node);
					PrepareTableNode(plan, tableVarNode);
					
					return new DevicePlanNode(node);
				}
			}
			else if (planNode is CreateTableVarBaseNode)
			{
				plan.Plan.CheckRight(GetRight(Schema.RightNames.CreateStore));
				return new DevicePlanNode(planNode);
			}
			else if (planNode is AlterTableNode)
			{
				plan.Plan.CheckRight(GetRight(Schema.RightNames.AlterStore));
				AlterTableNode alterTableNode = (AlterTableNode)planNode;
				if (alterTableNode.AlterTableStatement.CreateColumns.Count > 0)
					throw new RuntimeException(RuntimeException.Codes.UnimplementedCreateCommand, "Columns in a memory device");
				if (alterTableNode.AlterTableStatement.DropColumns.Count > 0)
					throw new RuntimeException(RuntimeException.Codes.UnimplementedDropCommand, "Columns in a memory device");
				return new DevicePlanNode(planNode);
			}
			else if (planNode is DropTableNode)
			{
				plan.Plan.CheckRight(GetRight(Schema.RightNames.DropStore));
				return new DevicePlanNode(planNode);
			}
			plan.IsSupported = false;
			return null;
		}

		/// <summary>
		/// Sets the node's physical order and scan direction to a tree of the given table whose order satisfies the one the node
		/// asks for, and answers whether the table keeps such a tree.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The candidates are the trees NativeTable builds, found the way it builds them: a key that tells any two rows apart is
		/// its own access path, and anything else - a sparse or unenforced key, a declared order - is keyed on its completion.
		/// Both sides go through the one chooser, NativeTable.AccessPathOrder, and that matters: while the device offered a
		/// declared order and the tree for it was keyed on that order followed by a value no row carried, an ordered scan of such
		/// a table came back in a different sequence on every load and could not be searched by key at all.
		/// </para>
		/// <para>
		/// A candidate is taken where the columns the expression named are a leading part of it, forwards or backwards. The rest
		/// of the access path is then the tie-break between rows those columns cannot separate, and the caller advertises the
		/// whole of it rather than the named part, so that what the plan says is what the scan gives. D4 leaves that tie-break
		/// unspecified, so it need not be the one the engine's own sort would use (Compiler.EnsureOrderUnique completes a partial
		/// order with the clustering key ascending, where a backwards scan of this tree gives it descending) - it needs to be
		/// stated and stable, which it now is.
		/// </para>
		/// </remarks>
		private static bool ChooseAccessPath(Schema.DevicePlan plan, OrderNode node, Schema.TableVar tableVar)
		{
			IValueManager manager = plan.Plan.ValueManager;
			// Found at most once, and only where a candidate needs completing: FindClusteringOrder builds its answer afresh and
			// numbers it from the catalog's identifier generator, so a table whose own key is the access path asked for spends
			// nothing on it. Same reason as the reversed-order probe below.
			Schema.Order clusteringOrder = null;

			foreach (Schema.Key key in tableVar.Keys)
			{
				Schema.Order keyOrder = manager.OrderFromKey(key);
				Schema.Order accessPath;
				if (!key.IsSparse && key.Enforced)
					accessPath = keyOrder;
				else
				{
					if (clusteringOrder == null)
						clusteringOrder = manager.FindClusteringOrder(tableVar);
					accessPath = NativeTable.AccessPathOrder(manager, clusteringOrder, keyOrder);
				}

				if (TakeAccessPath(node, accessPath))
					return true;
			}

			foreach (Schema.Order order in tableVar.Orders)
			{
				if (clusteringOrder == null)
					clusteringOrder = manager.FindClusteringOrder(tableVar);
				if (TakeAccessPath(node, NativeTable.AccessPathOrder(manager, clusteringOrder, order)))
					return true;
			}

			return false;
		}

		/// <summary>Takes the given access path for the node, forwards or backwards, where it begins with the order the node asks for.</summary>
		private static bool TakeAccessPath(OrderNode node, Schema.Order accessPath)
		{
			if (accessPath == null)
				return false;

			if (node.RequestedOrder.Equivalent(accessPath))
			{
				node.PhysicalOrder = accessPath;
				node.ScanDirection = ScanDirection.Forward;
				return true;
			}

			// The reversed order is only a probe: Equivalent compares columns, not identifiers, and the copy is discarded
			// either way, so numbering it would spend one of the catalog's identifiers per candidate on every compile.
			// See Schema.Object.UnassignedID.
			if (node.RequestedOrder.Equivalent(new Schema.Order(Schema.Object.UnassignedID, accessPath, true)))
			{
				node.PhysicalOrder = accessPath;
				node.ScanDirection = ScanDirection.Backward;
				return true;
			}

			return false;
		}
		
		protected override void InternalStart(ServerProcess process)
		{
			base.InternalStart(process);
			_tables = new NativeTables();
		}
		
		protected override void InternalStop(ServerProcess process)
		{
			if (_tables != null)
			{
				while (_tables.Count > 0)
				{
					_tables[0].Drop(process.ValueManager);
					_tables.RemoveAt(0);
				}

				_tables = null;
			}
			base.InternalStop(process);
		}
		
		private NativeTables _tables;
		public NativeTables Tables { get { return _tables; } }
	}
	
	#if USEMEMORYDEVICETRANSACTIONS
	public class MemoryDeviceTransaction : Disposable
	{
		public MemoryDeviceTransaction(IsolationLevel AIsolationLevel) : base()
		{
			FIsolationLevel = AIsolationLevel;
		}
		
		protected override void Dispose(bool ADisposing)
		{
			if (FOperations != null)
			{
				foreach (Operation LOperation in FOperations)
					LOperation.Dispose();
				FOperations.Clear();
				FOperations = null;
			}
			
			if (FTransactions != null)
			{
				foreach (MemoryDeviceTransaction LTransaction in FTransactions)
					LTransaction.Dispose();
				FTransactions.Clear();
				FTransactions = null;
			}

			base.Dispose(ADisposing);
		}		

		private Operations FOperations = new Operations();
		public Operations Operations { get { return FOperations; } }
		
		private IsolationLevel FIsolationLevel;
		public IsolationLevel IsolationLevel { get { return FIsolationLevel; } }
		
		private MemoryDeviceTransactions FTransactions;
		public MemoryDeviceTransactions Transactions 
		{ 
			get 
			{ 
				if (FTransactions == null)
					FTransactions = new MemoryDeviceTransactions();
				return FTransactions; 
			} 
		}
	}

	#if USETYPEDLIST
	public class MemoryDeviceTransactions : TypedList
	{
		public MemoryDeviceTransactions() : base(typeof(MemoryDeviceTransaction)){}
		
		public new MemoryDeviceTransaction this[int AIndex]
		{
			get { return (MemoryDeviceTransaction)base[AIndex]; }
			set { base[AIndex] = value; }
		}

	#else
	public class MemoryDeviceTransactions : BaseList<MemoryDeviceTransaction>
	{
	#endif
		public void BeginTransaction(IsolationLevel AIsolationLevel)
		{
			Add(new MemoryDeviceTransaction(AIsolationLevel));
		}
		
		public void EndTransaction(bool ASuccess)
		{
			if ((ASuccess) && (Count > 1))
				this[Count - 2].Transactions.Add(RemoveItemAt(Count - 1));
			else
				((MemoryDeviceTransaction)RemoveItemAt(Count - 1)).Dispose();
		}
		
		public MemoryDeviceTransaction CurrentTransaction()
		{
			return this[Count - 1];
		}
	}
	#endif
	
	public class MemoryDeviceSession : Schema.DeviceSession
	{
		protected internal MemoryDeviceSession
		(
			Schema.Device device, 
			ServerProcess serverProcess, 
			Schema.DeviceSessionInfo deviceSessionInfo
		) : base(device, serverProcess, deviceSessionInfo){}
		
		protected override void Dispose(bool disposing)
		{
			try
			{
				#if USEMEMORYDEVICETRANSACTIONS
				if (FTransactions != null)
				{
					while (FTransactions.Count > 0)
						InternalRollbackTransaction();
					FTransactions = null;
				}
				#endif
			}
			finally
			{
				base.Dispose(disposing);
			}
		}
		
		public new MemoryDevice Device { get { return (MemoryDevice)base.Device; } }
		
		private NativeTables _tables;

		public virtual NativeTables GetTables(Schema.TableVarScope scope) 
		{
			switch (scope)
			{
				case Schema.TableVarScope.Process : return _tables == null ? _tables = new NativeTables() : _tables;
				case Schema.TableVarScope.Session : return ServerProcess.ServerSession.Tables;
				case Schema.TableVarScope.Database :
				default : return Device.Tables;
			}
		}
		
		#if USEMEMORYDEVICETRANSACTIONS
		private MemoryDeviceTransactions FTransactions = new MemoryDeviceTransactions();
		public MemoryDeviceTransactions Transactions { get { return FTransactions; } }
		#endif
		
		// NOTE: accepted tradeoff (owner decision 2026-11-18) — the memory device serializes statements per table (see
		// NativeTable) but locks nothing for a transaction, so at every isolation level an uncommitted transaction's changes
		// are visible to other transactions and can be overwritten by them; rollback is the engine's undo log. Tracked by
		// debt-memory-device-transaction-isolation; revisit when that ticket is taken up.
		protected override void InternalBeginTransaction(IsolationLevel isolationLevel)
		{
			#if USEMEMORYDEVICETRANSACTIONS
			FTransactions.BeginTransaction(AIsolationLevel);
			#endif
		}
		
		protected override void InternalPrepareTransaction() {}

		protected override void InternalCommitTransaction()
		{
			#if USEMEMORYDEVICETRANSACTIONS
			FTransactions.EndTransaction(true);
			#endif
		}
		
		#if USEMEMORYDEVICETRANSACTIONS
		protected void RemoveTransactionReferences(MemoryDeviceTransaction ATransaction, Schema.TableVar ATableVar)
		{
			Operation LOperation;
			for (int LOperationIndex = ATransaction.Operations.Count - 1; LOperationIndex >= 0; LOperationIndex--)
			{
				LOperation = ATransaction.Operations[LOperationIndex];
				if (LOperation.TableVar.Equals(ATableVar))
				{
					ATransaction.Operations.RemoveAt(LOperationIndex);
					LOperation.Dispose();
				}
			}
			
			foreach (MemoryDeviceTransaction LTransaction in ATransaction.Transactions)
				RemoveTransactionReferences(LTransaction, ATableVar);
		}
		
		protected void RemoveTransactionReferences(Schema.TableVar ATableVar)
		{
			foreach (MemoryDeviceTransaction LTransaction in FTransactions)
				RemoveTransactionReferences(LTransaction, ATableVar);
		}
		
		protected void InternalRollbackTransaction(MemoryDeviceTransaction ATransaction)
		{
			Operation LOperation;
			InsertOperation LInsertOperation;
			UpdateOperation LUpdateOperation;
			DeleteOperation LDeleteOperation;
			for (int LIndex = ATransaction.Operations.Count - 1; LIndex >= 0; LIndex--)
			{
				LOperation = ATransaction.Operations[LIndex];

				LInsertOperation = LOperation as InsertOperation;
				if (LInsertOperation != null)
					InsertRow(LInsertOperation.TableVar, LInsertOperation.Row);

				LUpdateOperation = LOperation as UpdateOperation;
				if (LUpdateOperation != null)
					UpdateRow(LUpdateOperation.TableVar, LUpdateOperation.OldRow, LUpdateOperation.NewRow);

				LDeleteOperation = LOperation as DeleteOperation;
				if (LDeleteOperation != null)
					DeleteRow(LDeleteOperation.TableVar, LDeleteOperation.Row);
					
				ATransaction.Operations.RemoveAt(LIndex);
				LOperation.Dispose();
			}
			
			foreach (MemoryDeviceTransaction LTransaction in ATransaction.Transactions)
				InternalRollbackTransaction(LTransaction);
		}
		#endif
		
		protected override void InternalRollbackTransaction()
		{
			#if USEMEMORYDEVICETRANSACTIONS
			InternalRollbackTransaction(FTransactions.CurrentTransaction());
			FTransactions.EndTransaction(false);
			#endif
		}
		
		protected NativeTable EnsureNativeTable(Schema.TableVar tableVar)
		{
			if (!tableVar.IsSessionObject && !tableVar.IsATObject)
				tableVar.Scope = (Schema.TableVarScope)Enum.Parse(typeof(Schema.TableVarScope), MetaData.GetTag(tableVar.MetaData, "Storage.Scope", "Database"), false);

			NativeTables tables = GetTables(tableVar.Scope);
			lock (tables)
			{
				int index = tables.IndexOf(tableVar);
				if (index < 0)
					index = tables.Add(new NativeTable(ServerProcess.ValueManager, tableVar));
				return tables[index];
			}
		}

		protected override object InternalExecute(Program program, PlanNode planNode)
		{
			if (planNode is BaseTableVarNode)
			{
				MemoryScan scan = new MemoryScan(program, this, (BaseTableVarNode)planNode);
				try
				{
					scan.NativeTable = EnsureNativeTable(((BaseTableVarNode)planNode).TableVar);
					scan.Key = scan.NativeTable.ClusteredIndex.Key;
					scan.Open();
					return scan;
				}
				catch
				{
					scan.Dispose();
					throw;
				}
			}
			else if (planNode is OrderNode)
			{
				MemoryScan scan = new MemoryScan(program, this, (BaseTableVarNode)planNode.Nodes[0]);
				try
				{
					scan.NativeTable = EnsureNativeTable(((BaseTableVarNode)planNode.Nodes[0]).TableVar);
					scan.Key = ((OrderNode)planNode).PhysicalOrder;
					scan.Direction = ((OrderNode)planNode).ScanDirection;
					scan.Node.Order = ((OrderNode)planNode).Order;
					// The plan has claimed an order, and a consumer may search the scan by a row of it. Every column of the tree
					// that scan reads therefore has to be a column the table carries: a search key is built by copying from a
					// row (Scan.EnsureKeyRow), so a key column with nothing to copy from leaves FindKey looking for a value no
					// row has. That is what the random identifier these trees were keyed on until 4.0 did, on every lookup, and
					// nothing said so. IndexFor already answers the other half - the tree it returns is one whose key begins
					// with the order advertised here. See NativeTable.AccessPathOrder.
					AssertAddressableFromARow(scan);
					scan.Open();
					return scan;
				}
				catch
				{
					scan.Dispose();
					throw;
				}
			}
			else if (planNode is CreateTableVarBaseNode)
			{
				EnsureNativeTable(((CreateTableVarBaseNode)planNode).GetTableVar());
				return null;
			}
			else if (planNode is AlterTableNode)
			{
				// TODO: Memory device alter table support
				return null;
			}
			else if (planNode is DropTableNode)
			{
				Schema.TableVar tableVar = ((DropTableNode)planNode).Table;
				NativeTables tables = GetTables(tableVar.Scope);
				lock (tables)
				{
					int tableIndex = tables.IndexOf(tableVar);
					if (tableIndex >= 0)
					{
						NativeTable nativeTable = tables[tableIndex];
						#if USEMEMORYDEVICETRANSACTIONS
						RemoveTransactionReferences(nativeTable.TableVar);
						#endif
						nativeTable.Drop(program.ValueManager);
						tables.RemoveAt(tableIndex);
					}
				}
				return null;
			}
			else
				throw new DeviceException(DeviceException.Codes.InvalidExecuteRequest, Device.Name, planNode.ToString());
		}

		/// <summary>
		/// Fails where a column of the tree a scan is about to read is no column of its table, which would leave a search key
		/// built from a row looking for a value no row has.
		/// </summary>
		/// <remarks>
		/// The whole call is compiled out of a release build, which is why the walk it does costs a release scan nothing. It
		/// fails rather than warns because the invariant holds by construction - every tree of a memory table is keyed on
		/// columns of that table, see NativeTable.AccessPathOrder - so a violation is a defect in the chooser and not a
		/// condition to carry on through: carrying on gives a wrong sequence and a FindKey that never finds, with nothing said.
		/// </remarks>
		[System.Diagnostics.Conditional("DEBUG")]
		private static void AssertAddressableFromARow(MemoryScan scan)
		{
			Schema.Columns tableColumns = scan.NativeTable.RowType.Columns;
			foreach (Schema.Column column in scan.NativeTable.IndexFor(scan.Key).KeyRowType.Columns)
				if (!tableColumns.ContainsName(column.Name))
					Error.Fail
					(
						"The tree chosen for an ordered scan of \"{0}\" is keyed on \"{1}\", which the table does not carry.",
						scan.NativeTable.TableVar.DisplayName,
						column.Name
					);
		}
		
		protected override void InternalInsertRow(Program program, Schema.TableVar table, IRow row, BitArray valueFlags)
		{
			NativeTable localTable = GetTables(table.Scope)[table];
			
			if ((Device.MaxRowCount >= 0) && (localTable.RowCount >= Device.MaxRowCount) && (!InTransaction || !ServerProcess.CurrentTransaction.InRollback))
				throw new DeviceException(DeviceException.Codes.MaxRowCountExceeded, Device.MaxRowCount.ToString(), table.DisplayName, Device.DisplayName);

			localTable.Insert(ServerProcess.ValueManager, row);

			#if USEMEMORYDEVICETRANSACTIONS
			if (InTransaction && !ServerProcess.NonLogged && !ServerProcess.CurrentTransaction.InRollback)
				Transactions.CurrentTransaction().Operations.Add(new DeleteOperation(ATable, (IRow)ARow.Copy()));
			#endif
		}
		
		protected override void InternalUpdateRow(Program program, Schema.TableVar table, IRow oldRow, IRow newRow, BitArray valueFlags)
		{
			GetTables(table.Scope)[table].Update(ServerProcess.ValueManager, oldRow, newRow);
			#if USEMEMORYDEVICETRANSACTIONS
			if (InTransaction && !ServerProcess.NonLogged && !ServerProcess.CurrentTransaction.InRollback)
				Transactions.CurrentTransaction().Operations.Add(new UpdateOperation(ATable, (IRow)ANewRow.Copy(), (IRow)AOldRow.Copy()));
			#endif
		}
		
		protected override void InternalDeleteRow(Program program, Schema.TableVar table, IRow row)
		{
			GetTables(table.Scope)[table].Delete(ServerProcess.ValueManager, row);
			#if USEMEMORYDEVICETRANSACTIONS
			if (InTransaction && !ServerProcess.NonLogged && !ServerProcess.CurrentTransaction.InRollback)
				Transactions.CurrentTransaction().Operations.Add(new InsertOperation(ATable, (IRow)ARow.Copy()));
			#endif
		}
	}
	
	public class MemoryScan : TableScan
	{
		public MemoryScan(Program program, MemoryDeviceSession session, TableNode node) : base(node, program)
		{
			_session = session;
		}
		
		private MemoryDeviceSession _session; 
		public MemoryDeviceSession Session { get { return _session; } }
	}
}

