/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
namespace Alphora.Dataphor.DAE.Language.PGSQL
{
	using System;
	using System.Text;
	
	using Alphora.Dataphor.DAE.Language;
	using SQL = Alphora.Dataphor.DAE.Language.SQL;
	
	public class TSQLTextEmitter : SQL.SQLTextEmitter
	{
		protected override void EmitSelectExpression(SQL.SelectExpression expression)
		{
			AppendFormat("{0} ", Alphora.Dataphor.DAE.Language.SQL.Keywords.Select);
			IncreaseIndent();
			EmitSelectClause(expression.SelectClause);
			EmitFromClause(expression.FromClause);
			EmitWhereClause(expression.WhereClause);
			EmitGroupClause(expression.GroupClause);
			EmitHavingClause(expression.HavingClause);

			// Add the "for" clause, where this is a select PostgreSQL will carry a locking clause on
			var pgSelect = expression as SelectExpression;
			if ((pgSelect != null) && CanCarryLockingClause(expression))
				EmitForClause(pgSelect.ForSpecifier);

			DecreaseIndent();
		}

		protected override void EmitAlgebraicFromClause(Alphora.Dataphor.DAE.Language.SQL.AlgebraicFromClause clause)
		{
			// The "from" clause is optional for PG, omit the dummy from
			// NOTE: this covers only the algebraic path. SQLDevice builds the dummy from clause as a CalculusFromClause in
			// three of its four places (the key-check select in front of an insert among them), and this emitter does not
			// override EmitCalculusFromClause, so those still emit "from (select 0 as "dummy1") as "dummy1"" - measured
			// 2026-11-25 in tests/goldens/devices/PGSQL/DML.Insert.sql. That text is valid PostgreSQL, so nothing is wrong
			// today; if the redundancy ever matters, override the calculus clause too and read the golden diff.
			if (clause.TableSpecifier.TableAlias != "dummy1")
				base.EmitAlgebraicFromClause(clause);
		}

		// NOTE: PostgreSQL has no statement shape that both de-duplicates and locks, so a select that de-duplicates has to
		// go out without the locking clause the translation asked for. The gate is here, in the one place that sees the
		// finished select rather than one plan's view of it: "distinct" can be set on a retrieve's own select after the
		// retrieve set the locking clause, by SQLProject and by SQLJoin's semi-join arm reaching into it. The NOTE at
		// PostgreSQLRetrieve.Translate - the one place that sets the clause - carries the rest of the reasoning.
		// Measured against PostgreSQL 16.2, by sending each shape to the server
		// (bug-a-postgresql-table-with-no-key-of-its-own-cannot-be-written): it refuses a locking clause beside
		// "distinct" (0A000: FOR UPDATE is not allowed with DISTINCT clause), beside "group by", beside "having",
		// beside an aggregate function and beside "union" - and beside "distinct" however the two are nested, an outer
		// select over a "distinct" sub-query in its from clause being refused as well, the locking clause propagating
		// inward. It accepts one with none of those present, at the top level and nested inside an "exists" or a "from"
		// clause. Three of those five shapes are gated on, the three this select carries itself. The other two are left out
		// for a narrower reason than that nothing can produce them: SQLAggregate reuses the retrieve's own select expression -
		// for a scalar aggregate it puts the aggregate call in the select clause and adds no group clause, so all three
		// conditions here pass - and SQLUnion makes that same select the first arm of its union, which is the same reaching-in
		// that makes "distinct" arrive late. What keeps both off a server today is that the clause survives only where the
		// translation nests the select inside a larger statement (the NOTE at SQLTable's constructor), and the only such place
		// is the key check in front of a write, whose select is a restricted retrieve over one table: measured 2026-12-12,
		// "for update" appears in exactly the two insert key-check goldens under tests/goldens/devices/PGSQL and nowhere else
		// in the corpus. So a locking clause that does reach a server on an aggregate select, inside a union, or over a
		// "distinct" sub-query in its from clause will not be caught here - this gate sees this select's own three clauses and
		// nothing below or beside them. Widening it needs a server: the list above is what 16.2 refuses, not a rule read off
		// the grammar.
		protected virtual bool CanCarryLockingClause(SQL.SelectExpression expression)
		{
			return
				!((expression.SelectClause != null) && expression.SelectClause.Distinct)
					&& (expression.GroupClause == null)
					&& (expression.HavingClause == null);
		}

		protected virtual void EmitForClause(ForSpecifier forSpecifier)
		{
			if (forSpecifier != ForSpecifier.None)
			{
				NewLine();
				Indent();
				Append("for ");
				if (forSpecifier == ForSpecifier.Update)
					Append("update ");
				else
					Append("share ");
			}
		}

        protected override void EmitCreateIndexStatement(SQL.CreateIndexStatement statement)
        {
            Indent();
            AppendFormat("{0} ", SQL.Keywords.Create);
            if (statement.IsUnique)
                AppendFormat("{0} ", SQL.Keywords.Unique);
            //if (AStatement.IsClustered)
            //	AppendFormat("{0} ", SQL.Keywords.Clustered);
            AppendFormat("{0} ", SQL.Keywords.Index);
            if (statement.IndexSchema != String.Empty)
            {
                EmitIdentifier(statement.IndexSchema);
                Append(SQL.Keywords.Qualifier);
            }
            EmitIdentifier(statement.IndexName);
            AppendFormat(" {0} ", SQL.Keywords.On);
            if (statement.TableSchema != String.Empty)
            {
                EmitIdentifier(statement.TableSchema);
                Append(SQL.Keywords.Qualifier);
            }
            EmitIdentifier(statement.TableName);
            Append(SQL.Keywords.BeginGroup);
            for (int index = 0; index < statement.Columns.Count; index++)
            {
                if (index > 0)
                    EmitListSeparator();
                EmitOrderColumnDefinition(statement.Columns[index]);
            }
            Append(SQL.Keywords.EndGroup);
        }

		protected override void EmitAlterColumnDefinition(SQL.AlterColumnDefinition column)
		{
			if (column.DomainName != null)
			{
				AppendFormat("{0} {1} ", SQL.Keywords.Alter, SQL.Keywords.Column);
				EmitIdentifier(column.ColumnName);
				AppendFormat(" type {0}", column.DomainName);
				if (column.AlterNullable)
					Append(", ");
			}
			if (column.AlterNullable)
			{
				AppendFormat("{0} {1} ", SQL.Keywords.Alter, SQL.Keywords.Column);
				EmitIdentifier(column.ColumnName);
				if (column.IsNullable)
					AppendFormat(" set {0}", SQL.Keywords.Null);
				else
					AppendFormat(" set {0} {1}", SQL.Keywords.Not, SQL.Keywords.Null);
			}
		}
	}
}