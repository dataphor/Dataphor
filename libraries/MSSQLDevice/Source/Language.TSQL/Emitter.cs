/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
namespace Alphora.Dataphor.DAE.Language.TSQL
{
	using System;
	using System.Text;
	
	using Alphora.Dataphor.DAE.Language;
	using SQL = Alphora.Dataphor.DAE.Language.SQL;
	
	public class TSQLTextEmitter : SQL.SQLTextEmitter
	{
		protected override void EmitBinaryExpression(BinaryExpression expression)
		{
			if (expression.Instruction == "iNullValue")
			{
				Append("IsNull(");
				EmitExpression(expression.LeftExpression);
				Append(", ");
				EmitExpression(expression.RightExpression);
				Append(")");
			}
			else
				base.EmitBinaryExpression(expression);
		}

		
		// A string literal holding a character outside ASCII carries T-SQL's N prefix. A literal written without one is a
		// varchar: the server converts it to the database collation's code page while it parses the statement, and every
		// character that code page has no room for becomes a question mark before any comparison happens. Since the columns
		// this device creates became nvarchar (bug-mssql-device-text-columns-lose-characters), that conversion is what made a
		// restriction on a non-ASCII value match no row of a column that holds the value.
		//
		// The condition is the value rather than the receiving column - which the emitter has no route to in any case -
		// because an ASCII literal behaves identically prefixed or not, measured against an nvarchar and a varchar column in
		// both directions, while prefixing one costs the index seek: nvarchar is the higher-precedence type, so an N literal
		// compared against an indexed varchar column in a *SQL* collation converts the column rather than the literal.
		// Measured 2026-12-09 on SQL Server 2016 SP1 Express LocalDB (13.0.4001.0), database collation
		// SQL_Latin1_General_CP1_CI_AS, 200,000 rows, an index on a varchar(50) column, one row matched: the bare literal gave
		// Index Seek and 3 logical reads, the N literal Index Scan with CONVERT_IMPLICIT(nvarchar(50), column) and 625 - 208
		// times the reads, and the optimizer does not fold the constant away, so a literal gets the same plan treatment a
		// parameter gets (the accepted-tradeoff note on MSSQLCommand.GetParamTypeDescriptor records the same measurement for
		// the parameter half). Prefixing unconditionally would therefore make every string restriction on a varchar schema
		// scan, ASCII ones included, which are the ordinary case and which change no answer. ASCII is a safe condition on any
		// collation SQL Server has: every code page it collates with agrees with ASCII below 0x80.
		//
		// What is left, and what the migration note states: a restriction on a non-ASCII value that a single-byte schema's
		// code page does hold - an accented Latin name on a CP1252 database - still finds its row, but scans the index to do
		// it. Deciding from the database's code page instead would need the collation down here, which the emitter has no way
		// to learn and should not acquire for this.
		protected override void EmitValueExpression(ValueExpression expression)
		{
			// The prefix is written in front of the literal the base emitter writes rather than beside a literal of this method's
			// own, so that how a literal is quoted - and how an apostrophe inside one is escaped - goes on being stated once.
			if ((expression.Token == TokenType.String) && (expression.Value != null) && NeedsAUnicodeLiteral((string)expression.Value))
				Append("N");
			base.EmitValueExpression(expression);
		}

		/// <summary>Whether the given string literal holds a character a varchar literal could lose: anything above ASCII.</summary>
		private static bool NeedsAUnicodeLiteral(string value)
		{
			for (int index = 0; index < value.Length; index++)
				if (value[index] > (char)0x7F)
					return true;
			return false;
		}

		protected override void EmitTableSpecifier(SQL.TableSpecifier tableSpecifier)
		{
			base.EmitTableSpecifier(tableSpecifier);
			if (tableSpecifier.TableExpression is TableExpression)
				AppendFormat(" {0}", ((TableExpression)tableSpecifier.TableExpression).OptimizerHints);
		}
		
		protected override void EmitSelectStatement(Alphora.Dataphor.DAE.Language.SQL.SelectStatement selectStatement)
		{
			base.EmitSelectStatement(selectStatement);
			
			if ((selectStatement.Modifiers != null) && selectStatement.Modifiers.Contains("OptimizerHints"))
			{
				NewLine();
				Indent();
				Append(selectStatement.Modifiers["OptimizerHints"].Value);
			}
		}

		
		protected override void EmitDropIndexStatement(SQL.DropIndexStatement statement)
		{
			if (statement is DropIndexStatement)
			{
				Indent();
				AppendFormat("{0} {1} ", SQL.Keywords.Drop, SQL.Keywords.Index);
				if (((DropIndexStatement)statement).TableSchema != String.Empty)
				{
					EmitIdentifier(((DropIndexStatement)statement).TableSchema);
					Append(SQL.Keywords.Qualifier);
				}
				EmitIdentifier(((DropIndexStatement)statement).TableName);
				Append(SQL.Keywords.Qualifier);
				EmitIdentifier(statement.IndexName);
			}
			else
				base.EmitDropIndexStatement(statement);
		}

		protected override string GetInstructionKeyword(string instruction)
		{
			if (instruction == "iConcatenation")
				return "+";
				
			else if (instruction == "iMod")
				return "%";

			else 
				return base.GetInstructionKeyword(instruction);
		}
	}
}