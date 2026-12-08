/*
	Dataphor
	© Copyright 2000-2018 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Alphora.Dataphor.DAE.Streams;

namespace Alphora.Dataphor.DAE.Runtime.Data
{
	/// <summary>A set of list elements, deduplicated by the element type's own D4 equality operator.</summary>
	/// <remarks>
	/// What the set holds is an element in the stack representation of the element type: the native value for a scalar
	/// element type, and a host value (Row, ListValue, TableValue) for every other. That is the representation
	/// EvaluateEqualitySort needs, because the comparison it runs is compiled against the element type and reads a row
	/// operand as IRow; it is also what ListValue's indexer hands out, so the caller has nothing to convert. Both
	/// representations are copied with DataValue.CopyValue and released with DataValue.DisposeValue, which handle
	/// either; the native-only DataValue.CopyNative / DisposeNative pair casts, and would throw on the host half.
	/// </remarks>
	public class NativeSet : System.Object
	{
		public NativeSet(Schema.IListType listType, Schema.Sort equalitySort) : base()
		{
			_listType = listType;
			_equalitySort = equalitySort;
			_equalityComparer = new NativeSetEqualityComparer(this);
			_elements = new HashSet<object>(_equalityComparer);
		}

		private Schema.IListType _listType;
		public Schema.IListType ListType { get { return _listType; } }

		private Schema.Sort _equalitySort;
		public Schema.Sort EqualitySort { get { return _equalitySort; } }

		private class NativeSetEqualityComparer : IEqualityComparer<object>
		{
			public NativeSetEqualityComparer(NativeSet nativeSet)
			{
				_nativeSet = nativeSet;
			}

			private NativeSet _nativeSet;

			public new bool Equals(object left, object right)
			{
				return _nativeSet.CompareEqual(_nativeSet._manager, left, right);
			}

			// A hash has to agree with the equality above, which is the element type's own D4 = operator. What .NET
			// makes of the value the engine holds agrees with it only where that hash is a hash of the contents: a
			// string or a boxed scalar. For everything else it is a hash of where the value lives - a StreamID hashes
			// as the number naming its stream, and a NativeRow, NativeList or NativeTable, or a host Row, ListValue or
			// TableValue, hashes by reference - so two equal values landed in different buckets and Equals was never
			// asked, and the set deduplicated nothing. Those all share one bucket instead, which leaves the equality
			// operator as the only thing that decides.
			// NOTE: one shared bucket makes a set of stream-backed or non-scalar values quadratic in the number of
			// distinct elements, and every comparison reads both values. Measured 2026-12-08: Distinct over an
			// all-distinct list(Binary) of 6-byte values cost +0.30 s at 200 elements, +0.50 s at 400, +1.78 s at 800
			// and +5.94 s at 1,600 over the same script with the call removed, and +24.2 s at 400 elements when the
			// values grew from 4 to 1,604 bytes. Nothing in the shipped tree calls Distinct at all, so this is free
			// today; if Distinct over a large list of pictures ever shows up as slow, the answer is to give the type
			// system a way to hash a value, not to put back a hash the type's equality does not stand behind. A cheap
			// bucket key such as the length of the stream is only correct where equality is byte equality, so it would
			// have to be asked of the type rather than assumed.
			// NOTE: deliberate limit at the other end - a scalar type whose own = disagrees with .NET equality on an
			// inline representation, a case-insensitive type over String say, still fails to deduplicate, because its
			// values keep hashing by contents. No such type exists anywhere in the tree, and closing it means either
			// never hashing (measured 2026-12-08: 8 s for an all-distinct list(String) of 5,000, against no measurable
			// cost at 20,000 with the branch below) or a hash declared in the type system. Revisit if D4 gains a way
			// for a type to declare a hash, or if a type with a custom equality operator meets Distinct.
			public int GetHashCode(object obj)
			{
				// StreamID is itself a struct, so it has to be answered before the ValueType branch below.
				if (obj is StreamID)
					return 0;
				return ((obj is string) || (obj is ValueType)) ? obj.GetHashCode() : 0;
			}
		}

		private NativeSetEqualityComparer _equalityComparer;
		private HashSet<object> _elements;
		
		internal IValueManager _manager; // Only used during the Add and Remove calls
		
		public bool CompareEqual(IValueManager manager, object index, object compare)
		{
			// If AIndexKeyRowType is null, the index key must have the structure of an index key,
			// Otherwise, the IndexKey row could be a subset of the actual index key.
			// In that case, AIndexKeyRowType is the RowType for the IndexKey row.
			// It is the caller's responsibility to ensure that the passed IndexKey RowType 
			// is a subset of the actual IndexKey with order intact.
			//Row LIndexKey = new Row(AManager, AIndexKeyRowType, AIndexKey);

			// If ACompareContext is null, the compare key must have the structure of an index key,
			// Otherwise the CompareKey could be a subset of the actual index key.
			// In that case, ACompareContext is the RowType for the CompareKey row.
			// It is the caller's responsibility to ensure that the passed CompareKey RowType 
			// is a subset of the IndexKey with order intact.
			//Row LCompareKey = new Row(AManager, ACompareKeyRowType, ACompareKey);

			return manager.EvaluateEqualitySort(_equalitySort, index, compare);

			//using (var indexValue = DataValue.FromNative(manager, _listType.ElementType, index))
			//{
			//	using (var compareValue = DataValue.FromNative(manager, _listType.ElementType, compare))
			//	{
			//		return manager.EvaluateEqualitySort(_equalitySort, indexValue, compareValue);
			//	}
			//}
		}
		
		public void Drop(IValueManager manager)
		{
			foreach (var element in _elements)
			{
				DisposeValue(manager, element);
			}
		}

		private void InternalAdd(IValueManager manager, object value)
		{
			_manager = manager;
			try
			{
				_elements.Add(value);
			}
			finally
			{
				_manager = null;
			}
		}
		
		private void InternalRemove(IValueManager manager, object value)
		{
			_manager = manager;
			try
			{
				_elements.Remove(value);
			}
			finally
			{
				_manager = null;
			}
		}

		private object InternalGet(IValueManager manager, object value)
		{
			_manager = manager;
			try
			{
				if (_elements.Contains(value))
				{
					return value;
				}

				return null;
			}
			finally
			{
				_manager = null;
			}
		}

		public HashSet<object>.Enumerator GetEnumerator()
		{
			return _elements.GetEnumerator();
		}

		public int Count()
		{
			return _elements.Count;
		}

		public bool Contains(IValueManager manager, object value)
		{
			return InternalGet(manager, value) != null;
		}

		public void Insert(IValueManager manager, object value)
		{
			InternalAdd(manager, value);
		}

		public void Update(IValueManager manager, object oldValue, object newValue)
		{
			DisposeValue(manager, oldValue);
			InternalRemove(manager, oldValue);

			if (newValue != null)
			{
				InternalAdd(manager, newValue);
			}
		}

		public void Delete(IValueManager manager, object value)
		{
			DisposeValue(manager, value);
			InternalRemove(manager, value);
		}

		public void DisposeValue(IValueManager manager, object value)
		{
			DataValue.DisposeValue(manager, value);
		}
	}
}
