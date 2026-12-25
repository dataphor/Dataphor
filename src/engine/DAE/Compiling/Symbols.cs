/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;

namespace Alphora.Dataphor.DAE.Compiling
{
	/// <summary>
	/// Defines the structure for a compile-time symbol
	/// </summary>
	public struct Symbol
	{
		public Symbol(string AName, Schema.IDataType ADataType, bool AIsConstant, bool AIsModified)
		{
			FName = AName;
			FDataType = ADataType;
			FIsConstant = AIsConstant;
			FIsModified = AIsModified;
			FIsBorrowed = false;
			FHidesColumns = false;
		}
		
		public Symbol(string AName, Schema.IDataType ADataType, bool AIsConstant)
		{
			FName = AName;
			FDataType = ADataType;
			FIsConstant = AIsConstant;
			FIsModified = false;
			FIsBorrowed = false;
			FHidesColumns = false;
		}
		
		public Symbol(string AName, Schema.IDataType ADataType)
		{
			FName = AName;
			FDataType = ADataType;
			FIsConstant = false;
			FIsModified = false;
			FIsBorrowed = false;
			FHidesColumns = false;
		}
		
		public Symbol(Symbol ASymbol)
		{
			FName = ASymbol.Name;
			FDataType = ASymbol.DataType;
			FIsConstant = ASymbol.IsConstant;
			FIsModified = ASymbol.IsModified;
			FIsBorrowed = ASymbol.IsBorrowed;
			FHidesColumns = ASymbol.HidesColumns;
		}
		
		private string FName;
		public string Name { get { return FName; } }
		
		private Schema.IDataType FDataType;
		public Schema.IDataType DataType { get { return FDataType; } }
		
		private bool FIsConstant;
		public bool IsConstant { get { return FIsConstant; } }
		
		internal bool FIsModified;
		public bool IsModified { get { return FIsModified; } }

		/// <summary>Whether the value in this symbol's run-time slot belongs to something other than the slot.</summary>
		/// <remarks>
		/// A stack slot normally owns the value in it and whatever overwrites the slot releases what it displaced
		/// (Alphora.Dataphor.DAE.Runtime.Stack.PokeOwned). A foreach loop variable is the exception: the loop lends
		/// its slot the row or element the iterator owns and goes on using that value, so an assignment to the loop
		/// variable must not release it. The mark covers the body of the statement that lends the slot and nothing
		/// after it: it is set where that statement is compiled and restored to what it was once the body has been
		/// compiled. It is read by the assignment node while that node compiles, which is why nothing sets it during
		/// a binding traversal.
		/// </remarks>
		internal bool FIsBorrowed;
		public bool IsBorrowed { get { return FIsBorrowed; } }

		/// <summary>Whether the columns of this symbol, a row, can be reached only through its name, even in a row context.</summary>
		/// <remarks>
		/// In a row context the columns of a row-typed symbol are names of their own. That is wrong for the row an expression
		/// written out and compiled again at run time is given to look up (Alphora.Dataphor.DAE.Runtime.Instructions.TableNode.PushLookupRow):
		/// the statement the expression came from had no such row, so a variable in it would be read as a column of that row.
		/// Pushing the row outside a row context is not enough, because one the statement was already in covers everything
		/// pushed after it. The binding traversal resolves every name again, so the mark has to be on the symbol for that too.
		/// </remarks>
		public bool HidesColumns { get { return FHidesColumns; } }
		private bool FHidesColumns;

		/// <summary>Returns a row-typed symbol that hides its columns; see <see cref="HidesColumns"/>.</summary>
		internal static Symbol WithHiddenColumns(string name, Schema.IRowType rowType)
		{
			Symbol symbol = new Symbol(name, rowType);
			symbol.FHidesColumns = true;
			return symbol;
		}

		public override string ToString()
		{
			return 
				String.Format
				(
					"{0}{1} : {2}{3}{4}", 
					IsConstant ? "const " : "", 
					Name == null ? "<unnamed>" : Name, 
					DataType == null ? "<untyped>" : DataType.Name, 
					IsModified ? " (modified)" : "",
					IsBorrowed ? " (borrowed)" : ""
				);
		}
		
		public static Symbol Empty = new Symbol(null, null, false, false);
	}

	public class Symbols : Stack<Symbol>
	{
		public Symbols() : base() 
		{ 
			// Push an empty window onto the stack
			PushWindow(0);
		}
		
		public Symbols(int maxStackDepth, int maxCallDepth) : base(maxStackDepth, maxCallDepth) 
		{ 
			// Push an empty window onto the stack
			PushWindow(0);
		}
		
		public void SetIsModified(int offset)
		{
			#if DEBUG 
			int index = _count - 1 - offset;
			if ((index >= _count) || (!AllowExtraWindowAccess && (index < Base)))
				throw new BaseException(BaseException.Codes.InvalidStackIndex, offset.ToString());
			_stack[index].FIsModified = true;
			#else
			_stack[_count - 1 - offset].FIsModified = true;
			#endif
		}

		/// <summary>Marks the symbol at the given offset as holding a value it does not own; see <see cref="Symbol.IsBorrowed"/>.</summary>
		public void SetIsBorrowed(int offset)
		{
			SetIsBorrowed(offset, true);
		}

		/// <summary>Sets or clears the mark on the symbol at the given offset; see <see cref="Symbol.IsBorrowed"/>.</summary>
		/// <remarks>
		/// A foreach over a variable the enclosing block declared lends that variable's slot for the loop and leaves
		/// the slot nil on the way out, so the slot owns its value again once the loop has finished and an assignment
		/// after the loop must release what it replaces. The foreach sites therefore save the mark they found and
		/// restore it through this overload once the body has been compiled - restore rather than clear, because the
		/// inner of two loops over one variable has to leave the outer loop's mark standing over the rest of the
		/// outer body.
		/// </remarks>
		public void SetIsBorrowed(int offset, bool value)
		{
			#if DEBUG 
			int index = _count - 1 - offset;
			if ((index >= _count) || (!AllowExtraWindowAccess && (index < Base)))
				throw new BaseException(BaseException.Codes.InvalidStackIndex, offset.ToString());
			_stack[index].FIsBorrowed = value;
			#else
			_stack[_count - 1 - offset].FIsBorrowed = value;
			#endif
		}

		public bool IsValidVariableIdentifier(string identifier, List<string> names)
		{
			// Returns true if the given identifier is a valid identifier in the current stack window.
			// If the return value is false, ANames will contain the offending identifier.
			// This only validates top-level variable names.  It is legitimate to declare a row variable
			// that contains a column name that effectively hides a variable further down the stack.
			for (int index = _count - 1; index >= (AllowExtraWindowAccess ? 0 : Base); index--)
			{
				#if DISALLOWAMBIGUOUSNAMES
				if (Schema.Object.NamesEqual(_stack[index].Name, AIdentifier) || Schema.Object.NamesEqual(AIdentifier, _stack[index].Name))
				{
					ANames.Add(_stack[index].Name);
					return false;
				}
				#else
				if (String.Compare(_stack[index].Name, identifier) == 0)
				{
					names.Add(_stack[index].Name);
					return false;
				}
				#endif
				
			}
			return true;
		}

		public int ResolveVariableIdentifier(string identifier, out int columnIndex, List<string> names)
		{
			columnIndex = -1;
			int variableIndex = -1;
			int rowBase = AllowExtraWindowAccess ? _windows.FrameRowBase : _windows.CurrentStackWindow.FrameRowBase;
			if (rowBase < 0)
				rowBase = _count;
			for (int index = _count - 1; index >= (AllowExtraWindowAccess ? 0 : Base); index--)
			{
				// if it's a row type check each of the columns
				if ((index >= rowBase) && !_stack[index].HidesColumns && (_stack[index].DataType is Schema.RowType))
				{
					columnIndex = ((Schema.RowType)_stack[index].DataType).Columns.IndexOf(identifier, names);
					if (columnIndex >= 0)
					{
						variableIndex = _count - 1 - index;
						break;
					}
					else
						if (names.Count > 0)
							break;
				}

				// check the object itself
				if (Schema.Object.NamesEqual(_stack[index].Name, identifier))
				{
					if (variableIndex >= 0)
					{
						names.Add(this[variableIndex].Name);
						names.Add(_stack[index].Name);
						variableIndex = -1;
						break;
					}
					variableIndex = _count - 1 - index;

					// If AllowExtraWindowAccess is true, we are binding a known good aggregate call, so allow variable hiding.
					if (AllowExtraWindowAccess)
						break;
				}
			}

			return variableIndex;
		}
		
		/// <summary>Replaces every symbol of the current window with a nameless one, and returns the symbols it replaced.</summary>
		/// <remarks>
		/// The replacements take the given type rather than keeping their own, because in a row context an identifier is
		/// also looked for among the columns of a row-typed symbol. This counts from Base and not by Count, which covers
		/// the whole stack while AllowExtraWindowAccess is on.
		/// </remarks>
		internal Symbol[] HideWindow(Schema.IDataType dataType)
		{
			Symbol[] hidden = new Symbol[_count - Base];
			Array.Copy(_stack, Base, hidden, 0, hidden.Length);
			for (int index = Base; index < _count; index++)
				_stack[index] = new Symbol(String.Empty, dataType);
			return hidden;
		}

		/// <summary>Puts back the symbols a call to <see cref="HideWindow"/> on the same window returned.</summary>
		internal void RestoreWindow(Symbol[] hidden)
		{
			Array.Copy(hidden, 0, _stack, Base, hidden.Length);
		}
		
		/// <summary>Pushes the symbols a name can resolve to here onto the given stack, with the row context they are in.</summary>
		/// <remarks>
		/// For compiling an expression again somewhere else with the names it had here. The row context has to begin at the
		/// symbol it begins at here: one around every symbol makes the columns of any row variable hide the variables declared
		/// before it, and none at all loses the columns of a foreach row. The range and the row base are those of
		/// <see cref="ResolveVariableIdentifier"/>. The frame this pushes is the caller's to discard, with the window it is in.
		/// </remarks>
		public void CopyTo(Symbols target)
		{
			int rowBase = AllowExtraWindowAccess ? _windows.FrameRowBase : _windows.CurrentStackWindow.FrameRowBase;
			for (int index = (AllowExtraWindowAccess ? 0 : Base); index < _count; index++)
			{
				if (index == rowBase)
					target.PushFrame(true);
				target.Push(_stack[index]);
			}
		}

		public bool HasCursorTypeVariables()
		{
			for (int index = _count - 1; index >= (AllowExtraWindowAccess ? 0 : Base); index--)
				if (_stack[index].DataType is Schema.ICursorType)
					return true;
			return false;
		}
	}
}
