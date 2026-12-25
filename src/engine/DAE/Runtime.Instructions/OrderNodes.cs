/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
#define USEINCLUDENILSWITHBROWSE
#define UseReferenceDerivation
#define UseElaborable
	
using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Collections;

namespace Alphora.Dataphor.DAE.Runtime.Instructions
{
	using Alphora.Dataphor.DAE.Language;
	using Alphora.Dataphor.DAE.Language.D4;
	using Alphora.Dataphor.DAE.Compiling;
	using Alphora.Dataphor.DAE.Server;
	using Alphora.Dataphor.DAE.Runtime;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using Alphora.Dataphor.DAE.Runtime.Instructions;
	using Alphora.Dataphor.DAE.Device.ApplicationTransaction;
	using Schema = Alphora.Dataphor.DAE.Schema;
	using System.Collections.Generic;

	public abstract class BaseOrderNode : UnaryTableNode
    {
		protected Schema.Order _requestedOrder;
		public Schema.Order RequestedOrder
		{
			get { return _requestedOrder; }
			set { _requestedOrder = value; }
		}
		
		protected CursorCapability _requestedCapabilities;
		public CursorCapability RequestedCapabilities
		{
			get { return _requestedCapabilities; }
			set { _requestedCapabilities = value; }
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			return Nodes[0].EmitStatement(mode);
		}
		
		public override void InferPopulateNode(Plan plan)
		{
			if (SourceNode.PopulateNode != null)
				_populateNode = SourceNode.PopulateNode;
		}
		
		protected bool _isAccelerator;
		public bool IsAccelerator
		{
			get { return _isAccelerator; }
			set { _isAccelerator = value; }
		}
		
		public override void DetermineDataType(Plan plan)		 
		{
			DetermineModifiers(plan);
			_dataType = new Schema.TableType();
			_tableVar = new Schema.ResultTableVar(plan, this);
			_tableVar.Owner = plan.User;
			_tableVar.InheritMetaData(SourceTableVar.MetaData);

			CopyTableVarColumns(SourceTableVar.Columns);
			
			DetermineRemotable(plan);

			CopyKeys(plan, SourceTableVar.Keys);
			CopyOrders(plan, SourceTableVar.Orders);

			#if UseReferenceDerivation
			#if UseElaborable
			if (plan.CursorContext.CursorCapabilities.HasFlag(CursorCapability.Elaborable))
			#endif
				CopyReferences(plan, SourceTableVar);
			#endif
			
			DetermineOrder(plan);
			
			// Ensure the order exists in the orders list
			if (!TableVar.Orders.Contains(Order))
				TableVar.Orders.Add(Order);
		}
		
		public virtual void DetermineOrder(Plan plan)
		{
			// Set up the order columns
			Order = new Schema.Order(plan.GetNextObjectID(), _requestedOrder.MetaData);
			Order.IsInherited = false;

			Schema.OrderColumn newColumn;			
			Schema.OrderColumn column;
			for (int index = 0; index < _requestedOrder.Columns.Count; index++)
			{
				column = _requestedOrder.Columns[index];
				newColumn = new Schema.OrderColumn(TableVar.Columns[column.Column], column.Ascending, column.IncludeNils);
				newColumn.Sort = column.Sort;
				newColumn.IsDefaultSort = column.IsDefaultSort;
				Error.AssertWarn(newColumn.Sort != null, "Sort is null");
				if (newColumn.IsDefaultSort)
					plan.AttachDependency(newColumn.Sort);
				else
				{
					if (newColumn.Sort.HasDependencies())
						plan.AttachDependencies(newColumn.Sort.Dependencies);
				}
				Order.Columns.Add(newColumn);
			}
			
			Compiler.EnsureOrderUnique(plan, TableVar, Order);

			// A browse an application wrote leaves out the rows with no value in a column of its order, unless the column says
			// include nil. Nothing else does, and its order has to say so: a browse the engine adds, to go backwards or to search,
			// reads by it, and a client opens its list again from the order the cursor reported.
			if (!HasRowsOfWrittenBrowse(this))
				foreach (Schema.OrderColumn orderColumn in Order.Columns)
					orderColumn.IncludeNils = true;
		}

		/// <summary>Whether the node returns the rows of a browse by that an application wrote: the browse itself, or the copy a static or countable cursor makes of it.</summary>
		private static bool HasRowsOfWrittenBrowse(PlanNode node)
		{
			return node is BrowseNode browseNode ? !browseNode.IsAccelerator : (node is CopyNode) && HasRowsOfWrittenBrowse(node.Nodes[0]);
		}
    }
    
	// operator iOrder(presentation{}) : presentation{}    
    public class OrderNode : BaseOrderNode
    {
		protected int _sequenceColumnIndex = -1;
		public int SequenceColumnIndex { get { return _sequenceColumnIndex; } }
		
		protected IncludeColumnExpression _sequenceColumn;
		public IncludeColumnExpression SequenceColumn
		{
			get { return _sequenceColumn; }
			set { _sequenceColumn = value; }
		}
		
		// physical access path used by the order node when device supported
		protected Schema.Order _physicalOrder;
		public Schema.Order PhysicalOrder 
		{ 
			get { return _physicalOrder; } 
			set { _physicalOrder = value; } 
		}
		
		// direction of the physical access path usage
		protected ScanDirection _scanDirection;
		public ScanDirection ScanDirection 
		{ 
			get { return _scanDirection; } 
			set { _scanDirection = value; } 
		}
		
		public override void DetermineDataType(Plan plan)
		{
			base.DetermineDataType(plan);

			if (_sequenceColumn != null)
			{
				Schema.TableVarColumn column =
					Compiler.CompileIncludeColumnExpression
					(
						plan,
						_sequenceColumn,
						Keywords.Sequence,
						plan.DataTypes.SystemInteger,
						Schema.TableVarColumnType.Sequence
					);
				DataType.Columns.Add(column.Column);
				TableVar.Columns.Add(column);
				_sequenceColumnIndex = TableVar.Columns.Count - 1;

				Schema.Key sequenceKey = new Schema.Key(plan.GetNextObjectID());
				sequenceKey.IsInherited = true;
				sequenceKey.Columns.Add(column);
				TableVar.Keys.Add(sequenceKey);
			}
		}
		
		public override void DetermineCursorBehavior(Plan plan)
		{
			_requestedCursorType = plan.CursorContext.CursorType;
			_cursorIsolation = plan.CursorContext.CursorIsolation;

			if (ShouldExecute())
			{
				_cursorType = CursorType.Static;
				_cursorCapabilities = 
					CursorCapability.Navigable | 
					CursorCapability.BackwardsNavigable |
					CursorCapability.Bookmarkable |
					CursorCapability.Searchable |
					CursorCapability.Countable |
					(
						(plan.CursorContext.CursorCapabilities & CursorCapability.Updateable) & 
						(SourceNode.CursorCapabilities & CursorCapability.Updateable)
					) |
					(
						plan.CursorContext.CursorCapabilities & SourceNode.CursorCapabilities & CursorCapability.Elaborable
					);
			}
			else
			{
				_cursorType = SourceNode.CursorType;
				_cursorCapabilities = SourceNode.CursorCapabilities;
				CopyDeviceSequence(SourceNode);
			}
		}
		
		private bool ShouldExecute()
		{
			// Only execute the order if it is required
			// i.e., if the source node has no ordering, or the source node's ordering is not equivalent to this order, or there is some capability requested of this node that is not provided by the source node
			return (SourceNode.Order == null) || !Order.Equivalent(SourceNode.Order) || ((SourceNode.CursorCapabilities & RequestedCapabilities) != RequestedCapabilities);
		}
		
		public override object InternalExecute(Program program)
		{
			if (ShouldExecute())
			{
				OrderTable table = new OrderTable(this, program);
				try
				{
					table.Open();
					return table;
				}
				catch
				{
					table.Dispose();
					throw;
				}
			}
			
			return SourceNode.Execute(program);
		}
		
		public override void JoinApplicationTransaction(Program program, IRow row)
		{
			if (_sequenceColumnIndex >= 0)
			{
				// Exclude any columns from AKey which were included by this node
				Schema.RowType rowType = new Schema.RowType();
				foreach (Schema.Column column in row.DataType.Columns)
					if (SourceNode.DataType.Columns.ContainsName(column.Name))
						rowType.Columns.Add(column.Copy());

				Row localRow = new Row(program.ValueManager, rowType);
				try
				{
					row.CopyTo(localRow);
					SourceNode.JoinApplicationTransaction(program, localRow);
				}
				finally
				{
					localRow.Dispose();
				}
			}
			else
				base.JoinApplicationTransaction(program, row);
		}

		public override Statement EmitStatement(EmitMode mode)
		{
			if (IsAccelerator)
				return Nodes[0].EmitStatement(mode);
			else
			{
				OrderExpression orderExpression = new OrderExpression();
				orderExpression.Expression = (Expression)Nodes[0].EmitStatement(mode);
				for (int index = 0; index < RequestedOrder.Columns.Count; index++)
					orderExpression.Columns.Add(RequestedOrder.Columns[index].EmitStatement(mode));
				return orderExpression;
			}
		}
    }

	// operator iCopy(const AValue : table) : table
	// operator iCopy(const AValue : presentation) : presentation
    public class CopyNode : BaseOrderNode // Internal node used to materialize an intermediate result set, used to ensure static cursors and certain cursor capabilities like countable
    {
		public override void DetermineCursorBehavior(Plan plan)
		{
			_cursorType = CursorType.Static;
			_requestedCursorType = plan.CursorContext.CursorType;
			_cursorCapabilities = 
				CursorCapability.Navigable | 
				CursorCapability.BackwardsNavigable |
				CursorCapability.Bookmarkable |
				CursorCapability.Searchable |
				CursorCapability.Countable |
				(
					(plan.CursorContext.CursorCapabilities & CursorCapability.Updateable) & 
					(SourceNode.CursorCapabilities & CursorCapability.Updateable)
				) |
				(
					plan.CursorContext.CursorCapabilities & SourceNode.CursorCapabilities & CursorCapability.Elaborable
				);
			_cursorIsolation = plan.CursorContext.CursorIsolation;
		}
		
		public override object InternalExecute(Program program)
		{
			CopyTable table = new CopyTable(this, program);
			try
			{
				table.Open();
				return table;
			}
			catch
			{
				table.Dispose();
				throw;
			}
		}
    }
    
	public class BrowseVariant
	{
		public BrowseVariant() : base(){}
		public BrowseVariant(PlanNode node, int originIndex, bool forward, bool inclusive) : base()
		{
			_node = node;
			_originIndex = originIndex;
			_forward = forward;
			_inclusive = inclusive;
		}
		
		private PlanNode _node;
		public PlanNode Node { get { return _node; } set { _node = value; } }
		
		private int _originIndex = -1;
		public int OriginIndex { get { return _originIndex; } set { _originIndex = value; } }
		
		private bool _forward;
		public bool Forward { get { return _forward; } set { _forward = value; } }
		
		private bool _inclusive;
		public bool Inclusive { get { return _inclusive; } set { _inclusive = value; } }
	}
	
	public class BrowseVariants : List
	{		
		public new BrowseVariant this[int index]
		{
			get { return (BrowseVariant)base[index]; }
			set { base[index] = value; }
		}
		
		public BrowseVariant this[int originIndex, bool forward, bool inclusive]
		{
			get
			{
				int index = IndexOf(originIndex, forward, inclusive);
				if (index >= 0)
					return this[index];
				throw new RuntimeException(RuntimeException.Codes.BrowseVariantNotFound, originIndex.ToString(), forward.ToString(), inclusive.ToString());
			}
		}
		
		public int IndexOf(int originIndex, bool forward, bool inclusive)
		{
			BrowseVariant browseVariant;
			for (int index = 0; index < Count; index++)
			{
				browseVariant = this[index];
				if ((browseVariant.OriginIndex == originIndex) && (browseVariant.Forward == forward) && (browseVariant.Inclusive == inclusive))
					return index;
			}
			return -1;
		}
	}
	
    public class BrowseNode : BaseOrderNode
    {
		public BrowseNode() : base()
		{
			IgnoreUnsupported = true;
		}
		
		public override void DetermineCursorBehavior(Plan plan)
		{
			// Each browse variant is a statement that ends in this order, so a source the device answers makes it the device's.
			if (SourceNode.DeviceSupported)
				DetermineDeviceSequence(plan, SourceNode.Device);
			else if ((SourceNode.Order != null) && Order.Equivalent(SourceNode.Order))
				CopyDeviceSequence(SourceNode);

			_cursorType = SourceNode.CursorType;
			_requestedCursorType = plan.CursorContext.CursorType;
			_cursorCapabilities = 
				CursorCapability.Navigable | 
				CursorCapability.BackwardsNavigable |
				CursorCapability.Bookmarkable |
				CursorCapability.Searchable |
				(
					(plan.CursorContext.CursorCapabilities & CursorCapability.Updateable) & 
					(SourceNode.CursorCapabilities & CursorCapability.Updateable)
				) |
				(
					plan.CursorContext.CursorCapabilities & SourceNode.CursorCapabilities & CursorCapability.Elaborable
				);
			_cursorIsolation = plan.CursorContext.CursorIsolation;
		}
		
		public override void DetermineAccessPath(Plan plan)
		{
			base.DetermineAccessPath(plan);
			if ((_cursorCapabilities & CursorCapability.Updateable) == 0)
				_symbols = Compiler.SnapshotSymbols(plan);
		}
		
		public override void BindToProcess(Plan plan)
		{
			foreach (BrowseVariant variant in _browseVariants)
				variant.Node.BindToProcess(plan);
			if (_runNode != null)
				_runNode.BindToProcess(plan);
			base.BindToProcess(plan);
		}
		
		/*
			for each column in the order descending
				if the current order column is also in the origin
					[or]
					for each column in the origin less than the current order column
						[and] 
						current origin column = current origin value
                        
					[and]
					if the current order column is ascending xor the requested set is forward
						if requested set is inclusive and current order column is the last origin column
							current order column <= current origin value
						else
							current order column < current origin value
					else
						if requested set is inclusive and the current order column is the last origin column
							current order column >= current origin value
						else
							current order column > current origin value
                            
					for each column in the order greater than the current order column
						if the current order column does not include nulls
							and current order column is not null
				else
					if the current order column does not include nulls
						[and] current order column is not null
		*/

		// The columnName and columnNames below are what the order's columns are called where the condition is put, which is not
		// what this node calls them once the condition is beneath a rename. The origin keeps this node's names.
		protected Expression EmitBrowseColumnExpression(Schema.OrderColumn column, string columnName, string instruction)
		{
			Expression expression = 
				new BinaryExpression
				(
					new IdentifierExpression(columnName),
					instruction, 
					new IdentifierExpression(Schema.Object.Qualify(column.Column.Name, Keywords.Origin))
				);
				
			if (column.Column.IsNilable && column.IncludeNils)
			{
				switch (instruction)
				{
					case Instructions.Equal :
						expression =
							new BinaryExpression
							(
								new BinaryExpression
								(
									EmitBrowseNilExpression(columnName, true),
									Instructions.And,
									EmitOriginNilExpression(column.Column, true)
								),
								Instructions.Or,
								expression
							);
					break;
					
					case Instructions.InclusiveGreater :
						expression =
							new BinaryExpression
							(
								EmitOriginNilExpression(column.Column, true),
								Instructions.Or,
								expression
							);
					break;
					
					case Instructions.Greater :
						expression =
							new BinaryExpression
							(
								new BinaryExpression
								(
									EmitOriginNilExpression(column.Column, true),
									Instructions.And,
									EmitBrowseNilExpression(columnName, false)
								),
								Instructions.Or,
								expression
							);
					break;
					
					case Instructions.InclusiveLess :
						expression =
							new BinaryExpression
							(
								EmitBrowseNilExpression(columnName, true),
								Instructions.Or,
								expression
							);
					break;

					case Instructions.Less :
						expression =
							new BinaryExpression
							(
								new BinaryExpression
								(
									EmitBrowseNilExpression(columnName, true),
									Instructions.And,
									EmitOriginNilExpression(column.Column, false)
								),
								Instructions.Or,
								expression
							);
					break;
				}
			}
			
			return expression;
		}
		
		protected PlanNode EmitBrowseColumnNode(Plan plan, Schema.OrderColumn column, string instruction)
		{
			PlanNode node = 
				Compiler.EmitBinaryNode
				(
					plan, 
					Compiler.EmitIdentifierNode(plan, column.Column.Name), 
					instruction, 
					Compiler.EmitIdentifierNode(plan, Schema.Object.Qualify(column.Column.Name, Keywords.Origin))
				);
				
			if (column.Column.IsNilable && column.IncludeNils)
			{
				switch (instruction)
				{
					case Instructions.Equal :
						node =
							Compiler.EmitBinaryNode
							(
								plan,
								Compiler.EmitBinaryNode
								(
									plan,
									EmitBrowseNilNode(plan, column.Column, true),
									Instructions.And,
									EmitOriginNilNode(plan, column.Column, true)
								),
								Instructions.Or,
								node
							);
					break;
					
					case Instructions.InclusiveGreater :
						node =
							Compiler.EmitBinaryNode
							(
								plan,
								EmitOriginNilNode(plan, column.Column, true),
								Instructions.Or,
								node
							);
					break;
					
					case Instructions.Greater :
						node =
							Compiler.EmitBinaryNode
							(
								plan,
								Compiler.EmitBinaryNode
								(
									plan,
									EmitOriginNilNode(plan, column.Column, true),
									Instructions.And,
									EmitBrowseNilNode(plan, column.Column, false)
								),
								Instructions.Or,
								node
							);
					break;
					
					case Instructions.InclusiveLess :
						node =
							Compiler.EmitBinaryNode
							(
								plan,
								EmitBrowseNilNode(plan, column.Column, true),
								Instructions.Or,
								node
							);
					break;

					case Instructions.Less :
						node =
							Compiler.EmitBinaryNode
							(
								plan,
								Compiler.EmitBinaryNode
								(
									plan,
									EmitBrowseNilNode(plan, column.Column, true),
									Instructions.And,
									EmitOriginNilNode(plan, column.Column, false)
								),
								Instructions.Or,
								node
							);
					break;
				}
			}
			
			return node;
		}

		protected Expression EmitBrowseNilExpression(string columnName, bool isNil)
		{
			if (isNil)
			{
				return new CallExpression("IsNil", new Expression[] { new IdentifierExpression(columnName) });
			}
			else
			{
				return new UnaryExpression(Instructions.Not, EmitBrowseNilExpression(columnName, true));
			}
		}

		protected PlanNode EmitBrowseNilNode(Plan plan, Schema.TableVarColumn column, bool isNil)
		{
			if (isNil)
			{
				return 
					Compiler.EmitCallNode
					(
						plan, 
						"IsNil",
						new PlanNode[]{Compiler.EmitIdentifierNode(plan, column.Name)}
					);
			}
			else
			{
				return 
					Compiler.EmitUnaryNode
					(
						plan,
						Instructions.Not,
						EmitBrowseNilNode(plan, column, true)
					);
			}
		}

		protected Expression EmitOriginNilExpression(Schema.TableVarColumn column, bool isNil)
		{
			if (isNil)
				return new CallExpression("IsNil", new Expression[] { new IdentifierExpression(Schema.Object.Qualify(column.Name, Keywords.Origin)) });
			else
				return new UnaryExpression(Instructions.Not, EmitOriginNilExpression(column, true));
		}
		
		protected PlanNode EmitOriginNilNode(Plan plan, Schema.TableVarColumn column, bool isNil)
		{
			if (isNil)
				return
					Compiler.EmitCallNode
					(
						plan, 
						"IsNil", 
						new PlanNode[]{Compiler.EmitIdentifierNode(plan, Schema.Object.Qualify(column.Name, Keywords.Origin))}
					);
			else
				return
					Compiler.EmitUnaryNode
					(
						plan,
						Instructions.Not,
						EmitOriginNilNode(plan, column, true)
					);
		}

		protected Expression EmitBrowseComparisonExpression
		(
			Schema.Order order,
			string[] columnNames,
			bool forward,
			bool inclusive,
			int originIndex
		)
		{
			Expression expression = null;
			Schema.OrderColumn originColumn = order.Columns[originIndex];
			if (originColumn.Ascending != forward)
			{
				if (inclusive && (originIndex == order.Columns.Count - 1))
					expression = EmitBrowseColumnExpression(originColumn, columnNames[originIndex], Instructions.InclusiveLess);
				else
					expression = EmitBrowseColumnExpression(originColumn, columnNames[originIndex], Instructions.Less);
			}
			else
			{
				if (inclusive && (originIndex == order.Columns.Count - 1))
					expression = EmitBrowseColumnExpression(originColumn, columnNames[originIndex], Instructions.InclusiveGreater);
				else
					expression = EmitBrowseColumnExpression(originColumn, columnNames[originIndex], Instructions.Greater);
			}

			return expression;
		}
        
		protected PlanNode EmitBrowseComparisonNode
		(
			Plan plan,
			Schema.Order order, 
			bool forward, 
			bool inclusive, 
			int originIndex
		)
		{
			PlanNode node = null;
			Schema.OrderColumn originColumn = order.Columns[originIndex];
			if (originColumn.Ascending != forward)
			{
				if (inclusive && (originIndex == order.Columns.Count - 1))
					node = EmitBrowseColumnNode(plan, originColumn, Instructions.InclusiveLess);
				else
					node = EmitBrowseColumnNode(plan, originColumn, Instructions.Less);
			}
			else
			{
				if (inclusive && (originIndex == order.Columns.Count - 1))
					node = EmitBrowseColumnNode(plan, originColumn, Instructions.InclusiveGreater);
				else
					node = EmitBrowseColumnNode(plan, originColumn, Instructions.Greater);
			}
			return node;
		}

		protected Expression EmitBrowseOriginExpression
		(
			Schema.Order order,
			string[] columnNames,
			bool forward,
			bool inclusive,
			int originIndex
		)
		{
			Expression expression = null;
			for (int index = 0; index < originIndex; index++)
			{
				Expression equalExpression = EmitBrowseColumnExpression(order.Columns[index], columnNames[index], Instructions.Equal);
						
				expression = AppendExpression(expression, Instructions.And, equalExpression);
			}
			
			expression = 
				AppendExpression
				(
					expression, 
					Instructions.And, 
					EmitBrowseComparisonExpression(order, columnNames, forward, inclusive, originIndex)
				);
			
			for (int index = originIndex + 1; index < order.Columns.Count; index++)
				if (order.Columns[index].Column.IsNilable && !order.Columns[index].IncludeNils)
					expression = 
						AppendExpression
						(
							expression, 
							Instructions.And, 
							EmitBrowseNilExpression(columnNames[index], false)
						);

			return expression;
		}
        
		protected PlanNode EmitBrowseOriginNode
		(
			Plan plan,
			Schema.Order order, 
			bool forward, 
			bool inclusive, 
			int originIndex
		)
		{
			PlanNode node = null;
			for (int index = 0; index < originIndex; index++)
			{
				PlanNode equalNode = EmitBrowseColumnNode(plan, order.Columns[index], Instructions.Equal);
						
				node = Compiler.AppendNode(plan, node, Instructions.And, equalNode);
			}
			
			node = 
				Compiler.AppendNode
				(
					plan, 
					node, 
					Instructions.And, 
					EmitBrowseComparisonNode(plan, order, forward, inclusive, originIndex)
				);
			
			for (int index = originIndex + 1; index < order.Columns.Count; index++)
				if (order.Columns[index].Column.IsNilable && !order.Columns[index].IncludeNils)
					node = 
						Compiler.AppendNode
						(
							plan, 
							node, 
							Instructions.And, 
							EmitBrowseNilNode(plan, order.Columns[index].Column, false)
						);
			return node;
		}

		protected Expression EmitBrowseConditionExpression
		(
			Schema.Order order,
			string[] columnNames,
			Schema.IRowType origin,
			bool forward,
			bool inclusive
		)
		{
			Expression expression = null;
			for (int orderIndex = order.Columns.Count - 1; orderIndex >= 0; orderIndex--)
			{
				if ((origin != null) && (orderIndex < origin.Columns.Count))
					expression = 
						AppendExpression
						(
							expression, 
							Instructions.Or, 
							EmitBrowseOriginExpression(order, columnNames, forward, inclusive, orderIndex)
						);
				else
					#if USEINCLUDENILSWITHBROWSE
					if (order.Columns[orderIndex].Column.IsNilable && !order.Columns[orderIndex].IncludeNils)
					#endif
					{
						expression = 
							AppendExpression
							(
								expression, 
								Instructions.And, 
								EmitBrowseNilExpression(columnNames[orderIndex], false)
							);
					}
			}

			if (expression == null)
				expression = new ValueExpression(inclusive, TokenType.Boolean);
			
			return expression;
		}

		protected Expression AppendExpression(Expression leftExpression, string instruction, Expression rightExpression)
		{
			if (leftExpression != null)
			{
				return new BinaryExpression(leftExpression, instruction, rightExpression);
			}
			else
			{
				return rightExpression;
			}
		}
        
		protected PlanNode EmitBrowseConditionNode
		(
			Plan plan,
			Schema.Order order, 
			Schema.IRowType origin, 
			bool forward, 
			bool inclusive
		)
		{
			PlanNode node = null;
			for (int orderIndex = order.Columns.Count - 1; orderIndex >= 0; orderIndex--)
			{
				if ((origin != null) && (orderIndex < origin.Columns.Count))
					node = 
						Compiler.AppendNode
						(
							plan, 
							node, 
							Instructions.Or, 
							EmitBrowseOriginNode(plan, order, forward, inclusive, orderIndex)
						);
				else
					#if USEINCLUDENILSWITHBROWSE
					if (order.Columns[orderIndex].Column.IsNilable && !order.Columns[orderIndex].IncludeNils)
					#endif
					{
						node = 
							Compiler.AppendNode
							(
								plan, 
								node, 
								Instructions.And, 
								EmitBrowseNilNode(plan, order.Columns[orderIndex].Column, false)
							);
					}
			}

			if (node == null)
				node = new ValueNode(plan.DataTypes.SystemBoolean, inclusive);

			return node;
		}

		protected Expression EmitBrowseVariantExpression(Schema.Order originOrder, Schema.IRowType origin, int originIndex, bool forward, bool inclusive)
		{
			Expression EmitFilteredAndSorted(Expression expression, string[] names)
			{
				Expression condition = EmitBrowseConditionExpression(originIndex < 0 ? Order : originOrder, names, originIndex < 0 ? null : origin, forward, inclusive);

				// An origin of fewer columns than the order says nothing about the others, and their nils are left out all the same.
				if (originIndex >= 0)
					for (int index = originIndex + 1; index < Order.Columns.Count; index++)
						if (Order.Columns[index].Column.IsNilable && !Order.Columns[index].IncludeNils)
							condition = AppendExpression(condition, Instructions.And, EmitBrowseNilExpression(names[index], false));

				return new OrderExpression(new RestrictExpression(expression, condition), EmitVariantOrder(forward, names));
			}

			string[] columnNames = (from c in Order.Columns select c.Column.Name).ToArray();
			if (!IsDeviceSequenceShared)
			{
				EnsureSourceExpression();
				return EmitFilteredAndSorted(_sourceExpression, columnNames);
			}

			// Emitted again for each variant, because the insertion is made in the text itself.
			Expression sourceExpression = (Expression)SourceNode.EmitStatement(EmitMode.ForCopy);
			return new OrderExpression(InsertBeneathEngine(SourceNode, sourceExpression, columnNames, EmitFilteredAndSorted), EmitVariantOrder(forward, columnNames));
		}

		private OrderColumnDefinition[] EmitVariantOrder(bool forward, string[] columnNames)
		{
			Schema.Order order = new Schema.Order(Schema.Object.UnassignedID, Order, !forward);
			OrderColumnDefinition[] definitions = new OrderColumnDefinition[order.Columns.Count];
			for (int index = 0; index < definitions.Length; index++)
			{
				definitions[index] = (OrderColumnDefinition)order.Columns[index].EmitStatement(EmitMode.ForCopy);
				definitions[index].ColumnName = Schema.Object.EnsureRooted(columnNames[index]);
			}
			return definitions;
		}

		/// <summary>Whether the engine works on rows in this node's order that a device sorted by a comparison of its own.</summary>
		/// <remarks>
		/// <para>
		/// The variants then have to leave both the filter and the sort to the device. Left on the outside, where they are for
		/// any other source, the filter is the engine's comparison, a forward variant passes the device's sequence through, and
		/// a backward one is sorted by the engine, so the rows a cursor returns depend on its direction and on where it starts.
		/// </para>
		/// <para>
		/// NOTE: an order that is exactly the reverse of the device's (ReversesDeviceSequence) is not put to the device,
		/// although that would work and would save reading the whole source. A list browsed descending over a source the engine
		/// evaluates shows the engine's order today, and would change to the device's.
		/// </para>
		/// </remarks>
		private bool IsDeviceSequenceShared
		{
			get { return !SourceNode.DeviceSupported && Order.IsDeviceSequence(Order.Columns.Count); }
		}

		/// <summary>Whether the reverse of this node's order, which is what a backward variant asks for, is a sequence a device sorted by a comparison of its own.</summary>
		private bool ReversesDeviceSequence
		{
			get
			{
				return
					!SourceNode.DeviceSupported &&
					(SourceNode.Order != null) &&
					SourceNode.Order.IsDeviceSequence(Order.Columns.Count) &&
					new Schema.Order(Order, true).Equivalent(SourceNode.Order);
			}
		}

		/// <summary>Makes the insertion in the text of the given node, beneath as many of the operators the engine evaluates as it can pass.</summary>
		/// <remarks>
		/// <para>
		/// Each operator passed returns its source's rows in their sequence, with the order's columns unchanged except in name,
		/// so filtering and sorting what it reads is the same as filtering and sorting what it returns. Whether the sequence
		/// really came through is not decided here but by looking at the compiled variant (KeepsDeviceSequence).
		/// </para>
		/// <para>
		/// A source with any other operator above the device's part, such as an inner join or a range, is read whole when it
		/// is opened. So is a projection that removes duplicates: it compares neighbouring rows, so it has a sort of the
		/// engine's own beneath it (ProjectNodeBase.DetermineAccessPath).
		/// </para>
		/// </remarks>
		private static Expression InsertBeneathEngine(TableNode node, Expression expression, string[] columnNames, Func<Expression, string[], Expression> insertion)
		{
			if (!node.DeviceSupported)
				switch (expression)
				{
					case RestrictExpression restrictExpression when node is RestrictNode restrictNode :
						restrictExpression.Expression = InsertBeneathEngine(restrictNode.SourceNode, restrictExpression.Expression, columnNames, insertion);
						return expression;

					case AdornExpression adornExpression when node is AdornNode adornNode :
						adornExpression.Expression = InsertBeneathEngine(adornNode.SourceNode, adornExpression.Expression, columnNames, insertion);
						return expression;

					case ExtendExpression extendExpression when (node is ExtendNode extendNode) && HasColumns(extendNode.SourceNode, columnNames) :
						extendExpression.Expression = InsertBeneathEngine(extendNode.SourceNode, extendExpression.Expression, columnNames, insertion);
						return expression;

					case LeftOuterJoinExpression joinExpression when (node is LeftOuterJoinNode joinNode) && HasColumns(joinNode.LeftNode, columnNames) :
						joinExpression.LeftExpression = InsertBeneathEngine(joinNode.LeftNode, joinExpression.LeftExpression, columnNames, insertion);
						return expression;

					case RenameExpression renameExpression when node is RenameNode renameNode :
						string[] sourceNames = (from n in columnNames select renameNode.SourceTableVar.Columns[renameNode.TableVar.Columns.IndexOfName(n)].Name).ToArray();
						renameExpression.Expression = InsertBeneathEngine(renameNode.SourceNode, renameExpression.Expression, sourceNames, insertion);
						return expression;

					case ProjectExpression projectExpression when (node is ProjectNode projectNode) && !projectNode.DistinctRequired :
						projectExpression.Expression = InsertBeneathEngine(projectNode.SourceNode, projectExpression.Expression, columnNames, insertion);
						return expression;

					case RemoveExpression removeExpression when (node is RemoveNode removeNode) && !removeNode.DistinctRequired :
						removeExpression.Expression = InsertBeneathEngine(removeNode.SourceNode, removeExpression.Expression, columnNames, insertion);
						return expression;

					case TableIdentifierExpression viewExpression when node is DerivedTableVarNode viewNode :
						Expression viewSource = (Expression)viewNode.SourceNode.EmitStatement(EmitMode.ForCopy);
						return new ViewIdentifierExpression(viewExpression, InsertBeneathEngine(viewNode.SourceNode, viewSource, columnNames, insertion));
				}

			return insertion(expression, columnNames);
		}

		private static bool HasColumns(TableNode node, string[] columnNames)
		{
			return columnNames.All(n => node.TableVar.Columns.ContainsName(n));
		}

		/// <summary>Whether a variant compiled for a shared device sequence returns the device's rows in the sequence the device sorted them in.</summary>
		private static bool KeepsDeviceSequence(TableNode variantNode)
		{
			// A node that sorts for itself does not mark its order as a device's, so a sort anywhere above the insertion shows here.
			if (!variantNode.Order.IsDeviceSequence(variantNode.Order.Columns.Count))
				return false;

			// The inserted sort is the first one below the variant's own that is not an accelerator the compiler added.
			TableNode node = variantNode;
			do
				node = node.NodeCount > 0 ? node.Nodes[0] as TableNode : null;
			while ((node != null) && !((node is OrderNode orderNode) && !orderNode.IsAccelerator));
			return (node != null) && node.DeviceSupported;
		}
		
		protected BrowseVariants _browseVariants = new BrowseVariants();
		public BrowseVariants BrowseVariants { get { return _browseVariants; } }

		protected PlanNode EmitBrowseVariantNode(Plan plan, int originIndex, bool forward, bool inclusive)
		{
			return EmitOriginNode(plan, originIndex, (originOrder, origin) => EmitBrowseVariantExpression(originOrder, origin, originIndex, forward, inclusive));
		}

		/// <summary>Compiles a cursor over the expression given, which may refer to the order's columns up to originIndex in a row named origin.</summary>
		private PlanNode EmitOriginNode(Plan plan, int originIndex, Func<Schema.Order, Schema.IRowType, Expression> emitExpression)
		{
			Schema.Order originOrder = new Schema.Order(plan.GetNextObjectID());
			for (int index = 0; index <= originIndex; index++)
				originOrder.Columns.Add(new Schema.OrderColumn(Order.Columns[index].Column, Order.Columns[index].Ascending, Order.Columns[index].IncludeNils));
			Schema.IRowType origin = new Schema.RowType(originOrder.Columns, Keywords.Origin);
			//plan.PushCursorContext(new CursorContext(CursorType, CursorCapabilities & ~(CursorCapability.BackwardsNavigable | CursorCapability.Bookmarkable | CursorCapability.Searchable | CursorCapability.Countable), CursorIsolation));
			//try
			//{
				plan.EnterRowContext();
				try
				{
					plan.Symbols.Push(new Symbol(String.Empty, origin));
					try
					{
						var cursorExpression = emitExpression(originOrder, origin);
						var cursorDefinition = 
							new CursorDefinition
							(
								cursorExpression, 
								CursorCapabilities & ~(CursorCapability.BackwardsNavigable | CursorCapability.Bookmarkable | CursorCapability.Searchable | CursorCapability.Countable), 
								CursorIsolation, 
								CursorType
							);
						var resultNode = Compiler.Compile(plan, cursorDefinition, true);

						return resultNode.ExtractNode<TableNode>();
					}
					finally
					{
						plan.Symbols.Pop();
					}
				}
				finally
				{
					plan.ExitRowContext();
				}
			//}
			//finally
			//{
			//	plan.PopCursorContext();
			//}
		}
		
		private Expression _sourceExpression;
		private void EnsureSourceExpression()
		{
			if (_sourceExpression == null)
				_sourceExpression = (Expression)SourceNode.EmitStatement(EmitMode.ForCopy);
		}
		
		private PlanNode _sourceNode;		
		private PlanNode GetSourceNode(Plan plan)
		{
			if (_sourceNode == null)
				_sourceNode = Compiler.CompileExpression(plan, _sourceExpression);
			return _sourceNode;
		}
		
		public bool HasBrowseVariant(int originIndex, bool forward, bool inclusive)
		{
			return _browseVariants.IndexOf(originIndex, forward, inclusive) >= 0;
		}
		
		public void CompileBrowseVariant(Program program, int originIndex, bool forward, bool inclusive)
		{
			TableNode node = CompileBrowseVariantNode(program, originIndex, forward, inclusive);
			if (IsDeviceSequenceShared && !KeepsDeviceSequence(node))
				throw new RuntimeException(RuntimeException.Codes.InternalError, "A browse variant does not return its rows in the sequence of the variants compiled before it.");
			_browseVariants.Add(new BrowseVariant(node, originIndex, forward, inclusive));
		}

		private TableNode CompileBrowseVariantNode(Program program, int originIndex, bool forward, bool inclusive)
		{
			return CompileNode(program, plan => EmitBrowseVariantNode(plan, originIndex, forward, inclusive));
		}

		private TableNode CompileNode(Program program, Func<Plan, PlanNode> emitNode)
		{
			Plan plan = new Plan(program.ServerProcess);
			try
			{
				plan.PushATCreationContext();
				try
				{
					PushSymbols(plan, _symbols);
					try
					{
						return (TableNode)emitNode(plan);
					}
					finally
					{
						PopSymbols(plan, _symbols);
					}
				}
				finally
				{
					plan.PopATCreationContext();
				}
			}
			finally
			{
				plan.Dispose();
			}
		}
		
		public PlanNode GetBrowseVariantNode(Plan plan, int originIndex, bool forward, bool inclusive)
		{
			return _browseVariants[originIndex, forward, inclusive].Node;
		}
		
		private bool? _isCopied;

		/// <summary>Whether this node's rows are read into a copy, in the engine's sequence, because its variants cannot all keep one.</summary>
		private bool IsCopied(Program program)
		{
			lock (this)
			{
				if (_isCopied == null)
					_isCopied = ReversesDeviceSequence || (IsDeviceSequenceShared && !DoVariantsKeepDeviceSequence(program));
				return _isCopied.Value;
			}
		}

		/// <summary>Compiles one variant of each kind and answers whether all of them keep the device's sequence; those that do are kept for use.</summary>
		/// <remarks>
		/// Both directions are tried because an operator can keep a sequence in one and not in the other: a range the engine
		/// evaluates asks for its source ascending. The variant with no origin is the one the first read uses.
		/// </remarks>
		private bool DoVariantsKeepDeviceSequence(Program program)
		{
			int lastIndex = Order.Columns.Count - 1;
			program.ServerProcess.PushGlobalContext();
			try
			{
				foreach (var (originIndex, forward) in new[] { (lastIndex, false), (lastIndex, true), (-1, true) })
				{
					bool inclusive = forward;
					if (!HasBrowseVariant(originIndex, forward, inclusive))
					{
						TableNode node = CompileBrowseVariantNode(program, originIndex, forward, inclusive);
						if (!KeepsDeviceSequence(node))
							return false;
						_browseVariants.Add(new BrowseVariant(node, originIndex, forward, inclusive));
					}
				}
				return true;
			}
			finally
			{
				program.ServerProcess.PopGlobalContext();
			}
		}

		/// <summary>How many of the order's first columns a join searches this node by, where it then reads every row equal to its key (a run); 0 anywhere else.</summary>
		/// <remarks>
		/// Compiler.EnsureRunSearchableNode sets it, over a source the device answers. The node then executes as a table that
		/// serves only such a search.
		/// </remarks>
		public int RunColumnCount { get; internal set; }

		/// <summary>How many runs are asked for before the whole source is read instead, where the device has no index to find a run by.</summary>
		/// <remarks>
		/// Without an index the server reads the whole table for each run, so after enough of them it is cheaper to read the table
		/// into memory once. Measured 2026-12-25 in Release over 200,000 rows, one such read costs as much as about 230 runs on SQL
		/// Server 2016 and 55 on PostgreSQL 16, and this is between the two. In Debug the numbers for a table of a tenth the size
		/// were lower by about a quarter at most, so they depend little on the size of the table.
		/// </remarks>
		public const int UnindexedRunSearchLimit = 100;

		/// <summary>How many times one cursor over this node asks the device for a run; the next search reads the whole source, and the ones after it are answered from that. 0 where there is no limit.</summary>
		public int RunSearchLimit { get; internal set; }

		/// <summary>Whether the source declares a key or an order that begins with the columns of a run, in any sequence or direction, and that an index in the device stands behind.</summary>
		/// <remarks>
		/// This reads the source's table variable, because the requested order is among this node's own (BaseOrderNode.DetermineDataType).
		/// No index stands behind a key that reconciliation imposed on a table without one, nor behind anything the device is told not to reconcile.
		/// </remarks>
		internal bool HasRunIndex
		{
			get
			{
				// NOTE: an index that begins with only some of the joined columns does not count, because a value of those alone may be
				// shared by much of the table; if a join on several columns is reported slow, or reads a large table into memory, over such
				// an index, count one whose first column is among them.
				var runColumns = new HashSet<string>(Order.Columns.Take(RunColumnCount).Select(c => c.Column.Name));
				bool IsIndexOverRun(MetaData metaData, IEnumerable<string> columnNames)
				{
					return
						runColumns.SetEquals(columnNames.Take(RunColumnCount)) &&
						!Compiler.GetBooleanTag(metaData, "Storage.IsImposedKey", false) &&
						Compiler.GetBooleanTag(metaData, "Storage.ShouldReconcile", true);
				}

				return
					SourceNode.TableVar.Keys.Any(k => IsIndexOverRun(k.MetaData, k.Columns.ColumnNames)) ||
					SourceNode.TableVar.Orders.Any(o => IsIndexOverRun(o.MetaData, o.Columns.Select(c => c.Column.Name)));
			}
		}

		private TableNode _runNode;

		/// <summary>The statement that reads the rows the device calls equal to the row named origin on the stack, in no particular order.</summary>
		private TableNode GetRunNode(Program program)
		{
			lock (this)
			{
				if (_runNode == null)
				{
					program.ServerProcess.PushGlobalContext();
					try
					{
						_runNode = CompileNode(program, plan => EmitOriginNode(plan, RunColumnCount - 1, (originOrder, origin) => EmitRunExpression(originOrder)));
					}
					finally
					{
						program.ServerProcess.PopGlobalContext();
					}
				}
				return _runNode;
			}
		}

		private Expression EmitRunExpression(Schema.Order originOrder)
		{
			// The join looks for no nil, so the nils that EmitBrowseColumnExpression would provide for are left out.
			Expression condition = null;
			foreach (Schema.OrderColumn column in originOrder.Columns)
				condition =
					AppendExpression
					(
						condition,
						Instructions.And,
						new BinaryExpression
						(
							new IdentifierExpression(column.Column.Name),
							Instructions.Equal,
							new IdentifierExpression(Schema.Object.Qualify(column.Column.Name, Keywords.Origin))
						)
					);
			EnsureSourceExpression();
			return new RestrictExpression(_sourceExpression, condition);
		}

		private Table CreateTable(Program program)
		{
			if (RunColumnCount > 0)
			{
				// Where the device cannot make the comparison, each search would read the whole source, so it is read once.
				TableNode runNode = GetRunNode(program);
				return runNode.DeviceSupported ? new BrowseRunTable(this, runNode, program) : new BrowseCopyTable(this, program);
			}
			return IsCopied(program) ? new BrowseCopyTable(this, program) : new BrowseTable(this, program);
		}

		public override object InternalExecute(Program program)
		{
			Table table = CreateTable(program);
			try
			{
				table.Open();
				return table;
			}
			catch
			{
				table.Dispose();
				throw;
			}
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			if (IsAccelerator)
				return Nodes[0].EmitStatement(mode);
			else
			{
				BrowseExpression browseExpression = new BrowseExpression();
				browseExpression.Expression = (Expression)Nodes[0].EmitStatement(mode);
				for (int index = 0; index < RequestedOrder.Columns.Count; index++)
					browseExpression.Columns.Add(RequestedOrder.Columns[index].EmitStatement(mode));
				return browseExpression;
			}
		}

		protected override void WritePlanAttributes(System.Xml.XmlWriter writer)
		{
			base.WritePlanAttributes(writer);
			if (RunColumnCount > 0)
				writer.WriteAttributeString("RunColumnCount", RunColumnCount.ToString());
			if (RunSearchLimit > 0)
				writer.WriteAttributeString("RunSearchLimit", RunSearchLimit.ToString());
		}
	}

	// operator iDistinct(const AValue : table) : table
	public class DistinctNode : UnaryTableNode
	{
		protected Schema.Key _key;
		public Schema.Key Key
		{
			get { return _key; }
			set { _key = value; }
		}

		protected CursorCapability _requestedCapabilities;
		public CursorCapability RequestedCapabilities
		{
			get { return _requestedCapabilities; }
			set { _requestedCapabilities = value; }
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			return Nodes[0].EmitStatement(mode);
		}
		
		public override void InferPopulateNode(Plan plan)
		{
			if (SourceNode.PopulateNode != null)
				_populateNode = SourceNode.PopulateNode;
		}
		
		protected bool _isAccelerator;
		public bool IsAccelerator
		{
			get { return _isAccelerator; }
			set { _isAccelerator = value; }
		}
		
		private Dictionary<String, Schema.Sort> _equalitySorts;
		private Schema.Sort GetEqualitySort(String columnName)
		{
			return _equalitySorts[columnName];
		}

		private void EnsureEqualitySorts(Plan plan)
		{
			_equalitySorts = new Dictionary<String, Schema.Sort>();
			foreach (var column in _key.Columns)
			{
				var equalitySort = Compiler.GetEqualitySort(plan, column.DataType);
				_equalitySorts.Add(column.Name, equalitySort);
				plan.AttachDependency(equalitySort);
			}
		}

		public Dictionary<String, Schema.Sort> EqualitySorts
		{
			get { return _equalitySorts; }
		}

		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			_dataType = new Schema.TableType();
			_tableVar = new Schema.ResultTableVar(plan, this);
			_tableVar.Owner = plan.User;
			_tableVar.InheritMetaData(SourceTableVar.MetaData);

			CopyTableVarColumns(SourceTableVar.Columns);
			
			DetermineRemotable(plan);

			CopyKeys(plan, SourceTableVar.Keys);
			CopyOrders(plan, SourceTableVar.Orders);

			#if UseReferenceDerivation
			#if UseElaborable
			if (plan.CursorContext.CursorCapabilities.HasFlag(CursorCapability.Elaborable))
			#endif
				CopyReferences(plan, SourceTableVar);
			#endif

			EnsureEqualitySorts(plan);
		}
		
		public override void DetermineCursorBehavior(Plan plan)
		{
			_cursorType = CursorType.Static;
			_requestedCursorType = plan.CursorContext.CursorType;
			_cursorCapabilities = 
				CursorCapability.Navigable | 
				CursorCapability.Bookmarkable |
				CursorCapability.Countable |
				(
					(plan.CursorContext.CursorCapabilities & CursorCapability.Updateable) & 
					(SourceNode.CursorCapabilities & CursorCapability.Updateable)
				) |
				(
					plan.CursorContext.CursorCapabilities & SourceNode.CursorCapabilities & CursorCapability.Elaborable
				);
			_cursorIsolation = plan.CursorContext.CursorIsolation;
		}
		
		public override object InternalExecute(Program program)
		{
			DistinctTable table = new DistinctTable(this, program);
			try
			{
				table.Open();
				return table;
			}
			catch
			{
				table.Dispose();
				throw;
			}
		}
	}
}