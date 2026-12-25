/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Compiling;
using Alphora.Dataphor.DAE.Compiling.Visitors;
using Alphora.Dataphor.DAE.Server;	
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Schema = Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.DAE.Runtime.Instructions
{
	// Nodes[0] - SourceNode
	// Nodes[1] - InitializationNode
	// Nodes[2] - AggregationNode
	// Nodes[3] - FinalizationNode
	public class AggregateCallNode : PlanNode
	{
		// Operator
		// The operator this node is implementing
		private Schema.AggregateOperator _operator;
		public Schema.AggregateOperator Operator
		{
			get { return _operator; }
			set { _operator = value; }
		}
		
		protected int[] _aggregateColumnIndexes;
		public int[] AggregateColumnIndexes
		{
			get { return _aggregateColumnIndexes; }
			set { _aggregateColumnIndexes = value; }
		}
		
		protected string[] _valueNames;
		public string[] ValueNames
		{
			get { return _valueNames; }
			set { _valueNames = value; }
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newAggregateNode = (AggregateCallNode)newNode;
			newAggregateNode.Operator = _operator;
			newAggregateNode.AggregateColumnIndexes = _aggregateColumnIndexes;
			newAggregateNode.ValueNames = _valueNames;
		}
		
		public TableNode SourceNode { get { return (TableNode)Nodes[0]; } }
		
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			
			// if the operator being invoked is order dependent, verify that the source is requested ordered by a unique order
			if (Operator.IsOrderDependent && !plan.SuppressWarnings)
			{
				OrderNode orderNode = SourceNode as OrderNode;
				if (orderNode == null)
					plan.Messages.Add(new CompilerException(CompilerException.Codes.InvalidOrderDependentAggregateInvocation, CompilerErrorLevel.Warning, Operator.OperatorName));
				else if (!Compiler.IsOrderUnique(plan, SourceNode.TableVar, orderNode.RequestedOrder))
					plan.Messages.Add(new CompilerException(CompilerException.Codes.InvalidOrderDependentAggregateInvocationOrder, CompilerErrorLevel.Warning, Operator.OperatorName));
			}
		}
		
		public override void DetermineCharacteristics(Plan plan)
		{
			if (Modifiers != null)
			{
				IsLiteral = Convert.ToBoolean(LanguageModifiers.GetModifier(Modifiers, "IsLiteral", Operator.IsLiteral.ToString()));
				IsFunctional = Convert.ToBoolean(LanguageModifiers.GetModifier(Modifiers, "IsFunctional", Operator.IsFunctional.ToString()));
				IsDeterministic = Convert.ToBoolean(LanguageModifiers.GetModifier(Modifiers, "IsDeterministic", Operator.IsDeterministic.ToString()));
				IsRepeatable = Convert.ToBoolean(LanguageModifiers.GetModifier(Modifiers, "IsRepeatable", Operator.IsRepeatable.ToString()));
				IsNilable = Convert.ToBoolean(LanguageModifiers.GetModifier(Modifiers, "IsNilable", Operator.IsNilable.ToString()));
			}
			else
			{
				IsLiteral = Operator.IsLiteral;
				IsFunctional = Operator.IsFunctional;
				IsDeterministic = Operator.IsDeterministic;
				IsRepeatable = Operator.IsRepeatable;
				IsNilable = Operator.IsNilable;
			}

			// Characteristics of an aggregate operator, unless overridden, are always based on the source node, rather than the
			// actual operands to the operator.
			IsLiteral = IsLiteral && Nodes[0].IsLiteral;
			IsFunctional = IsFunctional && Nodes[0].IsFunctional;
			IsDeterministic = IsDeterministic && Nodes[0].IsDeterministic;
			IsRepeatable = IsRepeatable && Nodes[0].IsRepeatable;
			IsNilable = IsNilable || Nodes[0].IsNilable;
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			plan.Symbols.PushWindow(0);
			try
			{
				plan.Symbols.Push(new Symbol(Keywords.Result, _dataType));
				try
				{
					#if USEVISIT
					Nodes[1] = visitor.Visit(plan, Nodes[1]);
					#else
					Nodes[1].BindingTraversal(plan, visitor);
					#endif

					for (int index = 0; index < _aggregateColumnIndexes.Length; index++)
						plan.Symbols.Push(new Symbol(_valueNames[index], SourceNode.DataType.Columns[_aggregateColumnIndexes[index]].DataType));
					try
					{
						// The source was compiled where the aggregate's own names do not exist, so a name in it that matches
						// one of them is the caller's. The slots stay, because the positions in the source count them.
						Symbol[] hiddenSymbols = plan.Symbols.HideWindow(plan.DataTypes.SystemScalar);
						// This AllowExtraWindowAccess call remains in the runtime because it allows the
						// determine binding step to find the reference to the external source restriction values
						plan.Symbols.AllowExtraWindowAccess = true;
						try
						{
							#if USEVISIT
							Nodes[0] = visitor.Visit(plan, Nodes[0]);
							#else
							Nodes[0].BindingTraversal(plan, visitor);
							#endif
						}
						finally
						{
							plan.Symbols.AllowExtraWindowAccess = false;
							plan.Symbols.RestoreWindow(hiddenSymbols);
						}
						
						plan.Symbols.PushFrame();
						try
						{
							#if USEVISIT
							Nodes[2] = visitor.Visit(plan, Nodes[2]);
							#else
							Nodes[2].BindingTraversal(plan, visitor);
							#endif
						}
						finally
						{
							plan.Symbols.PopFrame();
						}
					}
					finally
					{
						for (int index = 0; index < _aggregateColumnIndexes.Length; index++)
							plan.Symbols.Pop();
					}

					#if USEVISIT
					Nodes[3] = visitor.Visit(plan, Nodes[3]);
					#else
					Nodes[3].BindingTraversal(plan, visitor);
					#endif
				}
				finally
				{
					plan.Symbols.Pop();
				}
			}
			finally
			{
				plan.Symbols.PopWindow();
			}
		}
		
		public override void BindToProcess(Plan plan)
		{
			if (Operator != null)
			{
				plan.CheckRight(Operator.GetRight(Schema.RightNames.Execute));
				plan.EnsureApplicationTransactionOperator(Operator);
			}
			base.BindToProcess(plan);
		}
		
		public override object InternalExecute(Program program)
		{
			program.Stack.PushWindow(0, this, Operator.Locator);
			try
			{
				ITable table = null;
				try
				{
					// Everything above this depth is released on the way out; read before the result slot is pushed, so
					// that the result slot is one of them.
					int releaseDepth = program.Stack.Count;
					program.Stack.Push(null); // result
					int stackDepth = program.Stack.Count;

					// The three blocks share one scope above the result slot - the initialization block deliberately leaves
					// its variables for the aggregation and finalization blocks to use - so the release that covers them all
					// belongs here, on every path out. The result slot is in that region too, and has to be: a path that
					// does not reach the return below hands its value to nobody, so an aggregate whose initialization
					// assigned result and whose aggregation then raised orphaned that value. The return nulls the slot, so
					// a result the caller did take is not released. The aggregate column slots are above the result slot but
					// are popped by the inner finally below before this one runs, so they are never released here - they
					// hold values borrowed from the row the cursor selects into, and releasing one would be a
					// use-after-free.
					try
					{
						// Initialization
						try
						{
							Nodes[1].Execute(program);
						}
						catch (ExitError){}
						
						// Aggregation
						Row row = null;
						if (_aggregateColumnIndexes.Length > 0)
							row = new Row(program.ValueManager, SourceNode.DataType.RowType);
						//object[] LValues = new object[FAggregateColumnIndexes.Length];
						for (int index = 0; index < _aggregateColumnIndexes.Length; index++)
						{
							Schema.IDataType type = SourceNode.TableVar.Columns[_aggregateColumnIndexes[index]].DataType;
							//LValues[LIndex] = new DataVar(FValueNames[LIndex], LType, null);
							program.Stack.Push(null);
						}
						// A C# aggregation casts what it finds on the stack; a D4 one reads a deferred value where it uses it.
						bool readsDeferred = Operator.Aggregation.ClassDefinition != null;
						try
						{
							while (true)
							{
								#if DEBUG
								// This AllowExtraWindowAccess call is only necessary debug because the check is not
								// made in release executables
								program.Stack.AllowExtraWindowAccess = true;
								try
								{
								#endif
									if (table == null)
									{
										table = (ITable)Nodes[0].Execute(program);
										table.Open();
									}

									if (!table.Next())
										break;
										
									if (_aggregateColumnIndexes.Length > 0)
										table.Select(row);
								#if DEBUG
								}
								finally
								{
									program.Stack.AllowExtraWindowAccess = false;
								}
								#endif
								
								for (int index = 0; index < _aggregateColumnIndexes.Length; index++)
									if (row.HasValue(_aggregateColumnIndexes[index]))
									{
										object value = row[_aggregateColumnIndexes[index]];
										if (readsDeferred)
											value = DataValue.ReadDeferred(program.ValueManager, Operator.Operands[index].DataType, SourceNode.TableVar.Columns[_aggregateColumnIndexes[index]].DataType, value);
										program.Stack.Poke(_aggregateColumnIndexes.Length - 1 - index, value);
									}
									else
										program.Stack.Poke(_aggregateColumnIndexes.Length - 1 - index, null);
								
								// The aggregation block is a scope of its own, once per row: release what it left above the
								// depth it was entered at, before the frame pop nulls those slots. The aggregate column slots
								// poked just above are below this depth and so are not touched.
								int aggregationDepth = program.Stack.Count;
								program.Stack.PushFrame();
								try
								{
									Nodes[2].Execute(program);
								}
								catch (ExitError){}
								finally
								{
									program.Stack.ReleaseAbove(aggregationDepth, program.ValueManager);
									program.Stack.PopFrame();
								}
							}
						}
						finally
						{
							for (int index = 0; index < _aggregateColumnIndexes.Length; index++)
								program.Stack.Pop();

							if (_aggregateColumnIndexes.Length > 0)
								row.Dispose();
						}
						
						// Finalization
						try
						{
							Nodes[3].Execute(program);
						}
						catch (ExitError){}
						
						// Hand the result to the caller, nulling the slot it came out of: the caller owns the value from here,
						// and the release in the finally below must not take it back.
						int resultOffset = program.Stack.Count - stackDepth;
						object result = program.Stack.Peek(resultOffset);
						program.Stack.Poke(resultOffset, null);
						return result;
					}
					finally
					{
						program.Stack.ReleaseAbove(releaseDepth, program.ValueManager);
					}
				}
				finally
				{
					if (table != null)
						table.Dispose();
				}
			}
			finally
			{
				program.Stack.PopWindow();
			}
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			CallExpression expression = new CallExpression();
			expression.Identifier = Schema.Object.EnsureRooted(_operator.OperatorName);
			Expression sourceExpression = (Expression)Nodes[0].EmitStatement(mode);
			if (_aggregateColumnIndexes.Length > 0)
			{
				if (_aggregateColumnIndexes.Length == 0)
					expression.Expressions.Add(new ColumnExtractorExpression(((TableNode)Nodes[0]).DataType.Columns[_aggregateColumnIndexes[0]].Name, sourceExpression));
				else
				{
					ColumnExtractorExpression columnExpression = new ColumnExtractorExpression();
					columnExpression.Expression = sourceExpression;
					for (int index = 0; index < _aggregateColumnIndexes.Length; index++)
						columnExpression.Columns.Add(new ColumnExpression(((TableNode)Nodes[0]).DataType.Columns[_aggregateColumnIndexes[index]].Name));
					expression.Expressions.Add(columnExpression);
				}
			}
			else
				expression.Expressions.Add(sourceExpression);
			expression.Modifiers = Modifiers;
			return expression;
		}
	}
	
	public class CountInitializationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			program.Stack[0] = 0;
			return null;
		}
	}

    public class IntegerInitializationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			program.Stack[0] = null;
			return null;
		}
    }
    
    public class EmptyFinalizationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			return null;
		}
    }

    public class CountAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			program.Stack[0] = checked((int)program.Stack[0] + 1);
			return null;
		}
    }
    
    public class ObjectCountAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				program.Stack[1] = checked((int)program.Stack[1] + 1);
			return null;
		}
    }
    
    public class IntegerSumAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				program.Stack[1] =
					checked
					(
						(int)program.Stack[0] +
						(program.Stack[1] == null ? 0 : (int)program.Stack[1])
					);
			return null;
		}
    }
    
    public class IntegerMinAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if 
			(
				program.Stack[0] != null && 
				(
					program.Stack[1] == null || 
					((int)program.Stack[0] < (int)program.Stack[1])
				)
			)
				program.Stack[1] = program.Stack[0];
			return null;
		}
    }
    
    public class IntegerMaxAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if 
			(
				program.Stack[0] != null && 
				(
					program.Stack[1] == null || 
					((int)program.Stack[0] > (int)program.Stack[1])
				)
			)
				program.Stack[1] = program.Stack[0];
			return null;
		}
    }
    
    public class IntegerAvgInitializationNode : PlanNode
    {
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			plan.Symbols.Push(new Symbol("LCounter", plan.DataTypes.SystemInteger));
		}
		
		public override object InternalExecute(Program program)
		{
			program.Stack.Push(0);
			program.Stack[1] = 0;
			return null;
		}
    }
    
    public class IntegerAvgAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
			{
				program.Stack[1] = checked((int)program.Stack[1] + 1);
				program.Stack[2] = checked((int)program.Stack[2] + (int)program.Stack[0]);
			}
			return null;
		}
    }
    
    public class IntegerAvgFinalizationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if ((int)program.Stack[0] == 0)
				program.Stack[1] = null;
			else
				program.Stack[1] = (decimal)(int)program.Stack[1] / (decimal)(int)program.Stack[0];
			return null;
		}
    }

	public class LongInitializationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			program.Stack[0] = null;
			return null;
		}
	}

	public class LongSumAggregationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				program.Stack[1] =
					checked
					(
						(long)program.Stack[0] +
						(program.Stack[1] == null ? 0 : (long)program.Stack[1])
					);
			return null;
		}
	}

	public class LongMinAggregationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if
			(
				program.Stack[0] != null &&
				(
					program.Stack[1] == null ||
					((long)program.Stack[0] < (long)program.Stack[1])
				)
			)
				program.Stack[1] = program.Stack[0];
			return null;
		}
	}

	public class LongMaxAggregationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if
			(
				program.Stack[0] != null &&
				(
					program.Stack[1] == null ||
					((long)program.Stack[0] > (long)program.Stack[1])
				)
			)
				program.Stack[1] = program.Stack[0];
			return null;
		}
	}

	public class LongAvgInitializationNode : PlanNode
	{
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			plan.Symbols.Push(new Symbol("LCounter", plan.DataTypes.SystemInteger));
		}

		public override object InternalExecute(Program program)
		{
			program.Stack.Push(0);
			program.Stack[1] = (long)0;
			return null;
		}
	}

	public class LongAvgAggregationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
			{
				program.Stack[1] = checked((int)program.Stack[1] + 1);
				program.Stack[2] = checked((long)program.Stack[2] + (long)program.Stack[0]);
			}
			return null;
		}
	}

	public class LongAvgFinalizationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if ((int)program.Stack[0] == 0)
				program.Stack[1] = null;
			else
				program.Stack[1] = (decimal)(long)program.Stack[1] / (decimal)(int)program.Stack[0];
			return null;
		}
	}

	#if USEDOUBLE    
    public class DoubleInitializationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			AProgram.Stack[0].Value = Scalar.FromDouble((double)0.0);
			return null;
		}
    }
    
    public class DoubleMinInitializationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			AProgram.Stack[0].Value = Scalar.FromDouble(double.MaxValue);
			return null;
		}
    }
    
    public class DoubleMaxInitializationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			AProgram.Stack[0].Value = Scalar.FromDouble(double.MinValue);
			return null;
		}
    }
    
    public class DoubleSumAggregationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			AProgram.Stack[1] = Scalar.FromDouble(AProgram.Stack[1].Value.AsDouble() + AProgram.Stack[0].Value.AsDouble());
			return null;
		}
    }
    
    public class DoubleMinAggregationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			if (AProgram.Stack[0].Value.AsDouble() < AProgram.Stack[1].Value.AsDouble())
				AProgram.Stack[1] = AProgram.Stack[0].Value.Copy();
			return null;
		}
    }
    
    public class DoubleMaxAggregationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			if (AProgram.Stack[0].Value.AsDouble() > AProgram.Stack[1].Value.AsDouble())
				AProgram.Stack[1] = AProgram.Stack[0].Value.Copy();
			return null;
		}
    }
    
    public class DoubleAvgInitializationNode : PlanNode
    {
		protected override void InternalBindingTraversal(Plan APlan, PlanNodeVisitor visitor)
		{
			APlan.Symbols.Push(new Symbol("LCounter", Schema.DataType.SystemInteger));
		}
		
		public override object InternalExecute(Program AProgram)
		{
			AProgram.Stack.Push(0);
			AProgram.Stack[1] = Scalar.FromDouble((double)0.0);
			return null;
		}
    }
    
    public class DoubleAvgAggregationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			AProgram.Stack[1] = Scalar.FromInt32(AProcess, (int)AProgram.Stack[1] + 1);
			AProgram.Stack[2].Value = Scalar.FromDouble(AProgram.Stack[2].Value.AsDouble() + AProgram.Stack[0].Value.AsDouble());
			return null;
		}
    }
    
    public class DoubleAvgFinalizationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			AProgram.Stack[1] = Scalar.FromDouble(AProgram.Stack[1].Value.AsDouble() / (int)AProgram.Stack[0]);
			return null;
		}
    }
    #endif
    
    public class DecimalInitializationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			program.Stack[0] = null;
			return null;
		}
    }
    
    public class DecimalSumAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				program.Stack[1] = 
					program.Stack[1] == null ? 
						(decimal)program.Stack[0] : 
						((decimal)program.Stack[1] + (decimal)program.Stack[0]);
			return null;
		}
    }
    
    public class DecimalMinAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				if (program.Stack[1] == null || ((decimal)program.Stack[0] < (decimal)program.Stack[1]))
					program.Stack[1] = program.Stack[0];
			return null;
		}
    }
    
    public class DecimalMaxAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				if (program.Stack[1] == null || ((decimal)program.Stack[0] > (decimal)program.Stack[1]))
					program.Stack[1] = program.Stack[0];
			return null;
		}
    }
    
    public class DecimalAvgInitializationNode : PlanNode
    {
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			plan.Symbols.Push(new Symbol("LCounter", plan.DataTypes.SystemInteger));
		}
		
		public override object InternalExecute(Program program)
		{
			program.Stack.Push(0);
			program.Stack[1] = 0.0m;
			return null;
		}
    }
    
    public class DecimalAvgAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
			{
				program.Stack[1] = checked((int)program.Stack[1] + 1);
				program.Stack[2] = (decimal)program.Stack[2] + (decimal)program.Stack[0];
			}
			return null;
		}
    }
    
    public class DecimalAvgFinalizationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if ((int)program.Stack[0] == 0)
				program.Stack[1] = null;
			else
				program.Stack[1] = (decimal)program.Stack[1] / (int)program.Stack[0];
			return null;
		}
    }
    
	public class MoneyInitializationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			program.Stack[0] = null;
			return null;
		}
	}
    
	public class MoneySumAggregationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				program.Stack[1] = 
					program.Stack[1] == null ? 
						(decimal)program.Stack[0] :
						((decimal)program.Stack[1] + (decimal)program.Stack[0]);
			return null;
		}
	}
	
	public class MoneyMinAggregationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				if (program.Stack[1] == null || ((decimal)program.Stack[0] < (decimal)program.Stack[1]))
					program.Stack[1] = program.Stack[0];
			return null;
		}
	}
    
	public class MoneyMaxAggregationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				if (program.Stack[1] == null || ((decimal)program.Stack[0] > (decimal)program.Stack[1]))
					program.Stack[1] = program.Stack[0];
			return null;
		}
	}
	
	public class MoneyAvgInitializationNode : PlanNode
	{
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			plan.Symbols.Push(new Symbol("LCounter", plan.DataTypes.SystemInteger));
		}
		
		public override object InternalExecute(Program program)
		{
			program.Stack.Push(0);
			program.Stack[1] = 0.0m;
			return null;
		}
	}
    
	public class MoneyAvgAggregationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
			{
				program.Stack[1] = checked((int)program.Stack[1] + 1);
				program.Stack[2] = (decimal)program.Stack[2] + (decimal)program.Stack[0];
			}
			return null;
		}
	}
	
	public class MoneyAvgFinalizationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			if ((int)program.Stack[0] == 0)
				program.Stack[1] = null;
			else
				program.Stack[1] = (decimal)program.Stack[1] / (int)program.Stack[0];
			return null;
		}
	}
	
	public class StringInitializationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			program.Stack[0] = null;
			return null;
		}
    }
    
	// NOTE: Min and Max over a String compare with OrdinalIgnoreCase, so they ignore case where every other D4 String
	// comparison in this engine does not - iCompare and iLess are ordinal and case-sensitive, and
	// TestFramework.Coverage.Scripts' Globalization script pins that rule. Measured 2026-12-11: Min and Max over just
	// 'Dataphor' and 'dataphor' both return 'Dataphor', the first value seen, while 'dataphor' > 'Dataphor' is true.
	// This is deliberate rather than a port defect: it dates to the 2009 upstream commit b6d4917c, and check 659 of the
	// device-coverage corpus records the case-insensitive answer, so the behaviour is the specification by this
	// repository's rule. Do not "correct" it to a case-sensitive comparison - that would break a recorded expectation.
	// It is also why no collation a device could name lets a SQL device reproduce Max(String); a device answers by its
	// database's comparison instead (docs/architecture/devices/whose-answer-a-device-gives.md).
    public class StringMinAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				if (program.Stack[1] == null || (String.Compare((string)program.Stack[0], (string)program.Stack[1], StringComparison.OrdinalIgnoreCase) < 0))
					program.Stack[1] = program.Stack[0];
			return null;
		}
    }
    
    public class StringMaxAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				if (program.Stack[1] == null || (String.Compare((string)program.Stack[0], (string)program.Stack[1], StringComparison.OrdinalIgnoreCase) > 0))
					program.Stack[1] = program.Stack[0];
			return null;
		}
    }

    public class VersionNumberMinAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				if ((program.Stack[1] == null) || (VersionNumber.Compare((VersionNumber)program.Stack[0], (VersionNumber)program.Stack[1]) < 0))
					program.Stack[1] = program.Stack[0];
			return null;
		}
    }
    
    public class VersionNumberMaxAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				if ((program.Stack[1] == null) || (VersionNumber.Compare((VersionNumber)program.Stack[0], (VersionNumber)program.Stack[1]) > 0))
					program.Stack[1] = program.Stack[0];
			return null;
		}
    }

	#if USEISTRING    
    public class IStringInitializationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			AProgram.Stack[0].Value = new Scalar(AProcess, AProcess.DataTypes.SystemIString, null);
			return null;
		}
    }
    
    public class IStringMinAggregationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			if (AProgram.Stack[0] != null)
				if (AProgram.Stack[1] == null || (String.Compare((string)AProgram.Stack[0], (string)AProgram.Stack[1], true) < 0))
					AProgram.Stack[1] = AProgram.Stack[0].Value.Copy();
			return null;
		}
    }
    
    public class IStringMaxAggregationNode : PlanNode
    {
		public override object InternalExecute(Program AProgram)
		{
			if (AProgram.Stack[0] != null)
				if (AProgram.Stack[1] == null || (String.Compare((string)AProgram.Stack[0], AProgram.Stack[2].Value.AsString, true) > 0))
					AProgram.Stack[1] = AProgram.Stack[0].Value.Copy();
			return null;
		}
    }
    #endif
    
	public class BooleanAllInitializationNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			program.Stack[0] = true;
			return null;
		}
	}
	    
    public class BooleanAllAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				program.Stack[1] = (bool)program.Stack[1] && (bool)program.Stack[0];
			return null;
		}
    }
    
    public class BooleanAnyInitializationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			program.Stack[0] = false;
			return null;
		}
    }
    
    public class BooleanAnyAggregationNode : PlanNode
    {
		public override object InternalExecute(Program program)
		{
			if (program.Stack[0] != null)
				program.Stack[1] = (bool)program.Stack[1] || (bool)program.Stack[0];
			return null;
		}
    }
}

