/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Collections.Generic;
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

			List<Schema.Order> accessPaths = AccessPaths(manager, TableVar);
			Schema.Order clusteringKey = accessPaths[0];

			// The clustered tree holds the rows themselves: its key is the first access path, its data every other column
			Schema.RowType keyRowType = new Schema.RowType(clusteringKey.Columns);
			Schema.RowType dataRowType = new Schema.RowType();
			foreach (Schema.Column column in TableVar.DataType.Columns)
				if (!clusteringKey.Columns.Contains(column.Name))
					dataRowType.Columns.Add(new Schema.Column(column.Name, column.DataType));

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

			// A tree for each later access path that no tree built already can be read in - the leading-part rule stated on
			// AccessPaths, which is also the lookup IndexFor makes, so every access path is served by one of these trees
			// whether or not it got one of its own.
			for (int index = 1; index < accessPaths.Count; index++)
				if (!IsKept(accessPaths[index], NonClusteredIndexes))
					NonClusteredIndexes.Add(NewNonClusteredIndex(accessPaths[index]));
		}

		/// <summary>An empty tree keyed on the given access path.</summary>
		/// <remarks>
		/// Its data is the clustered tree's key, which is what a lookup through a non-clustered tree finds the row itself by, so
		/// its data row type is the clustered tree's key row type. One place builds these, because <see cref="Reconcile"/> adds
		/// one for an access path the table has gained and it has to be the tree <see cref="Create"/> would have built for it.
		/// </remarks>
		private NativeRowTree NewNonClusteredIndex(Schema.Order accessPath)
		{
			return
				new NativeRowTree
				(
					accessPath,
					new Schema.RowType(accessPath.Columns),
					ClusteredIndex.KeyRowType,
					_fanout,
					_capacity,
					false
				);
		}

		/// <summary>Whether the clustered tree or one of the given trees can be read in the given order - the lookup
		/// <see cref="IndexFor"/> makes, asked without its lock or its error, by a caller that holds the lock itself or is still
		/// building the trees.</summary>
		private bool IsKept(Schema.Order accessPath, NativeRowTreeList nonClusteredIndexes)
		{
			return accessPath.Equivalent(ClusteredIndex.Key) || nonClusteredIndexes.Contains(accessPath);
		}

		/// <summary>
		/// The orders a table of the given table variable can be read in: the clustered tree's key first, then one for each key
		/// and each declared order.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This is the one derivation of "which orders does a table of this table variable offer", and everyone who needs the
		/// answer asks it rather than working it out again: <see cref="Create"/> builds the trees from it, the memory device
		/// offers exactly these orders as the access paths of an ordered scan (MemoryDevice.ChooseAccessPath), and LocalTable
		/// and a scan of a table value read the table in the first of them. Three separate derivations of it disagreed before
		/// 4.0, and the device's own left it offering an order no tree could be read in - which a table cannot survive, because
		/// checking a second key is itself a read of the table in that key's order.
		/// </para>
		/// <para>
		/// <b>A tree can be read in an order only where that order is a leading part of the tree's own key.</b> Appending to a
		/// key cannot change where the first columns put a row, but a tree keyed { A, B } says nothing about where the rows sit
		/// in B alone. That is what Schema.Order.Equivalent tests and what <see cref="IndexFor"/> looks a tree up by, and it is
		/// what decides in <see cref="Create"/> which of these paths needs a tree of its own: one that an earlier path's tree can
		/// be read in is still offered here and still served, by that tree. Which is why the question "what does this table
		/// offer" and the question "what trees does it keep" are one derivation and two rules, rather than one of each: a device
		/// that answered the second to the first offered a declared key whose columns sit inside the clustering order but not at
		/// its front, and no tree kept that.
		/// </para>
		/// <para>
		/// The device cannot ask the table itself for this, because it chooses an access path while compiling and the
		/// NativeTable is built when the table is first touched - which is why this is a function of the table variable rather
		/// than a question put to the table.
		/// </para>
		/// </remarks>
		public static List<Schema.Order> AccessPaths(IValueManager manager, Schema.TableVar tableVar)
		{
			// Asked once each, and not once per candidate: both build their answer afresh and number it from the catalog's
			// identifier generator, so asking per candidate would spend one of the catalog's object identifiers on every
			// candidate of every compile. See Schema.ObjectIDGenerator, and the remarks on MemoryDevice.CanGiveRequestedOrder.
			Schema.Order clusteringOrder = manager.FindClusteringOrder(tableVar);
			Schema.Order clusteringKeyOrder = ClusteringKeyOrder(manager, tableVar) ?? clusteringOrder;

			List<Schema.Order> accessPaths = new List<Schema.Order>();

			// The clustered tree holds the rows, so its key has to tell any two of them apart: the clustering order, completed
			// with the clustering key. Where that order cannot be completed - it sorts a clustering key column under a different
			// comparison, so no completion of it is unique - the tag's physical ordering is given up and the clustering key kept
			// instead; the declared order is then simply not an access path of this table, and the engine sorts for it as it does
			// for any order no tree keeps.
			accessPaths.Add(AccessPathOrder(manager, clusteringKeyOrder, clusteringOrder) ?? clusteringKeyOrder);

			foreach (Schema.Key key in tableVar.Keys)
			{
				Schema.Order keyOrder = manager.OrderFromKey(key);
				// A key the engine polices tells any two rows of the table apart on its own, so it is its own access path. A
				// sparse key does not - it permits any number of rows with no value in one of its columns - and an unenforced
				// one does, but on a promise this device declines to depend on, so for either the path is the completed order.
				// NOTE: accepted tradeoff - the index kept for an unenforced key that is not the clustering key is deliberately
				// non-unique, where Compiler.IsOrderUnique does rely on the promise such a key makes
				// (docs/reference/tags.md, Enforced). Aligning the two by keying the index on the key itself was weighed and
				// declined: it breaks the use case the declaration exists for. The header of the 2009 Alphora coverage script
				// TestSargabilityWithConversion.d4, which this port inherited unaltered, states as one of the things that script
				// verifies that the internal index created to support an unenforced key is created non-unique, and its body swaps
				// two rows' values for such a key inside one transaction with a deferred transition constraint policing the same
				// columns - a sequence whose intermediate state holds a duplicate and which only a non-unique index tolerates.
				// Measured 2026-12-18: keying the index on the key itself as well fails that script, Orders and Tables. Storage
				// that keeps more than it must can never make the compiler's reliance wrong, so the asymmetry costs nothing.
				// Revisit if a decision withdraws the deferred-enforcement pattern.
				AddAccessPath(accessPaths, (!key.IsSparse && key.Enforced) ? keyOrder : AccessPathOrder(manager, clusteringKeyOrder, keyOrder));
			}

			foreach (Schema.Order order in tableVar.Orders)
				AddAccessPath(accessPaths, AccessPathOrder(manager, clusteringKeyOrder, order));

			return accessPaths;
		}

		/// <summary>The order of the table variable's clustering key, or null where it has no key for an order to be completed with.</summary>
		/// <remarks>
		/// FindClusteringKey raises rather than answering null, and a table variable built at run time need not have a key at
		/// all: the private buffer a sort materializes into carries the order and nothing else (SortTableBase.InternalOpen).
		/// Nothing is appended for such a table, which is sound because the compiler has already made that order unique over
		/// the rows the buffer will hold (Compiler.EnsureOrderUnique). A table variable all of whose keys are sparse has no
		/// clustering key either, but no such table can be created - the engine refuses one with the same error
		/// FindClusteringKey raises, the DAE.IsClustered tag no longer exempting a sparse key from that - so this does not
		/// answer for that shape.
		/// </remarks>
		// NOTE: FindClusteringKey naming an unenforced key is correct, and not the gap it reads as. DAE.Enforced = "false" is
		// the application promising that the key's values identify a row and asking the server to rely on that rather than
		// check it (docs/reference/tags.md, Enforced), so such a key is as good a clustering key as any other; narrowing the
		// condition to exclude one is not even available, SystemCatalog.d4 declaring every key of every catalog table
		// DAE.Enforced = "False" and relying on each identifying a row. Where the promise is broken the clustered tree built
		// on the answer refuses the second of two rows that tie, which is the report that reading owes the application: see
		// DuplicateKeyError, which is what says who broke what.
		private static Schema.Order ClusteringKeyOrder(IValueManager manager, Schema.TableVar tableVar)
		{
			return tableVar.Keys.Count == 0 ? null : manager.OrderFromKey(manager.FindClusteringKey(tableVar));
		}

		/// <summary>Adds the given access path, unless it is null or the list already offers exactly it.</summary>
		/// <remarks>
		/// Only an exact repeat is dropped - a table whose key is { A } and which also declares the order { A } offers that order
		/// once. A path that is a leading part of a longer one is kept, because offering the shorter order is what lets the
		/// engine seek by it: a plan that claims more columns than it has a condition for is one RestrictNode answers with a
		/// scan of the matching range rather than a seek. Which of these paths needs a tree of its own is
		/// <see cref="Create"/>'s question, not this one.
		/// </remarks>
		private static void AddAccessPath(List<Schema.Order> accessPaths, Schema.Order accessPath)
		{
			if ((accessPath == null) || accessPaths.Contains(accessPath))
				return;

			accessPaths.Add(accessPath);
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
		/// Null where the given order already sorts by a clustering key column under a different comparison: appending that
		/// column would give the access path two columns of one name, which a row type collapses into one and so leaves the
		/// tree's key shorter than the order it claims, while leaving it out would give a key two rows can still share. So there
		/// is no tree for such an order, and the engine sorts for it instead.
		/// </para>
		/// <para>
		/// One order of one table is rarely the question on its own: <see cref="AccessPaths"/> is what the trees of a table and
		/// the access paths the memory device offers are both derived from, and it is what to call.
		/// </para>
		/// </remarks>
		public static Schema.Order AccessPathOrder(IValueManager manager, Schema.TableVar tableVar, Schema.Order order)
		{
			// The same basis AccessPaths completes with, fallback included: a table variable with no key of its own is completed
			// with its clustering order, and answering for that shape is the difference between this and FindClusteringKey.
			return AccessPathOrder(manager, ClusteringKeyOrder(manager, tableVar) ?? manager.FindClusteringOrder(tableVar), order);
		}

		/// <summary>
		/// As <see cref="AccessPathOrder(IValueManager, Schema.TableVar, Schema.Order)"/>, for a caller that already has the
		/// order of the table's clustering key.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The completion basis is the clustering <i>key</i>, which is what Compiler.EnsureOrderUnique completes a partial order
		/// with, so that a tree holds the table in the sequence the engine's own sort would give. For every table that carries
		/// no DAE.IsClustered tag it is also the clustering order, because FindClusteringOrder is then OrderFromKey of
		/// FindClusteringKey; the two part company only where a key or a declared order carries that tag, and a clustering order
		/// which is a declared order may be one two rows can share - appending it would leave the access path non-unique too.
		/// </para>
		/// <para>
		/// Every caller completes more than one order of the same table, and FindClusteringKey's order is built afresh and
		/// numbered from the catalog's identifier generator, so asking for it once per order would spend one of the catalog's
		/// identifiers per candidate on every compile - which the remarks on MemoryDevice.CanGiveRequestedOrder refuse for the
		/// same reason. See Schema.ObjectIDGenerator.
		/// </para>
		/// </remarks>
		internal static Schema.Order AccessPathOrder(IValueManager manager, Schema.Order clusteringKeyOrder, Schema.Order order)
		{
			Schema.Order accessPath = new Schema.Order(Schema.Object.UnassignedID, order);
			if (manager.OrderIncludesOrder(accessPath, clusteringKeyOrder))
				return accessPath;

			// Read before the loop, as Compiler.EnsureOrderUnique reads it: appending to the order changes the answer
			bool isDescending = accessPath.IsDescending;
			foreach (Schema.OrderColumn clusteringColumn in clusteringKeyOrder.Columns)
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
		
		/// <summary>The key of this table variable the given tree refuses a duplicate of, or null where its key is no key of the table.</summary>
		/// <remarks>
		/// Compared as sets of column names, because a tree keyed on a key holds that key's columns in whatever sequence the
		/// clustering order put them in (<see cref="AccessPathOrder(IValueManager, Schema.Order, Schema.Order)"/>) and a duplicate
		/// of those columns in any sequence is a duplicate of the key. Null for the trees whose key is an order rather than a key:
		/// a declared order, or a key completed with the clustering key because it does not tell two rows apart by itself.
		/// </remarks>
		private Schema.Key KeyRefusedBy(NativeRowTree index)
		{
			foreach (Schema.Key key in TableVar.Keys)
			{
				if (key.Columns.Count != index.Key.Columns.Count)
					continue;

				bool isKey = true;
				foreach (Schema.TableVarColumn column in key.Columns)
					if (!index.Key.Columns.Contains(column.Name))
					{
						isKey = false;
						break;
					}

				if (isKey)
					return key;
			}
			return null;
		}
		
		/// <summary>The sentence that says whose promise a duplicate in an unenforced key breaks - see <see cref="DuplicateKeyError"/>.</summary>
		/// <remarks>
		/// Half of one message rather than a message of its own, so that a caller matching on the error code sees one code for a
		/// duplicate in a named table's key whether or not the key carries the tag. It is the only part that says the refusal is
		/// the application's own declaration being broken rather than a fault in the engine, which is why it is worth its length.
		/// </remarks>
		// NOTE: being half a message, this sentence sits in code rather than in RuntimeException.resx, which is where every other
		// word the engine reports lives. Nothing in the tree is translated - there is one resx per exception class and no culture
		// satellite anywhere - so it costs nothing today; if the messages are ever translated, this is one of the strings a
		// translator would not be handed.
		private const string UnenforcedKeyPromise = " That key is declared DAE.Enforced = \"false\", which promises that its values identify a row.";
		
		/// <summary>The error for the given tree of this table refusing a row whose key it already holds.</summary>
		/// <remarks>
		/// <para>
		/// A key the server enforces does not reach this: its key constraint refuses the row first, naming the table and the key.
		/// What reaches it is a key the application asked the server not to check - no constraint is compiled for one, so the only
		/// thing left policing those columns is the tree keyed on them - and reporting the row it cannot store is what that tag
		/// promises (docs/reference/tags.md, Enforced). The tree's own IndexException, which names no table, no key and no
		/// statement, becomes the inner exception: error 117105 is still in the chain for anything that reads it.
		/// </para>
		/// <para>
		/// Two messages, because this class serves two different things. A table variable a reader can look up is named; a private
		/// buffer - what a sort, a union, an explode, a table literal and a copied cursor materialize into - is named by nothing a
		/// reader could look up, so its message says only that two rows could not both be kept. See
		/// <see cref="Schema.Object.IsUniqueName"/> for what tells the two apart; having keys does not, most of those buffers
		/// carrying one, which is why both messages name whatever the refusing tree is keyed on the same way - the table variable's
		/// own key where the tree is keyed on exactly that, and the tree's order otherwise.
		/// </para>
		/// <para>
		/// A generated name is not on its own enough to call a table variable private, which is why
		/// <see cref="Schema.Object.IsSessionObject"/> is asked as well: a session table is created under a generated global
		/// name too, with the name the application wrote kept beside it as the session object name
		/// (Compiler.CompileCreateTableStatement), and that is the name its own session resolves and the one DisplayName gives.
		/// Measured 2026-12-18 on the name alone, an insert of a duplicate into a session table declaring such a key reported the
		/// private-buffer message, which names no table and tells the reader the rows came from an expression they never wrote.
		/// </para>
		/// </remarks>
		private Exception DuplicateKeyError(NativeRowTree index, IndexException exception)
		{
			Schema.Key key = KeyRefusedBy(index);
			string refused = key == null ? index.Key.Name : key.Name;

			if (Schema.Object.IsUniqueName(TableVar.Name) && !TableVar.IsSessionObject)
				return new RuntimeException(RuntimeException.Codes.RowsCannotBothBeKept, exception, refused);

			return new RuntimeException
			(
				RuntimeException.Codes.RowCannotBeStored,
				exception,
				TableVar.DisplayName,
				refused,
				((key != null) && !key.Enforced) ? UnenforcedKeyPromise : String.Empty
			);
		}
		
		/// <summary>An insert into one tree of a table that has been found but not written: the rows built for that tree, and where they go in it.</summary>
		/// <remarks>
		/// The rows own the copies of the values they were filled with until <see cref="Write"/> gives them to the tree, so
		/// disposing an insert that was never written frees those copies, and disposing one that was written frees nothing.
		/// </remarks>
		private sealed class PendingInsert : IDisposable
		{
			public PendingInsert(IValueManager manager, NativeRowTree index, IRow row)
			{
				_index = index;
				try
				{
					_key = CopyColumns(manager, index.KeyRowType, row);
					_data = CopyColumns(manager, index.DataRowType, row);
					IsDuplicate = index.FindKey(manager, index.KeyRowType, (NativeRow)_key.AsNative, _searchPath, out _entryNumber);
				}
				catch
				{
					Dispose();
					throw;
				}
			}

			private readonly NativeRowTree _index;
			private readonly Row _key;
			private readonly Row _data;
			private readonly RowTreeSearchPath _searchPath = new RowTreeSearchPath();
			private readonly int _entryNumber;

			/// <summary>Whether the tree already holds the row's key, in which case the insert must not be written.</summary>
			public readonly bool IsDuplicate;

			private static Row CopyColumns(IValueManager manager, Schema.IRowType rowType, IRow source)
			{
				Row target = new Row(manager, rowType);
				try
				{
					for (int index = 0; index < rowType.Columns.Count; index++)
					{
						int sourceIndex = source.DataType.Columns.GetIndexOfColumn(rowType.Columns[index].Name);
						if (source.HasValue(sourceIndex))
							target[index] = source.GetNativeValue(sourceIndex);
					}
					return target;
				}
				catch
				{
					target.Dispose();
					throw;
				}
			}

			public void Write(IValueManager manager)
			{
				_key.ValuesOwned = false;
				_data.ValuesOwned = false;
				_index.Insert(manager, _searchPath, _entryNumber, (NativeRow)_key.AsNative, (NativeRow)_data.AsNative);
			}

			public void Dispose()
			{
				_searchPath.Dispose();
				if (_data != null)
					_data.Dispose();
				if (_key != null)
					_key.Dispose();
			}
		}

		/// <summary>Finds where the given row goes in the given tree of this table, raising if the tree already holds its key.</summary>
		private PendingInsert FindInsert(IValueManager manager, NativeRowTree index, IRow row)
		{
			PendingInsert insert = new PendingInsert(manager, index, row);
			if (insert.IsDuplicate)
			{
				insert.Dispose();
				throw DuplicateKeyError(index, new IndexException(IndexException.Codes.DuplicateKey));
			}
			return insert;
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

		/// <remarks>
		/// Every tree's insert point is found before any tree is written, for the reason <see cref="CheckUpdatedKeys"/> gives:
		/// which tree refuses a row depends on what the table declares, and one that refused after another had been written would
		/// leave the row readable in some of the table's orders and not in others. The positions stay good until they are used,
		/// because the trees are independent and each is written once - so this makes the searches an insert makes anyway, and
		/// no more.
		/// </remarks>
		// NOTE: as on CheckUpdatedKeys, this holds the trees together against a duplicate key only. A sort operator that raises
		// does so while the positions are being found, before anything is written - except where a full node splits, when the write
		// itself compares keys again - but running out of memory part-way through the writes still leaves the trees disagreeing.
		private void InternalInsert(IValueManager manager, IRow row)
		{
			PendingInsert[] inserts = new PendingInsert[NonClusteredIndexes.Count + 1];
			try
			{
				inserts[0] = FindInsert(manager, ClusteredIndex, row);
				for (int index = 1; index < inserts.Length; index++)
					inserts[index] = FindInsert(manager, NonClusteredIndexes[index - 1], row);

				foreach (PendingInsert insert in inserts)
					insert.Write(manager);
			}
			finally
			{
				foreach (PendingInsert insert in inserts)
					if (insert != null)
						insert.Dispose();
			}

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
				return ClusteredIndex.ContainsKey(manager, (NativeRow)key.AsNative);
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

		/// <summary>Moves an entry of the given tree of this table from one key to another, reporting a key the tree already holds.</summary>
		/// <remarks>
		/// Only the forms that move the entry to a different key come through here. <see cref="NativeRowTree.Update"/> compares
		/// the two keys first and updates the entry in place where they are equal, so the calls below that pass the old key as the
		/// new one cannot reach its duplicate check and are left calling the tree directly.
		/// </remarks>
		private void IndexUpdate(IValueManager manager, NativeRowTree index, NativeRow oldKey, NativeRow newKey, NativeRow newData)
		{
			try
			{
				index.Update(manager, oldKey, newKey, newData);
			}
			catch (IndexException exception) when (exception.Code == (int)IndexException.Codes.DuplicateKey)
			{
				throw DuplicateKeyError(index, exception);
			}
		}
		
		/// <summary>Whether an update to the given row writes to any tree of this table besides the clustered one.</summary>
		/// <remarks>A clustered key that changes is written to every non-clustered tree, being the data those trees hold.</remarks>
		private bool IsNonClusteredIndexWritten(IRow newRow, bool isClusteredIndexKeyAffected)
		{
			foreach (NativeRowTree tree in NonClusteredIndexes)
				if (isClusteredIndexKeyAffected || GetIsIndexAffected(tree.KeyRowType, newRow))
					return true;
			return false;
		}
		
		/// <summary>Raises for the first tree of this table that already holds the key an update would move its entry to.</summary>
		/// <remarks>
		/// Every tree is asked before any is written, because which of them refuses depends on what the table declares: the trees
		/// are written one at a time, and one that refused after another had been written would leave the table's orders
		/// disagreeing about the rows it holds. The device has no undo entry for an update that threw, so nothing above this
		/// would put the written trees back.
		/// </remarks>
		// NOTE: this holds the trees together against a duplicate key only. An update that fails part-way through for another
		// reason - a key's sort operator raising from D4, memory running out - still leaves the trees written before it changed,
		// and can lose the entry the failing tree was moving. If a library ever declares a sort that can raise, find every
		// position the update needs before writing to any tree.
		// NOTE: measured when added (Debug, 10,000 updates, three trees), this made an update of a column in no key about 14%
		// slower and one that moves a key 4 to 5%. It builds and compares each tree's keys, which the writes then do again; if
		// memory-table updates show up in profiles, build the keys once and hand them to the writes.
		private void CheckUpdatedKeys(IValueManager manager, IRow newRow, Row oldClusteredKey, Row oldClusteredData)
		{
			foreach (NativeRowTree tree in NonClusteredIndexes)
				CheckUpdatedKey(manager, tree, newRow, oldClusteredKey, oldClusteredData);
			CheckUpdatedKey(manager, ClusteredIndex, newRow, oldClusteredKey, oldClusteredData);
		}
		
		private void CheckUpdatedKey(IValueManager manager, NativeRowTree tree, IRow newRow, Row oldClusteredKey, Row oldClusteredData)
		{
			if (!GetIsIndexAffected(tree.KeyRowType, newRow))
				return;

			Row oldKey = GetIndexData(manager, tree.KeyRowType, new IRow[]{oldClusteredKey, oldClusteredData});
			try
			{
				Row newKey = GetIndexData(manager, tree.KeyRowType, new IRow[]{newRow, oldClusteredKey, oldClusteredData});
				try
				{
					if
					(
						(tree.Compare(manager, tree.KeyRowType, (NativeRow)oldKey.AsNative, tree.KeyRowType, (NativeRow)newKey.AsNative) != 0)
							&& tree.ContainsKey(manager, (NativeRow)newKey.AsNative)
					)
						throw DuplicateKeyError(tree, new IndexException(IndexException.Codes.DuplicateKey));
				}
				finally
				{
					newKey.Dispose();
				}
			}
			finally
			{
				oldKey.Dispose();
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
							// Where the clustered tree is the only one written, its own check is all the atomicity there is to have
							if (IsNonClusteredIndexWritten(newRow, isClusteredIndexKeyAffected))
								CheckUpdatedKeys(manager, newRow, oldClusteredKey, oldClusteredData);

							// The clustered tree is written last, after this loop: oldClusteredData is its own entry, and every
							// other tree's keys are built from it.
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
												IndexUpdate(manager, tree, (NativeRow)oldIndexKey.AsNative, (NativeRow)newIndexKey.AsNative, (NativeRow)newIndexData.AsNative);
												newIndexKey.ValuesOwned = false;
												newIndexData.ValuesOwned = false;
											}
											else if (isIndexAffected)
											{
												IndexUpdate(manager, tree, (NativeRow)oldIndexKey.AsNative, (NativeRow)newIndexKey.AsNative, null);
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
						IndexUpdate(manager, ClusteredIndex, (NativeRow)oldClusteredKey.AsNative, (NativeRow)newClusteredKey.AsNative, (NativeRow)newClusteredData.AsNative);
						newClusteredKey.ValuesOwned = false;
						newClusteredData.ValuesOwned = false;
					}				
					else if (isClusteredIndexKeyAffected)
					{
						IndexUpdate(manager, ClusteredIndex, (NativeRow)oldClusteredKey.AsNative, (NativeRow)newClusteredKey.AsNative, null);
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

		/// <summary>
		/// Brings this table's trees back into step with its table variable, keeping the rows: drops each tree whose order the
		/// variable no longer offers, builds and fills one for each order it has gained, and rebuilds the table where the order
		/// its rows are physically kept in has itself changed. Does nothing where the orders are the ones the trees were built
		/// from.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The trees are derived from the table variable (<see cref="AccessPaths"/>) when the table is created, and an
		/// <c>alter table</c> that adds or drops a key or an order changes that answer afterwards. Without this the device goes
		/// on offering what the variable says while the table keeps what the variable said: a read in an added order finds no
		/// tree for the access path the plan claims, and a dropped order leaves a tree that every insert, update and delete
		/// maintains and nothing reads.
		/// </para>
		/// <para>
		/// Columns are the one part of the definition that cannot have moved - the memory device refuses an alteration that
		/// creates or drops one (MemoryDevice.InternalPrepare), and the engine refuses one that changes a column's type for
		/// any device (AlterTableVarNode.AlterColumns) - which is why <see cref="TableType"/> and <see cref="RowType"/> are
		/// left alone except where the whole table is rebuilt.
		/// </para>
		/// </remarks>
		// NOTE: the memory device's own rollback is a no-op - the engine's undo log drives it, see the accepted-tradeoff NOTE
		// in MemoryDeviceSession - so an alteration that is rolled back leaves the trees as the alteration made them. Where it
		// added an order, that is a tree maintained on every write that nothing reads. Where it took one away, or changed the order
		// the rows are kept in, the table variable offers an order again that no tree keeps and a read in it fails (measured
		// 2026-12-18). The reverse happens where an alteration this refuses is caught and its transaction committed: the trees
		// stay as they were and the catalog keeps the altered definition. Both are filed as
		// bug-rolling-back-an-alteration-leaves-a-memory-table-unreadable.
		public void Reconcile(IValueManager manager)
		{
			_lock.EnterWriteLock();
			try
			{
				InternalReconcile(manager);
			}
			finally
			{
				_lock.ExitWriteLock();
			}
		}

		private void InternalReconcile(IValueManager manager)
		{
			List<Schema.Order> accessPaths = AccessPaths(manager, TableVar);

			// The clustered tree holds the rows and both of its row types are derived from its key, so a change in the first
			// access path - which an alteration moving the DAE.IsClustered tag can make - is not a tree added or dropped but
			// every tree rebuilt.
			if (!accessPaths[0].Equals(ClusteredIndex.Key))
			{
				InternalRebuild(manager);
				return;
			}

			NativeRowTreeList reconciled = new NativeRowTreeList();
			foreach (NativeRowTree tree in NonClusteredIndexes)
				if (accessPaths.Contains(tree.Key))
					reconciled.Add(tree);

			// The rule Create builds trees by, asked of the trees that are left: one for each access path no remaining tree can
			// be read in, filled from the rows the table already holds. Filled before any tree is dropped, for the reason
			// InternalRebuild gives: dropping the clustering key can leave a key the server was told not to check as the new
			// one without moving the clustered tree, and the tree then built on that key can refuse a row.
			int remainingCount = reconciled.Count;
			try
			{
				for (int index = 1; index < accessPaths.Count; index++)
					if (!IsKept(accessPaths[index], reconciled))
					{
						NativeRowTree tree = NewNonClusteredIndex(accessPaths[index]);
						reconciled.Add(tree);
						InternalPopulate(manager, tree);
					}
			}
			catch
			{
				for (int index = remainingCount; index < reconciled.Count; index++)
					reconciled[index].Drop(manager);
				throw;
			}

			foreach (NativeRowTree tree in NonClusteredIndexes)
				if (!accessPaths.Contains(tree.Key))
					tree.Drop(manager);
			NonClusteredIndexes = reconciled;
		}

		/// <summary>Builds every tree afresh from the table variable, fills them from the rows the table holds, and replaces the old ones.</summary>
		/// <remarks>
		/// The new trees are filled before the old ones are dropped, because a row can be refused on the way: an alteration can make
		/// the clustering key one the server was told not to check, and the rows need not keep that promise. The error then leaves
		/// this table as it was, which is what its definition goes back to when the alteration's transaction is rolled back. Call
		/// with the write lock held.
		/// </remarks>
		private void InternalRebuild(IValueManager manager)
		{
			NativeTable rebuilt = new NativeTable(manager, TableVar, _fanout, _capacity);
			try
			{
				ForEachRow(manager, row => rebuilt.InternalInsert(manager, row));
			}
			catch
			{
				rebuilt.InternalDrop(manager);
				throw;
			}

			InternalDrop(manager);
			TableType = rebuilt.TableType;
			RowType = rebuilt.RowType;
			ClusteredIndex = rebuilt.ClusteredIndex;
			NonClusteredIndexes = rebuilt.NonClusteredIndexes;
			_rowCount = rebuilt._rowCount;
		}

		/// <summary>Inserts every row the table holds into the given tree. Call with the write lock held.</summary>
		private void InternalPopulate(IValueManager manager, NativeRowTree tree)
		{
			ForEachRow
			(
				manager,
				row =>
				{
					using (PendingInsert insert = FindInsert(manager, tree, row))
						insert.Write(manager);
				}
			);
		}

		/// <summary>
		/// Calls back for each row of the table, read out of the clustered tree. The row is disposed once the call returns, so a
		/// caller that keeps a row past it keeps a copy of its own. Call with the lock held.
		/// </summary>
		/// <remarks>
		/// The rows are read from the clustered tree's own chain of data nodes rather than through a <see cref="Scan"/>, because
		/// a scan takes the table's read lock and the two callers hold the write lock, which the lock refuses to recurse
		/// through.
		/// </remarks>
		private void ForEachRow(IValueManager manager, Action<IRow> action)
		{
			for (NativeRowTreeNode node = ClusteredIndex.Head; node != null; node = node.NextNode)
			{
				NativeRowTreeDataNode dataNode = (NativeRowTreeDataNode)node;
				for (int entryNumber = 0; entryNumber < dataNode.EntryCount; entryNumber++)
				{
					// The clustered tree holds each row as a key and a data row and owns the values of both; the wrappers over
					// them here do not, because the NativeRow constructor of Row leaves them unowned. Copying out of them gives
					// this row values of its own - CopyTo copies, whoever owns the source - which its Dispose then frees.
					Row row = new Row(manager, RowType);
					try
					{
						using (Row key = new Row(manager, ClusteredIndex.KeyRowType, dataNode.Keys[entryNumber]))
							key.CopyTo(row);
						using (Row data = new Row(manager, ClusteredIndex.DataRowType, dataNode.Rows[entryNumber]))
							data.CopyTo(row);

						action(row);
					}
					finally
					{
						row.Dispose();
					}
				}
			}
		}

		/// <summary>The tree that keeps this table in the given order, chosen under the read lock because a Truncate rebuilds the list of trees.</summary>
		/// <remarks>
		/// Fails where no tree can be read in the order, which is a defect in whoever chose it rather than anything the caller
		/// of the statement did: every order this table can be read in is one of <see cref="AccessPaths"/>, and that is also
		/// what the trees are built from. It is named so that the defect says which table and which order, where indexing the
		/// list of trees with the -1 of a failed lookup said only that an index was outside the bounds of an array.
		/// </remarks>
		internal NativeRowTree IndexFor(Schema.Order key)
		{
			_lock.EnterReadLock();
			try
			{
				return InternalIndexFor(key);
			}
			finally
			{
				_lock.ExitReadLock();
			}
		}

		/// <summary>As <see cref="IndexFor"/>, for a caller that holds the lock itself.</summary>
		private NativeRowTree InternalIndexFor(Schema.Order key)
		{
			if (key.Equivalent(ClusteredIndex.Key))
				return ClusteredIndex;

			int index = NonClusteredIndexes.IndexOf(key);
			if (index < 0)
				throw new RuntimeException(RuntimeException.Codes.NoAccessPathForOrder, TableVar.DisplayName, key.Name);

			return NonClusteredIndexes[index];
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
			// Through the named lookup, because a Reconcile can drop a tree rather than replace it: a scan left open on the
			// order an alteration has just taken away has no tree to move to, and saying which table and which order is the
			// whole point of that error.
			return index.IsClustered ? ClusteredIndex : InternalIndexFor(index.Key);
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
