/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Text;
using System.Collections.Generic;

namespace Alphora.Dataphor.DAE.Runtime
{
	using Alphora.Dataphor.DAE.Schema;
	using Alphora.Dataphor.DAE.Language.D4;
	using Alphora.Dataphor.DAE.Compiling;
	using Alphora.Dataphor.DAE.Server;
	using Alphora.Dataphor.DAE.Streams;
	using Alphora.Dataphor.DAE.Runtime.Data;
	using Alphora.Dataphor.DAE.Runtime.Instructions;
	using Alphora.Dataphor.DAE.Language;
	
	/// <summary>
	/// Provides value management services for processes within the DAE.
	/// </summary>
	public interface IValueManager
	{
		Schema.DataTypes DataTypes { get; }
		IStreamManager StreamManager { get; }
		IConveyor GetConveyor(Schema.IScalarType AScalarType);
		Schema.IDataType CompileTypeSpecifier(string ATypeSpecifier);
		Schema.Order FindClusteringOrder(Schema.TableVar ATableVar);
		/// <summary>The key a table of the given table variable is physically kept in the order of.</summary>
		/// <remarks>
		/// Beside FindClusteringOrder because the two answer different questions where a key or a declared order carries
		/// the DAE.IsClustered tag: the order is what the tag names, the key is what tells two rows of it apart. The
		/// memory device's access paths are derived from both - see NativeTable.AccessPaths.
		/// </remarks>
		Schema.Key FindClusteringKey(Schema.TableVar ATableVar);
		Schema.Order OrderFromKey(Schema.Key AKey);
		bool OrderIncludesKey(Schema.Order AIncludingOrder, Schema.Key AIncludedKey);
		bool OrderIncludesOrder(Schema.Order AIncludingOrder, Schema.Order AIncludedOrder);
		Schema.Sort GetUniqueSort(Schema.IDataType ADataType);
		int EvaluateSort(Schema.OrderColumn AOrderColumn, object AIndexValue, object ACompareValue);
		Schema.Sort GetEqualitySort(Schema.IDataType ADataType);
		bool EvaluateEqualitySort(Schema.Sort ASort, object AIndexValue, object ACompareValue);
		IDataValue GetAsDataValue(Schema.Representation ARepresentation, object AValue);
		object GetAsNative(Schema.Representation ARepresentation, object AValue);
		object SetAsNative(Schema.Representation ARepresentation, object AValue, object ANewValue);
		/// <summary>The data type of a value, found from the value itself.</summary>
		/// <remarks>
		/// Takes the value, not its Type: it calls GetType for itself. Handing it a Type answers the generic
		/// System.Scalar for everything, which has no class definition and so no conveyor, and the value then throws
		/// the first time anything asks for its physical size.
		/// </remarks>
		Schema.IDataType GetRuntimeType(object AValue);
	}
	
	/// <summary>
	/// Provides value management services for processes within the DAE.
	/// </summary>
	public class ValueManager : IValueManager
	{
		public ValueManager(ServerProcess serverProcess, IServerProcess serverProcessInterface)
		{
			_serverProcess = serverProcess;
			_serverProcessInterface = serverProcessInterface;
			_plan = new Plan(_serverProcess);
		}
		
		private ServerProcess _serverProcess;
		private IServerProcess _serverProcessInterface;

		private Plan _plan;
		
		public Schema.DataTypes DataTypes { get { return _serverProcess.DataTypes; } }
		
		public IStreamManager StreamManager { get { return (IStreamManager)_serverProcessInterface; } }
		
		private Dictionary<string, IConveyor> _conveyors = new Dictionary<string, IConveyor>();
		
		public IConveyor GetConveyor(Schema.IScalarType scalarType)
		{
			IConveyor conveyor;
			if (!_conveyors.TryGetValue(scalarType.Name, out conveyor))
			{
				conveyor = (IConveyor)_serverProcessInterface.CreateObject(scalarType.ClassDefinition, null);
				_conveyors.Add(scalarType.Name, conveyor);
			}
			return conveyor;
		}
		
		public Schema.IDataType CompileTypeSpecifier(string typeSpecifier)
		{
			return Compiler.CompileTypeSpecifier(_plan, new Parser().ParseTypeSpecifier(typeSpecifier));
		}
		
		public Schema.Order FindClusteringOrder(Schema.TableVar tableVar)
		{
			return Compiler.FindClusteringOrder(_plan, tableVar);
		}
		
		public Schema.Key FindClusteringKey(Schema.TableVar tableVar)
		{
			return Compiler.FindClusteringKey(_plan, tableVar);
		}
		
		public bool OrderIncludesKey(Schema.Order includingOrder, Schema.Key includedKey)
		{
			return Compiler.OrderIncludesKey(_plan, includingOrder, includedKey);
		}
		
		public bool OrderIncludesOrder(Schema.Order includingOrder, Schema.Order includedOrder)
		{
			return Compiler.OrderIncludesOrder(_plan, includingOrder, includedOrder);
		}
		
		public Schema.Order OrderFromKey(Schema.Key key)
		{
			return Compiler.OrderFromKey(_plan, key);
		}
		
		public Schema.Sort GetUniqueSort(Schema.IDataType type)
		{
			return Compiler.GetUniqueSort(_plan, type);
		}

		public Schema.Sort GetEqualitySort(Schema.IDataType type)
		{
			return Compiler.GetEqualitySort(_plan, type);
		}
		
		public int EvaluateSort(Schema.OrderColumn orderColumn, object indexValue, object compareValue)
		{
			#if USEICOMPARABLE
			IComparable indexComparable = AIndexValue as IComparable;
			if (indexComparable != null)
				return indexComparable.CompareTo(ACompareValue) * (AOrderColumn.Ascending ? 1 : -1);
			else
			{
			#endif
				// NOTE: Use currently executing program because the whole point is that this is inner loop sort code.
				// We don't want to have to use a new program, or
				Program program = _serverProcess.ExecutingProgram;
				//LProgram.Stack.PushWindow(0);
				//try
				//{
					program.Stack.Push(indexValue);
					program.Stack.Push(compareValue);
					try
					{
						// NOTE: this cast is the one EvaluateEqualitySort below no longer makes, and for the same
						// reason it is still safe here: an ordering sort is an iCompare expression, which answers nil
						// if it cannot tell. Its caller NativeRowTree.Compare guards a nil key column itself, and the
						// non-scalar branch it guards into cannot be built - a row, list or table type resolves no
						// iLess, so no ordering sort exists for one (verified 2026-12-08: a key over a row-typed
						// column fails to compile with "Unable to construct a sort"), where an equality sort does.
						// So only a scalar type whose own iCompare answers nil for two non-nil operands reaches it,
						// and no built-in type does. Revisit if one ever can: an order has three answers rather than
						// two, so what a nil means here is a decision and not the false below.
						return ((int)orderColumn.Sort.CompareNode.Execute(program)) * (orderColumn.Ascending ? 1 : -1);
					}
					finally
					{
						program.Stack.Pop();
						program.Stack.Pop();
					}
				//}
				//finally
				//{
				//	LProgram.Stack.PopWindow();
				//}
			#if USEICOMPARABLE
			} 
			#endif
		}

		public bool EvaluateEqualitySort(Schema.Sort sort, object indexValue, object compareValue)
		{
			// NOTE: Use currently executing program because the whole point is that this is inner loop sort code.
			// We don't want to have to use a new program, or
			Program program = _serverProcess.ExecutingProgram;
			//LProgram.Stack.PushWindow(0);
			//try
			//{
				program.Stack.Push(indexValue);
				program.Stack.Push(compareValue);
				try
				{
					// An equality sort is an ordinary D4 expression, so it answers nil whenever it cannot tell: 'a' =
					// nil is nil, and so is row { nil ID } = row { 1 ID }. Casting that to bool threw a
					// NullReferenceException, which the engine reported as "A nil was encountered where a value was
					// expected". An answer the engine cannot give is not equality, which is the only reading a set or
					// an index can act on.
					// NOTE: NativeSet is the only caller a D4 script can reach, so Distinct over a list is the whole
					// of what this answers for today. The other caller, NativeRowMap.CompareKeys, is unreachable:
					// the only two things that build a NativeRowMap are ProjectTableMap, gated on a
					// ProjectNodeBase.EqualitySorts nothing ever assigns, and DistinctTable, built only from
					// DistinctNode, which is reached only through Compiler.EmitDistinctNode - itself uncalled, and
					// resolving an operator iDistinct that no library registers (read 2026-12-08). An in-memory table
					// does not come through here at all: NativeTable keeps its indexes as NativeRowTrees, which order
					// through EvaluateSort above. Were NativeRowMap wired up, it guards nil itself at the top of each
					// key column - two nil columns compare equal and one nil unequal, neither reaching here - so it
					// would meet a nil answer only for a non-scalar key column whose own contents include a nil, or a
					// scalar type whose = answers nil for two non-nil operands; both threw before and now compare
					// unequal. If an index ever needs two such keys to collide, that decision belongs in
					// NativeRowMap rather than here.
					var result = sort.CompareNode.Execute(program);
					return (result is bool booleanResult) && booleanResult;
				}
				finally
				{
					program.Stack.Pop();
					program.Stack.Pop();
				}
			//}
			//finally
			//{
			//	LProgram.Stack.PopWindow();
			//}
		}
		
        private void EnsureReadNode(Plan plan, Schema.Representation representation)
        {
			if (representation.ReadNode == null)
			{
				if (representation.Properties.Count > 1)
					throw new SchemaException(SchemaException.Codes.InvalidConversionRepresentation, representation.Name, representation.ScalarType.Name);
					
				plan.Symbols.Push(new Symbol("AValue", representation.ScalarType));
				try
				{
					representation.ReadNode = Compiler.Compile(plan, new QualifierExpression(new IdentifierExpression("AValue"), new IdentifierExpression(representation.Properties[0].Name)));
				}
				finally
				{
					plan.Symbols.Pop();
				}
			}
        }
        
        public IDataValue GetAsDataValue(Schema.Representation representation, object tempValue)
        {
			EnsureReadNode(_plan, representation);
			Program program = _serverProcess.ExecutingProgram;
			program.Stack.Push(tempValue);
			try
			{
				return DataValue.FromNative(this, representation.ScalarType, representation.ReadNode.Execute(program));
			}
			finally
			{
				program.Stack.Pop();
			}
        }
        
        public object GetAsNative(Schema.Representation representation, object tempValue)
        {
			EnsureReadNode(_plan, representation);
			Program program = _serverProcess.ExecutingProgram;
			program.Stack.Push(tempValue);
			try
			{
				return representation.ReadNode.Execute(program);
			}
			finally
			{
				program.Stack.Pop();
			}
        }

        private void EnsureWriteNode(Plan plan, Schema.Representation representation)
        {
			if (representation.WriteNode == null)
			{
				if (representation.Properties.Count > 1)
					throw new SchemaException(SchemaException.Codes.InvalidConversionRepresentation, representation.Name, representation.ScalarType.Name);
					
				plan.Symbols.Push(new Symbol("AValue", representation.ScalarType));
				try
				{
					plan.Symbols.Push(new Symbol("ANewValue", representation.Properties[0].DataType));
					try
					{
						representation.WriteNode = Compiler.Compile(plan, new AssignmentStatement(new QualifierExpression(new IdentifierExpression("AValue"), new IdentifierExpression(representation.Properties[0].Name)), new IdentifierExpression("ANewValue"))).Nodes[1];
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
        }
        
        public object SetAsNative(Schema.Representation representation, object tempValue, object newValue)
        {
			EnsureWriteNode(_plan, representation);
			Program program = _serverProcess.ExecutingProgram;
			program.Stack.Push(tempValue);
			try
			{
				program.Stack.Push(newValue);
				try
				{
					return representation.WriteNode.Execute(program);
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

		public Schema.IDataType GetRuntimeType(object tempValue)
		{
			if (tempValue == null)
				return _plan.Catalog.DataTypes.SystemScalar;

			if (tempValue is DataValue)
				return ((DataValue)tempValue).DataType;

			var type = _plan.Catalog.GetRuntimeType(tempValue.GetType());
			if (type == null) 
			{
				type = (Schema.ScalarType)NativeTypeToScalarType(tempValue.GetType());
			}

			return type;
		}

		private Schema.IScalarType NativeTypeToScalarType(Type type)
		{
			if (type == NativeAccessors.AsBoolean.NativeType) return DataTypes.SystemBoolean;
			if (type == NativeAccessors.AsByte.NativeType) return DataTypes.SystemByte;
			if (type == NativeAccessors.AsByteArray.NativeType) return DataTypes.SystemBinary;
			if (type == NativeAccessors.AsDateTime.NativeType) return DataTypes.SystemDateTime;
			if (type == NativeAccessors.AsDecimal.NativeType) return DataTypes.SystemDecimal;
			if (type == NativeAccessors.AsException.NativeType) return DataTypes.SystemError;
			if (type == NativeAccessors.AsGuid.NativeType) return DataTypes.SystemGuid;
			if (type == NativeAccessors.AsInt16.NativeType) return DataTypes.SystemShort;
			if (type == NativeAccessors.AsInt32.NativeType) return DataTypes.SystemInteger;
			if (type == NativeAccessors.AsInt64.NativeType) return DataTypes.SystemLong;
			if (type == NativeAccessors.AsString.NativeType) return DataTypes.SystemString;
			if (type == NativeAccessors.AsTimeSpan.NativeType) return DataTypes.SystemTimeSpan;
			return DataTypes.SystemScalar;
		}
	}
}
