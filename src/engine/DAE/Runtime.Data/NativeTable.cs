/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.IO;
using System.Threading;

using Alphora.Dataphor;
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Streams;
using Alphora.Dataphor.DAE.Runtime;

namespace Alphora.Dataphor.DAE.Runtime.Data
{
	public class NativeTable : System.Object
	{
		public const int DefaultFanout = 100;
		public const int DefaultCapacity = 100;

		public NativeTable(IValueManager manager, Schema.TableVar tableVar) : base()
		{
			TableVar = tableVar;
			_fanout = DefaultFanout;
			_capacity = DefaultCapacity;
			Create(manager);
		}
		
		public NativeTable(IValueManager manager, Schema.TableVar tableVar, int fanout, int capacity) : base()
		{
			TableVar = tableVar;
			_fanout = fanout;
			_capacity = capacity;
			Create(manager);
		}
		
		public Schema.TableVar TableVar;
		
		public Schema.ITableType TableType;
		
		public Schema.IRowType RowType;
		
		public NativeRowTree ClusteredIndex;
		
		public NativeRowTreeList NonClusteredIndexes = new NativeRowTreeList();

		private int _fanout;
		public int Fanout { get { return _fanout; } }

		private int _capacity;
		public int Capacity { get { return _capacity; } }
		
		private int _rowCount = 0;
		/// <remarks>Read without the table's lock: a caller that checks it before an insert (the memory device's MaxRowCount) gets an advisory answer.</remarks>
		public int RowCount { get { return _rowCount; } }
		
		/// <summary>
		/// Serializes access to this table's trees, which every session of a database-scoped memory table (and every process of
		/// a session-scoped one) shares. Insert, Update, Delete, Truncate and Drop hold it for writing; HasRow and every call on a
		/// <see cref="Scan"/> of this table hold it for reading. It is held for one call only, never between calls, so a cursor
		/// left open never blocks a writer. A scan keeps its position valid through the trees' row-moved and row-deleted events,
		/// which run on the writer's thread inside the write lock.
		/// </summary>
		/// <remarks>
		/// Every table has one, including the private buffers that sorts, unions and explodes create, which are never shared and
		/// whose lock is therefore never contended. It locks statements, not transactions: see MemoryDeviceSession.
		/// </remarks>
		// NOTE: a key's sort operator can run D4 inside a tree operation. If that D4 reads this same table, the read throws
		// LockRecursionException (NoRecursion); if it reads another memory table, it takes that table's lock inside this one,
		// and two such sorts reading each other's tables could deadlock. Both are contrived; if a library ever needs either,
		// move the sort evaluation out of the lock rather than allowing recursion.
		// NOTE: measured when added, a scan of a 50,000-row table read about 16% slower (about 95 ns more per row, a few
		// uncontended lock calls per row); inserts, keyed lookups and sorts showed no difference beyond noise. If memory-table
		// scans show up in profiles, let the private buffers, which are never shared, skip the lock.
		private readonly ReaderWriterLockSlim _lock = new ReaderWriterLockSlim(LockRecursionPolicy.NoRecursion);

		internal void EnterReadLock()
		{
			_lock.EnterReadLock();
		}

		internal void ExitReadLock()
		{
			_lock.ExitReadLock();
		}

		// TODO: Compile row types for each index, saving column indexes to prevent the need for lookup during insert, update, and delete.		
		private void Create(IValueManager manager)
		{
			TableType = TableVar.DataType;
			RowType = TableType.RowType;

			Schema.RowType keyRowType;
			Schema.RowType dataRowType;

			// Create the indexes required to store data as described by the given table variable
			// Determine Fanout, Capacity, Clustering Key
			Schema.Order clusteringKey = manager.FindClusteringOrder(TableVar);
			keyRowType = new Schema.RowType(clusteringKey.Columns);
			dataRowType = new Schema.RowType();
			foreach (Schema.Column column in TableVar.DataType.Columns)
				if (!clusteringKey.Columns.Contains(column.Name))
					dataRowType.Columns.Add(new Schema.Column(column.Name, column.DataType));
				
			// Create the Clustered index
			ClusteredIndex = 
				new NativeRowTree
				(
					clusteringKey,
					keyRowType,
					dataRowType,
					_fanout,
					_capacity,
					true
				);

			// DataLength and DataColumns for all non clustered indexes is the key length and columns of the clustered key				
			dataRowType = keyRowType;
				
			// Create non clustered indexes for each key and order (unique sets)
			foreach (Schema.Key nonClusteredKey in TableVar.Keys)
				if (!nonClusteredKey.IsSparse && nonClusteredKey.Enforced)
				{
					// Such a key tells any two rows of the table apart on its own, so it is its own access path
					if (!manager.OrderIncludesKey(ClusteredIndex.Key, nonClusteredKey))
						EnsureNonClusteredIndex(manager.OrderFromKey(nonClusteredKey), dataRowType);
				}
				else
					// A sparse or unenforced key does not, so its tree is keyed on the completed order
					EnsureNonClusteredIndex(AccessPathOrder(manager, clusteringKey, manager.OrderFromKey(nonClusteredKey)), dataRowType);

			foreach (Schema.Order order in TableVar.Orders)
				EnsureNonClusteredIndex(AccessPathOrder(manager, clusteringKey, order), dataRowType);
		}

		/// <summary>Adds a non-clustered tree keyed on the given order, unless the order is null or a tree already keeps it.</summary>
		private void EnsureNonClusteredIndex(Schema.Order key, Schema.RowType dataRowType)
		{
			if ((key == null) || NonClusteredIndexes.Contains(key))
				return;

			NonClusteredIndexes.Add
			(
				new NativeRowTree
				(
					key,
					new Schema.RowType(key.Columns),
					dataRowType,
					_fanout,
					_capacity,
					false
				)
			);
		}

		/// <summary>
		/// The order a tree keeping a table in the given order must be keyed on: the given order, followed by the table's
		/// clustering key where the order does not already contain it. Null where no tree can keep it - see below.
		/// </summary>
		/// <remarks>
		/// <para>
		/// A tree's entries are keyed, so a tree for an order that two rows of the table can share needs something appended to
		/// tell those two rows apart, and that something has to be the clustering key. The engine completes a partial order the
		/// same way (Compiler.EnsureOrderUnique), so a tree keyed any other way holds the table in a sequence no plan claims;
		/// and a key column that is no column of the row cannot be built from a row, which leaves a scan's FindKey searching for
		/// a value nothing has (Scan.EnsureKeyRow). The random identifier appended here until 4.0 was both at once.
		/// </para>
		/// <para>
		/// The memory device chooses and advertises the access path of an ordered scan through this same method, so that the
		/// order a plan claims and the key of the tree serving it stay one thing. See MemoryDevice.InternalPrepare.
		/// </para>
		/// <para>
		/// Null where the given order already sorts by a clustering key column under a different comparison: appending that
		/// column would give the access path two columns of one name, which a row type collapses into one and so leaves the
		/// tree's key shorter than the order it claims, while leaving it out would give a key two rows can still share. So there
		/// is no tree for such an order, and the engine sorts for it instead.
		/// </para>
		/// </remarks>
		// NOTE: the completion is the clustering order - what this table's own clustered tree is keyed on - where
		// Compiler.EnsureOrderUnique completes with the clustering *key*. They are the same thing unless a key or a declared
		// order carries DAE.IsClustered, which makes FindClusteringOrder return that one rather than the smallest key's;
		// appending a non-unique order would then leave this access path non-unique too. Untested, and deliberately so: a
		// table whose clustering order carries that tag over more than one column is already unusable before it gets here,
		// which is bug-memory-device-offers-an-index-it-does-not-keep - a declared key whose columns sit inside that order
		// but not at its front gets no tree and is offered as an access path anyway, so the table cannot take a row. Settle
		// that ticket before trusting this path; it is where the two derivations of "which trees does this table keep" become
		// one, and that is also where this completion would move to the clustering key.
		public static Schema.Order AccessPathOrder(IValueManager manager, Schema.TableVar tableVar, Schema.Order order)
		{
			return AccessPathOrder(manager, manager.FindClusteringOrder(tableVar), order);
		}

		/// <summary>
		/// As <see cref="AccessPathOrder(IValueManager, Schema.TableVar, Schema.Order)"/>, for a caller that already has the
		/// table's clustering order.
		/// </summary>
		/// <remarks>
		/// Every caller completes more than one order of the same table, and FindClusteringOrder builds its answer afresh and
		/// numbers it from the catalog's identifier generator, so asking it once per order would spend one of the catalog's
		/// identifiers per candidate on every compile - which the remarks on MemoryDevice.TakeAccessPath refuse for the same
		/// reason. See Schema.ObjectIDGenerator.
		/// </remarks>
		internal static Schema.Order AccessPathOrder(IValueManager manager, Schema.Order clusteringOrder, Schema.Order order)
		{
			Schema.Order accessPath = new Schema.Order(Schema.Object.UnassignedID, order);
			if (manager.OrderIncludesOrder(accessPath, clusteringOrder))
				return accessPath;

			// Read before the loop, as Compiler.EnsureOrderUnique reads it: appending to the order changes the answer
			bool isDescending = accessPath.IsDescending;
			foreach (Schema.OrderColumn clusteringColumn in clusteringOrder.Columns)
			{
				int existing = accessPath.Columns.IndexOf(clusteringColumn.Column.Name);
				if (existing >= 0)
				{
					if (!accessPath.Columns[existing].Sort.Equivalent(clusteringColumn.Sort))
						return null;
				}
				else
				{
					Schema.OrderColumn newColumn = new Schema.OrderColumn(clusteringColumn.Column, !isDescending);
					newColumn.Sort = clusteringColumn.Sort;
					newColumn.IsDefaultSort = clusteringColumn.IsDefaultSort;
					accessPath.Columns.Add(newColumn);
				}
			}
			return accessPath;
		}
		
		public void Drop(IValueManager manager)
		{
			_lock.EnterWriteLock();
			try
			{
				InternalDrop(manager);
			}
			finally
			{
				_lock.ExitWriteLock();
			}
		}

		private void InternalDrop(IValueManager manager)
		{
			for (int index = NonClusteredIndexes.Count - 1; index >= 0; index--)
			{
				NonClusteredIndexes[index].Drop(manager);
				NonClusteredIndexes.RemoveAt(index);
			}
			
			ClusteredIndex.Drop(manager);
			
			_rowCount = 0;
		}
		
		private void IndexInsert(IValueManager manager, NativeRowTree index, IRow row)
		{
			int columnIndex;
			Row key = new Row(manager, index.KeyRowType);
			try
			{
				Row data = new Row(manager, index.DataRowType);
				try
				{
					key.ValuesOwned = false;
					data.ValuesOwned = false;

					for (int localIndex = 0; localIndex < key.DataType.Columns.Count; localIndex++)
					{
						columnIndex = row.DataType.Columns.GetIndexOfColumn(key.DataType.Columns[localIndex].Name);
						if (row.HasValue(columnIndex))
							key[localIndex] = row.GetNativeValue(columnIndex);
						else
							key.ClearValue(localIndex);
					}

					for (int localIndex = 0; localIndex < data.DataType.Columns.Count; localIndex++)
					{
						columnIndex = row.DataType.Columns.GetIndexOfColumn(data.DataType.Columns[localIndex].Name);
						if (row.HasValue(columnIndex))
							data[localIndex] = row.GetNativeValue(columnIndex);
						else
							data.ClearValue(localIndex);
					}

					index.Insert(manager, (NativeRow)key.AsNative, (NativeRow)data.AsNative);
				}
				finally
				{
					data.Dispose();
				}
			}
			finally
			{
				key.Dispose();
			}
		}
		
		/// <summary>Inserts the given row into all the indexes of the table value.</summary>
		/// <param name="row">The given row must conform to the structure of the table value.</param>
		public void Insert(IValueManager manager, IRow row)
		{
			_lock.EnterWriteLock();
			try
			{
				InternalInsert(manager, row);
			}
			finally
			{
				_lock.ExitWriteLock();
			}
		}

		private void InternalInsert(IValueManager manager, IRow row)
		{
			// Insert the row into all indexes
			IndexInsert(manager, ClusteredIndex, row);
			foreach (NativeRowTree index in NonClusteredIndexes)
				IndexInsert(manager, index, row);
			
			_rowCount++;
		}
		
		private Row GetIndexData(IValueManager manager, Schema.IRowType rowType, IRow[] sourceRows)
		{
			Row row = new Row(manager, rowType);
			try
			{
				int columnIndex;
				bool found;
				for (int index = 0; index < row.DataType.Columns.Count; index++)
				{
					found = false;
					foreach (Row sourceRow in sourceRows)
					{
						columnIndex = sourceRow.DataType.Columns.IndexOfName(row.DataType.Columns[index].Name);
						if (columnIndex >= 0)
						{
							if (sourceRow.HasValue(columnIndex))
								row[index] = sourceRow.GetNativeValue(columnIndex);
							else
								row.ClearValue(index);
							found = true;
							break;
						}
					}
					if (found)
						continue;
					
					throw new RuntimeException(RuntimeException.Codes.UnableToConstructIndexKey);
				}
				return row;
			}
			catch
			{
				row.Dispose();
				throw;
			}
		}
		
		private bool GetIsIndexAffected(Schema.IRowType rowType, IRow row)
		{
			foreach (Schema.Column column in rowType.Columns)
				if (row.DataType.Columns.ContainsName(column.Name))
					return true;
			return false;
		}
		
		public bool HasRow(IValueManager manager, IRow row)
		{
			_lock.EnterReadLock();
			try
			{
				return InternalHasRow(manager, row);
			}
			finally
			{
				_lock.ExitReadLock();
			}
		}

		private bool InternalHasRow(IValueManager manager, IRow row)
		{
			IRow key = GetIndexData(manager, ClusteredIndex.KeyRowType, new IRow[]{row});
			try
			{
				using (RowTreeSearchPath searchPath = new RowTreeSearchPath())
				{
					int entryNumber;
					return ClusteredIndex.FindKey(manager, ClusteredIndex.KeyRowType, (NativeRow)key.AsNative, searchPath, out entryNumber);
				}
			}
			finally
			{
				key.Dispose();
			}
		}
		
		public void Update(IValueManager manager, IRow oldRow, IRow newRow)
		{
			_lock.EnterWriteLock();
			try
			{
				InternalUpdate(manager, oldRow, newRow);
			}
			finally
			{
				_lock.ExitWriteLock();
			}
		}

		private void InternalUpdate(IValueManager manager, IRow oldRow, IRow newRow)
		{
			// AOldRow must have at least the columns of the clustered index key
			Row oldClusteredKey = GetIndexData(manager, ClusteredIndex.KeyRowType, new IRow[]{oldRow});
			try
			{
				bool isClusteredIndexKeyAffected = GetIsIndexAffected(ClusteredIndex.KeyRowType, newRow);
				bool isClusteredIndexDataAffected = GetIsIndexAffected(ClusteredIndex.DataRowType, newRow);

				Row newClusteredKey = null;
				Row newClusteredData = null;
				try
				{					
					// Update the row in each index
					using (RowTreeSearchPath searchPath = new RowTreeSearchPath())
					{
						int entryNumber;
						bool result = ClusteredIndex.FindKey(manager, ClusteredIndex.KeyRowType, (NativeRow)oldClusteredKey.AsNative, searchPath, out entryNumber);
						if (!result)
							throw new IndexException(IndexException.Codes.KeyNotFound);
							
						Row oldClusteredData = new Row(manager, ClusteredIndex.DataRowType, searchPath.DataNode.DataNode.Rows[entryNumber]);
						try
						{
							bool isIndexAffected;
							foreach (NativeRowTree tree in NonClusteredIndexes)
							{
								isIndexAffected = GetIsIndexAffected(tree.KeyRowType, newRow);
								
								if (isClusteredIndexKeyAffected || isIndexAffected)
								{
									Row oldIndexKey = GetIndexData(manager, tree.KeyRowType, new Row[]{oldClusteredKey, oldClusteredData});
									try
									{
										Row newIndexKey = null;
										Row newIndexData = null;
										try
										{
											if (isIndexAffected)
												newIndexKey = GetIndexData(manager, tree.KeyRowType, new IRow[]{newRow, oldClusteredKey, oldClusteredData});
												
											if (isClusteredIndexKeyAffected)
												newIndexData = GetIndexData(manager, tree.DataRowType, new IRow[]{newRow, oldClusteredKey, oldClusteredData});
												
											if (isIndexAffected && isClusteredIndexKeyAffected)
											{
												tree.Update(manager, (NativeRow)oldIndexKey.AsNative, (NativeRow)newIndexKey.AsNative, (NativeRow)newIndexData.AsNative);
												newIndexKey.ValuesOwned = false;
												newIndexData.ValuesOwned = false;
											}
											else if (isIndexAffected)
											{
												tree.Update(manager, (NativeRow)oldIndexKey.AsNative, (NativeRow)newIndexKey.AsNative);
												newIndexKey.ValuesOwned = false;
											}
											else if (isClusteredIndexKeyAffected)
											{
												tree.Update(manager, (NativeRow)oldIndexKey.AsNative, (NativeRow)oldIndexKey.AsNative, (NativeRow)newIndexData.AsNative);
												newIndexData.ValuesOwned = false;
											}
										}
										finally
										{
											if (newIndexKey != null)
												newIndexKey.Dispose();
												
											if (newIndexData != null)
												newIndexData.Dispose();
										}
									}
									finally
									{
										oldIndexKey.Dispose();
									}
								}
							}
							
							if (isClusteredIndexKeyAffected)
								newClusteredKey = GetIndexData(manager, ClusteredIndex.KeyRowType, new IRow[]{newRow, oldClusteredKey, oldClusteredData});
								
							if (isClusteredIndexDataAffected)
								newClusteredData = GetIndexData(manager, ClusteredIndex.DataRowType, new IRow[]{newRow, oldClusteredData});
						}
						finally
						{
							oldClusteredData.Dispose();
						}
					}

					if (isClusteredIndexKeyAffected && isClusteredIndexDataAffected)
					{
						ClusteredIndex.Update(manager, (NativeRow)oldClusteredKey.AsNative, (NativeRow)newClusteredKey.AsNative, (NativeRow)newClusteredData.AsNative);
						newClusteredKey.ValuesOwned = false;
						newClusteredData.ValuesOwned = false;
					}				
					else if (isClusteredIndexKeyAffected)
					{
						ClusteredIndex.Update(manager, (NativeRow)oldClusteredKey.AsNative, (NativeRow)newClusteredKey.AsNative);
						newClusteredKey.ValuesOwned = false;
					}
					else if (isClusteredIndexDataAffected)
					{
						ClusteredIndex.Update(manager, (NativeRow)oldClusteredKey.AsNative, (NativeRow)oldClusteredKey.AsNative, (NativeRow)newClusteredData.AsNative);
						newClusteredData.ValuesOwned = false;
					}
				}
				finally
				{
					if (newClusteredKey != null)
						newClusteredKey.Dispose();
						
					if (newClusteredData != null)
						newClusteredData.Dispose();
				}
			}
			finally
			{
				oldClusteredKey.Dispose();
			}
		}

		public void Delete(IValueManager manager, IRow row)
		{
			_lock.EnterWriteLock();
			try
			{
				InternalDelete(manager, row);
			}
			finally
			{
				_lock.ExitWriteLock();
			}
		}

		private void InternalDelete(IValueManager manager, IRow row)
		{
			// Delete the row from all indexes
			Row clusteredKey = GetIndexData(manager, ClusteredIndex.KeyRowType, new IRow[]{row});
			try
			{
				using (RowTreeSearchPath searchPath = new RowTreeSearchPath())
				{
					int entryNumber;
					bool result = ClusteredIndex.FindKey(manager, ClusteredIndex.KeyRowType, (NativeRow)clusteredKey.AsNative, searchPath, out entryNumber);
					if (!result)
						throw new IndexException(IndexException.Codes.KeyNotFound);
						
					Row clusteredData = new Row(manager, ClusteredIndex.DataRowType, searchPath.DataNode.DataNode.Rows[entryNumber]);
					try
					{
						foreach (NativeRowTree bufferIndex in NonClusteredIndexes)
						{
							Row key = GetIndexData(manager, bufferIndex.KeyRowType, new IRow[]{clusteredKey, clusteredData});
							try
							{
								bufferIndex.Delete(manager, (NativeRow)key.AsNative);
							}
							finally
							{
								key.Dispose();
							}
						}
					}
					finally
					{
						clusteredData.Dispose();
					}
				}

				ClusteredIndex.Delete(manager, (NativeRow)clusteredKey.AsNative);
			}
			finally
			{	
				clusteredKey.Dispose();
			}
			
			_rowCount--;
		}
		
		public void Truncate(IValueManager manager)
		{
			_lock.EnterWriteLock();
			try
			{
				InternalDrop(manager);
				Create(manager);
			}
			finally
			{
				_lock.ExitWriteLock();
			}
		}

		/// <summary>The tree that keeps this table in the given order, chosen under the read lock because a Truncate rebuilds the list of trees.</summary>
		internal NativeRowTree IndexFor(Schema.Order key)
		{
			_lock.EnterReadLock();
			try
			{
				return key.Equivalent(ClusteredIndex.Key) ? ClusteredIndex : NonClusteredIndexes[key];
			}
			finally
			{
				_lock.ExitReadLock();
			}
		}

		/// <summary>
		/// The tree of this table that has the order of the given one. A Truncate replaces every tree, and a scan's tree can be
		/// one it replaced: the scan read it from the table before taking the lock, or kept it from an earlier call. Call with
		/// the read lock held.
		/// </summary>
		internal NativeRowTree CurrentIndex(NativeRowTree index)
		{
			if ((index == ClusteredIndex) || NonClusteredIndexes.Contains(index))
				return index;
			return index.IsClustered ? ClusteredIndex : NonClusteredIndexes[index.Key];
		}
	}

	public class NativeTables : List
	{
		public NativeTables() : base(){}
		
		public new NativeTable this[int index]
		{
			get { lock (this) { return (NativeTable)base[index]; } } 
			set { lock (this) { base[index] = value; } }
		}

		public int IndexOf(Schema.TableVar tableVar)
		{
			lock (this)
			{
				for (int index = 0; index < Count; index++)
					if (this[index].TableVar == tableVar)
						return index;
				return -1;
			}
		}
		
		public bool Contains(Schema.TableVar tableVar)
		{
			return IndexOf(tableVar) >= 0;
		}
		
		public NativeTable this[Schema.TableVar tableVar]
		{
			get
			{
				lock (this)
				{
					int index = IndexOf(tableVar);
					if (index < 0)
						throw new RuntimeException(RuntimeException.Codes.NativeTableNotFound, tableVar.DisplayName);
					return this[index];
				}
			}
		}
	}
}
