/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections;

namespace Alphora.Dataphor.DAE.Runtime.Data
{
	using Alphora.Dataphor.DAE.Language.D4;
	using Alphora.Dataphor.DAE.Streams;
	using Alphora.Dataphor.DAE.Runtime;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using Alphora.Dataphor.DAE.Runtime.Instructions;
	using Alphora.Dataphor.DAE.Device.Memory;
	using Schema = Alphora.Dataphor.DAE.Schema;

    public abstract class RestrictTable : Table
    {
        public RestrictTable(RestrictNode node, Program program) : base(node, program){}
        
        public new RestrictNode Node { get { return (RestrictNode)_node; } }
		
		protected ITable _sourceTable;
		protected IRow _sourceRow;
        
        protected override void InternalOpen()
        {
			_sourceTable = (ITable)Node.Nodes[0].Execute(Program);
			_sourceRow = new Row(Manager, _sourceTable.DataType.RowType);
        }
        
        protected override void InternalClose()
        {
            if (_sourceRow != null)
            {
				_sourceRow.Dispose();
				_sourceRow = null;
            }

			if (_sourceTable != null)
			{
				_sourceTable.Dispose();
				_sourceTable = null;
			}
        }
        
        protected override void InternalSelect(IRow row)
        {
            _sourceTable.Select(row);
        }
    }
    
    public class FilterTable : RestrictTable
    {
		public FilterTable(RestrictNode node, Program program) : base(node, program) {}
		
		protected bool _bOF;
		
		protected override void InternalOpen()
		{
			base.InternalOpen();
			_bOF = true;
		}

        protected override void InternalReset()
        {
            _sourceTable.Reset();
            _bOF = true;
        }
        
        protected override bool InternalNext()
        {
            while (_sourceTable.Next())
            {
                _sourceTable.Select(_sourceRow);
                Program.Stack.Push(_sourceRow);
                try
                {
					object tempValue = Node.Nodes[1].Execute(Program);
					if ((tempValue != null) && (bool)tempValue)
					{
						_bOF = false;
					    return true;
					}
				}
				finally
				{
					Program.Stack.Pop();
				}
            }
            return false;
        }
        
        protected override bool InternalBOF()
        {
			return _bOF;
        }
        
        protected override bool InternalEOF()
        {
			if (_bOF)
			{
				InternalNext();
				if (_sourceTable.EOF())
					return true;
				else
				{
					if (_sourceTable.Supports(CursorCapability.BackwardsNavigable))
						_sourceTable.First();
					else
						_sourceTable.Reset();
					_bOF = true;
					return false;
				}
			}
			return _sourceTable.EOF();
        }
    }
    
    public class ScanKey : System.Object
    {
		public ScanKey(object argument, bool isExclusive) : base()
		{
			Argument = argument;
			IsExclusive = isExclusive;
		}
		
		public object Argument;
		public bool IsExclusive;
    }
    
    public class ScanTable : RestrictTable
    {
		public ScanTable(RestrictNode node, Program program) : base(node, program) {}
		
		protected bool _bOF;
		protected bool _eOF;

		protected IRow _firstKey;
		protected IRow _lastKey;

		protected bool _isFirstKeyExclusive;
		protected bool _isLastKeyExclusive;
		protected bool _isContradiction;
		public ScanKey[] _firstKeys;
		public ScanKey[] _lastKeys;
		
		public ScanDirection Direction; // ??
		
		protected void ResolveKeys()
		{
			if (Node.OpenConditionsUseFirstKey)
			{
				_firstKeys = new ScanKey[Node.ClosedConditions.Count + Node.OpenConditions.Count];
				_lastKeys = new ScanKey[Node.ClosedConditions.Count];
			}
			else
			{
				_firstKeys = new ScanKey[Node.ClosedConditions.Count];
				_lastKeys = new ScanKey[Node.ClosedConditions.Count + Node.OpenConditions.Count];

				// A row with no value satisfies no comparison, and comes before every value (RestrictNode.IsValidScanOrder has
				// the column ascending), so a range with no lower bound of its own starts after those rows.
				// NOTE: it steps over them one at a time. If a range over a column that is mostly nil turns out slow, search the
				// tree for the first value instead.
				if ((Node.OpenConditions.Count > 0) && Node.MayScanNils)
				{
					_firstKeys = new ScanKey[Node.ClosedConditions.Count + 1];
					_firstKeys[Node.ClosedConditions.Count] = new ScanKey(null, true);
				}
			}
		
			Program.Stack.Push(null); // var Dummy : Scalar?
			try
			{
				// NOTE: each of the claim's leading ClosedConditions.Count + OpenConditions.Count columns has to carry one of those
				// conditions, which RestrictNode.DetermineRestrictionAlgorithm establishes by making the source searchable by an order
				// the claim begins with. Where a claim ever leads with something else, the lookup below asks Conditions for a column it
				// does not hold, whose indexer answers by creating an empty entry - and then CreateKeys throws, finding no bound (K61).
				for (int index = 0; index < Node.ClosedConditions.Count + Node.OpenConditions.Count; index++)
				{
					Schema.OrderColumn orderColumn = Node.Order.Columns[index];
					ColumnConditions conditions = (index < Node.ClosedConditions.Count ? Node.ClosedConditions : Node.OpenConditions)[orderColumn.Column];

					// Every condition has to hold, so each one narrows the range, an equality at both ends.
					ScanKey lower = null;
					ScanKey upper = null;
					for (int conditionIndex = 0; conditionIndex < conditions.Count; conditionIndex++)
					{
						string instruction = conditions[conditionIndex].Instruction;
						ScanKey bound = new ScanKey(conditions[conditionIndex].Argument.Execute(Program), Instructions.IsExclusiveInstruction(instruction));

						// No row satisfies a comparison with a missing value
						if (bound.Argument == null)
						{
							_isContradiction = true;
							return;
						}

						if (!Instructions.IsLessInstruction(instruction) && ((lower == null) || IsNarrower(CompareKeyValues(bound.Argument, lower.Argument, orderColumn.Sort.CompareNode), bound)))
							lower = bound;

						if (!Instructions.IsGreaterInstruction(instruction) && ((upper == null) || IsNarrower(CompareKeyValues(upper.Argument, bound.Argument, orderColumn.Sort.CompareNode), bound)))
							upper = bound;
					}

					if ((lower != null) && (upper != null))
					{
						int compareValue = CompareKeyValues(lower.Argument, upper.Argument, orderColumn.Sort.CompareNode);
						if ((compareValue > 0) || ((compareValue == 0) && (lower.IsExclusive || upper.IsExclusive)))
						{
							_isContradiction = true;
							return;
						}
					}

					if (lower != null)
						_firstKeys[index] = lower;

					if (upper != null)
						_lastKeys[index] = upper;
				}
			}
			finally
			{
				Program.Stack.Pop();
			}
		}
		
		/// <summary>Whether a bound replaces the one at the same end of the range, given how far inside that one it is.</summary>
		private static bool IsNarrower(int compareValue, ScanKey bound)
		{
			return (compareValue > 0) || ((compareValue == 0) && bound.IsExclusive);
		}

		protected void CreateKeys()
		{
			Schema.RowType rowType;
			
			if (_firstKeys.Length > 0)
			{
				rowType = new Schema.RowType();
				for (int index = 0; index < _firstKeys.Length; index++)
					rowType.Columns.Add(Node.Order.Columns[index].Column.Column.Copy());
				_firstKey = new Row(Manager, rowType);
				for (int index = 0; index < _firstKeys.Length; index++)
					if (_firstKeys[index].Argument != null)
						_firstKey[index] = _firstKeys[index].Argument;

				_isFirstKeyExclusive = _firstKeys[_firstKeys.Length - 1].IsExclusive;
			}
			
			if (_lastKeys.Length > 0)
			{
				rowType = new Schema.RowType();
				for (int index = 0; index < _lastKeys.Length; index++)
					rowType.Columns.Add(Node.Order.Columns[index].Column.Column.Copy());
				_lastKey = new Row(Manager, rowType);
				for (int index = 0; index < _lastKeys.Length; index++)
					if (_lastKeys[index].Argument != null)
						_lastKey[index] = _lastKeys[index].Argument;
				
				_isLastKeyExclusive = _lastKeys[_lastKeys.Length - 1].IsExclusive;
			}
		}
		
		protected override void InternalOpen()
		{
			_isContradiction = false;
			ResolveKeys();
			if (!_isContradiction)
			{
				base.InternalOpen();
				CreateKeys();
				InternalFirst();
			}
			else
			{
				_bOF = true;
				_eOF = true;
			}
		}
		
        protected override void InternalClose()
        {
			if (_firstKey != null)
			{
				_firstKey.Dispose();
				_firstKey = null;
			}
			
			if (_lastKey != null)
			{
				_lastKey.Dispose();
				_lastKey = null;
			}
			base.InternalClose();
        }
        
        protected override void InternalReset()
        {
			Close();
			Open();
        }
        
        protected override bool InternalRefresh(IRow row)
        {
			InternalReset();
			if (row != null)
			{
				bool result = InternalFindKey(row, true);
				if (!result)
					InternalFindNearest(row);
				return result;
			}
			return false;
        }
        
        protected override bool InternalBOF()
        {
			return _bOF;
        }
        
        protected override bool InternalEOF()
        {
			return _eOF;
        }
        
        protected override void InternalFirst()
        {
			if (!_isContradiction)
			{
				_bOF = true;
				if (Direction == ScanDirection.Forward)
				{
					if (_firstKey != null)
					{
						_sourceTable.FindNearest(_firstKey);
						
						if (_isFirstKeyExclusive)
						{
							// navigate to the first key that is greater than the search key
							while (!_sourceTable.EOF())
							{
								IRow currentKey = _sourceTable.GetKey();
								try
								{
									if (CompareKeys(currentKey, _firstKey) > 0)
									{
										_sourceTable.Prior();
										break;
									}
									else
										_sourceTable.Next();
								}
								finally
								{
									currentKey.Dispose();
								}
							}
						}
						else
						{
							if (_sourceTable.EOF())
								_sourceTable.Prior();

							while (!_sourceTable.BOF())
							{
								IRow currentKey = _sourceTable.GetKey();
								try
								{
									if (CompareKeys(currentKey, _firstKey) < 0)
										break;
									else
										_sourceTable.Prior();
								}
								finally
								{
									currentKey.Dispose();
								}
							}
						}
					}
					else
						_sourceTable.First();
						
					_eOF = _sourceTable.EOF();
				}
				else
				{
					if (_lastKey != null)
					{
						if (!_sourceTable.FindKey(_firstKey))
						{
							_sourceTable.FindNearest(_firstKey);
							_sourceTable.Prior();
						}
						
						if (_isFirstKeyExclusive)
						{
							while (!_sourceTable.BOF())
							{
								IRow currentKey = _sourceTable.GetKey();
								try
								{
									if (CompareKeys(currentKey, _firstKey) > 0)
									{
										_sourceTable.Next();
										break;
									}
									else
										_sourceTable.Prior();
								}
								finally
								{
									currentKey.Dispose();
								}
							}
						}
						else
						{
							if (_sourceTable.BOF())
								_sourceTable.Next();

							while (!_sourceTable.EOF())
							{
								IRow currentKey = _sourceTable.GetKey();
								try
								{
									if (CompareKeys(currentKey, _firstKey) < 0)
										break;
									else
										_sourceTable.Next();
								}
								finally
								{
									currentKey.Dispose();
								}
							}
						}
					}
					else
						_sourceTable.Last();
						
					_eOF = _sourceTable.BOF();
				}

				InternalNext();
				if (Direction == ScanDirection.Forward)
					_sourceTable.Prior();
				else
					_sourceTable.Next();
				_bOF = true;
			}
        }
        
        protected override void InternalLast()
        {
			if (!_isContradiction)
			{
				_eOF = true;
				if (Direction == ScanDirection.Forward)
				{
					if (_lastKey != null)
					{
						if (!_sourceTable.FindKey(_lastKey))
						{
							_sourceTable.FindNearest(_lastKey);
							_sourceTable.Prior();
						}
						
						if (_isLastKeyExclusive)
						{
							while (!_sourceTable.BOF())
							{
								IRow currentKey = _sourceTable.GetKey();
								try
								{
									if (CompareKeys(currentKey, _lastKey) < 0)
									{
										_sourceTable.Next();
										break;
									}
									else
										_sourceTable.Prior();
								}
								finally
								{
									currentKey.Dispose();
								}
							}
						}
						else
						{
							if (_sourceTable.BOF())
								_sourceTable.Next();

							while (!_sourceTable.EOF())
							{
								IRow currentKey = _sourceTable.GetKey();
								try
								{
									if (CompareKeys(currentKey, _lastKey) > 0)
										break;
									else
										_sourceTable.Next();
								}
								finally
								{
									currentKey.Dispose();
								}
							}
						}
					}
					else
						_sourceTable.Last();
					_bOF = _sourceTable.BOF();
				}
				else
				{
					if (_lastKey != null)
					{
						_sourceTable.FindNearest(_lastKey);
						
						if (_isLastKeyExclusive)
						{
							while (!_sourceTable.EOF())
							{
								IRow currentKey = _sourceTable.GetKey();
								try
								{
									if (CompareKeys(currentKey, _lastKey) < 0)
									{
										_sourceTable.Prior();
										break;
									}
									else
										_sourceTable.Next();
								}
								finally
								{
									currentKey.Dispose();
								}
							}
						}
						else
						{
							if (_sourceTable.EOF())
								_sourceTable.Prior();
								
							while (!_sourceTable.BOF())
							{
								IRow currentKey = _sourceTable.GetKey();
								try
								{
									if (CompareKeys(currentKey, _lastKey) > 0)
										break;
									else
										_sourceTable.Prior();
								}
								finally
								{
									currentKey.Dispose();
								}
							}
						}
					}
					else
						_sourceTable.First();
					_bOF = _sourceTable.EOF();
				}
				InternalPrior();
				if (Direction == ScanDirection.Forward)
					_sourceTable.Next();
				else
					_sourceTable.Prior();
				_eOF = true;
			}
        }
        
        protected int CompareKeyValues(object keyValue1, object keyValue2, PlanNode compareNode)
        {
			Program.Stack.Push(keyValue1);
			Program.Stack.Push(keyValue2);
			int result = (int)compareNode.Execute(Program);
			Program.Stack.Pop();
			Program.Stack.Pop();
			return result;
        }
        
        protected int CompareKeys(IRow key1, IRow key2)
        {
			int result = 0;
			for (int index = 0; index < Node.Order.Columns.Count; index++)
			{
				if ((index >= key1.DataType.Columns.Count) || (index >= key2.DataType.Columns.Count))
					return result;
				else if (key1.HasValue(index))
					if (key2.HasValue(index))
						result = CompareKeyValues(key1[index], key2[index], Node.Order.Columns[index].Sort.CompareNode) * (Node.Order.Columns[index].Ascending ? 1 : -1);
					else
						result = Node.Order.Columns[index].Ascending ? 1 : -1;
				else
					if (key2.HasValue(index))
						result = Node.Order.Columns[index].Ascending ? -1 : 1;
					else
						result = 0;
				
				if (result != 0)
					return result;
			}
			return result;
        }
        
        protected bool IsGreater(IRow key1, IRow key2, bool isExclusive)
        {
			return CompareKeys(key1, key2) >= (isExclusive ? 0 : 1);
        }
        
		protected bool IsLess(IRow key1, IRow key2, bool isExclusive)
		{
			return CompareKeys(key1, key2) <= (isExclusive ? 0 : -1);
		}

        protected void CheckEOF()
        {
			if (!_eOF && (_lastKey != null) && !_sourceTable.BOF())
			{
				IRow key = _sourceTable.GetKey();
				try
				{
					_eOF = IsGreater(key, _lastKey, _isLastKeyExclusive);
				}
				finally
				{
					key.Dispose();
				}
			}
        }
        
        protected void CheckBOF()
        {
			if (!_bOF && (_firstKey != null) && !_sourceTable.EOF())
			{
				IRow key = _sourceTable.GetKey();
				try
				{
					_bOF = IsLess(key, _firstKey, _isFirstKeyExclusive);
				}
				finally
				{
					key.Dispose();
				}
			}
        }

        protected override bool InternalNext()
        {
			if (!_isContradiction)
			{
				if (Direction == ScanDirection.Forward)
				{
					if (_sourceTable.Next())
					{
						_bOF = false;
						_eOF = false;
					}
					else
					{
						_bOF = _sourceTable.BOF();
						_eOF = true;
					}
				}
				else
				{
					if (_sourceTable.Prior())
					{
						_bOF = false;
						_eOF = false;
					}
					else
					{
						_bOF = _sourceTable.EOF();
						_eOF = true;
					}
				}
				CheckEOF();
				return !_eOF;
			}
			return false;
        }
        
        protected override bool InternalPrior()
        {
			if (!_isContradiction)
			{
				if (Direction == ScanDirection.Forward)
				{
					if (_sourceTable.Prior())
					{
						_eOF = false;
						_bOF = false;
					}
					else
					{
						_eOF = _sourceTable.EOF();
						_bOF = true;
					}
				}
				else
				{
					if (_sourceTable.Next())
					{
						_eOF = false;
						_bOF = false;
					}
					else
					{
						_eOF = _sourceTable.BOF();
						_bOF = true;
					}
				}
				CheckBOF();
				return !_bOF;
			}
			return false;
        }
        
        protected override IRow InternalGetKey()
        {
			return _sourceTable.GetKey();
        }

		/// <summary>Whether the key has no value in the column of the open condition, which puts it before every row of a range that has no lower bound.</summary>
		/// <remarks>
		/// The source cannot be asked for such a key: a browse that leaves out the rows with no value in the column finds nothing
		/// at or after it. A range over this one asks for it, to start after those rows (ResolveKeys).
		/// </remarks>
		private bool IsBeforeEveryValue(IRow key)
		{
			int index = Node.ClosedConditions.Count;
			return (Node.OpenConditions.Count > 0) && !Node.OpenConditionsUseFirstKey && (index < key.DataType.Columns.Count) && !key.HasValue(index);
		}

		protected override bool InternalFindKey(IRow key, bool forward)
        {
			if (!_isContradiction)
			{
				IRow localKey = EnsureKeyRow(key);
				try
				{
					if ((_firstKey != null) && IsLess(localKey, _firstKey, _isFirstKeyExclusive))
						return false;
					else if ((_lastKey != null) && IsGreater(localKey, _lastKey, _isLastKeyExclusive))
						return false;
					else
					{
						if (_sourceTable.FindKey(localKey, forward))
						{
							_bOF = false;
							_eOF = false;
							return true;
						}
						else
							return false;
					}
				}
				finally
				{
					if (!Object.ReferenceEquals(localKey, key))
						localKey.Dispose();
				}
			}
			else
				return false;
        }
        
        protected override void InternalFindNearest(IRow key)
        {
			if (!_isContradiction)
			{
				IRow localKey = EnsurePartialKeyRow(key);
				try
				{
					if (localKey != null)
					{
						if (Direction == ScanDirection.Forward)
						{
							if ((_firstKey != null) && IsLess(localKey, _firstKey, _isFirstKeyExclusive))
							{
								InternalFirst();
								InternalNext();
							}
							else if ((_lastKey != null) && IsGreater(localKey, _lastKey, _isLastKeyExclusive))
							{
								InternalLast();
								InternalPrior();
							}
							else if (IsBeforeEveryValue(localKey))
							{
								InternalFirst();
								InternalNext();
							}
							else
							{
								_sourceTable.FindNearest(localKey);
								_bOF = _sourceTable.BOF();
								_eOF = _sourceTable.EOF();
							}
						}
						else
						{
							if ((_firstKey != null) && IsLess(localKey, _firstKey, _isFirstKeyExclusive))
							{
								InternalLast();
								InternalPrior();
							}
							else if ((_lastKey != null) && IsGreater(localKey, _lastKey, _isLastKeyExclusive))
							{
								InternalFirst();
								InternalNext();
							}
							else
							{
								if (IsKeyRow(localKey) && _sourceTable.FindKey(localKey))
								{
									_bOF = false;
									_eOF = false;
								}
								else
								{
									_sourceTable.FindNearest(localKey);
									_sourceTable.Prior();
									_bOF = _sourceTable.BOF();
									_eOF = _sourceTable.EOF();
								}
							}				
						}
					}
				}
				finally
				{
					if (!Object.ReferenceEquals(key, localKey))
						localKey.Dispose();
				}
			}
        }
    }
    
    public class SeekTable : RestrictTable
    {
		public SeekTable(RestrictNode node, Program program) : base(node, program) {}
		
		protected bool _bOF;
		protected bool _eOF;
		protected bool _rowFound;
		protected Row _keyRow;
		
		/// <summary>Looks the one row up, by a search row spanning the whole of the source's order.</summary>
		/// <remarks>
		/// This depends on an invariant nothing here can check: the order the source claims is the restriction's seek order and
		/// nothing more, so that there is one of Node.FirstKeyNodes per column of the row built below.
		/// RestrictNode.DetermineRestrictionAlgorithm is what establishes it, by choosing a seek only where the claim and the seek
		/// order are equal and scanning otherwise; the remark there says why the search row cannot simply be narrowed to the key's
		/// columns instead. No guard is added here on purpose - the compiler has already answered the question, and a claim longer
		/// than the conditions leaves FirstKeyNodes shorter than the row, which is the shape this would silently look up by a
		/// prefix.
		/// </remarks>
		protected override void InternalOpen()
		{
			base.InternalOpen();
			int FKeyCount = 0;
			_keyRow = new Row(Manager, new Schema.RowType(_sourceTable.Order.Columns));
			Program.Stack.Push(_keyRow);
			try
			{
				object var;
				for (int index = 0; index < Node.FirstKeyNodes.Length; index++)
				{
					var = Node.FirstKeyNodes[index].Argument.Execute(Program);
					if ((var != null))
					{
						_keyRow[index] = var;
						FKeyCount++;
					}
				}
			}
			finally
			{
				Program.Stack.Pop();
			}
			_rowFound = (FKeyCount > 0) && _sourceTable.FindKey(_keyRow);
			InternalFirst();
		}
		
		protected override void InternalClose()
		{
			if (_keyRow != null)
			{
				_keyRow.Dispose();
				_keyRow = null;
			}				   
			base.InternalClose();
		}

		protected override bool InternalBOF()
		{
			return _bOF;
		}		
		
		protected override bool InternalEOF()
		{
			return _eOF;
		}
		
		protected override bool InternalNext()
		{
			if (_bOF)
				_bOF = !_rowFound;
			else
				_eOF = true;
			return !_eOF;
		}
		
		protected override bool InternalPrior()
		{
			if (_eOF)
				_eOF = !_rowFound;
			else
				_bOF = true;
			return !_bOF;
		}
		
		protected override void InternalFirst()
		{
			_bOF = true;
			_eOF = !_rowFound;
		}
		
		protected override void InternalLast()
		{
			_eOF = true;
			_bOF = !_rowFound;
		}
		
		protected override void InternalReset()
		{
			_sourceTable.Reset();
			_rowFound = _sourceTable.FindKey(_keyRow);
			InternalFirst();
		}
    }
}