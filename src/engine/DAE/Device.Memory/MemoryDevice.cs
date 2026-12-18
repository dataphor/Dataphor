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
				// The clustering key's order, which some tree of the table can always be read in - NativeTable.AccessPaths
				// keeps one for it. InternalExecute opens that tree rather than the clustered one, so that the scan gives
				// what this claims; it used to open the clustered tree whatever the claim was, and for a table whose
				// clustering order is a declared order the two are different trees. The claim stays a key order rather than
				// becoming the clustered tree's key because the engine performs a seek directly on a scan that already
				// claims the search order (Compiler.EnsureSearchableNode), and RestrictNode takes that seek only where the
				// claim is the search order and nothing more - a longer claim is answered by a scan of the matching range
				// instead, which costs a pass over that range rather than one lookup.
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
		/// The candidates are exactly the orders a table of this table variable can be read in, read from the one derivation of
		/// them (NativeTable.AccessPaths) rather than worked out again here. Working them out here was half of this defect: this
		/// walked the keys and orders with no condition on a tree being able to serve what it offered, so for a table whose
		/// clustering order spans more than one column it offered a declared key whose columns sit inside that order but not at
		/// its front - which no tree could be read in - and a table that offers such an order cannot take a row at all, because
		/// checking a second key is itself a read of the table in that key's order.
		/// </para>
		/// <para>
		/// A candidate can give the order asked for where the columns the expression named are a leading part of it, forwards or
		/// backwards, and the one taken is the shortest that can. The rest of the access path is then the tie-break between rows
		/// those columns cannot separate, and the caller advertises the whole of what it took rather than the named part, so that
		/// what the plan says is what the scan gives. D4 leaves that tie-break unspecified, so it need not be the one the
		/// engine's own sort would use (Compiler.EnsureOrderUnique completes a partial order with the clustering key ascending,
		/// where a backwards scan of this tree gives it descending) - it needs to be stated and stable, which it now is.
		/// </para>
		/// </remarks>
		private static bool ChooseAccessPath(Schema.DevicePlan plan, OrderNode node, Schema.TableVar tableVar)
		{
			Schema.Order chosen = null;
			ScanDirection chosenDirection = ScanDirection.Forward;

			foreach (Schema.Order accessPath in NativeTable.AccessPaths(plan.Plan.ValueManager, tableVar))
			{
				// The fewest columns of any path that can give the order asked for, so that the node claims the least it can:
				// a longer path gives the order too, but every column of it beyond the ones the expression named is a column of
				// the claim that nothing downstream has a condition for - and a seek the engine performs directly on a scan that
				// already claims the search order needs one per column, so a longer claim costs the restriction its seek and
				// gets a scan of the matching range instead (RestrictNode.DetermineRestrictionAlgorithm).
				if ((chosen != null) && (accessPath.Columns.Count >= chosen.Columns.Count))
					continue;

				ScanDirection direction;
				if (!CanGiveRequestedOrder(node, accessPath, out direction))
					continue;

				chosen = accessPath;
				chosenDirection = direction;
			}

			if (chosen == null)
				return false;

			node.PhysicalOrder = chosen;
			node.ScanDirection = chosenDirection;
			return true;
		}

		/// <summary>Whether the given access path, read in the direction answered, gives the order the node asks for.</summary>
		private static bool CanGiveRequestedOrder(OrderNode node, Schema.Order accessPath, out ScanDirection direction)
		{
			if (node.RequestedOrder.Equivalent(accessPath))
			{
				direction = ScanDirection.Forward;
				return true;
			}

			// The reversed order is only a probe: Equivalent compares columns, not identifiers, and the copy is discarded
			// either way, so numbering it would spend one of the catalog's identifiers per candidate on every compile.
			// See Schema.Object.UnassignedID.
			if (node.RequestedOrder.Equivalent(new Schema.Order(Schema.Object.UnassignedID, accessPath, true)))
			{
				direction = ScanDirection.Backward;
				return true;
			}

			direction = ScanDirection.Forward;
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
			// At the outermost begin rather than at the outermost commit, because a device whose commit does more after this
			// class's - SimpleDevice saves its tables - can still fail there, and the rollback that follows needs the record.
			// What an earlier transaction left here was committed, or reconciled by the rollback that ended it.
			if (Transactions.Count == 1)
				_alteredTableVars = null;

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

		// The table variables an alter table has reached since this session's outermost transaction began. Compared by
		// reference, as NativeTables.IndexOf finds a table's storage.
		private System.Collections.Generic.HashSet<Schema.TableVar> _alteredTableVars;

		/// <summary>
		/// Brings the table of each table variable an <c>alter table</c> reached in the transaction back into step with the
		/// definition the catalog's undo has just restored, keeping the rows the undo of the rows left.
		/// </summary>
		/// <remarks>
		/// Not in <see cref="InternalRollbackTransaction()"/>, which runs before the catalog's undo: the definition is still the
		/// altered one there, and the rows are undone against the trees built for it. After both undos the rows are the ones
		/// the table held under the restored definition before the transaction began, so the reconciliation has no row to
		/// refuse - unless another transaction wrote to the table meanwhile, which this device does not prevent (see the NOTE
		/// on <see cref="InternalBeginTransaction"/>); a refusal is then logged and thrown, and leaves the table as it was.
		/// A table whose trees already match its definition - one altered at a level still open, or one whose alteration was
		/// refused - is left as it is (NativeTable.Reconcile).
		/// </remarks>
		// NOTE: an alternative was to reconcile lazily, comparing a table's trees with its definition on each access, which
		// would also reach the copies held by other sessions and processes (bug-altering-a-memory-table-reaches-one-process).
		// Not taken: every scan would pay for deriving the access paths, and nothing on a table variable says cheaply that its
		// definition changed.
		protected internal override void AfterCatalogRollback()
		{
			if (_alteredTableVars == null)
				return;

			try
			{
				Exception exception = null;
				foreach (Schema.TableVar tableVar in _alteredTableVars)
				{
					try
					{
						ReconcileNativeTable(tableVar, ServerProcess.ValueManager);
					}
					catch (Exception E)
					{
						exception = E;
						ServerProcess.ServerSession.Server.LogError(E);
					}
				}

				if (exception != null)
					throw exception;
			}
			finally
			{
				// Kept across a nested rollback: what an outer level altered is still to be undone if that level is.
				if (!InTransaction)
					_alteredTableVars = null;
			}
		}

		/// <summary>Brings the table that stores the given table variable back into step with it, where there is one.</summary>
		private void ReconcileNativeTable(Schema.TableVar tableVar, IValueManager manager)
		{
			NativeTables tables = GetTables(tableVar.Scope);
			lock (tables)
			{
				// Nothing to bring into step where the table has not been touched yet: there is no NativeTable, and the one
				// built when it is first touched is built from the table variable as it then is. The same holds for a table
				// dropped in a rolled-back transaction, whose storage may be gone or built afresh.
				int tableIndex = tables.IndexOf(tableVar);
				if (tableIndex >= 0)
					tables[tableIndex].Reconcile(manager);
			}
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
					// Whichever tree can be read in the order the plan claimed, which InternalPrepare took from the clustering
					// key and NativeTable.AccessPaths keeps one for - so IndexFor always finds one. Opening the clustered tree
					// instead, whatever the claim was, is what let a plain scan of a table whose clustering order is a declared
					// order come back in a sequence no plan claimed.
					// NOTE: where that clustering order is a declared order not led by the clustering key - which needs the
					// DAE.IsClustered tag, and no shipped library or sample uses it - the tree this opens is a non-clustered
					// one, so a plain scan of such a table pays one clustered lookup per row. If one ever shows up as slow,
					// the way out is to claim the clustered tree's own key instead, which needs RestrictNode to build a search
					// key from fewer columns than the claim carries - see the backlog ticket
					// debt-a-seek-needs-a-condition-per-claimed-column.
					scan.Key = ((BaseTableVarNode)planNode).Order;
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
				// An alteration that adds or drops a key or an order changes which orders the table variable offers, and so
				// which trees a table of it keeps (NativeTable.AccessPaths). The catalog half of the alteration is already in
				// the table variable by the time it reaches the device, so the table is asked to derive its trees again and
				// bring itself back into step, keeping its rows. Without this the device went on offering what the variable
				// says while the table kept what it said before, and a read in an added order found no tree for the access
				// path its plan claimed.
				// AlterTableNode.InternalExecute calls the device once per group of alterations - columns, then dropped keys
				// and orders, then created ones - and only the last of those calls comes after the catalog has both the drops
				// and the creates, so the reconciliation is asked for on each of them rather than gated on what this group
				// carries. The earlier calls derive the orders, find them the ones the trees were built from, and do nothing.
				// NOTE: a table variable tagged Storage.Scope = "Session" or "Process" has a native table per session or per
				// process while the variable itself is one catalog object any of them can alter, so this brings only the
				// executing one's copy into step and another's goes on keeping the trees it was built with. Measured 2026-12-13
				// over two processes of one session: the process that ran the alteration read in the added order and the other
				// failed with "keeps no access path that can be read in". The DropTableNode arm below reaches no further, and
				// no shipped library or sample carries the tag; filed as bug-altering-a-memory-table-reaches-one-process.
				Schema.TableVar tableVar = ((AlterTableNode)planNode).TableVar;

				// Rolling the alteration back puts the definition back and nothing else, so the table is recorded for
				// AfterCatalogRollback to bring back into step afterwards. Recorded before the reconciliation, so that one this
				// refuses is covered as well; its trees never moved, and the later call finds nothing to do. A refused alteration
				// whose transaction commits instead is not covered: see the NOTE on NativeTable.Reconcile.
				if (InTransaction)
				{
					if (_alteredTableVars == null)
						_alteredTableVars = new System.Collections.Generic.HashSet<Schema.TableVar>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
					_alteredTableVars.Add(tableVar);
				}

				ReconcileNativeTable(tableVar, program.ValueManager);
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

