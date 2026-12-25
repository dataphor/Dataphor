/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

#define NILPROPOGATION

// TODO: don't use exceptions for flow control at run-time
// TODO: don't push frames unless it is necessary
// TODO: optimize application transaction calls in the CallNode

using System;
using System.Text;
using System.Threading;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;
using Alphora.Dataphor.DAE.Compiling;
using Alphora.Dataphor.DAE.Compiling.Visitors;
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.DAE.Streams;
using Alphora.Dataphor.DAE.Runtime;
using Alphora.Dataphor.DAE.Runtime.Data;
using Alphora.Dataphor.DAE.Runtime.Instructions;
using Alphora.Dataphor.DAE.Device.Catalog;
using Alphora.Dataphor.DAE.Device.ApplicationTransaction;
using Schema = Alphora.Dataphor.DAE.Schema;
using System.Collections.Generic;
using System.Collections;
using System.Linq;

namespace Alphora.Dataphor.DAE.Runtime.Instructions
{
	public class BlockNode : PlanNode
	{
		public BlockNode() : base()
		{
			IsBreakable = true;
		}
		
		public override object InternalExecute(Program program)
		{
			for (int index = 0; index < NodeCount; index++)
				Nodes[index].Execute(program);
			return null;
		}

		public override Statement EmitStatement(EmitMode mode)
		{
			Block block = new Block();
			Statement statement;
			for (int index = 0; index < NodeCount; index++)
			{
				statement = Nodes[index].EmitStatement(mode);
				if (!(statement is EmptyStatement))
					block.Statements.Add(statement);
			}
			switch (block.Statements.Count)
			{
				case 0: return new EmptyStatement();
				case 1: return block.Statements[0];
				default: return block;
			}
		}
	}
	
	public class DelimitedBlockNode : PlanNode
	{
		public DelimitedBlockNode() : base()
		{
			IsBreakable = true;
		}
		
		public override object InternalExecute(Program program)
		{
			for (int index = 0; index < NodeCount; index++)
				Nodes[index].Execute(program);
			return null;
		}

		public override Statement EmitStatement(EmitMode mode)
		{
			// NOTE: this DelimitedBlock holds its children directly, which is not the shape parsing "begin ... end"
			// gives (see the canonical-shape rule on Parser.DelimitedBlock(string[])). It prints correctly - the
			// emitter walks whatever statements it finds - and nothing compares a plan-emitted tree with a re-parse
			// of its text, so it is fine as it stands. If something ever does compare them, give this block one Block
			// child the way the parser now does.
			DelimitedBlock block = new DelimitedBlock();
			Statement statement;
			for (int index = 0; index < NodeCount; index++)
			{
				statement = Nodes[index].EmitStatement(mode);
				if (!(statement is EmptyStatement))
					block.Statements.Add(statement);
			}
			return block;
		}
	}
	
	public class FrameNode : PlanNode
	{
		public FrameNode() : base()
		{
			IsBreakable = true;
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			plan.Symbols.PushFrame();
			try
			{
				base.InternalBindingTraversal(plan, visitor);
			}
			finally
			{
				plan.Symbols.PopFrame();
			}
		}
		
		// This is the D4 "begin ... end" statement, and the scope whose variables a raise, an exit, a break or a
		// continue used to leak: the releases were statements the compiler appended to the end of the block, so only
		// control reaching that end ran them (bug-an-error-inside-a-block-leaks-its-binary-values). Releasing above the
		// entry depth in the finally that already pops the frame covers every path out, and needs no agreement with the
		// compiler about which slots the block declared.
		public override object InternalExecute(Program program)
		{
			int stackDepth = program.Stack.Count;
			program.Stack.PushFrame();
			try
			{
				Nodes[0].Execute(program);
				return null;
			}
			finally
			{
				program.Stack.ReleaseAbove(stackDepth, program.ValueManager);
				program.Stack.PopFrame();
			}
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			return Nodes[0].EmitStatement(mode);
		}
	}
	
	public class ExpressionStatementNode : PlanNode
	{
		public ExpressionStatementNode() : base()
		{
			IsBreakable = true;
		}
		
		public ExpressionStatementNode(PlanNode node) : base()
		{
			Nodes.Add(node);
		}
		
		public override object InternalExecute(Program program)
		{
			object objectValue = Nodes[0].Execute(program);
			DataValue.DisposeValue(program.ValueManager, objectValue);
			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			return new ExpressionStatement((Expression)Nodes[0].EmitStatement(mode));
		}
	}
	
	public class ControlError : Exception
	{
		public ControlError() : base(){} 
	}

	public class ExitError : ControlError
	{
		public ExitError() : base(){}
	}
	
	public class ExitNode : PlanNode
	{
		public ExitNode() : base()
		{
			IsBreakable = true;
		}

		public override object InternalExecute(Program program)
		{
			throw new ExitError();
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			return new ExitStatement();
		}
	}
	
	public class WhileNode : PlanNode
	{
		public WhileNode() : base()
		{
			IsBreakable = true;
		}

		public override object InternalExecute(Program program)
		{
			try
			{
				while (true)
				{
					try
					{
						object objectValue = Nodes[0].Execute(program);
						if ((objectValue == null) || !(bool)objectValue)
							break;
							
						Nodes[1].Execute(program);
					}
					catch (ContinueError) { }
				}
			}
			catch (BreakError) { }
			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			WhileStatement statement = new WhileStatement();
			statement.Condition = (Expression)Nodes[0].EmitStatement(mode);
			statement.Statement = Nodes[1].EmitStatement(mode);
			return statement;
		}
	}
	
	public class DoWhileNode : PlanNode
	{
		public DoWhileNode() : base()
		{
			IsBreakable = true;
		}

		public override object InternalExecute(Program program)
		{
			try
			{
				while (true)
				{
					try
					{
						Nodes[0].Execute(program);
						object objectValue = Nodes[1].Execute(program);
						if ((objectValue == null) || !(bool)objectValue)
							break;
					}
					catch (ContinueError){}
				}
			}
			catch (BreakError){}
			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			DoWhileStatement statement = new DoWhileStatement();
			statement.Statement = Nodes[0].EmitStatement(mode);
			statement.Condition = (Expression)Nodes[1].EmitStatement(mode);
			return statement;
		}
	}

	// ForEachNode
	//	Nodes[0] - Iteration Expression
	//	Nodes[1] - Iteration Statement
	public class ForEachNode : PlanNode
	{
		public ForEachNode() : base()
		{
			IsBreakable = true;
		}
		
		private ForEachStatement _statement;
		public ForEachStatement Statement
		{
			get { return _statement; }
			set { _statement = value; }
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
		/// Everything the compiler puts on this node, not only the borrowed flag: a copy that lost the statement, the
		/// variable's type or the stack location would bind to the wrong slot. Nothing clones a foreach today - Clone
		/// is reached only from the nodes that copy a comparison or a call's result allocation, neither of which can
		/// hold one - so this is for whoever makes it reachable.
		/// </remarks>
		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newForEachNode = (ForEachNode)newNode;
			newForEachNode._statement = _statement;
			newForEachNode._variableType = _variableType;
			newForEachNode._location = _location;
			newForEachNode._releaseTargetBeforeLending = _releaseTargetBeforeLending;
		}

		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			#if USEVISIT
			Nodes[0] = visitor.Visit(plan, Nodes[0]);
			#else
			Nodes[0].BindingTraversal(plan, visitor);
			#endif
			if (_statement.VariableName == String.Empty)
				plan.EnterRowContext();
			try
			{
				if ((_statement.VariableName == String.Empty) || _statement.IsAllocation)
					plan.Symbols.Push(new Symbol(_statement.VariableName, _variableType));
				try
				{
					if ((_statement.VariableName != String.Empty) && !_statement.IsAllocation)
					{
						int columnIndex;
						Location = Compiler.ResolveVariableIdentifier(plan, _statement.VariableName, out columnIndex);
						if (Location < 0)
							throw new CompilerException(CompilerException.Codes.UnknownIdentifier, _statement.VariableName);
							
						if (columnIndex >= 0)
							throw new CompilerException(CompilerException.Codes.InvalidColumnBinding, _statement.VariableName);
					}

					#if USEVISIT
					Nodes[1] = visitor.Visit(plan, Nodes[1]);
					#else
					Nodes[1].BindingTraversal(plan, visitor);
					#endif
				}
				finally
				{
					if ((_statement.VariableName == String.Empty) || _statement.IsAllocation)
						plan.Symbols.Pop();
				}
			}
			finally
			{
				if (_statement.VariableName == String.Empty)
					plan.ExitRowContext();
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
			if (Nodes[0].DataType is Schema.ICursorType)
			{
				CursorValue cursorValue = (CursorValue)Nodes[0].Execute(program);
				Cursor cursor = program.CursorManager.GetCursor(cursorValue.ID);
				try
				{
					int stackIndex = 0;
					if ((_statement.VariableName == String.Empty) || _statement.IsAllocation)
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
										Nodes[1].Execute(program);
									}
									catch (ContinueError) {}
								}
							}
							finally
							{
								program.Stack.Poke(stackIndex, null);
							}
						}
					}
					finally
					{
						if ((_statement.VariableName == String.Empty) || _statement.IsAllocation)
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
						if ((_statement.VariableName == String.Empty) || _statement.IsAllocation)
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
									Nodes[1].Execute(program);
								}
								catch (ContinueError) {}
							}
						}
						finally
						{
							// The slot was lent an element the list owns, so it is nulled rather than released, and nulled on
							// every path out - which is what the cursor branch above has always done. A loop over a variable
							// the script declared itself therefore leaves that variable nil, where it used to hold the list's
							// last element; the release below is the list's, and the two together release each element once.
							program.Stack.Poke(stackIndex, null);
							if ((_statement.VariableName == String.Empty) || _statement.IsAllocation)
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
			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			ForEachStatement statement = new ForEachStatement();
			statement.IsAllocation = _statement.IsAllocation;
			statement.VariableName = _statement.VariableName;
			if (Nodes[0] is CursorNode)
			{
				CursorSelectorExpression cursorSelectorExpression = (CursorSelectorExpression)Nodes[0].EmitStatement(mode);
				statement.Expression = cursorSelectorExpression.CursorDefinition;
			}
			else
				statement.Expression = new CursorDefinition((Expression)Nodes[0].EmitStatement(mode));
			
			statement.Statement = Nodes[1].EmitStatement(mode);	
			
			return statement;
		}
	}

	public class BreakError : ControlError
	{
		public BreakError() : base(){}
	}
	
	public class BreakNode : PlanNode
	{
		public BreakNode() : base()
		{
			IsBreakable = true;
		}

		public override object InternalExecute(Program program)
		{
			throw new BreakError();
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			return new BreakStatement();
		}
	}

	public class ContinueError : ControlError
	{
		public ContinueError() : base(){}
	}
	
	public class ContinueNode : PlanNode
	{
		public ContinueNode() : base()
		{
			IsBreakable = true;
		}

		public override object InternalExecute(Program program)
		{
			throw new ContinueError();
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			return new ContinueStatement();
		}
	}

	public class RaiseNode : PlanNode
	{
		public RaiseNode() : base()
		{
			IsBreakable = true;
		}

		public override object InternalExecute(Program program)
		{
			object error;
			bool isReraise;
			if (NodeCount > 0)
			{
				error = Nodes[0].Execute(program);
				// Re-raising the error the enclosing handler caught (on E : Error do raise E;) is passing it on unchanged.
				isReraise = (error != null) && Object.ReferenceEquals(error, program.Stack.ErrorVar);
				program.Stack.ErrorVar = error;
			}
			else
			{
				error = program.Stack.ErrorVar;
				isReraise = true;
			}
			if (error == null)
				throw new RuntimeException(RuntimeException.Codes.NilEncountered);
			program.ReportThrow();
			if (isReraise)
				ExceptionDispatchInfo.Throw((Exception)error);
			// NOTE: accepted tradeoff - any other raise is a plain throw, which starts the error's stack here, rather than an ExceptionDispatchInfo rethrow on every raise: that would add the current frames to the saved trace of an error value kept in a variable and raised again and again (a retry loop), and only a plain throw resets it. TryExceptNode clears ErrorVar after each handled error, so a later raise of the stored value lands here. Revisit if a report needs the first raise's stack for a stored error value.
			throw (Exception)error;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			RaiseStatement statement = new RaiseStatement();
			if (NodeCount > 0)
				statement.Expression = (Expression)Nodes[0].EmitStatement(mode);
			return statement;
		}
	}
	
	public class TryFinallyNode : PlanNode
	{
		public TryFinallyNode() : base()
		{
			IsBreakable = true;
		}

		public override object InternalExecute(Program program)
		{
			try
			{
				Nodes[0].Execute(program);
				return null;
			}
			finally
			{
				Nodes[1].Execute(program);
			}
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			TryFinallyStatement statement = new TryFinallyStatement();
			statement.TryStatement = Nodes[0].EmitStatement(mode);
			statement.FinallyStatement = Nodes[1].EmitStatement(mode);
			return statement;
		}
	}
	
	public class ErrorHandlerNode : PlanNode
	{
		public ErrorHandlerNode() : base()
		{
		    IsBreakable = true;
		}
		
		protected bool _isGeneric;
		public bool IsGeneric
		{
			get { return _isGeneric; }
			set { _isGeneric = value; }
		}
		
		protected Schema.IDataType _errorType;
		public Schema.IDataType ErrorType
		{
			get { return _errorType; }
			set { _errorType = value; }
		}
		
		protected string _variableName = String.Empty;
		public string VariableName
		{
			get { return _variableName; }
			set { _variableName = value == null ? String.Empty : value; }
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			plan.Symbols.PushFrame();
			try
			{
				if (_variableName != String.Empty)
					plan.Symbols.Push(new Symbol(_variableName, _errorType));
				base.InternalBindingTraversal(plan, visitor);
			}
			finally
			{
				plan.Symbols.PopFrame();
			}
		}

		// The same rule as FrameNode, covering the copy of the error this pushes as well as whatever the handler's own
		// statement declares. The compiler used to wrap this node in a release block, which never ran: TryExceptNode
		// reaches the handler through GetErrorHandlerNode and executes the handler itself, and the wrapper's releases
		// would in any case have run after the frame holding their slots was popped.
		public override object InternalExecute(Program program)
		{
			int stackDepth = program.Stack.Count;
			program.Stack.PushFrame();
			try
			{
				if (_variableName != String.Empty)
					program.Stack.Push(DataValue.CopyValue(program.ValueManager, program.Stack.ErrorVar));
				Nodes[0].Execute(program);	   
				return null;
			}
			finally
			{
				program.Stack.ReleaseAbove(stackDepth, program.ValueManager);
				program.Stack.PopFrame();
			}
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			if (IsGeneric)
			{
				GenericErrorHandler handler = new GenericErrorHandler();
				handler.Statement = Nodes[0].EmitStatement(mode);
				return handler;
			}
			else
			{
				if (VariableName != String.Empty)
				{
					ParameterizedErrorHandler handler = new ParameterizedErrorHandler(ErrorType.Name, VariableName);
					handler.Statement = Nodes[0].EmitStatement(mode);
					return handler;
				}
				else
				{
					SpecificErrorHandler handler = new SpecificErrorHandler(ErrorType.Name);
					handler.Statement = Nodes[0].EmitStatement(mode);
					return handler;
				}
			}
		}
	}
	
	public class TryExceptNode : PlanNode
	{
		public TryExceptNode() : base()
		{
			IsBreakable = true;
		}
		
		public static ErrorHandlerNode GetErrorHandlerNode(PlanNode node)
		{
			ErrorHandlerNode result = node as ErrorHandlerNode;
			if (result != null)
				return result;
			return GetErrorHandlerNode(node.Nodes[0]);
		}
		
		public override object InternalExecute(Program program)
		{
			try
			{
				Nodes[0].Execute(program);
			}
			catch (Exception exception)
			{
				// if this is a host exception, set the error variable
				if (program.Stack.ErrorVar == null)
					program.Stack.ErrorVar = exception;
					
				ErrorHandlerNode node;
				object errorVar = program.Stack.ErrorVar;
				for (int index = 1; index < NodeCount; index++)
				{
					node = GetErrorHandlerNode(Nodes[index]);
					if (program.DataTypes.SystemError.Is(node.ErrorType)) // TODO: No RTTI on the error
					{
						node.Execute(program);
						break;
					}
				}
				program.Stack.ErrorVar = null;
			}
			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			TryExceptStatement statement = new TryExceptStatement();
			statement.TryStatement = Nodes[0].EmitStatement(mode);
			for (int index = 1; index < Nodes.Count; index++)
				statement.ErrorHandlers.Add((GenericErrorHandler)GetErrorHandlerNode(Nodes[index]).EmitStatement(mode));
			return statement;
		}
	}
	
	public class IfNode : PlanNode
	{
		public IfNode() : base()
		{
			IsBreakable = true;
		}

		public override object InternalExecute(Program program)
		{
			object objectValue = Nodes[0].Execute(program);
			bool tempValue = false;
			#if NILPROPOGATION
			if ((objectValue == null))
				tempValue = false;
			else
			#endif
				tempValue = (bool)objectValue;
			if (tempValue)
				Nodes[1].Execute(program);
			else
				if (Nodes.Count > 2)
					Nodes[2].Execute(program);

			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			IfStatement statement = new IfStatement();
			statement.Expression = (Expression)Nodes[0].EmitStatement(mode);
			statement.TrueStatement = Nodes[1].EmitStatement(mode);
			if (Nodes.Count > 2)
				statement.FalseStatement = Nodes[2].EmitStatement(mode);
			return statement;
		}
	}
	
	public class CaseNode : PlanNode
	{
		public CaseNode() : base()
		{
			IsBreakable = true;
		}
		
		public override object InternalExecute(Program program)
		{
			foreach (CaseItemNode node in Nodes)
			{
				if (node.Nodes.Count == 2)
				{
					bool tempValue = false;
					object objectValue = node.Nodes[0].Execute(program);
					#if NILPROPOGATION
					if ((objectValue == null))
						tempValue = false;
					else
					#endif
						tempValue = (bool)objectValue;
					
					if (tempValue)
					{
						node.Nodes[1].Execute(program);
						break;
					}
				}
				else
				{
					node.Nodes[0].Execute(program);
					break;
				}
			}
			
			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			CaseStatement caseStatement = new CaseStatement();
			foreach (CaseItemNode node in Nodes)
			{
				if (node.Nodes.Count == 2)
					caseStatement.CaseItems.Add(new CaseItemStatement((Expression)node.Nodes[0].EmitStatement(mode), node.Nodes[1].EmitStatement(mode)));
				else
					caseStatement.ElseStatement = node.Nodes[0].EmitStatement(mode);
			}
			return caseStatement;
		}
	}
	
	// Nodes[0] -> Selector expression
	// Nodes[1] -> Selector equality node
	// Nodes[2..N] -> case item nodes
		// Nodes[0] -> case item when expression
		// Nodes[1] -> case item then statement
	public class SelectedCaseNode : PlanNode
	{
		public SelectedCaseNode() : base()
		{
			IsBreakable = true;
		}

		// TODO: Change the way this compiles so that it doesn't use nameless stack references so that this binding override can be removed
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			#if USEVISIT
			Nodes[0] = visitor.Visit(plan, Nodes[0]);
			#else
			Nodes[0].BindingTraversal(plan, visitor);
			#endif
			// Do not bind node 1, it will fail (it contains nameless stack references)
			plan.Symbols.Push(new Symbol(String.Empty, Nodes[0].DataType));
			try
			{
				for (int index = 2; index < Nodes.Count; index++)
					#if USEVISIT
					Nodes[index] = visitor.Visit(plan, Nodes[index]);
					#else
					Nodes[index].BindingTraversal(plan, visitor);
					#endif
			}
			finally
			{
				plan.Symbols.Pop();
			}
		}

		public override object InternalExecute(Program program)
		{
			object selector = Nodes[0].Execute(program);
			try
			{
				program.Stack.Push(selector);
				try
				{
					for (int index = 2; index < Nodes.Count; index++)
					{
						CaseItemNode node = (CaseItemNode)Nodes[index];
						if (node.Nodes.Count == 2)
						{
							bool tempValue = false;
							object whenVar = node.Nodes[0].Execute(program);
							try
							{
								program.Stack.Push(whenVar);
								try
								{
									object objectValue = Nodes[1].Execute(program);
									#if NILPROPOGATION
									if (objectValue == null)
										tempValue = false;
									else
									#endif
										tempValue = (bool)objectValue;
								}
								finally
								{
									program.Stack.Pop();
								}
							}
							finally
							{
								DataValue.DisposeValue(program.ValueManager, whenVar);
							}

							if (tempValue)
							{
								node.Nodes[1].Execute(program);
								break;
							}
						}
						else
						{
							node.Nodes[0].Execute(program);
							break;
						}
					}
				}
				finally
				{	
					program.Stack.Pop();
				}
			}
			finally
			{
				DataValue.DisposeValue(program.ValueManager, selector);
			}
			
			return null;
		}

		public override Statement EmitStatement(EmitMode mode)
		{
			CaseStatement caseStatement = new CaseStatement();
			caseStatement.Expression = (Expression)Nodes[0].EmitStatement(mode);
			for (int index = 2; index < Nodes.Count; index++)
			{
				CaseItemNode node = (CaseItemNode)Nodes[index];
				if (node.Nodes.Count == 2)
					caseStatement.CaseItems.Add(new CaseItemStatement((Expression)node.Nodes[0].EmitStatement(mode), node.Nodes[1].EmitStatement(mode)));
				else
					caseStatement.ElseStatement = node.Nodes[0].EmitStatement(mode);
			}
			return caseStatement;
		}
	}
	
	public class CaseItemNode : PlanNode
	{
		public CaseItemNode() : base()
		{
			IsBreakable = true;
		}
		
		public override object InternalExecute(Program program)
		{
			return null;
		}
	}

	/// <summary>A value settled while the plan was compiled, handed back on every execution of it.</summary>
	/// <remarks>
	/// NOTE: this hands back the value it holds without copying it, yet answers ReturnsByReference false - so a const
	/// operand releases a value this node still holds and will hand back again on the next execution (the const branch
	/// of InstructionNodeBase.CleanupOperand, and the nodes that apply the same rule by hand; see
	/// docs/architecture/operand-ownership/lending-a-value.md). Nothing is broken by it today, because no site builds
	/// a ValueNode over a value with a stream behind it: the literals the compiler folds are natives the garbage
	/// collector reclaims; RestrictTables.cs builds one over an order column's value, and a stream-backed type has no
	/// comparison operator so it cannot be an order column; CatalogNodes.cs builds one over a compound value whose
	/// properties are all parser literals, which DataValue.DisposeValue walks without releasing anything; and the one
	/// place that did need to lend a row uses its own subclass (RowEqualNode.BorrowedValueNode). The answer is a
	/// SetByReference here, so that the node lends what it holds rather than having each consumer know not to release
	/// it. It is not taken yet because its blast radius is every call in the engine with a literal argument. Take it
	/// before building a ValueNode over a Binary or a Graphic, or over a row or list holding one.
	/// </remarks>
	public class ValueNode : PlanNode
    {		
		// constructor
		public ValueNode() : base() 
		{
			IsLiteral = true;
			IsFunctional = true;
			IsDeterministic = true;
			IsRepeatable = true;
			IsNilable = false;
		}

		public ValueNode(Schema.IDataType dataType, object tempValue) : base()
		{
			_dataType = dataType;
			_value = tempValue;
			IsLiteral = true;
			IsFunctional = true;
			IsDeterministic = true;
			IsRepeatable = true;
			IsNilable = _value == null;
		}
		
		protected object _value;
		public object Value
		{
			get { return _value; }
			set 
			{ 
				_value = value; 
				IsNilable = _value == null;
			}
		}

		// Execute
		public override object InternalExecute(Program program)
		{
			return _value;		 
		}
		
		// EmitStatement
		public override Statement EmitStatement(EmitMode mode)
		{
			if (_value == null)
				return new ValueExpression(null, TokenType.Nil);
			else if (Schema.Object.NamesEqual(_dataType.Name, Schema.DataTypes.SystemBooleanName))
				return new ValueExpression(_value, TokenType.Boolean);
			else if (Schema.Object.NamesEqual(_dataType.Name, Schema.DataTypes.SystemLongName))
				return new ValueExpression(_value, TokenType.Integer);
			else if (Schema.Object.NamesEqual(_dataType.Name, Schema.DataTypes.SystemIntegerName))
				return new ValueExpression(_value, TokenType.Integer);
			else if (Schema.Object.NamesEqual(_dataType.Name, Schema.DataTypes.SystemDecimalName))
				return new ValueExpression(_value, TokenType.Decimal);
			else if (Schema.Object.NamesEqual(_dataType.Name, Schema.DataTypes.SystemStringName))
				return new ValueExpression(_value, TokenType.String);
			#if USEISTRING
			else if (Schema.Object.NamesEqual(FDataType.Name, Schema.DataTypes.CSystemIString))
				return new ValueExpression(FValue, LexerToken.IString);
			#endif
			else if (Schema.Object.NamesEqual(_dataType.Name, Schema.DataTypes.SystemMoneyName))
				return new ValueExpression(_value, TokenType.Money);
			else
				throw new RuntimeException(RuntimeException.Codes.UnsupportedValueType, _dataType.Name);
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newValueNode = (ValueNode)newNode;
			newValueNode._value = _value;
		}
    }																			
    
	public class ParameterNode : PlanNode
	{
		public ParameterNode() : base()
		{
		}

		public ParameterNode(PlanNode node, Modifier modifier)
		{
			Nodes.Add(node);
			_modifier = modifier;
		}
		
		private Modifier _modifier;
		public Modifier Modifier
		{
			get { return _modifier; }
			set { _modifier = value; }
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			return new ParameterExpression(_modifier, (Expression)Nodes[0].EmitStatement(mode));
		}
		
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			_dataType = Nodes[0].DataType;
		}
		
		// NOTE: the static cursor context these two methods push cannot make a var table parameter a live scan, so neither needs
		// the EmitCopyNode compensation CursorNode performs, now that the in-memory device offers an ordered scan whatever cursor
		// type was requested (bug-engine-delete-quota-scans-the-table). A genuine var operand leaves no ParameterNode to bind:
		// InstructionNodeBase.DetermineDataType removes it and requires what remains to be a StackReferenceNode, which is a leaf,
		// and a base table var cannot be passed by reference at all ("Constant data object cannot be passed by reference"). What
		// does survive binding is only "var" written on an operand the resolved operator declares in, and such an argument was
		// never a snapshot either: "Op(var T)" hands the callee the live BaseTableVarNode, as it did before. Both shapes were
		// read off their plans through Diagnostics.ShowPlan, 2026-11-22.
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			if (Modifier == Modifier.Var)
				plan.PushCursorContext(new CursorContext(CursorType.Static, CursorCapability.Navigable | CursorCapability.Updateable, CursorIsolation.Isolated));
			try
			{
				base.InternalBindingTraversal(plan, visitor);
			}
			finally
			{
				if (Modifier == Modifier.Var)
					plan.PopCursorContext();
			}
		}
		
		public override void BindToProcess(Plan plan)
		{
			if (Modifier == Modifier.Var)
				plan.PushCursorContext(new CursorContext(CursorType.Static, CursorCapability.Navigable | CursorCapability.Updateable, CursorIsolation.Isolated));
			try
			{	
				base.BindToProcess(plan);
			}
			finally
			{
				if (Modifier == Modifier.Var)
					plan.PopCursorContext();
			}
		}

		public override object InternalExecute(Program program)
		{
			return Nodes[0].Execute(program);
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newParameterNode = (ParameterNode)newNode;
			newParameterNode._modifier = _modifier;
		}
	}
	
	// The CallNode is responsible for preparing the stack with the given arguments.
	// The CallNode is also responsible for the Result variable, if the call is a function.
	public class CallNode : InstructionNode
	{
		public CallNode() : base()
		{
			IsBreakable = true;
		}
		
		private PlanNode _allocateResultNode;

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newCallNode = (CallNode)newNode;
			if (_allocateResultNode != null)
			{
				newCallNode._allocateResultNode = _allocateResultNode.Clone();
			}
		}
		
		public override void DetermineDataType(Plan plan)
		{
			base.DetermineDataType(plan);

			if (_dataType != null)
			{
				_allocateResultNode = new VariableNode(Keywords.Result, _dataType);
				_allocateResultNode.IsBreakable = false;
			}

			if (plan.IsEngine && (Modifiers != null))
			{
				var tableType = LanguageModifiers.GetModifier(Modifiers, "TableType", String.Empty);

				if (!String.IsNullOrEmpty(tableType))
				{
					_dataType = Compiler.CompileTypeSpecifier(plan, new Parser().ParseTypeSpecifier(tableType)) as Schema.TableType;
					if (_dataType == null)
						throw new CompilerException(CompilerException.Codes.TableTypeExpected);
				}
			}
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			bool saveIsInsert = plan.IsInsert;
			plan.IsInsert = false;
			try
			{
				base.InternalBindingTraversal(plan, visitor);
			}
			finally
			{
				plan.IsInsert = saveIsInsert;
			}

			for (int index = 0; index < Operator.Operands.Count; index++)
				plan.Symbols.Push(new Symbol(Operator.Operands[index].Name, Nodes[index].DataType));
				
			plan.Symbols.PushWindow(Operator.Operands.Count);
			try
			{
				if (_allocateResultNode != null)
					_allocateResultNode.BindingTraversal(plan, visitor);
			}
			finally
			{
				plan.Symbols.PopWindow();
			}
		}

		/// <summary>Whether the operand at the given index shares a caller slot with an earlier operand that one of the two can release.</summary>
		/// <remarks>
		/// <para>
		/// A by-reference operand - every var operand, and a const one that names a variable - hands the callee the
		/// caller's own value rather than a copy, so one variable passed twice would give the callee two slots holding
		/// one value. If the body assigns to either, that assignment releases the value (Stack.PokeOwned) and the other
		/// slot is left naming a released one: a second assignment releases it again, which the stream manager reports
		/// as an error, and a read of the other operand reads a disposed value. Giving the later operand its own copy
		/// keeps each slot's value its own.
		/// </para>
		/// <para>
		/// Only a collision in which one of the two operands is var is worth a copy. A const operand's slot is compiled
		/// as constant and cannot be assigned to, so two const operands sharing a slot can never release anything - and
		/// a copy made for one of them would have no owner at all: a collision is only ever detected on a by-reference
		/// StackReferenceNode, which answers PlanNode.ReturnsByReference, so the const branch of
		/// InstructionNodeBase.CleanupOperand leaves that operand's value to the caller's slot instead of releasing it
		/// and nothing releases the copy. Copying there leaked one value per call of an ordinary operator called as
		/// F(LB, LB).
		/// </para>
		/// <para>
		/// NOTE: such a call still leaks one value, whatever the body does, because every var operand bound to the one
		/// caller slot writes back to it in turn and only the last write survives - the earlier write-back, or the
		/// untouched copy when the body assigns to neither, is then named by nothing. Measured: the call leaked two
		/// values before this fix when the body assigned to both and none when it assigned to neither, so it is one
		/// better in the first shape and one worse in the second. Closing it means CallNode handing every var operand
		/// in such a group the value that survives and releasing the rest here, which leaves a caller slot naming a
		/// released value until the write-back reaches it - and reaching a const member of such a group some other way,
		/// since ReconcileOperandSlots does not read a const operand's slot back at all. Worth doing only if a real
		/// application turns out to pass one variable to two by-reference parameters of one call - a call that always
		/// loses one of its two writes, so today it is a programming error either way.
		/// </para>
		/// <para>
		/// The scan costs a type test per operand and runs no comparison at all for the single-operand calls that
		/// dominate.
		/// </para>
		/// </remarks>
		private bool ReferencesAnEarlierOperandsSlot(int index)
		{
			StackReferenceNode reference = Nodes[index] as StackReferenceNode;
			if ((reference == null) || !reference.ByReference)
				return false;

			bool isVar = Operator.Operands[index].Modifier == Modifier.Var;
			for (int earlier = 0; earlier < index; earlier++)
			{
				StackReferenceNode earlierReference = Nodes[earlier] as StackReferenceNode;
				if 
				(
					(earlierReference != null) 
						&& earlierReference.ByReference 
						&& (earlierReference.Location == reference.Location)
						&& (isVar || (Operator.Operands[earlier].Modifier == Modifier.Var))
				)
					return true;
			}

			return false;
		}

		/// <summary>Whether the operand at the given index names a caller slot that holds a value it does not own.</summary>
		/// <remarks>
		/// <para>
		/// A var operand's slot is an alias of the caller's: nothing is copied, an assignment in the body releases what
		/// the slot held, and the cleanup writes the slot's final value back to the caller. That is right while the
		/// caller's slot owns the value it passed - the ordinary case - and wrong where it does not. A foreach lends its
		/// loop variable the row or element the iterator owns and goes on reading it, so a body that assigned to such a
		/// parameter released a value the caller's loop was still using and the loop then read a released one
		/// (bug-a-var-parameter-written-in-the-body-can-release-a-callers-loop-value). Handing the callee a copy it
		/// really owns restores the invariant the rest of the design rests on - everything that receives a value owns
		/// what it is given - rather than adding a second kind of slot at run time; see
		/// docs/architecture/operand-ownership.md.
		/// </para>
		/// <para>
		/// NOTE: only CallNode acts on the mark. That is enough today because a built-in C# instruction node with a var
		/// operand never pushes a slot and never releases the value it was handed - it returns a replacement, which
		/// CleanupOperand writes back - so there is nothing there to make safe. A new built-in that did release its var
		/// operand's input would need this copy too, and would meet this rule rather than a silent double release.
		/// </para>
		/// </remarks>
		private bool ReferencesABorrowedSlot(int index)
		{
			StackReferenceNode reference = Nodes[index] as StackReferenceNode;
			return (reference != null) && reference.ByReference && reference.ReferencesBorrowedSlot;
		}

		/// <summary>None: the body is given the handle, and whatever in the body needs the value reads it.</summary>
		protected override bool ReadsOperand(int index)
		{
			return false;
		}

		public override object InternalExecute(Program program, object[] arguments)
		{
			// The copies pushed for operands whose caller slot holds a value it does not own, by operand index, so that
			// the reconcile on the way out (ReconcileOperandSlots) can tell a copy the body never wrote over from the
			// value that replaced it. Allocated only for a call that has such an operand, which is the rare shape.
			// NOTE: the push loop below has no failure path of its own. If DataValue.CopyValue threw part way through it,
			// on either arm, a copy already pushed would be nulled by the window pop rather than released - one leaked
			// stream on a path that is already unwinding. Nothing guards it because a stream copy fails only where the
			// stream is already gone, which is the defect this arm exists to prevent; if either arm is ever seen to
			// throw here, the fix is a try around the loop that releases what borrowedCopies already holds.
			object[] borrowedCopies = null;

			for (int index = 0; index < Operator.Operands.Count; index++)
			{
				object operandValue = arguments[index];

				if (ReferencesABorrowedSlot(index))
				{
					// A slot of the callee's own rather than an alias of a slot whose value belongs to something else;
					// see ReferencesABorrowedSlot. Checked before the repeat below, so that an operand that is both -
					// one borrowed variable passed twice - is reconciled rather than left to the last write-back.
					// Measured in that shape, F(var LB, var LB) over a list of two Binary: a body assigning both leaves
					// two streams per iteration, the same as the two direct assignments to the loop variable it stands
					// in for, and a body assigning neither leaves none while the loop still reads its own element. The
					// two orders are indistinguishable when the body assigns; the read-only shape is what they differ
					// on, because the repeat arm's copy is not reconciled - the write-back would hand the caller's loop
					// variable that copy and orphan the element the loop lent. Hence this order.
					operandValue = DataValue.CopyValue(program.ValueManager, operandValue);
					if (borrowedCopies == null)
						borrowedCopies = new object[Operator.Operands.Count];
					borrowedCopies[index] = operandValue;
				}
				else if (ReferencesAnEarlierOperandsSlot(index))
					// A repeat of a by-reference operand gets its own copy, so that each of the callee's slots owns a
					// distinct value; the last write-back still wins, which is what such a call did before.
					operandValue = DataValue.CopyValue(program.ValueManager, operandValue);

				program.Stack.Push(operandValue);
			}

			// TODO: I am not sure this is necessary, the derived table var does not do this
			// All rights checking should be being performed at compile-time, so there should
			// be no reason to impersonate the operator owner at this point...				
			program.Plan.PushSecurityContext(new SecurityContext(Operator.Owner));
			try
			{
				bool saveIsInsert = program.ServerProcess.IsInsert;
				program.ServerProcess.IsInsert = false;
				try
				{
					if (!Operator.ShouldTranslate)
						program.ServerProcess.PushGlobalContext();
					try
					{
						// Everything above this depth is released on the way out; read before the result slot is pushed, so
						// that the result slot is one of them and the operand slots below it are not.
						int releaseDepth = program.Stack.Count;

						// Prepare the result
						if (_allocateResultNode != null)
							_allocateResultNode.Execute(program);

						// Record the stack depth
						int stackDepth = program.Stack.Count;

						try
						{
							try
							{
								Operator.Block.BlockNode.Execute(program);
							}
							catch (ExitError){}

							// Return the result, nulling the slot it came out of: the caller owns the value from here, and the
							// release below must not take it back.
							if (_allocateResultNode != null)
							{
								int resultOffset = program.Stack.Count - stackDepth;
								object result = program.Stack[resultOffset];
								program.Stack.Poke(resultOffset, null);
								return result;
							}

							return null;
						}
						finally
						{
							ReconcileOperandSlots(program, arguments, borrowedCopies, stackDepth);

							// Then release whatever the body left above the operand slots, on every path out. An operator
							// body is not a FrameNode - the parser hands the body's statement list over directly - so the
							// body's own locals are leftovers in this call's stack window rather than frame variables, and
							// this is the site that owns them. The result slot is in that region too, and has to be: a body
							// left by a raise never reaches the return that hands its value to the caller, so a function
							// that assigned result and then raised orphaned that value. The return above nulls the slot, so
							// a result the caller did take is not released here. The operands are below releaseDepth and are
							// left alone: they belong to the caller or to the instruction's cleanup, which the hand-back
							// above has just given them to.
							program.Stack.ReleaseAbove(releaseDepth, program.ValueManager);
						}
					}
					finally
					{
						if (!Operator.ShouldTranslate)
							program.ServerProcess.PopGlobalContext();
					}
				}
				finally
				{
					program.ServerProcess.IsInsert = saveIsInsert;
				}
			}
			finally
			{
				program.Plan.PopSecurityContext();
			}
		}

		/// <summary>Hands each assignable operand slot's current value back to the instruction, for the cleanup after the call to act on.</summary>
		/// <remarks>
		/// <para>
		/// <see cref="InstructionNodeBase.CleanupOperand"/> has to see the value the slot holds now rather than the one
		/// the call started with, because an assignment in the body released the value it replaced (Stack.PokeOwned) and
		/// that value is what arguments[index] still named: cleanup would release a var operand's value a second time
		/// through the caller's slot, and an in operand's copy a second time directly. Called on the way out of a raise as
		/// well as of a return, which is also what makes the caller see the callee's last assignment to a var parameter
		/// when the body raises - it did not before (docs/migration-notes.md). The index arithmetic takes
		/// program.Stack.Count as it is now, so a body that left the stack deeper than it started still reads its own
		/// operands; nothing pops the operands themselves before the window pops, above the calling frame.
		/// </para>
		/// <para>
		/// In and var operands and no others. A const operand's slot cannot be assigned to - the compiler makes its
		/// symbol constant, and both sites that write a slot at a resolved variable location refuse a constant one
		/// (<see cref="AssignmentNode.DetermineDataType"/>, and the var branch of
		/// InstructionNodeBase.DetermineDataType, which is what stops a const parameter reaching a nested call's var
		/// operand) - so the value the argument node produced is the whole of the ownership question for a const operand,
		/// and re-reading the slot can only lose it. The one thing a body can do to that slot is a foreach lending it and
		/// leaving it nil on the way out, which handed the cleanup's const branch that nil instead of the value the call
		/// owned: one orphaned stream per call over a computed Binary or Graphic
		/// (bug-a-loop-over-a-read-only-parameter-orphans-a-computed-argument).
		/// </para>
		/// <para>
		/// NOTE: the hand-back balances for the two modifiers it still runs for only because every construct that lends
		/// such a slot releases what it displaces first - <see cref="ForEachNode.ReleaseTargetBeforeLending"/> and its two
		/// siblings, which the compiler sets for exactly those slots (Compiler.LendForEachTarget). A future construct that
		/// lent an in or var operand's slot without that release would orphan the displaced value the way const did; the
		/// in shape of AForEachOverAConstOperandReleasesTheValueComputedForIt is what would catch it.
		/// </para>
		/// </remarks>
		/// <param name="borrowedCopies">The copies pushed for operands whose caller slot holds a value it does not own, by operand index, or null where this call has no such operand.</param>
		/// <param name="stackDepth">The stack depth recorded once the operand slots and the result slot had been pushed.</param>
		private void ReconcileOperandSlots(Program program, object[] arguments, object[] borrowedCopies, int stackDepth)
		{
			for (int index = 0; index < Operator.Operands.Count; index++)
			{
				if (Operator.Operands[index].Modifier == Modifier.Const)
					continue;

				object slotValue = program.Stack[program.Stack.Count - stackDepth + (Operator.Operands.Count + (_allocateResultNode != null ? 1 : 0) - 1 - index)];

				// An operand given a copy because the caller's slot holds a value it does not own is
				// reconciled rather than handed back. Where the slot still holds that copy, nothing in the
				// body wrote to this operand, so the copy is this call's to release and arguments[index]
				// goes on naming the caller's own value: the cleanup's write-back then stores the caller's
				// value back into the caller's slot, which is a no-op and exactly what the cleanup does on
				// the unchanged non-borrowed path. Where the body did write, it released the copy itself
				// (Stack.PokeOwned) and the slot's final value is the operator's output, which the caller
				// must see, so this reads like every other operand.
				// NOTE: that write-back leaks the value it hands over, because whatever stores into the slot
				// next displaces it without releasing it - the next iteration over a list, and over a cursor
				// the next write to the loop variable or, failing that, the loop nulling the slot on the way
				// out. Same accepted tradeoff as a direct assignment to a loop variable, and measured equal
				// to it; it is recorded on the borrowed branch of AssignmentNode, which also records what a
				// cursor loop's variable reads once such a store has happened.
				if ((borrowedCopies != null) && ReferencesABorrowedSlot(index) && Stack.IsSameValue(slotValue, borrowedCopies[index]))
					DataValue.DisposeValue(program.ValueManager, borrowedCopies[index]);
				else
					arguments[index] = slotValue;
			}
		}
	}
	
	public class VariableNode : PlanNode
	{
		public VariableNode() : base()
		{
			IsBreakable = true;
		}

		public VariableNode(string variableName, Schema.IDataType variableType) : base()
		{
			IsBreakable = true;
			_variableName = variableName;
			_variableType = variableType;
		}
		
		protected string _variableName = String.Empty;
		public string VariableName
		{
			get { return _variableName; }
			set { _variableName = value == null ? String.Empty : value; }
		}
		
		protected Schema.IDataType _variableType;
		public Schema.IDataType VariableType
		{
			get { return _variableType; }
			set { _variableType = value; }
		}
		
		private bool _hasDefault;
		public bool HasDefault 
		{ 
			get { return _hasDefault; } 
			set { _hasDefault = value; } 
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			if (NodeCount > 0)
				plan.Symbols.Push(new Symbol(String.Empty, plan.DataTypes.SystemGeneric));
			try
			{
				base.InternalBindingTraversal(plan, visitor);
			}
			finally
			{
				if (NodeCount > 0)
					plan.Symbols.Pop();
			}
			plan.Symbols.Push(new Symbol(_variableName, _variableType));

			// TODO: This is more of a DetermineBehavior type call
			Schema.ScalarType scalarType = _variableType as Schema.ScalarType;
			if (scalarType != null)
				_hasDefault = ((scalarType.Default != null) || (scalarType.HasHandlers(EventType.Default)));
		}

		// Note that initialization is more efficient than the equivalent declaration / assignment construct 
		public override object InternalExecute(Program program)
		{
			program.Stack.Push(null);
			int stackDepth = program.Stack.Count;

			// NOTE: a plain Poke, not Stack.PokeOwned: the slot both branches fill is the null that was just pushed,
			// so there is never a value in it to release.
			if (NodeCount > 0)
			{
				object tempValue = Nodes[0].Execute(program);
				if (Nodes[0].DataType is Schema.ScalarType)
					tempValue = ValueUtility.ValidateValue(program, (Schema.ScalarType)Nodes[0].DataType, tempValue);
				program.Stack.Poke(program.Stack.Count - stackDepth, tempValue);
			}
			else
			{
				if (_hasDefault && (VariableType is Schema.ScalarType))
					program.Stack.Poke(0, ValueUtility.DefaultValue(program, (Schema.ScalarType)VariableType));
			}


			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			VariableStatement statement = new VariableStatement();
			statement.VariableName = new IdentifierExpression(VariableName);
			statement.TypeSpecifier = VariableType.EmitSpecifier(mode);
			if (NodeCount > 0)
				statement.Expression = (Expression)Nodes[0].EmitStatement(mode);
			return statement;
		}
	}
	
	public class DropVariableNode : PlanNode
	{
		public DropVariableNode() : base()
		{
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			plan.Symbols.Pop();
		}

		public override object InternalExecute(Program program)
		{
			program.Stack.Pop();
			return null;
		}
	}
	
	public class NoOpNode : PlanNode
	{
		public NoOpNode() : base()
		{
		}

		public override object InternalExecute(Program program)
		{
			return null;
		}

		public override Statement EmitStatement(EmitMode mode)
		{
			return new EmptyStatement();
		}
	}
	
	public class AssignmentNode : PlanNode
	{
		public AssignmentNode() : base()
		{
			IsBreakable = true;
		}
		
		public AssignmentNode(PlanNode targetNode, PlanNode valueNode) : base()
		{
			Nodes.Add(targetNode);
			Nodes.Add(valueNode);
			IsBreakable = true;
		}

		/// <summary>Whether the target slot holds a value it does not own, so that this assignment must not release what it replaces; see <see cref="Symbol.IsBorrowed"/>.</summary>
		private bool _targetIsBorrowed;

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			((AssignmentNode)newNode)._targetIsBorrowed = _targetIsBorrowed;
		}

		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			int location = ((StackReferenceNode)Nodes[0]).Location;
			Symbol symbol = plan.Symbols[location];
			if (symbol.IsConstant)
				throw new CompilerException(CompilerException.Codes.ConstantObjectCannotBeAssigned, plan.CurrentStatement(), symbol.Name);
			_targetIsBorrowed = symbol.IsBorrowed;
			plan.Symbols.SetIsModified(location);
		}

		public override object InternalExecute(Program program)
		{
			object objectValue = Nodes[1].Execute(program);
			if (Nodes[1].DataType is Schema.ScalarType)
				objectValue = ValueUtility.ValidateValue(program, (Schema.ScalarType)Nodes[1].DataType, objectValue);
			int location = ((StackReferenceNode)Nodes[0]).Location;
			if (_targetIsBorrowed)
				// NOTE: a plain Poke, not Stack.PokeOwned: a foreach lends its loop variable's slot the row or element
				// the iterator owns and goes on using it, so releasing it here would leave the next iteration selecting
				// into a disposed row. What such an assignment displaces is leaked. That is harmless for the row or
				// element the loop lent - the loop's own row, or the source list, releases that - and leaks the value a
				// previous assignment in the same body put there, which the next plain store into the slot, or the loop
				// nulling it on the way out, displaces in turn. Assigning to a loop variable is an error in any case: the
				// top of the next turn stores the loop's value in the slot again - the next element over a list, the loop's
				// own row over a cursor - and that is where the displaced value is orphaned. The mark reaches only the body
				// of the loop that lends the slot, so an assignment after the loop takes the owned branch below; see
				// Symbol.IsBorrowed.
				// The var operand write-back reaches this slot the same way and leaks the same one value: a call that
				// takes the caller's loop variable by reference is given a copy of it (CallNode.ReferencesABorrowedSlot),
				// and where the body replaced that copy, InstructionNodeBase.CleanupOperand pokes the replacement in
				// here - a plain store like this one, with the same leak and the same outcome. Measured equal to this
				// branch's own leak, which is why collecting either means the loop releasing what its slot holds
				// whenever that is not the value it lent, a design deliberately not taken.
				program.Stack.Poke(location, objectValue);
			else
				// The slot owns its value, so the assignment releases the one it replaces; see Stack.PokeOwned.
				program.Stack.PokeOwned(location, objectValue, program.ValueManager);
			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			AssignmentStatement statement = new AssignmentStatement();
			statement.Target = (Expression)Nodes[0].EmitStatement(mode);
			statement.Expression = (Expression)Nodes[1].EmitStatement(mode);
			return statement;
		}
	}
	
    // Nodes[0] = If condition (must be boolean)
    // Nodes[1] = True expression
    // Nodes[2] = False expression (must be the same type as the true expression)
    public class ConditionNode : PlanNode
    {
		// DetermineDataType
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			if (!Nodes[0].DataType.Is(plan.DataTypes.SystemBoolean))
				throw new CompilerException(CompilerException.Codes.BooleanExpressionExpected, plan.CurrentStatement());
				
			if ((!Nodes[1].DataType.IsNil && Nodes[2].DataType.Is(Nodes[1].DataType)) || Nodes[2].DataType.IsNil)
			{
				_dataType = Nodes[1].DataType;
				Nodes[2] = Compiler.Upcast(plan, Nodes[2], _dataType);
			}
			else if (Nodes[1].DataType.Is(Nodes[2].DataType) || Nodes[1].DataType.IsNil)
			{
				_dataType = Nodes[2].DataType;
				Nodes[1] = Compiler.Upcast(plan, Nodes[1], _dataType);
			}
			else
			{
				ConversionContext context = Compiler.FindConversionPath(plan, Nodes[2].DataType, Nodes[1].DataType);
				if (context.CanConvert)
				{
					_dataType = Nodes[1].DataType;
					Nodes[2] = Compiler.Upcast(plan, Compiler.ConvertNode(plan, Nodes[2], context), Nodes[1].DataType);
				}
				else
				{
					context = Compiler.FindConversionPath(plan, Nodes[1].DataType, Nodes[2].DataType);
					if (context.CanConvert)
					{
						_dataType = Nodes[2].DataType;
						Nodes[1] = Compiler.Upcast(plan, Compiler.ConvertNode(plan, Nodes[1], context), Nodes[2].DataType);
					}
					else
						Compiler.CheckConversionContext(plan, context);
				}
			}
		}
		
		// Execute
		public override object InternalExecute(Program program)
		{
			bool tempValue = false;
			object objectValue = Nodes[0].Execute(program);
			#if NILPROPOGATION
			if ((objectValue == null))
				tempValue = false;
			else
			#endif
				tempValue = (bool)objectValue;

			if (tempValue)
				return Nodes[1].Execute(program);
			else
				return Nodes[2].Execute(program);
		}
		
		// EmitStatement
		public override Statement EmitStatement(EmitMode mode)
		{
			return new IfExpression((Expression)Nodes[0].EmitStatement(mode), (Expression)Nodes[1].EmitStatement(mode), (Expression)Nodes[2].EmitStatement(mode));
		}
    }

	public class ConditionedCaseNode : PlanNode
	{
		// DetermineDataType
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);

			// Data type is first item that doesn't result in nil literal
			_dataType = Nodes.FirstOrDefault(n => !n.Nodes.Last.DataType.IsNil)
				?.Nodes.Last.DataType ?? plan.DataTypes.SystemGeneric;
			for (int index = 1; index < Nodes.Count; index++)
			{
				int nodeIndex = Nodes[index].Nodes.Count - 1;
				if (Nodes[index].Nodes[nodeIndex].DataType.Is(Nodes[0].Nodes[1].DataType))
					Nodes[index].Nodes[nodeIndex] = Compiler.Upcast(plan, Nodes[index].Nodes[nodeIndex], _dataType);
				else
				{	
					ConversionContext context = Compiler.FindConversionPath(plan, Nodes[index].Nodes[nodeIndex].DataType, _dataType);
					if (context.CanConvert)
						Nodes[index].Nodes[nodeIndex] = Compiler.Upcast(plan, Compiler.ConvertNode(plan, Nodes[index].Nodes[nodeIndex], context), _dataType);
					else
						Compiler.CheckConversionContext(plan, context);
				}
			}
		}
		
		public override object InternalExecute(Program program)
		{
			foreach (ConditionedCaseItemNode node in Nodes)
			{
				if (node.Nodes.Count == 2)
				{
					bool tempValue = false;
					object objectValue = node.Nodes[0].Execute(program);
					#if NILPROPOGATION
					if ((objectValue == null))
						tempValue = false;
					else
					#endif
						tempValue = (bool)objectValue;
					
					if (tempValue)
						return node.Nodes[1].Execute(program);
				}
				else
					return node.Nodes[0].Execute(program);
			}
			
			return null;
		}
		
		public override Statement EmitStatement(EmitMode mode)
		{
			CaseExpression caseExpression = new CaseExpression();
			foreach (ConditionedCaseItemNode node in Nodes)
			{
				if (node.Nodes.Count == 2)
					caseExpression.CaseItems.Add(new CaseItemExpression((Expression)node.Nodes[0].EmitStatement(mode), (Expression)node.Nodes[1].EmitStatement(mode)));
				else
					caseExpression.ElseExpression = new CaseElseExpression((Expression)node.Nodes[0].EmitStatement(mode));
			}
			return caseExpression;
		}
	}
	
	// Nodes[0] -> Selector expression
	// Nodes[1] -> Selector equality node
	// Nodes[2..N] -> case item nodes
		// Nodes[0] -> case item when expression
		// Nodes[1] -> case item then expression
	public class SelectedConditionedCaseNode : PlanNode
	{
		// DetermineDataType
		public override void DetermineDataType(Plan plan)
		{
			DetermineModifiers(plan);
			// Data type is first item that doesn't result in nil literal
			_dataType = Nodes.Skip(2).FirstOrDefault(n => !n.Nodes.Last.DataType.IsNil)
				?.Nodes.Last.DataType ?? plan.DataTypes.SystemGeneric;
			for (int index = 3; index < Nodes.Count; index++)
			{
				var other = Nodes[index].Nodes.Last;
				if (other.DataType.Is(_dataType))
					other = Compiler.Upcast(plan, other, _dataType);
				else
				{	
					ConversionContext context = Compiler.FindConversionPath(plan, other.DataType, _dataType);
					if (context.CanConvert)
						other = Compiler.Upcast(plan, Compiler.ConvertNode(plan, other, context), _dataType);
					else
						Compiler.CheckConversionContext(plan, context);
				}
			}
		}
		
		// TODO: Change the way this compiles so that it doesn't use nameless stack references so that this binding override can be removed
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			#if USEVISIT
			Nodes[0] = visitor.Visit(plan, Nodes[0]);
			#else
			Nodes[0].BindingTraversal(plan, visitor);
			#endif
			// Do not bind node 1, it will fail (it contains nameless stack references)
			for (int index = 2; index < Nodes.Count; index++)
				#if USEVISIT
				Nodes[index] = visitor.Visit(plan, Nodes[index]);
				#else
				Nodes[index].BindingTraversal(plan, visitor);
				#endif
		}

		public override object InternalExecute(Program program)
		{
			object selector = Nodes[0].Execute(program);
			try
			{
				for (int index = 2; index < Nodes.Count; index++)
				{
					ConditionedCaseItemNode node = (ConditionedCaseItemNode)Nodes[index];
					if (node.Nodes.Count == 2)
					{
						bool tempValue = false;
						object whenVar = node.Nodes[0].Execute(program);
						try
						{
							program.Stack.Push(selector);
							try
							{
								program.Stack.Push(whenVar);
								try
								{
									object objectValue = Nodes[1].Execute(program);
									#if NILPROPOGATION
									if ((objectValue == null))
										tempValue = false;
									else
									#endif
										tempValue = (bool)objectValue;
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
						finally
						{
							DataValue.DisposeValue(program.ValueManager, whenVar);
						}

						if (tempValue)
							return node.Nodes[1].Execute(program);
					}
					else
						return node.Nodes[0].Execute(program);
				}
			}
			finally
			{
				DataValue.DisposeValue(program.ValueManager, selector);
			}
			
			return null;
		}

		public override Statement EmitStatement(EmitMode mode)
		{
			CaseExpression caseExpression = new CaseExpression();
			caseExpression.Expression = (Expression)Nodes[0].EmitStatement(mode);
			for (int index = 2; index < Nodes.Count; index++)
			{
				ConditionedCaseItemNode node = (ConditionedCaseItemNode)Nodes[index];
				if (node.Nodes.Count == 2)
					caseExpression.CaseItems.Add(new CaseItemExpression((Expression)node.Nodes[0].EmitStatement(mode), (Expression)node.Nodes[1].EmitStatement(mode)));
				else
					caseExpression.ElseExpression = new CaseElseExpression((Expression)node.Nodes[0].EmitStatement(mode));
			}
			return caseExpression;
		}
	}
	
	public class ConditionedCaseItemNode : PlanNode
	{
		public override object InternalExecute(Program program)
		{
			return null;
		}
	}

	public abstract class VarReferenceNode : PlanNode
	{
		public VarReferenceNode() : base()
		{
			IsLiteral = false;
			IsFunctional = true;
			IsDeterministic = true;
			IsRepeatable = true;
			IsUniquePreserving = true;
			IsOrderPreserving = true;
		}
		
		public VarReferenceNode(Schema.IDataType dataType) : base()
		{
			_dataType = dataType;
			IsLiteral = false;
			IsFunctional = true;
			IsDeterministic = true;
			IsRepeatable = true;
			IsUniquePreserving = true;
			IsOrderPreserving = true;
		}
	}
	
    public class StackReferenceNode : VarReferenceNode
    {
		// constructor
		public StackReferenceNode() : base()
		{
		}
		
		public StackReferenceNode(Schema.IDataType dataType, int location) : base(dataType)
		{
			Location = location;
		}
		
		public StackReferenceNode(Schema.IDataType dataType, int location, bool byReference) : base(dataType)
		{
			Location = location;
			ByReference = byReference;
		}
		
		public StackReferenceNode(string identifier, Schema.IDataType dataType, int location) : base(dataType)
		{
			Identifier = identifier;
			Location = location;
		}
		
		public StackReferenceNode(string identifier, Schema.IDataType dataType, int location, bool byReference) : base(dataType)
		{
			Identifier = identifier;
			Location = location;
			ByReference = byReference;
		}
		
		// Identifier
		protected string _identifier = String.Empty;
		public string Identifier
		{
			get { return _identifier; }
			set { _identifier = value == null ? String.Empty : value; }
		}
		
		// Location
		public int Location = -1;
		
		// ByReference
		public bool ByReference;

		/// <summary>Whether the slot this node reads holds a value it does not own; see <see cref="Symbol.IsBorrowed"/>.</summary>
		/// <remarks>
		/// Set only on the var branch of InstructionNodeBase.DetermineDataType, which is where a node is bound to an
		/// operand that will alias this slot, and read only by CallNode, which copies the value for the callee rather
		/// than letting the callee's slot alias a slot whose value belongs to something else. The node is built per
		/// call site, which is the granularity the fact needs: one operator may be called with a borrowed argument
		/// from one site and an owned one from another.
		/// </remarks>
		public bool ReferencesBorrowedSlot;

		/// <summary>By reference, this node hands over the value its slot owns; otherwise a copy the caller owns.</summary>
		public override bool ReturnsByReference { get { return ByReference; } }

		/// <summary>A slot's value can always be lent: the slot holds it for as long as the slot is in scope.</summary>
		public override bool SetByReference()
		{
			ByReference = true;
			return true;
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newStackReferenceNode = (StackReferenceNode)newNode;
			newStackReferenceNode.Identifier = _identifier;
			newStackReferenceNode.Location = Location;
			newStackReferenceNode.ByReference = ByReference;
			newStackReferenceNode.ReferencesBorrowedSlot = ReferencesBorrowedSlot;
		}
		
		// Statement
		public override Statement EmitStatement(EmitMode mode)
		{
			return new VariableIdentifierExpression(_identifier);
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			int columnIndex;
			Location = Compiler.ResolveVariableIdentifier(plan, _identifier, out columnIndex);
			if (Location < 0)
				throw new CompilerException(CompilerException.Codes.UnknownIdentifier, _identifier);
				
			if (columnIndex >= 0)
				throw new CompilerException(CompilerException.Codes.InvalidColumnBinding, _identifier);
		}

		// Execute
		public override object InternalExecute(Program program)
		{
			if (ByReference)
				return program.Stack[Location];
			else
				return DataValue.CopyValue(program.ValueManager, program.Stack[Location]);
		}

		protected override void WritePlanAttributes(System.Xml.XmlWriter writer)
		{
			base.WritePlanAttributes(writer);
			writer.WriteAttributeString("Identifier", Identifier);
			writer.WriteAttributeString("StackIndex", Location.ToString());
			writer.WriteAttributeString("ByReference", Convert.ToString(ByReference));
		}

		public override bool IsContextLiteral(int location, IList<string> columnReferences)
		{
			if (Location == location)
				return false;
			return true;
		}
    }
    
    public class StackColumnReferenceNode : VarReferenceNode
    {
		// constructor
		#if USECOLUMNLOCATIONBINDING
		public StackColumnReferenceNode() : base(){}
		public StackColumnReferenceNode(Schema.IDataType ADataType, int ALocation, int AColumnLocation) : base(ADataType)
		{
			Location = ALocation;
			ColumnLocation = AColumnLocation;
		}
		
		public StackColumnReferenceNode(string AIdentifier, Schema.IDataType ADataType, int ALocation, int AColumnLocation) : base(ADataType)
		{
			Identifier = AIdentifier;
			Location = ALocation;
			ColumnLocation = AColumnLocation;
		}
		#else
		public StackColumnReferenceNode() : base()
		{
		}
		
		public StackColumnReferenceNode(string identifier, Schema.IDataType dataType, int location) : base(dataType)
		{
			Identifier = identifier;
			Location = location;
		}
		#endif
		
		// Identifier
		private string _identifier;
		public string Identifier
		{
			get { return _identifier; }
			set 
			{ 
				_identifier = value;
				#if !USECOLUMNLOCATIONBINDING
				SetResolvingIdentifier();
				#endif
			}
		}

		#if !USECOLUMNLOCATIONBINDING		
		private string _resolvingIdentifier;
		private void SetResolvingIdentifier()
		{
			switch (Schema.Object.Qualifier(Schema.Object.EnsureUnrooted(Identifier)))
			{
				case Keywords.Parent :
				case Keywords.Left :
				case Keywords.Right :
				case Keywords.Source :
					_resolvingIdentifier = Schema.Object.Dequalify(Schema.Object.EnsureUnrooted(Identifier)); break;
				
				default : _resolvingIdentifier = Identifier; break;
			}
		}
		#endif
		
		// Location
		public int Location = -1;

		// ColumnLocation
		#if USECOLUMNLOCATIONBINDING
		public int ColumnLocation;
		#endif

		// ByReference
		public bool ByReference;

		/// <summary>By reference, this node hands over the column value the row in its slot owns; otherwise a copy.</summary>
		public override bool ReturnsByReference { get { return ByReference; } }

		/// <summary>The row lives in a slot, so a column of it can always be lent for the length of the call.</summary>
		public override bool SetByReference()
		{
			ByReference = true;
			return true;
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newStackColumnReferenceNode = (StackColumnReferenceNode)newNode;
			newStackColumnReferenceNode.Identifier = Identifier;
			newStackColumnReferenceNode._resolvingIdentifier = _resolvingIdentifier;
			newStackColumnReferenceNode.Location = Location;
			newStackColumnReferenceNode.ByReference = ByReference;
		}
		
		// Statement
		public override Statement EmitStatement(EmitMode mode)
		{
			if (Schema.Object.Qualifier(Schema.Object.EnsureUnrooted(Identifier)) == Keywords.Parent)
				return new ExplodeColumnExpression(_resolvingIdentifier);
			else
				return new ColumnIdentifierExpression(_resolvingIdentifier);
		}
		
		protected override void InternalBindingTraversal(Plan plan, PlanNodeVisitor visitor)
		{
			#if USECOLUMNLOCATIONBINDING
			Location = Compiler.ResolveVariableIdentifier(APlan, Identifier, out ColumnLocation);
			if ((Location < 0) || (ColumnLocation < 0))
				throw new CompilerException(CompilerException.Codes.UnknownIdentifier, Identifier);
			#else
			int columnIndex;
			Location = Compiler.ResolveVariableIdentifier(plan, Identifier, out columnIndex);
			if ((Location < 0) || (columnIndex < 0))
				throw new CompilerException(CompilerException.Codes.UnknownIdentifier, Identifier);
			#endif
		}

		#if !USECOLUMNLOCATIONBINDING
		/// <summary>Where this node's column was found, and the row type it was found in; see <see cref="_rememberedColumn"/>.</summary>
		/// <remarks>
		/// Immutable, with readonly fields, so that it can be installed whole in one reference assignment, and installed in a
		/// volatile field so that the assignment is also a release: between them that is what lets the memo be written without
		/// a lock.
		/// </remarks>
		private sealed class ColumnOfARowType
		{
			public ColumnOfARowType(Schema.IRowType rowType, int index)
			{
				RowType = rowType;
				Index = index;
			}

			public readonly Schema.IRowType RowType;

			public readonly int Index;
		}

		/// <summary>
		/// Where this node's column sits in the row type it was last asked about, so that a scan resolves the name once
		/// rather than once a row. Null until the first execution; a clone starts with none, the memo being per node
		/// instance and <see cref="InternalClone"/> deliberately not copying it.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The branch that would have bound a column position at compile time is compiled out of this engine (see the
		/// USECOLUMNLOCATIONBINDING sections above), so without this the node calls Schema.Columns.IndexOf(string) on every
		/// execution - which takes a lock on the column list, allocates a name list for the ambiguity report and a match
		/// list, and does a dictionary lookup per namespace depth. docs/precompilation-research.md measured that at 0.28 to
		/// 0.36 microseconds a column read per row; docs/perf-baseline.md records what remembering it is worth.
		/// </para>
		/// <para>
		/// <b>The race is benign, which is why there is no lock - and the field is volatile, which is why it stays benign.</b>
		/// A plan node is shared by every execution of a cached plan, concurrent ones included, and two executions racing here
		/// compute the same index for the same row type, so whichever assignment wins is the right answer. What immutability
		/// alone does not buy is that a reader sees the pair's fields at all: C#'s readonly is not Java's final, so on a weak
		/// memory model a plain reference store can be seen ahead of the constructor's writes, and a reader could then match on
		/// the row type and read an Index of zero - the wrong column, silently. Volatile makes the store a release, which is
		/// what <see cref="Schema.LoadedLibrary"/> does for the one other memo of this shape in the engine (its
		/// _nameResolutionPath, Schema/Library.cs). It costs nothing where this was measured: on x64 a volatile reference read
		/// is an ordinary load, so the figures in docs/perf-baseline.md stand.
		/// </para>
		/// <para>
		/// <b>Reference identity of the row type is the whole test</b>, and the index needs no second check. A row sizes its
		/// storage from its type when it is constructed (new NativeRow(DataType.Columns.Count), Runtime.Data/RowValue.cs), so
		/// a row type instance whose column list changed while rows of it were alive would already have broken those rows,
		/// memo or no memo. Nothing re-validates the name either: a resolving identifier may be unqualified where the column
		/// it resolves to is qualified, so comparing the two would make the memo miss on exactly the reads it is for.
		/// </para>
		/// <para>
		/// <b>Only a found index is ever remembered</b>, so an ambiguous name - which IndexOf throws on - and an unknown one
		/// take the identical path on every execution, as often as they do with no memo at all.
		/// </para>
		/// </remarks>
		// NOTE: one entry, matched by reference, so a site handed a row whose type is a fresh instance every time - the
		// native CLI's per-call row marshalling and the browse tables' per-seek key rows build rows that way - misses every
		// time and pays one small allocation and a reference comparison on top of the lookup this removes. That is against a
		// lookup which already takes a lock and allocates about four objects, so no fallback and no self-disabling second
		// mechanism is warranted and none is here; the cost of that case is unmeasured. If the replacement path ever shows up
		// in a profile, the remedies are a memo keyed on the column object, or a fall back to the plain lookup after repeated
		// replacement.
		private volatile ColumnOfARowType _rememberedColumn;

		/// <summary>Resolves the column by name, remembers where it was found and returns the index; raises if the name does not resolve.</summary>
		/// <remarks>
		/// Separate from <see cref="InternalExecute"/> so that the per-row path there is a field read and a reference
		/// comparison, and the lookup, the raise and the allocation are all out of it.
		/// </remarks>
		private int ResolveTheColumnAndRememberIt(Schema.IRowType rowType)
		{
			int columnIndex = rowType.Columns.IndexOf(_resolvingIdentifier);
			if (columnIndex < 0)
				throw new CompilerException(CompilerException.Codes.UnknownIdentifier, _resolvingIdentifier);

			_rememberedColumn = new ColumnOfARowType(rowType, columnIndex);
			return columnIndex;
		}
		#endif

		// Execute
		public override object InternalExecute(Program program)
		{
			IRow row = (IRow)program.Stack[Location];
			#if NILPROPOGATION
			if ((row == null) || row.IsNil)
				return null;
			#endif

			#if USECOLUMNLOCATIONBINDING
			if (row.HasValue(ColumnLocation))
				return ByReference ? row[ColumnLocation] : DataValue.CopyValue(AProgram.ServerProcess, row[ColumnLocation]);
			else
				return null;
			#else
			// Read the memo once into a local: another execution of this same shared node may replace the field at any point.
			Schema.IRowType rowType = row.DataType;
			ColumnOfARowType rememberedColumn = _rememberedColumn;
			int columnIndex =
				((rememberedColumn != null) && ReferenceEquals(rememberedColumn.RowType, rowType))
					? rememberedColumn.Index
					: ResolveTheColumnAndRememberIt(rowType);
			if (row.HasValue(columnIndex))
				return ByReference ? row[columnIndex] : DataValue.CopyValue(program.ValueManager, row[columnIndex]);
			else
				return null;
			#endif
		}

		protected override void WritePlanAttributes(System.Xml.XmlWriter writer)
		{
			base.WritePlanAttributes(writer);
			writer.WriteAttributeString("ColumnName", Identifier);
			writer.WriteAttributeString("StackIndex", Location.ToString());
		}

		public override bool IsContextLiteral(int location, IList<string> columnReferences)
		{
			if (Location == location)
			{
				if (columnReferences != null)
					columnReferences.Add(_identifier);
				return false;
			}

			return true;
		}

		public override void DetermineCharacteristics(Plan plan)
		{
			IsLiteral = false;
			IsFunctional = true;
			IsDeterministic = true;
			IsRepeatable = true;
			// TODO: introduce infrastructure (possible by merging tablevar with tabletype) to infer nilability through columns
			IsNilable = false;  //((Schema.RowType)APlan.Symbols[Location].DataType).Columns[FResolvingIdentifier].IsNilable;
			base.DetermineCharacteristics(plan);
		}
    }

    public class PropertyReferenceNode : VarReferenceNode
    {
		public PropertyReferenceNode() : base(){}
		public PropertyReferenceNode(Schema.IDataType dataType, Schema.ScalarType scalarType, PlanNode valueNode, int representationIndex, int propertyIndex) : base(((Schema.ScalarType)dataType).Representations[representationIndex].Properties[propertyIndex].DataType)
		{
			Nodes.Add(valueNode);
			_scalarType = scalarType;
			_representationIndex = representationIndex;
			_propertyIndex = propertyIndex;
		}
		
		private Schema.ScalarType _scalarType;
		public Schema.ScalarType ScalarType
		{
			get { return _scalarType; }
			set { _scalarType = value; }
		}
		
		private int _representationIndex;
		public int RepresentationIndex
		{
			get { return _representationIndex; }
			set { _representationIndex = value; }
		}
		
		private int _propertyIndex;
		public int PropertyIndex
		{
			get { return _propertyIndex; }
			set { _propertyIndex = value; }
		}
		
		public override object InternalExecute(Program program)
		{
			throw new RuntimeException(RuntimeException.Codes.PropertyRefNodeExecuted);
		}

		protected override void InternalClone(PlanNode newNode)
		{
			base.InternalClone(newNode);

			var newPropertyReferenceNode = (PropertyReferenceNode)newNode;
			newPropertyReferenceNode.ScalarType = _scalarType;
			newPropertyReferenceNode.RepresentationIndex = _representationIndex;
			newPropertyReferenceNode.PropertyIndex = _propertyIndex;
		}
    }
}
