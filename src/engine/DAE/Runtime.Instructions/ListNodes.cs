/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
#define NILPROPOGATION

using System;

namespace Alphora.Dataphor.DAE.Runtime.Instructions
{
	using System.Collections;
	using Alphora.Dataphor.DAE.Compiling;
	using Alphora.Dataphor.DAE.Compiling.Visitors;
	using Alphora.Dataphor.DAE.Language;
	using Alphora.Dataphor.DAE.Language.D4;
	using Alphora.Dataphor.DAE.Runtime;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using Schema = Alphora.Dataphor.DAE.Schema;

	public class ListNode : PlanNode
	{
		// ListType
		public Schema.ListType ListType { get { return (Schema.ListType)_dataType; } } 
		
		// DetermineDataType not used, ListNode.ListType is set by the compiler
		
		public override void DetermineCharacteristics(Plan plan)
		{
			IsLiteral = true;
			IsFunctional = true;
			IsDeterministic = true;
			IsRepeatable = true;
			IsNilable = false;
			for (int index = 0; index < NodeCount; index++)
			{
				IsLiteral = IsLiteral && Nodes[index].IsLiteral;
				IsFunctional = IsFunctional && Nodes[index].IsFunctional;
				IsDeterministic = IsDeterministic && Nodes[index].IsDeterministic;
				IsRepeatable = IsRepeatable && Nodes[index].IsRepeatable;
			} 
		}
		
		// Evaluate
		public override object InternalExecute(Program program)
		{
			ListValue list = new ListValue(program.ValueManager, ListType);
			try
			{
				for (int index = 0; index < NodeCount; index++)
				{
					object element = Nodes[index].Execute(program);
					list.Add(element);

					// The list copied the element, so the value this node produced is ours to release. Nothing asks a
					// selector's element nodes to lend (only the const operand branch asks), so the guard is here for
					// whoever changes that rather than for a path that runs today - without it, lending would mean
					// releasing a value a stack slot still holds.
					if (!Nodes[index].ReturnsByReference)
						DataValue.DisposeValue(program.ValueManager, element);
				}
			}
			catch
			{
				// An element node that raises leaves the elements already copied in a list nothing else will release.
				list.Dispose();
				throw;
			}
			return list;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			ListSelectorExpression expression = new ListSelectorExpression();
			expression.TypeSpecifier = ListType.EmitSpecifier(mode);
			for (int index = 0; index < NodeCount; index++)
				expression.Expressions.Add(Nodes[index].EmitStatement(mode));
			expression.Modifiers = Modifiers;
			return expression;
		}
	}

	// operator iIndexer(const AList : list, const AIndex : integer) : generic
	public class IndexerNode : BinaryInstructionNode
	{
		public bool ByReference;
		
		// NOTE: there is deliberately no SetByReference override to go with this. Nothing sets ByReference today, so
		// this node always copies the element and always answers false; the override is here so that whoever does set
		// the field meets the ownership rule rather than a silent leak - a borrowed element handed to a const operand
		// has to be declared, or the call releases a value the list still holds, which a list now does release.
		public override bool ReturnsByReference { get { return ByReference; } }
		
		public override void DetermineDataType(Plan plan)
		{
			base.DetermineDataType(plan);
			_dataType = ((Schema.ListType)Nodes[0].DataType).ElementType;
		}
		
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			#if NILPROPOGATION
			if (argument1 == null || argument2 == null)
				return null;
			#endif
			
			if (ByReference)
				return ((IList)argument1)[(int)argument2];

			return DataValue.CopyValue(program.ValueManager, ((IList)argument1)[(int)argument2]);
		}

		public override Statement EmitStatement(EmitMode mode)
		{
			D4IndexerExpression expression = new D4IndexerExpression();
			expression.Expression = (Expression)Nodes[0].EmitStatement(mode);
			expression.Indexer = (Expression)Nodes[1].EmitStatement(mode);
			expression.Modifiers = Modifiers;
			return expression;
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newIndexerNode = (IndexerNode)newNode;
			newIndexerNode.ByReference = ByReference;
		}
	}
	
	// operator Count(const AList : list) : integer;	
	public class ListCountNode : UnaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1)
		{
			#if NILPROPOGATION
			if (argument1 == null)
				return null;
			#endif
			
			return ((IList)argument1).Count;
		}
	}
	
	// operator Clear(var AList : list);
	public class ListClearNode : UnaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1)
		{
			((IList)argument1).Clear();
			return null;
		}
	}
	
	// operator Add(var AList : list, AValue : generic) : integer;
	public class ListAddNode : BinaryInstructionNode
	{
		public override void DetermineDataType(Plan plan)
		{
			if (!Nodes[1].DataType.Is(((Schema.IListType)Nodes[0].DataType).ElementType))
			{
				ConversionContext context = Compiler.FindConversionPath(plan, Nodes[1].DataType, ((Schema.IListType)Nodes[0].DataType).ElementType);
				Compiler.CheckConversionContext(plan, context);
				Nodes[1] = Compiler.ConvertNode(plan, Nodes[1], context);
			}

			Nodes[1] = Compiler.Upcast(plan, Nodes[1], ((Schema.IListType)Nodes[0].DataType).ElementType);
			base.DetermineDataType(plan);
		}
		
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			return ((IList)argument1).Add(argument2);
		}
	}
	
	// operator Insert(var AList : list, AValue : generic, AIndex : integer);
	public class ListInsertNode : TernaryInstructionNode
	{
		public override void DetermineDataType(Plan plan)
		{
			if (!Nodes[1].DataType.Is(((Schema.IListType)Nodes[0].DataType).ElementType))
			{
				ConversionContext context = Compiler.FindConversionPath(plan, Nodes[1].DataType, ((Schema.IListType)Nodes[0].DataType).ElementType);
				Compiler.CheckConversionContext(plan, context);
				Nodes[1] = Compiler.ConvertNode(plan, Nodes[1], context);
			}

			Nodes[1] = Compiler.Upcast(plan, Nodes[1], ((Schema.IListType)Nodes[0].DataType).ElementType);
			base.DetermineDataType(plan);
		}
		
		public override object InternalExecute(Program program, object argument1, object argument2, object argument3)
		{
			((IList)argument1).Insert((int)argument3, argument2);
			return null;
		}
	}
	
	// operator RemoveAt(var AList : list, const AIndex : integer);
	public class ListRemoveAtNode : BinaryInstructionNode
	{
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			((IList)argument1).RemoveAt((int)argument2);
			return null;
		}
	}
	
	public abstract class BaseListIndexOfNode : InstructionNode
	{
		public PlanNode _equalNode; // The equality node used to compare each item in the list against AValue
		
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			plan.Symbols.Push(new Symbol("AValue", Nodes[1].DataType));
			try
			{
				plan.Symbols.Push(new Symbol("ACompareValue", ((Schema.ListType)Nodes[0].DataType).ElementType));
				try
				{
					_equalNode = Compiler.CompileExpression(plan, new BinaryExpression(new IdentifierExpression("AValue"), Instructions.Equal, new IdentifierExpression("ACompareValue")));
				}
				finally
				{
					plan.Symbols.Pop();
				}
			}
			finally
			{
				plan.Symbols.Pop();
			}
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			base.InternalBindingTraversal(plan, visitor);
			plan.Symbols.Push(new Symbol("AValue", Nodes[1].DataType));
			try
			{
				plan.Symbols.Push(new Symbol("ACompareValue", ((Schema.ListType)Nodes[0].DataType).ElementType));
				try
				{
					#if USEVISIT
					_equalNode = visitor.Visit(plan, _equalNode);
					#else
					_equalNode.BindingTraversal(plan, visitor);
					#endif
				}
				finally
				{
					plan.Symbols.Pop();
				}
			}
			finally
			{
				plan.Symbols.Pop();
			}
		}

		protected object InternalSearch(Program program, IList list, object tempValue, int startIndex, int length, int incrementor)
		{
			if (length < 0)
				throw new RuntimeException(RuntimeException.Codes.InvalidLength, ErrorSeverity.Application);
			if (length == 0)
				return -1;

			int localStartIndex = Math.Max(Math.Min(startIndex, list.Count - 1), 0);
			int endIndex = Math.Max(Math.Min(startIndex + ((length - 1) * incrementor), list.Count - 1), 0);
			
			program.Stack.Push(tempValue);
			try
			{
				int index = localStartIndex;
				while (((incrementor > 0) && (index <= endIndex)) || ((incrementor < 0) && (index >= endIndex)))
				{
					program.Stack.Push(list[index]);
					try
					{
						object localTempValue = _equalNode.Execute(program);
						if ((localTempValue != null) && (bool)localTempValue)
							return index;
					}
					finally
					{
						program.Stack.Pop();
					}
					index += incrementor;
				}
			}
			finally
			{
				program.Stack.Pop();
			}

			return -1;
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			if (_equalNode != null)
			{
				var newBaseListIndexOfNode = (BaseListIndexOfNode)newNode;
				newBaseListIndexOfNode._equalNode = _equalNode.Clone();
			}
		}
	}

	// operator IndexOf(const AList : list, const AValue : generic);
	public class ListIndexOfNode : BaseListIndexOfNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			#if NILPROPOGATION
			if (arguments[0] == null || arguments[1] == null)
				return null;
			#endif
			
			IList list = (IList)arguments[0];
			return InternalSearch(program, list, arguments[1], 0, list.Count, 1);
		}
	}

	// operator IndexOf(const AList : list, const AValue : generic, const AStartIndex : Integer);
	public class ListIndexOfStartNode : BaseListIndexOfNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			#if NILPROPOGATION
			if (arguments[0] == null || arguments[1] == null || arguments[2] == null)
				return null;
			#endif
			
			IList list = (IList)arguments[0];
			return InternalSearch(program, list, arguments[1], (int)arguments[2], list.Count, 1);
		}
	}

	// operator IndexOf(const AList : list, const AValue : generic, const AStartIndex : Integer, const ALength : Integer);
	public class ListIndexOfStartLengthNode : BaseListIndexOfNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			#if NILPROPOGATION
			if (arguments[0] == null || arguments[1] == null || arguments[2] == null || arguments[3] == null)
				return null;
			#endif
			
			return InternalSearch(program, (IList)arguments[0], arguments[1], (int)arguments[2], (int)arguments[3], 1);
		}
	}

	// operator LastIndexOf(const AList : list, const AValue : generic);
	public class ListLastIndexOfNode : BaseListIndexOfNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			#if NILPROPOGATION
			if (arguments[0] == null || arguments[1] == null)
				return null;
			#endif
			
			IList list = (IList)arguments[0];
			return InternalSearch(program, list, arguments[1], list.Count - 1, list.Count, -1);
		}
	}

	// operator LastIndexOf(const AList : list, const AValue : generic, const AStartIndex : Integer);
	public class ListLastIndexOfStartNode : BaseListIndexOfNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			#if NILPROPOGATION
			if (arguments[0] == null || arguments[1] == null || arguments[2] == null)
				return null;
			#endif
			
			IList list = (IList)arguments[0];
			return InternalSearch(program, list, arguments[1], (int)arguments[2], list.Count, -1);
		}
	}

	// operator LastIndexOf(const AList : list, const AValue : generic, const AStartIndex : Integer, const ALength : Integer);
	public class ListLastIndexOfStartLengthNode : BaseListIndexOfNode
	{
		public override object InternalExecute(Program program, object[] arguments)
		{
			#if NILPROPOGATION
			if (arguments[0] == null || arguments[1] == null || arguments[2] == null || arguments[3] == null)
				return null;
			#endif
			
			return InternalSearch(program, (IList)arguments[0], arguments[1], (int)arguments[2], (int)arguments[3], -1);
		}
	}

	// operator Remove(var AList : list, const AValue : generic);
	public class ListRemoveNode : BinaryInstructionNode
	{
		public PlanNode _equalNode; // The equality node used to compare each item in the list against AValue
		
		public override void DetermineDataType(Plan plan)
		{
			base.DetermineDataType(plan);
			plan.Symbols.Push(new Symbol("AValue", Nodes[1].DataType));
			try
			{
				plan.Symbols.Push(new Symbol("ACompareValue", ((Schema.ListType)Nodes[0].DataType).ElementType));
				try
				{
					_equalNode = Compiler.CompileExpression(plan, new BinaryExpression(new IdentifierExpression("AValue"), Instructions.Equal, new IdentifierExpression("ACompareValue")));
				}
				finally
				{
					plan.Symbols.Pop();
				}
			}
			finally
			{
				plan.Symbols.Pop();
			}
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			base.InternalBindingTraversal(plan, visitor);
			plan.Symbols.Push(new Symbol("AValue", Nodes[1].DataType));
			try
			{
				plan.Symbols.Push(new Symbol("ACompareValue", ((Schema.ListType)Nodes[0].DataType).ElementType));
				try
				{
					#if USEVISIT
					_equalNode = visitor.Visit(plan, _equalNode);
					#else
					_equalNode.BindingTraversal(plan, visitor);
					#endif
				}
				finally
				{
					plan.Symbols.Pop();
				}
			}
			finally
			{
				plan.Symbols.Pop();
			}
		}
		
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			IList list = (IList)argument1;
			int listIndex = -1;
			program.Stack.Push(argument2);
			try
			{
				for (int index = 0; index < list.Count; index++)
				{
					program.Stack.Push(list[index]);
					try
					{
						object tempValue = _equalNode.Execute(program);
						if ((tempValue != null) && (bool)tempValue)
						{
							listIndex = index;
							break;
						}
					}
					finally
					{
						program.Stack.Pop();
					}
				}
			}
			finally
			{
				program.Stack.Pop();
			}

			list.RemoveAt(listIndex);
			return null;
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			if (_equalNode != null)
			{
				var newListRemoveNode = (ListRemoveNode)newNode;
				newListRemoveNode._equalNode = _equalNode.Clone();
			}
		}
	}
	
	// operator iEqual(const ALeftList : list, const ARightList : list) : Boolean;
	public class ListEqualNode : BinaryInstructionNode
	{
		public PlanNode _equalNode; // The equality node used to compare successive values in the lists
		
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			plan.Symbols.Push(new Symbol("ALeftValue", ((Schema.ListType)Nodes[0].DataType).ElementType));
			try
			{
				plan.Symbols.Push(new Symbol("ARightValue", ((Schema.ListType)Nodes[1].DataType).ElementType));
				try
				{
					_equalNode = Compiler.CompileExpression(plan, new BinaryExpression(new IdentifierExpression("ALeftValue"), Instructions.Equal, new IdentifierExpression("ARightValue")));
				}
				finally
				{
					plan.Symbols.Pop();
				}
			}
			finally
			{
				plan.Symbols.Pop();
			}
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			base.InternalBindingTraversal(plan, visitor);
			plan.Symbols.Push(new Symbol("ALeftValue", ((Schema.ListType)Nodes[0].DataType).ElementType));
			try
			{
				plan.Symbols.Push(new Symbol("ARightValue", ((Schema.ListType)Nodes[1].DataType).ElementType));
				try
				{
					#if USEVISIT
					_equalNode = visitor.Visit(plan, _equalNode);
					#else
					_equalNode.BindingTraversal(plan, visitor);
					#endif
				}
				finally
				{
					plan.Symbols.Pop();
				}
			}
			finally
			{
				plan.Symbols.Pop();
			}
		}
		
		public override object InternalExecute(Program program, object argument1, object argument2)
		{
			IList leftList = (IList)argument1;
			IList rightList = (IList)argument2;
			#if NILPROPOGATION
			if ((leftList == null) || (rightList == null))
				return null;
			#endif
			
			bool listsEqual = leftList.Count == rightList.Count;
			if (listsEqual)
			{
				for (int index = 0; index < leftList.Count; index++)
				{
					program.Stack.Push(leftList[index]);
					try
					{
						program.Stack.Push(rightList[index]);
						try
						{
							object tempValue = _equalNode.Execute(program);
							#if NILPROPOGATION
							if ((tempValue == null))
								return null;
							#endif

							listsEqual = (bool)tempValue;
							if (!listsEqual)
								break;
						}
						finally
						{
							program.Stack.Pop();
						}
					}
					finally
					{
						program.Stack.Pop();
					}
				}
			}

			return listsEqual;
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			if (_equalNode != null)
			{
				var newListEqualNode = (ListEqualNode)newNode;
				newListEqualNode._equalNode = _equalNode.Clone();
			}
		}
	}

	// operator ToTable(const AList : list) : table
	// operator ToTable(const AList : list, const AColumnName : Name) : table
	// operator ToTable(const AList : list, const AColumnName : Name, const ASequenceName : Name) : table
	public class ListToTableNode : TableNode
	{
		public const string DefaultColumnName = "value";
		public const string DefaultSequenceName = "sequence";

		private bool _isListOfRows = false;
		
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			_dataType = new Schema.TableType();
			_tableVar = new Schema.ResultTableVar(plan, this);
			_tableVar.Owner = plan.User;
			
			Schema.ListType listType = (Schema.ListType)Nodes[0].DataType;
			if (listType.ElementType is Schema.RowType)
			{
				// If given a list of rows, use the row's columns for the table
				_isListOfRows = true;
				foreach (Schema.Column column in ((Schema.RowType)listType.ElementType).Columns)
					DataType.Columns.Add(column.Copy());
			}
			else
			{
				// Determine the name for the value column
				string columnName = DefaultColumnName;
				if (Nodes.Count >= 2)
				{
					columnName = (string)plan.EvaluateLiteralArgument(Nodes[1], "AColumnName");
					SystemNameSelectorNode.CheckValidName(columnName);
				}
				
				DataType.Columns.Add(new Schema.Column(columnName, listType.ElementType));
			}

			// Determine the sequence column name
			string sequenceName = DefaultSequenceName;
			if (Nodes.Count == 3)
			{
				sequenceName = (string)plan.EvaluateLiteralArgument(Nodes[2], "ASequenceName");
				SystemNameSelectorNode.CheckValidName(sequenceName);
			}
			
			// Add sequence column and make it the key
			int sequencePrefix = 0;
			while (DataType.Columns.ContainsName(BuildName(sequenceName, sequencePrefix)))
				sequencePrefix++;
			Schema.Column sequenceColumn = new Schema.Column(BuildName(sequenceName, sequencePrefix), plan.DataTypes.SystemInteger);
			DataType.Columns.Add(sequenceColumn);
			_tableVar.EnsureTableVarColumns();
			_tableVar.Keys.Add(new Schema.Key(plan.GetNextObjectID(), new Schema.TableVarColumn[] { _tableVar.Columns[sequenceColumn.Name] }));

			TableVar.DetermineRemotable(plan.CatalogDeviceSession);
			Order = Compiler.FindClusteringOrder(plan, TableVar);
			
			// Ensure the order exists in the orders list
			if (!TableVar.Orders.Contains(Order))
				TableVar.Orders.Add(Order);
		}

		private static string BuildName(string sequenceName, int sequencePrefix)
		{
			return sequenceName + (sequencePrefix == 0 ? "" : sequencePrefix.ToString());
		}
		
		public override object InternalExecute(Program program)
		{
			LocalTable result = new LocalTable(this, program);
			try
			{
				result.Open();
				
				IList listValue = Nodes[0].Execute(program) as IList;
				try
				{
					if (_isListOfRows)
					{
						for (int index = 0; index < listValue.Count; index++)
						{
							IRow row = new Row(program.ValueManager, DataType.RowType);
							(listValue[index] as IRow).CopyTo(row);
							row[DataType.RowType.Columns.Count - 1] = index;
							result.Insert(row);
						}
					}
					else
					{
						for (int index = 0; index < listValue.Count; index++)
						{
							Row row = new Row(program.ValueManager, DataType.RowType);
							row[0] = listValue[index];
							row[1] = index;
							result.Insert(row);
						}
					}
				}
				finally
				{
					if (listValue is IDisposable)
						((IDisposable)listValue).Dispose();
				}
				
				result.First();
				
				return result;
			}
			catch
			{
				result.Dispose();
				throw;
			}
		}
	}
	
	// operator Distinct(const AList : list) : list
	public class DistinctListNode : UnaryInstructionNode
	{
		private Schema.Sort _equalitySort;
		public Schema.Sort EqualitySort
		{
			get { return _equalitySort; }
			set { _equalitySort = value; }
		}
		
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			_dataType = new Schema.ListType(((Schema.ListType)Nodes[0].DataType).ElementType);
			_equalitySort = Compiler.GetEqualitySort(plan, ((Schema.ListType)_dataType).ElementType);
			plan.AttachDependency(_equalitySort);
		}
		
		public override object InternalExecute(Program program, object argument1)
		{
			IList sourceList = (IList)argument1;
			#if NILPROPOGATION
			if (sourceList == null)
				return null;
			#endif

			// TODO: This would be better as a SetValue, but for now, managing a set to perform the distinct will have to do
			ListValue result = new ListValue(program.ValueManager, (Schema.IListType)_dataType);
			try
			{
				NativeSet set = new NativeSet((Schema.IListType)_dataType, _equalitySort);
				try
				{
					for (int index = 0; index < sourceList.Count; index++)
					{
						if (!set.Contains(program.ValueManager, sourceList[index]))
						{
							// The set releases every element it holds when it is dropped, so what goes into it is a copy
							// rather than the source list's own element: the source list still owns that, and the result
							// takes a copy of its own. Handing the set the element itself released, on the drop below, a
							// value both lists were still pointing at.
							set.Insert(program.ValueManager, DataValue.CopyValue(program.ValueManager, sourceList[index]));
							result.Add(sourceList[index]);
						}
					}
				}
				finally
				{
					set.Drop(program.ValueManager);
				}
			}
			catch
			{
				if (result is IDisposable)
					((IDisposable)result).Dispose();
				throw;
			}

			return result;
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			if (_equalitySort != null)
			{
				var newDistinctListNode = (DistinctListNode)newNode;
				newDistinctListNode._equalitySort = _equalitySort;
			}
		}
	}

	// operator ToList(const ATable : cursor) : list
	public class TableToListNode : InstructionNodeBase
	{
		public override void DetermineDataType(Plan plan)
		{
			if (Nodes[0].DataType is Schema.CursorType)
			{
				_dataType = new Schema.ListType(((Schema.CursorType)Nodes[0].DataType).TableType.RowType);
			}
			else
			{
				_dataType = new Schema.ListType(((Schema.ITableType)Nodes[0].DataType).RowType);
			}
		}
		
		protected bool CursorNext(Program program, Cursor cursor)
		{
			cursor.SwitchContext(program);
			try
			{
				return cursor.Table.Next();
			}
			finally
			{
				cursor.SwitchContext(program);
			}
		}
		
		protected IRow CursorSelect(Program program, Cursor cursor)
		{
			cursor.SwitchContext(program);
			try
			{
				return cursor.Table.Select();
			}
			finally
			{
				cursor.SwitchContext(program);
			}
		}

		public override object InternalExecute(Program program)
		{
			if (Nodes[0].DataType is Schema.CursorType)
			{
				Cursor cursor = program.CursorManager.GetCursor(((CursorValue)Nodes[0].Execute(program)).ID);
				try
				{
					ListValue listValue = new ListValue(program.ValueManager, (Schema.IListType)_dataType);
					try
					{
						while (CursorNext(program, cursor))
						{
							// The list copies the row, so the row the cursor selected is ours to release.
							using (IRow row = CursorSelect(program, cursor))
								listValue.Add(row);
						}
					}
					catch
					{
						// The rows already copied in are the list's, so a raise part way through releases them here rather
						// than leaving a list nothing will dispose.
						listValue.Dispose();
						throw;
					}

					return listValue;
				}
				finally
				{
					program.CursorManager.CloseCursor(cursor.ID);
				}
			}
			else
			{
				var source = Nodes[0].Execute(program);
				var sourceTable = source as ITable;
				if (sourceTable == null)
					sourceTable = ((TableValue)source).OpenCursor();

				try
				{
					ListValue listValue = new ListValue(program.ValueManager, (Schema.IListType)_dataType);
					try
					{
						while (sourceTable.Next())
						{
							using (IRow row = sourceTable.Select())
								listValue.Add(row);
						}
					}
					catch
					{
						listValue.Dispose();
						throw;
					}

					return listValue;
				}
				finally
				{
					sourceTable.Close();
					if (source is TableValue)
						((TableValue)source).Dispose();
				}
			}
		}
	}

	// ListForEachNode
	//	Nodes[0] - Iteration Expression
	//	Nodes[1] - Return Expression
	public class ListForEachNode : PlanNode
	{
		public ListForEachNode() : base()
		{
			IsBreakable = true;
		}
		
		private ForEachExpression _expression;
		public ForEachExpression Expression
		{
			get { return _expression; }
			set { _expression = value; }
		}
		
		private Schema.IDataType _variableType;
		public Schema.IDataType VariableType
		{
			get { return _variableType; }
			set { _variableType = value; }
		}
		
		private int _location;
		public int Location
		{
			get { return _location; }
			set { _location = value; }
		}

		private bool _isMany;
		public bool IsMany
		{
			get { return _isMany; }
			set { _isMany = value; }
		}

		/// <summary>Whether this loop releases the value its loop variable's slot already holds before lending the slot the row or element the iterator owns.</summary>
		/// <remarks>
		/// A slot normally owns its value, so the loan has to be paid for: the displaced value is the slot's
		/// own and nothing else would free it. The two slots whose value is not the loop's to release, and why,
		/// are at Compiler.LendForEachTarget, which is what sets this.
		/// </remarks>
		private bool _releaseTargetBeforeLending;
		public bool ReleaseTargetBeforeLending
		{
			get { return _releaseTargetBeforeLending; }
			set { _releaseTargetBeforeLending = value; }
		}

		/// <remarks>
		/// Everything the compiler puts on this node, not only the borrowed flag: a copy that lost the expression, the
		/// variable's type or the stack location would bind to the wrong slot. Nothing clones a foreach today - Clone
		/// is reached only from the nodes that copy a comparison or a call's result allocation, neither of which can
		/// hold one - so this is for whoever makes it reachable.
		/// </remarks>
		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newListForEachNode = (ListForEachNode)newNode;
			newListForEachNode._expression = _expression;
			newListForEachNode._variableType = _variableType;
			newListForEachNode._location = _location;
			newListForEachNode._isMany = _isMany;
			newListForEachNode._releaseTargetBeforeLending = _releaseTargetBeforeLending;
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			#if USEVISIT
			Nodes[0] = visitor.Visit(plan, Nodes[0]);
			#else
			Nodes[0].BindingTraversal(plan, visitor);
			#endif
			if (_expression.VariableName == String.Empty)
				plan.EnterRowContext();
			try
			{
				if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
					plan.Symbols.Push(new Symbol(_expression.VariableName, _variableType));
				try
				{
					if ((_expression.VariableName != String.Empty) && !_expression.IsAllocation)
					{
						int columnIndex;
						Location = Compiler.ResolveVariableIdentifier(plan, _expression.VariableName, out columnIndex);
						if (Location < 0)
							throw new CompilerException(CompilerException.Codes.UnknownIdentifier, _expression.VariableName);
							
						if (columnIndex >= 0)
							throw new CompilerException(CompilerException.Codes.InvalidColumnBinding, _expression.VariableName);
					}

					#if USEVISIT
					Nodes[1] = visitor.Visit(plan, Nodes[1]);
					#else
					Nodes[1].BindingTraversal(plan, visitor);
					#endif
				}
				finally
				{
					if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
						plan.Symbols.Pop();
				}
			}
			finally
			{
				if (_expression.VariableName == String.Empty)
					plan.ExitRowContext();
			}
		}
		
		public override void DetermineDataType(Plan plan)
		{
			// A ForEach List Node always returns a list
			if (Nodes[1].DataType is Schema.ListType)
			{
				_isMany = true;
				_dataType = new Schema.ListType(((Schema.ListType)Nodes[1].DataType).ElementType);
			}
			else
			{
				_dataType = new Schema.ListType(Nodes[1].DataType);
			}
		}
		
		private bool CursorNext(Program program, Cursor cursor)
		{
			cursor.SwitchContext(program);
			try
			{
				return cursor.Table.Next();
			}
			finally
			{
				cursor.SwitchContext(program);
			}
		}
		
		private void CursorSelect(Program program, Cursor cursor, Row row)
		{
			cursor.SwitchContext(program);
			try
			{
				cursor.Table.Select(row);
			}
			finally
			{
				cursor.SwitchContext(program);
			}
		}
		
		public override object InternalExecute(Program program)
		{
			ListValue listValue = new ListValue(program.ValueManager, (Schema.IListType)_dataType);
			try
			{
				Iterate(program, listValue);
			}
			catch
			{
				// The elements already copied in are the list's, so a raise part way through the iteration releases them
				// here rather than leaving a list nothing will dispose - the same reason the list selector disposes its
				// partial list.
				listValue.Dispose();
				throw;
			}

			return listValue;
		}

		/// <summary>Runs the iteration, adding to the given list what the return expression produces each time.</summary>
		private void Iterate(Program program, ListValue listValue)
		{
			if (Nodes[0].DataType is Schema.ICursorType)
			{
				CursorValue cursorValue = (CursorValue)Nodes[0].Execute(program);
				Cursor cursor = program.CursorManager.GetCursor(cursorValue.ID);
				try
				{
					int stackIndex = 0;
					if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
						program.Stack.Push(null);
					else
						stackIndex = Location;
					try
					{
						// The loop's one release: the value the slot holds now is the slot's own, and every Poke after
						// this one displaces the row the loop is lending. The compiler sets the flag only for a loop
						// over a variable the enclosing block declared, and only where that slot's value is the loop's
						// to release; see ReleaseTargetBeforeLending.
						if (_releaseTargetBeforeLending)
							program.Stack.PokeOwned(stackIndex, null, program.ValueManager);
						using (Row row = new Row(program.ValueManager, (Schema.IRowType)_variableType))
						{
							program.Stack.Poke(stackIndex, row);
							try
							{
								while (CursorNext(program, cursor))
								{
									try
									{
										// The loan is renewed at the top of every turn: the body may have stored something else in
										// this slot, and the loop variable has to hold the row this turn is on from the top of the
										// turn. A plain Poke, not PokeOwned, because the loop goes on reading into this one row -
										// see the NOTE on AssignmentNode's borrowed branch in ImperativeNodes.cs.
										program.Stack.Poke(stackIndex, row);
										CursorSelect(program, cursor, row);
										var returnResult = Nodes[1].Execute(program);
										if (returnResult != null)
										{
											try
											{
												// The list copies what it is given, in both shapes: a many-valued return goes in element by
												// element and a single-valued one whole. Either way the value the return expression produced is
												// this node's to release - the many-valued shape always released it, and the single-valued one
												// used to hand it to the list instead, which then released none of it.
												if (returnResult is IList)
													for (int resultIndex = 0; resultIndex < ((IList)returnResult).Count; resultIndex++)
														listValue.Add(((IList)returnResult)[resultIndex]);
												else
													listValue.Add(returnResult);
											}
											finally
											{
												DataValue.DisposeValue(program.ValueManager, returnResult);
											}
										}
									}
									catch (ContinueError) {}
								}
							}
							finally
							{
								program.Stack.Poke(stackIndex, null); // TODO: Stack imbalance if the iteration statement allocates a variable - reproduced and filed as
								// bug-a-loop-body-that-declares-a-variable-unbalances-the-stack
							}
						}
					}
					finally
					{
						if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
							program.Stack.Pop();
					}
				}
				catch (BreakError) {}
				finally
				{
					program.CursorManager.CloseCursor(cursorValue.ID);
				}
			}
			else
			{
				IList tempValue = (IList)Nodes[0].Execute(program);
				if (tempValue != null)
				{
					try
					{
						int stackIndex = 0;
						if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
							program.Stack.Push(null);
						else
							stackIndex = Location;
						
						try
						{
							// The loop's one release: the value the slot holds now is the slot's own, and every Poke after
							// this one displaces the element the list still owns. The compiler sets the flag only for a loop
							// over a variable the enclosing block declared, and only where that slot's value is the loop's
							// to release; see ReleaseTargetBeforeLending.
							if (_releaseTargetBeforeLending)
								program.Stack.PokeOwned(stackIndex, null, program.ValueManager);
							for (int index = 0; index < tempValue.Count; index++)
							{
								try
								{
									// Select iteration value
									program.Stack.Poke(stackIndex, tempValue[index]);
									var returnResult = Nodes[1].Execute(program);
									if (returnResult != null)
									{
										try
										{
											// The list copies what it is given, in both shapes: a many-valued return goes in element by
											// element and a single-valued one whole. Either way the value the return expression produced is
											// this node's to release - the many-valued shape always released it, and the single-valued one
											// used to hand it to the list instead, which then released none of it.
											if (returnResult is IList)
												for (int resultIndex = 0; resultIndex < ((IList)returnResult).Count; resultIndex++)
													listValue.Add(((IList)returnResult)[resultIndex]);
											else
												listValue.Add(returnResult);
										}
										finally
										{
											DataValue.DisposeValue(program.ValueManager, returnResult);
										}
									}
								}
								catch (ContinueError) {}
							}
						}
						finally
						{
							// The slot was lent an element the list owns, so it is nulled rather than released, and nulled on
							// every path out - which is what the cursor branch above has always done. The release below is the
							// list's, and the two together release each element once.
							program.Stack.Poke(stackIndex, null);
							if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
								program.Stack.Pop();
						}
					}
					catch (BreakError) {}
					finally
					{
						// This node evaluated the list, so this node releases it. Nothing asks a foreach's source node to
						// lend - only the const operand branch asks - so reading a list variable here produced a copy; the
						// guard is for whoever changes that rather than for a path that runs today.
						if (!Nodes[0].ReturnsByReference)
							DataValue.DisposeValue(program.ValueManager, tempValue);
					}
				}
			}
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			ForEachExpression expression = new ForEachExpression();
			expression.IsAllocation = _expression.IsAllocation;
			expression.VariableName = _expression.VariableName;
			if (Nodes[0] is CursorNode)
			{
				CursorSelectorExpression cursorSelectorExpression = (CursorSelectorExpression)Nodes[0].EmitStatement(mode);
				expression.Expression = cursorSelectorExpression.CursorDefinition;
			}
			else
				expression.Expression = new CursorDefinition((Expression)Nodes[0].EmitStatement(mode));
			
			expression.Return = (Expression)Nodes[1].EmitStatement(mode);	
			
			return expression;
		}
	}

	// TableForEachNode -- Used when the source is a table and the return is a row
	//	Nodes[0] - Iteration Expression
	//	Nodes[1] - Return Expression
	// NOTE: accepted tradeoff - the compiler cannot reach this class. Compiler.CompileForEachExpression always builds
	// a ListForEachNode and its own TODO is the decision that was never made, and nothing in the engine, the libraries
	// or the tests names this type. Deleting it was weighed along with the other dead compiled files and declined,
	// because DAERegister.GetClasses() in Register.cs registers every PlanNode subclass under a D4 class name, so this
	// class is published as System.TableForEachNode and removing it would retire a name from a compatibility surface
	// this project does not change without a ticket that says so. Revisit when a ticket deliberately retires that class
	// name - as the unreachable redefine implementation was retired - or when that compiler TODO is settled.
	// It is kept in step with ListForEachNode and ForEachNode by hand meanwhile, because the three hold one copy each
	// of the same lending code and a fix applied to only two of the three is the thing to prevent.
	public class TableForEachNode : TableNode
	{
		public TableForEachNode() : base()
		{
			IsBreakable = true;
		}
		
		private ForEachExpression _expression;
		public ForEachExpression Expression
		{
			get { return _expression; }
			set { _expression = value; }
		}
		
		private Schema.IDataType _variableType;
		public Schema.IDataType VariableType
		{
			get { return _variableType; }
			set { _variableType = value; }
		}
		
		private int _location;
		public int Location
		{
			get { return _location; }
			set { _location = value; }
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			#if USEVISIT
			Nodes[0] = visitor.Visit(plan, Nodes[0]);
			#else
			Nodes[0].BindingTraversal(plan, visitor);
			#endif
			if (_expression.VariableName == String.Empty)
				plan.EnterRowContext();
			try
			{
				if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
					plan.Symbols.Push(new Symbol(_expression.VariableName, _variableType));
				try
				{
					if ((_expression.VariableName != String.Empty) && !_expression.IsAllocation)
					{
						int columnIndex;
						Location = Compiler.ResolveVariableIdentifier(plan, _expression.VariableName, out columnIndex);
						if (Location < 0)
							throw new CompilerException(CompilerException.Codes.UnknownIdentifier, _expression.VariableName);
							
						if (columnIndex >= 0)
							throw new CompilerException(CompilerException.Codes.InvalidColumnBinding, _expression.VariableName);
					}

					#if USEVISIT
					Nodes[1] = visitor.Visit(plan, Nodes[1]);
					#else
					Nodes[1].BindingTraversal(plan, visitor);
					#endif
				}
				finally
				{
					if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
						plan.Symbols.Pop();
				}
			}
			finally
			{
				if (_expression.VariableName == String.Empty)
					plan.ExitRowContext();
			}
		}
		
		/// <summary>Whether this loop releases the value its loop variable's slot already holds before lending the slot the row or element the iterator owns.</summary>
		/// <remarks>
		/// A slot normally owns its value, so the loan has to be paid for: the displaced value is the slot's
		/// own and nothing else would free it. The two slots whose value is not the loop's to release, and why,
		/// are at Compiler.LendForEachTarget, which is what sets this.
		/// </remarks>
		private bool _releaseTargetBeforeLending;
		public bool ReleaseTargetBeforeLending
		{
			get { return _releaseTargetBeforeLending; }
			set { _releaseTargetBeforeLending = value; }
		}

		/// <remarks>
		/// Everything the compiler puts on this node, not only the borrowed flag: a copy that lost the expression, the
		/// variable's type or the stack location would bind to the wrong slot. Nothing clones a foreach today - Clone
		/// is reached only from the nodes that copy a comparison or a call's result allocation, neither of which can
		/// hold one - so this is for whoever makes it reachable.
		/// </remarks>
		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newTableForEachNode = (TableForEachNode)newNode;
			newTableForEachNode._expression = _expression;
			newTableForEachNode._variableType = _variableType;
			newTableForEachNode._location = _location;
			newTableForEachNode._releaseTargetBeforeLending = _releaseTargetBeforeLending;
		}

		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			// A ForEach TableNode returns a table of the same type as the row type of the return
			_dataType = new Schema.TableType();
			_tableVar = new Schema.ResultTableVar(plan, this);
			_tableVar.Owner = plan.User;

			Schema.RowType rowType = (Schema.RowType)Nodes[1].DataType;
			foreach (Schema.Column column in rowType.Columns)
				DataType.Columns.Add(column.Copy());

			_tableVar.EnsureTableVarColumns();

			Schema.Key key = new Schema.Key(plan.GetNextObjectID());
			key.IsInherited = true;
			foreach (Schema.TableVarColumn column in TableVar.Columns)
				key.Columns.Add(column);
			TableVar.Keys.Add(key);

			TableVar.DetermineRemotable(plan.CatalogDeviceSession);
			Order = Compiler.FindClusteringOrder(plan, TableVar);
			
			// Ensure the order exists in the orders list
			if (!TableVar.Orders.Contains(Order))
				TableVar.Orders.Add(Order);
		}
		
		private bool CursorNext(Program program, Cursor cursor)
		{
			cursor.SwitchContext(program);
			try
			{
				return cursor.Table.Next();
			}
			finally
			{
				cursor.SwitchContext(program);
			}
		}
		
		private void CursorSelect(Program program, Cursor cursor, Row row)
		{
			cursor.SwitchContext(program);
			try
			{
				cursor.Table.Select(row);
			}
			finally
			{
				cursor.SwitchContext(program);
			}
		}

		// TODO: Convert this to pipelined execution when possible...
		public override object InternalExecute(Program program)
		{
			LocalTable result = new LocalTable(this, program);
			try
			{
				result.Open();
				
				if (Nodes[0].DataType is Schema.ICursorType)
				{
					CursorValue cursorValue = (CursorValue)Nodes[0].Execute(program);
					Cursor cursor = program.CursorManager.GetCursor(cursorValue.ID);
					try
					{
						int stackIndex = 0;
						if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
							program.Stack.Push(null);
						else
							stackIndex = Location;
						try
						{
							// The loop's one release: the value the slot holds now is the slot's own, and every Poke after
							// this one displaces the row the loop is lending. The compiler sets the flag only for a loop
							// over a variable the enclosing block declared, and only where that slot's value is the loop's
							// to release; see ReleaseTargetBeforeLending.
							if (_releaseTargetBeforeLending)
								program.Stack.PokeOwned(stackIndex, null, program.ValueManager);
							using (Row row = new Row(program.ValueManager, (Schema.IRowType)_variableType))
							{
								program.Stack.Poke(stackIndex, row);
								try
								{
									while (CursorNext(program, cursor))
									{
										try
										{
											// The loan is renewed at the top of every turn: the body may have stored something else in
											// this slot, and the loop variable has to hold the row this turn is on from the top of the
											// turn. A plain Poke, not PokeOwned, because the loop goes on reading into this one row -
											// see the NOTE on AssignmentNode's borrowed branch in ImperativeNodes.cs.
											program.Stack.Poke(stackIndex, row);
											CursorSelect(program, cursor, row);
											var resultRow = Nodes[1].Execute(program) as IRow;
											if (resultRow != null)
												result.Insert(resultRow);
											
										}
										catch (ContinueError) {}
									}
								}
								finally
								{
									program.Stack.Poke(stackIndex, null); // TODO: Stack imbalance if the iteration statement allocates a variable - reproduced and filed as
									// bug-a-loop-body-that-declares-a-variable-unbalances-the-stack
								}
							}
						}
						finally
						{
							if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
								program.Stack.Pop();
						}
					}
					catch (BreakError) {}
					finally
					{
						program.CursorManager.CloseCursor(cursorValue.ID);
					}
				}
				else
				{
					IList tempValue = (IList)Nodes[0].Execute(program);
					if (tempValue != null)
					{
						try
						{
							int stackIndex = 0;
							if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
								program.Stack.Push(null);
							else
								stackIndex = Location;
						
							try
							{
								// The loop's one release: the value the slot holds now is the slot's own, and every Poke after
								// this one displaces the element the list still owns. The compiler sets the flag only for a loop
								// over a variable the enclosing block declared, and only where that slot's value is the loop's
								// to release; see ReleaseTargetBeforeLending.
								if (_releaseTargetBeforeLending)
									program.Stack.PokeOwned(stackIndex, null, program.ValueManager);
								for (int index = 0; index < tempValue.Count; index++)
								{
									try
									{
										// Select iteration value
										program.Stack.Poke(stackIndex, tempValue[index]);
										var resultRow = Nodes[1].Execute(program) as IRow;
										if (resultRow != null)
											result.Insert(resultRow);
									}
									catch (ContinueError) {}
								}
							}
							finally
							{
								// The slot was lent an element the list owns, so it is nulled rather than released, and nulled
								// on every path out - which is what the cursor branch above has always done. The release below
								// is the list's, and the two together release each element once.
								program.Stack.Poke(stackIndex, null);
								if ((_expression.VariableName == String.Empty) || _expression.IsAllocation)
									program.Stack.Pop();
							}
						}
						catch (BreakError) {}
						finally
						{
							// This node evaluated the list, so this node releases it. Nothing asks a foreach's source node
							// to lend - only the const operand branch asks - so reading a list variable here produced a
							// copy; the guard is for whoever changes that rather than for a path that runs today.
							if (!Nodes[0].ReturnsByReference)
								DataValue.DisposeValue(program.ValueManager, tempValue);
						}
					}
				}

				
				result.First();
				
				return result;
			}
			catch
			{
				result.Dispose();
				throw;
			}
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			ForEachExpression expression = new ForEachExpression();
			expression.IsAllocation = _expression.IsAllocation;
			expression.VariableName = _expression.VariableName;
			if (Nodes[0] is CursorNode)
			{
				CursorSelectorExpression cursorSelectorExpression = (CursorSelectorExpression)Nodes[0].EmitStatement(mode);
				expression.Expression = cursorSelectorExpression.CursorDefinition;
			}
			else
				expression.Expression = new CursorDefinition((Expression)Nodes[0].EmitStatement(mode));
			
			expression.Return = (Expression)Nodes[1].EmitStatement(mode);	
			
			return expression;
		}
	}
}
