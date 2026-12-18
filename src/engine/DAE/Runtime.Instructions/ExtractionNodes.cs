/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
#define UseReferenceDerivation
#define NILPROPOGATION
	
using System;
using System.Text;
using System.Threading;
using System.Collections;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Compiling;
using Alphora.Dataphor.DAE.Server;	
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Runtime.Instructions;
using Alphora.Dataphor.DAE.Device.ApplicationTransaction;
using Schema = Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Runtime.Instructions
{
	/*
		Extraction Operators
		    Extract(table{}): row{}
			Extract(table{}, ColumnName): scalar
			Extract(row{}, ColumnName): scalar
			
		// These operators cannot be overloaded, nor can they be invoked by call
	*/
	
	// operator Extract(table{}): row{}
	public class ExtractRowNode : PlanNode
	{		
		public ExtractRowNode() : base()
		{
		}

		private bool _isSingleton;
		public bool IsSingleton { get { return _isSingleton; } }
		
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			TableNode sourceNode = (TableNode)Nodes[0];
			_isSingleton = false;
			foreach (Schema.Key key in sourceNode.TableVar.Keys)
				if (key.Columns.Count == 0)
				{
					_isSingleton = true;
					break;
				}
			
			if (!_isSingleton && !plan.SuppressWarnings && !plan.InTypeOfContext)
				plan.Messages.Add(new CompilerException(CompilerException.Codes.InvalidRowExtractorExpression, CompilerErrorLevel.Warning, plan.CurrentStatement()));
			_dataType = sourceNode.TableVar.DataType.RowType;
		}
		
		public override Schema.IDataType DataType { get { return base.DataType; } set { base.DataType = value; } }
		
		public override void DetermineCharacteristics(Plan plan)
		{
			IsLiteral = true;
			IsFunctional = true;
			IsDeterministic = true;
			IsRepeatable = true;
			IsNilable = true;
			for (int index = 0; index < NodeCount; index++)
			{
				IsLiteral = IsLiteral && Nodes[index].IsLiteral;
				IsFunctional = IsFunctional && Nodes[index].IsFunctional;
				IsDeterministic = IsDeterministic && Nodes[index].IsDeterministic;
				IsRepeatable = IsRepeatable && Nodes[index].IsRepeatable;
			} 
		}
		
		public override object InternalExecute(Program program)
		{
			ITable table = (ITable)Nodes[0].Execute(program);
			#if NILPROPOGATION
			if ((table == null))
				return null;
			#endif
			try
			{
				table.Open();
				if (table.Next())
				{
					IRow row = table.Select();
					try
					{
						if (table.Next())
							throw new RuntimeException(RuntimeException.Codes.InvalidRowExtractorExpression);
						return row;
					}
					catch
					{
						row.Dispose();
						throw;
					}
				}
				else
					#if NILPROPOGATION
					return null;
					#else
					throw new RuntimeException(RuntimeException.Codes.RowTableEmpty);
					#endif
			}
			finally
			{
				table.Dispose();
			}
		}
		
		private D4IndexerExpression _indexerExpression;
		public D4IndexerExpression IndexerExpression
		{
			get { return _indexerExpression; }
			set { _indexerExpression = value; }
		}

		public override Statement EmitStatement(EmitMode mode)
		{
			if (_indexerExpression != null)
				return _indexerExpression;
			else
			{
				D4IndexerExpression indexerExpression = new D4IndexerExpression();
				indexerExpression.Expression = (Expression)Nodes[0].EmitStatement(mode);
				return indexerExpression;
			}
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newExtractRowNode = (ExtractRowNode)newNode;
			newExtractRowNode.IndexerExpression = _indexerExpression;
		}
	}

	//	Extract(row{}, ColumnName): scalar
	//  Extract(table{}, ColumnName): scalar
	public class ExtractColumnNode : PlanNode
	{		
		public ExtractColumnNode()
		{
			ExpectsTableValues = false;
		}

		public override void DetermineCharacteristics(Plan plan)
		{
			IsLiteral = true;
			IsFunctional = true;
			IsDeterministic = true;
			IsRepeatable = true;
			IsNilable = true;
			for (int index = 0; index < NodeCount; index++)
			{
				IsLiteral = IsLiteral && Nodes[index].IsLiteral;
				IsFunctional = IsFunctional && Nodes[index].IsFunctional;
				IsDeterministic = IsDeterministic && Nodes[index].IsDeterministic;
				IsRepeatable = IsRepeatable && Nodes[index].IsRepeatable;
			} 
		}
		
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			#if USECOLUMNLOCATIONBINDING
			if (Nodes[0].DataType is Schema.RowType)
				FDataType = ((Schema.RowType)Nodes[0].DataType).Columns[Location].DataType;
			else
				FDataType = ((Schema.TableType)Nodes[0].DataType).Columns[Location].DataType;
			#else
			if (Nodes[0].DataType is Schema.RowType)
			{
				_dataType = ((Schema.RowType)Nodes[0].DataType).Columns[Identifier].DataType;
				if (Nodes[0] is StackReferenceNode)
				{
					_shouldDisposeSource = false;
					((StackReferenceNode)Nodes[0]).ByReference = true;
				}
			}
			else
				_dataType = ((Schema.TableType)Nodes[0].DataType).Columns[Identifier].DataType;
			#endif
		}
		
		#if USECOLUMNLOCATIONBINDING
		public int Location = -1;
		#endif

		public string Identifier = String.Empty;		
		
		private bool _shouldDisposeSource = true;
		
		/// <summary>Whether this node hands over the source row's own column value rather than a copy of it.</summary>
		private bool _byReference;
		
		public override bool ReturnsByReference { get { return _byReference; } }
		
		/// <summary>
		/// A column can be lent only out of a source this node leaves alive. A source it disposes on the way out owns
		/// its column values, so lending one would hand the caller a value released before it could read it;
		/// _shouldDisposeSource is false exactly when the source is a row-typed StackReferenceNode, which
		/// DetermineDataType marks by-reference at the same time, so the two stay in step.
		/// </summary>
		public override bool SetByReference()
		{
			if (!_shouldDisposeSource)
				_byReference = true;
			return _byReference;
		}
		
		public override object InternalExecute(Program program)
		{
			object objectValue = Nodes[0].Execute(program);
			#if NILPROPOGATION
			if (objectValue == null)
				return null;
			#endif

			ITable table = objectValue as ITable;
			if (table != null)
			{
				try
				{
					table.Open();
					if (table.Next())
					{
						IRow row = table.Select();
						try
						{
							if (table.Next())
								throw new RuntimeException(RuntimeException.Codes.InvalidRowExtractorExpression);
							#if USECOLUMNLOCATIONBINDING
							if (row.HasValue(Location))
								return row[Location].AsNative;
							else
								return null;
							#else
							int columnIndex = row.DataType.Columns.IndexOf(Identifier);
							// NOTE: unreachable from the compiler - Compiler.EmitColumnExtractorNode raises InvalidExtractionTarget
							// for a source that is not row-typed, so nothing builds a node that gets here. The copy is
							// unconditional because this row is this node's own (TableValue.Select builds it with ValuesOwned
							// set) and the finally below disposes it: handing back its column would hand back a released value.
							if (row.HasValue(columnIndex))
								return DataValue.CopyValue(program.ValueManager, row[columnIndex]);
							else
								return null;
							#endif
						}
						finally
						{
							row.Dispose();
						}
					}
					else
						#if NILPROPOGATION
						return null;
						#else
						throw new RuntimeException(RuntimeException.Codes.ColumnTableEmpty);
						#endif
				}
				finally
				{
					if (_shouldDisposeSource)
						table.Dispose();
				}
			}
			else
			{
				IRow row = (IRow)objectValue;
				try
				{
					#if USECOLUMNLOCATIONBINDING
					if (row.HasValue(Location))
						return row[Location].AsNative;
					else
						return null;
					#else
					// NOTE: this resolves the column by name on every execution, which is the cost
					// remember-a-columns-position-per-row-type took out of StackColumnReferenceNode (the node behind a bare
					// column name) with a one-entry memo keyed on the row type by reference. It was not taken out here: WS14
					// measured the bare column name, not the row extractor, and D4 warns about row extractors in the first
					// place, so this site had no measurement behind it. If an extractor ever shows up in a profile, the same
					// memo fits unchanged; see the remarks on StackColumnReferenceNode._rememberedColumn for what it costs
					// and what it assumes.
					int columnIndex = row.DataType.Columns.IndexOf(Identifier);
					// The row's own column value only where a consumer asked for it (SetByReference); otherwise a copy,
					// because whoever receives it - a variable, a row selector, a by-value operand - releases it, and
					// the row still holds the original. Lending unasked is what left a row's column released while the
					// row still named it (bug-an-operator-argument-is-released-by-the-wrong-owner).
					if (!row.IsNil && row.HasValue(columnIndex))
						return _byReference ? row[columnIndex] : DataValue.CopyValue(program.ValueManager, row[columnIndex]);
					else
						return null;
					#endif
				}
				finally
				{
					if (_shouldDisposeSource)
						row.Dispose();
				}
			}
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			return new QualifierExpression((Expression)Nodes[0].EmitStatement(mode), new IdentifierExpression(Schema.Object.EnsureUnrooted(Identifier)));
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newExtractColumnNode = (ExtractColumnNode)newNode;
			newExtractColumnNode.Identifier = Identifier;
			newExtractColumnNode._shouldDisposeSource = _shouldDisposeSource;
			newExtractColumnNode._byReference = _byReference;
		}
	}
	
    // operator iExists(table) : bool
    public class ExistsNode : InstructionNodeBase
    {
		public ExistsNode()
		{
			ExpectsTableValues = false;
		}

		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			_dataType = plan.DataTypes.SystemBoolean;
		}
		
		public override object InternalExecute(Program program)
		{
			ITable table = (ITable)Nodes[0].Execute(program);
			#if NILPROPOGATION
			if (table == null)
				return null;
			#endif
			try
			{
				table.Open();
				return !table.IsEmpty();
			}
			finally
			{
				table.Dispose();
			}
		}
    }
}
