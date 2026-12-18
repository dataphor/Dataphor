/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.SQL;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The text <see cref="SQLTextEmitter"/> writes for a SQL syntax tree: the last step before a statement reaches a
	/// customer's database server. Every SQL back end goes through this emitter - the SQLDevice library builds the tree
	/// and asks the device's emitter for the text, and the SQL Server and PostgreSQL devices subclass it to add their
	/// dialects - so what it writes is what a server runs.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <b>No server, no device, no catalog and no connection.</b> The emitter is a pure function from a tree to a string,
	/// so every case here builds a tree by hand and asserts the text. Each case instantiates <see cref="SQLTextEmitter"/>
	/// itself and names no device type: the two dialect subclasses are pinned end to end by the device golden passes
	/// (<see cref="MSSQLDeviceTranslationGoldenTests"/> and <see cref="PGSQLDeviceTranslationGoldenTests"/>), and their
	/// overrides belong with whatever ticket makes those devices testable on their own.
	/// </para>
	/// <para>
	/// <b>The expected text may never be edited to make a later change pass.</b> There is no reference runtime for this:
	/// the text a working system produces is the specification (decision D2 of the modernization plan, and the project's
	/// ticket rules). A difference here is either a defect in the change that produced it or a deliberate, reviewed
	/// change to what a device sends - and in the second case the new text is read, line by line, before it is checked in.
	/// </para>
	/// <para>
	/// <b>Two oddities in the current output are reproduced here deliberately and must not be tidied up.</b> The first
	/// line of every select is "select " with a trailing space, and the null test carries two spaces before "is", because
	/// the emitter formats the operator as " {0}" over a keyword that itself begins with a space. Both are already pinned
	/// by a device golden file - tests/goldens/devices/MSSQL/Query.Table.sql and Query.Restrict.Nil.sql - so tidying
	/// either would fail there as well.
	/// </para>
	/// <para>
	/// <b>Why several cases emit a bare expression.</b> An expression is a statement in this syntax tree, so
	/// <see cref="TextEmitter.Emit"/> accepts one and dispatches straight into the expression half of the emitter. That is
	/// not a contrivance of the test: it is the path <c>EmitUserExpression</c> itself takes, emitting each of its
	/// arguments through a clone of the emitter.
	/// </para>
	/// <para>
	/// <b>What this fixture is the complement of.</b> The two device golden passes already drive this emitter through both
	/// dialects, and so already pin its select, join, insert-values and create-table text. The corpus below is what they
	/// do not reach: the statements, clauses and literals no shipped device happens to build. A case that re-pinned
	/// something a golden file holds would buy nothing, because a change to it would fail there first.
	/// </para>
	/// </remarks>
	// [Parallelizable]: nothing here starts an engine, prepares a plan or touches process-wide state - each case builds a
	// tree and a fresh emitter. Almost every other fixture in this assembly starts an engine and so is not parallel; the
	// note on CoverageScripts says what two engines in one process share.
	[Parallelizable(ParallelScope.Self)]
	[TestFixture]
	public class SQLTextEmitterTest
	{
		#region Assertions

		/// <summary>Asserts the text the emitter writes for a statement, one argument per line of it.</summary>
		/// <remarks>
		/// The lines are joined with a literal carriage return and line feed because that is what
		/// <c>TextEmitter.NewLine</c> writes, whatever the platform - so the expectation does not depend on how this
		/// source file is stored. One argument per line, rather than one multi-line literal, for a duller reason: several
		/// of the emitter's lines end in a space, and inside a one-line literal that space sits in the middle of a source
		/// line where no editor and no formatter will quietly eat it.
		/// </remarks>
		private static void AssertEmits(Statement statement, params string[] expectedLines)
		{
			AssertEmits(new SQLTextEmitter(), statement, expectedLines);
		}

		/// <summary>The same assertion against a configured emitter, for the cases that turn one of its two settings off.</summary>
		private static void AssertEmits(SQLTextEmitter emitter, Statement statement, params string[] expectedLines)
		{
			Assert.That(emitter.Emit(statement), Is.EqualTo(String.Join("\r\n", expectedLines)));
		}

		/// <summary>Asserts that the emitter refuses a tree, with the error code the refusal has to carry.</summary>
		/// <remarks>
		/// The numeric code is asserted rather than the message because error codes are a compatibility surface. Each
		/// caller names the <c>LanguageException.Codes</c> member its number belongs to, so that renumbering that enum
		/// fails here too.
		/// </remarks>
		private static void AssertRefuses(Statement statement, int errorCode)
		{
			LanguageException exception = Assert.Throws<LanguageException>(() => { new SQLTextEmitter().Emit(statement); });
			Assert.That(exception.Code, Is.EqualTo(errorCode));
		}

		#endregion

		#region Tree builders

		/// <summary>A field reference with no table qualifier.</summary>
		private static QualifiedFieldExpression Field(string fieldName)
		{
			return new QualifiedFieldExpression(fieldName);
		}

		/// <summary>A from clause over one table, with no alias and no joins.</summary>
		private static AlgebraicFromClause From(string tableName)
		{
			return new AlgebraicFromClause(new TableSpecifier(new TableExpression(tableName)));
		}

		/// <summary>A table specifier over a named table, under an alias.</summary>
		private static TableSpecifier Aliased(string tableName, string alias)
		{
			return new TableSpecifier(new TableExpression(tableName), alias);
		}

		/// <summary>A select expression over a from clause, projecting the given expressions with no column aliases.</summary>
		private static SelectExpression SelectOver(FromClause fromClause, params Expression[] columns)
		{
			var expression = new SelectExpression { SelectClause = new SelectClause(), FromClause = fromClause };
			foreach (Expression column in columns)
				expression.SelectClause.Columns.Add(new ColumnExpression(column));
			return expression;
		}

		/// <summary>A select statement over one select expression, with no table operators and no order clause.</summary>
		private static SelectStatement SelectStatementOver(SelectExpression expression)
		{
			return new SelectStatement { QueryExpression = new QueryExpression { SelectExpression = expression } };
		}

		/// <summary>The equality filter the statement cases below use where the filter itself is not the point.</summary>
		private static WhereClause WhereIdIsSeven()
		{
			return new WhereClause(new BinaryExpression(Field("ID"), "iEqual", new ValueExpression(7)));
		}

		/// <summary>A delete over one table, with the given filter (null for none).</summary>
		private static DeleteStatement Delete(string tableName, WhereClause whereClause)
		{
			return new DeleteStatement
			{
				DeleteClause = new DeleteClause { TableExpression = new TableExpression(tableName) },
				WhereClause = whereClause
			};
		}

		#endregion

		#region Statements no device builds

		[Test]
		public void UpdateStatement_SetsItsColumnsAndFilters()
		{
			var statement = new UpdateStatement { UpdateClause = new UpdateClause { TableExpression = new TableExpression("Employee") } };
			statement.UpdateClause.Columns.Add(new UpdateFieldExpression { FieldName = "Name", Expression = new ValueExpression("x") });
			// The nil assignment is also the only place in this fixture that reaches the bare null literal: a value
			// expression with no value emits the SQL null keyword rather than D4's "nil". Devices reach nil through
			// "is null" and never build this.
			statement.UpdateClause.Columns.Add(new UpdateFieldExpression { FieldName = "DeptID", Expression = new ValueExpression(null, TokenType.Nil) });
			statement.WhereClause = WhereIdIsSeven();

			AssertEmits
			(
				statement,
				"update \"Employee\"",
				"\tset \"Name\" = 'x', \"DeptID\" = null",
				"\twhere (\"ID\" = 7);"
			);
		}

		[Test]
		public void UpdateStatement_WithNoFilter()
		{
			var statement = new UpdateStatement { UpdateClause = new UpdateClause { TableExpression = new TableExpression("Employee") } };
			statement.UpdateClause.Columns.Add(new UpdateFieldExpression { FieldName = "Name", Expression = new ValueExpression("x") });

			AssertEmits
			(
				statement,
				"update \"Employee\"",
				"\tset \"Name\" = 'x';"
			);
		}

		[Test]
		public void DeleteStatement_Filters()
		{
			AssertEmits
			(
				Delete("Employee", WhereIdIsSeven()),
				"delete from \"Employee\"",
				"\twhere (\"ID\" = 7);"
			);
		}

		[Test]
		public void DeleteStatement_WithNoFilter()
		{
			AssertEmits(Delete("Employee", null), "delete from \"Employee\";");
		}

		/// <remarks>
		/// The two insert-from-a-query cases emit the same text, because a query expression carrying no table operator
		/// forwards to its select expression. What differs is which arm of the values dispatch runs, and that is the
		/// behaviour: a device that handed the emitter either shape must get a statement, not nothing. (The third arm,
		/// a values list, is pinned by the DML.Insert golden of both devices.)
		/// </remarks>
		[Test]
		public void InsertStatement_FromAQueryExpression()
		{
			var statement = NamedColumnInsertInto("Employee");
			statement.Values = new QueryExpression { SelectExpression = SelectOver(From("Temp"), Field("ID"), Field("Name")) };

			AssertEmits
			(
				statement,
				"insert into \"Employee\"(\"ID\", \"Name\")",
				"\tselect ",
				"\t\t\"ID\", \"Name\"",
				"\t\tfrom \"Temp\";"
			);
		}

		[Test]
		public void InsertStatement_FromASelectExpression()
		{
			var statement = NamedColumnInsertInto("Employee");
			statement.Values = SelectOver(From("Temp"), Field("ID"), Field("Name"));

			AssertEmits
			(
				statement,
				"insert into \"Employee\"(\"ID\", \"Name\")",
				"\tselect ",
				"\t\t\"ID\", \"Name\"",
				"\t\tfrom \"Temp\";"
			);
		}

		private static InsertStatement NamedColumnInsertInto(string tableName)
		{
			var statement = new InsertStatement { InsertClause = new InsertClause { TableExpression = new TableExpression(tableName) } };
			statement.InsertClause.Columns.Add(new InsertFieldExpression("ID"));
			statement.InsertClause.Columns.Add(new InsertFieldExpression("Name"));
			return statement;
		}

		[Test]
		public void Batch_SeparatesItsStatementsWithANewlineAndTerminatesEach()
		{
			AssertEmits
			(
				TwoDeleteBatch(),
				"delete from \"A\";",
				"delete from \"B\";"
			);
		}

		[Test]
		public void Batch_WithNoStatementTerminator_LeavesOnlyTheNewline()
		{
			AssertEmits
			(
				new SQLTextEmitter { UseStatementTerminator = false },
				TwoDeleteBatch(),
				"delete from \"A\"",
				"delete from \"B\""
			);
		}

		private static Batch TwoDeleteBatch()
		{
			var batch = new Batch();
			batch.Statements.Add(Delete("A", null));
			batch.Statements.Add(Delete("B", null));
			return batch;
		}

		/// <remarks>
		/// A Block is any statement that is none of the emitter's nine. Refusing it matters because the alternative is a
		/// statement silently reduced to its terminator and sent to a server.
		/// </remarks>
		[Test]
		public void AStatementClassTheEmitterDoesNotKnow_IsRefused()
		{
			AssertRefuses(new Block(), 107202); // LanguageException.Codes.UnknownStatementClass
		}

		#endregion

		#region Clauses no device builds

		[Test]
		public void HavingClause_FollowsTheGroupClause()
		{
			var expression = SelectOver(From("Employee"), Field("DeptID"));
			expression.GroupClause = new GroupClause();
			expression.GroupClause.Columns.Add(Field("DeptID"));
			expression.HavingClause = new HavingClause(new BinaryExpression(Field("DeptID"), "iGreater", new ValueExpression(1)));

			AssertEmits
			(
				SelectStatementOver(expression),
				"select ",
				"\t\"DeptID\"",
				"\tfrom \"Employee\"",
				"\tgroup by \"DeptID\"",
				"\thaving (\"DeptID\" > 1);"
			);
		}

		[Test]
		public void GroupClause_SeparatesItsColumns()
		{
			var expression = SelectOver(From("Employee"), Field("DeptID"), Field("Region"));
			expression.GroupClause = new GroupClause();
			expression.GroupClause.Columns.Add(Field("DeptID"));
			expression.GroupClause.Columns.Add(Field("Region"));

			AssertEmits
			(
				SelectStatementOver(expression),
				"select ",
				"\t\"DeptID\", \"Region\"",
				"\tfrom \"Employee\"",
				"\tgroup by \"DeptID\", \"Region\";"
			);
		}

		[Test]
		public void OrderClause_SeparatesItsColumns()
		{
			var statement = SelectStatementOver(SelectOver(From("Employee"), Field("ID")));
			statement.OrderClause = new OrderClause();
			statement.OrderClause.Columns.Add(new OrderFieldExpression("ID", String.Empty, true, null));
			statement.OrderClause.Columns.Add(new OrderFieldExpression("Name", String.Empty, true, null));

			AssertEmits
			(
				statement,
				"select ",
				"\t\"ID\"",
				"\tfrom \"Employee\"",
				"order by \"ID\" asc, \"Name\" asc;"
			);
		}

		/// <remarks>
		/// The ascending/descending choice and the nulls-first/nulls-last choice are each one source line carrying a
		/// ternary, so line coverage cannot tell which way either went; a device golden pins "asc" and "nulls first"
		/// only. Hence one case for the other two.
		/// </remarks>
		[Test]
		public void OrderClause_DescendingAndNullsLast()
		{
			var statement = SelectStatementOver(SelectOver(From("Employee"), Field("ID")));
			statement.OrderClause = new OrderClause();
			statement.OrderClause.Columns.Add(new OrderFieldExpression("ID", String.Empty, false, null));
			statement.OrderClause.Columns.Add(new OrderFieldExpression("Name", String.Empty, true, false));

			AssertEmits
			(
				statement,
				"select ",
				"\t\"ID\"",
				"\tfrom \"Employee\"",
				"order by \"ID\" desc, \"Name\" asc nulls last;"
			);
		}

		[Test]
		public void JoinClause_Cross()
		{
			var fromClause = new AlgebraicFromClause(Aliased("A", "A1"));
			fromClause.Joins.Add(new JoinClause(new AlgebraicFromClause(Aliased("B", "B1")), JoinType.Cross, null));

			AssertEmits
			(
				SelectStatementOver(SelectOver(fromClause, new QualifiedFieldExpression("ID", "A1"))),
				"select ",
				"\t\"A1\".\"ID\"",
				"\tfrom \"A\" as \"A1\"",
				"\t\tcross join \"B\" as \"B1\";"
			);
		}

		/// <remarks>A join under a join is a second level of indentation, and the only reader of JoinClause.FromClause.Joins.</remarks>
		[Test]
		public void JoinClause_NestedUnderAnotherJoin()
		{
			var innerFrom = new AlgebraicFromClause(Aliased("B", "B1"));
			innerFrom.Joins.Add
			(
				new JoinClause
				(
					new AlgebraicFromClause(Aliased("C", "C1")),
					JoinType.Inner,
					new BinaryExpression(new QualifiedFieldExpression("ID", "B1"), "iEqual", new QualifiedFieldExpression("BID", "C1"))
				)
			);

			var fromClause = new AlgebraicFromClause(Aliased("A", "A1"));
			fromClause.Joins.Add
			(
				new JoinClause
				(
					innerFrom,
					JoinType.Inner,
					new BinaryExpression(new QualifiedFieldExpression("ID", "A1"), "iEqual", new QualifiedFieldExpression("AID", "B1"))
				)
			);

			AssertEmits
			(
				SelectStatementOver(SelectOver(fromClause, new QualifiedFieldExpression("ID", "A1"))),
				"select ",
				"\t\"A1\".\"ID\"",
				"\tfrom \"A\" as \"A1\"",
				"\t\tinner join \"B\" as \"B1\" on (\"A1\".\"ID\" = \"B1\".\"AID\")",
				"\t\t\tinner join \"C\" as \"C1\" on (\"B1\".\"ID\" = \"C1\".\"BID\");"
			);
		}

		/// <remarks>JoinType has the value and the emitter has no text for it, so a full outer join must raise rather than come back half-written.</remarks>
		[Test]
		public void JoinClause_FullOuter_IsRefused()
		{
			var fromClause = new AlgebraicFromClause(Aliased("A", "A1"));
			fromClause.Joins.Add
			(
				new JoinClause
				(
					new AlgebraicFromClause(Aliased("B", "B1")),
					JoinType.Full,
					new BinaryExpression(new QualifiedFieldExpression("ID", "A1"), "iEqual", new QualifiedFieldExpression("AID", "B1"))
				)
			);

			AssertRefuses(SelectStatementOver(SelectOver(fromClause, new QualifiedFieldExpression("ID", "A1"))), 107178); // LanguageException.Codes.InvalidJoinType
		}

		[Test]
		public void CalculusFromClause_SeparatesItsTableSpecifiers()
		{
			var fromClause = new CalculusFromClause(new[] { Aliased("A", "A1"), new TableSpecifier(SelectOver(From("B"), Field("X")), "B1") });

			AssertEmits
			(
				SelectStatementOver(SelectOver(fromClause, new QualifiedFieldExpression("ID", "A1"))),
				"select ",
				"\t\"A1\".\"ID\"",
				"\tfrom \"A\" as \"A1\", (select ",
				"\t\t\"X\"",
				"\t\tfrom \"B\") as \"B1\";"
			);
		}

		[Test]
		public void ATableSpecifierOverNeitherATableNorAQuery_IsRefused()
		{
			var fromClause = new AlgebraicFromClause(new TableSpecifier(new ValueExpression(1)));

			AssertRefuses(SelectStatementOver(SelectOver(fromClause, Field("ID"))), 107203); // LanguageException.Codes.UnknownExpressionClass
		}

		#endregion

		#region Names with a schema

		// Seven "if the schema is not empty" arms, one each in EmitTableExpression, EmitCreateTableStatement,
		// EmitAlterTableStatement, EmitDropTableStatement and EmitDropIndexStatement and two in
		// EmitCreateIndexStatement. Nothing else in the suite sets a schema: both shipped devices leave it empty and
		// qualify through the connection instead.

		[Test]
		public void TableExpression_WithASchema()
		{
			AssertEmits
			(
				SelectStatementOver(SelectOver(new AlgebraicFromClause(new TableSpecifier(new TableExpression("dbo", "Employee"))), Field("ID"))),
				"select ",
				"\t\"ID\"",
				"\tfrom \"dbo\".\"Employee\";"
			);
		}

		/// <remarks>
		/// Two columns rather than one, because the list separator is emitted before the newline: the first column's line
		/// ends with a comma and a space. The create-table golden of both devices has one column and so does not show it.
		/// </remarks>
		[Test]
		public void CreateTableStatement_WithASchema()
		{
			var statement = new CreateTableStatement { TableSchema = "dbo", TableName = "Employee" };
			statement.Columns.Add(new ColumnDefinition("ID", "int", false));
			statement.Columns.Add(new ColumnDefinition("Name", "varchar(20)", true));

			AssertEmits
			(
				statement,
				"create table \"dbo\".\"Employee\"",
				"(",
				"\t\"ID\" int not null, ",
				"\t\"Name\" varchar(20) null",
				");"
			);
		}

		/// <remarks>The add arm itself is pinned by the Table.Scratch.AlterAddColumn golden of both devices, so this case contributes the schema and nothing else.</remarks>
		[Test]
		public void AlterTableStatement_WithASchema()
		{
			var statement = new AlterTableStatement { TableSchema = "dbo", TableName = "Employee" };
			statement.AddColumns.Add(new ColumnDefinition("Note", "varchar(20)", true));

			AssertEmits(statement, "alter table \"dbo\".\"Employee\" add \"Note\" varchar(20) null;");
		}

		[Test]
		public void DropTableStatement_WithASchema()
		{
			AssertEmits(new DropTableStatement { TableSchema = "dbo", TableName = "Employee" }, "drop table \"dbo\".\"Employee\";");
		}

		[Test]
		public void CreateIndexStatement_WithASchemaOnBothTheIndexAndTheTable()
		{
			var statement = new CreateIndexStatement { IndexSchema = "dbo", IndexName = "IX_Employee", TableSchema = "dbo", TableName = "Employee" };
			statement.Columns.Add(new OrderColumnDefinition { ColumnName = "ID", Ascending = true });

			AssertEmits(statement, "create index \"dbo\".\"IX_Employee\" on \"dbo\".\"Employee\"(\"ID\");");
		}

		/// <remarks>
		/// Drop index has no coverage at all, schema or no schema: the SQL Server device overrides it and the PostgreSQL
		/// device issues none.
		/// </remarks>
		[Test]
		public void DropIndexStatement_WithASchema()
		{
			AssertEmits(new DropIndexStatement { IndexSchema = "dbo", IndexName = "IX_Employee" }, "drop index \"dbo\".\"IX_Employee\";");
		}

		#endregion

		#region Data definition the devices leave alone

		/// <remarks>
		/// The alter-column arm standing alone, in each of the three shapes an alter column takes: nullability with no
		/// domain name, a domain name with nullability, and a domain name with the column's nullability left alone. Three
		/// of them in one statement also shows the arm emitting its own separators.
		/// </remarks>
		[Test]
		public void AlterTableStatement_AlterColumnArmAlone_InEachShapeOfAlterColumn()
		{
			var statement = new AlterTableStatement { TableName = "Employee" };
			statement.AlterColumns.Add(new AlterColumnDefinition("A", true));
			statement.AlterColumns.Add(new AlterColumnDefinition("B", "varchar(80)", false));
			statement.AlterColumns.Add(new AlterColumnDefinition("C", "varchar(80)"));

			AssertEmits(statement, "alter table \"Employee\" alter column \"A\" null, alter column \"B\" varchar(80) not null, alter column \"C\" varchar(80);");
		}

		[Test]
		public void AlterTableStatement_DropColumnArmAlone()
		{
			var statement = new AlterTableStatement { TableName = "Employee" };
			statement.DropColumns.Add(new DropColumnDefinition("Old"));

			AssertEmits(statement, "alter table \"Employee\" drop column \"Old\";");
		}

		/// <remarks>
		/// The three loops share one "first" flag, so the comma placement when a later arm is the first thing emitted is
		/// the behaviour worth having; all three arms at once is the case that shows it. A device only ever builds one arm
		/// at a time, with one column in it - so the second added column is here as well, for the one separator the flag
		/// writes inside an arm rather than between two.
		/// </remarks>
		[Test]
		public void AlterTableStatement_AllThreeArmsAtOnce()
		{
			var statement = new AlterTableStatement { TableName = "Employee" };
			statement.AddColumns.Add(new ColumnDefinition("Extra", "int", true));
			statement.AddColumns.Add(new ColumnDefinition("More", "int", true));
			statement.AlterColumns.Add(new AlterColumnDefinition("Name", "varchar(80)", false));
			statement.DropColumns.Add(new DropColumnDefinition("Old"));

			AssertEmits(statement, "alter table \"Employee\" add \"Extra\" int null, add \"More\" int null, alter column \"Name\" varchar(80) not null, drop column \"Old\";");
		}

		[Test]
		public void CreateIndexStatement_WithADescendingColumn()
		{
			var statement = new CreateIndexStatement { IndexName = "IX_Employee", TableName = "Employee" };
			statement.Columns.Add(new OrderColumnDefinition { ColumnName = "ID", Ascending = true });
			statement.Columns.Add(new OrderColumnDefinition { ColumnName = "Name", Ascending = false });

			AssertEmits(statement, "create index \"IX_Employee\" on \"Employee\"(\"ID\", \"Name\" desc);");
		}

		#endregion

		#region Expressions and literals

		[Test]
		public void CastExpression_NamesItsDomain()
		{
			AssertEmits(new CastExpression(Field("Salary"), "varchar(10)"), "cast(\"Salary\" as varchar(10))");
		}

		/// <remarks>Note the spaces inside the list's parentheses; "in" itself comes from the shared base emitter.</remarks>
		[Test]
		public void ListExpression_AsTheRightSideOfIn()
		{
			var list = new ListExpression(new Expression[] { new ValueExpression(1), new ValueExpression(2) });

			AssertEmits(new BinaryExpression(Field("ID"), "iIn", list), "(\"ID\" in ( 1, 2 ))");
		}

		/// <remarks>
		/// A whole value gains a ".0" so that it reaches the server as a decimal rather than an integer; a fractional one
		/// is written as it stands, trailing zeros in its scale included. There is no exponential arm to pin: .NET's "G"
		/// form for decimal never goes exponential.
		///
		/// The value arrives as text and is parsed rather than written as a numeric literal, because a decimal's scale is
		/// part of what is being pinned and a test-case argument reaches a decimal parameter through a double, which does
		/// not carry one.
		/// </remarks>
		[TestCase("3", "3.0", TestName = "DecimalLiteral_WholeValueGainsAFractionalPart")]
		[TestCase("3.5", "3.5", TestName = "DecimalLiteral_FractionalValue")]
		[TestCase("-2.5", "-2.5", TestName = "DecimalLiteral_NegativeFractionalValue")]
		[TestCase("1.50", "1.50", TestName = "DecimalLiteral_TrailingZerosInTheScaleSurvive")]
		public void DecimalLiteral(string value, string expected)
		{
			decimal parsed = Decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

			AssertEmits(new ValueExpression(parsed, TokenType.Decimal), expected);
		}

		/// <remarks>
		/// The two spaces before "is" are the oddity the class remarks name, here in its other arm: the "is null" side is
		/// pinned by a device golden, this side by nothing.
		/// </remarks>
		[Test]
		public void IsNotNull()
		{
			AssertEmits(new UnaryExpression("iIsNotNull", Field("Name")), "\"Name\"  is not null");
		}

		[Test]
		public void TableOperator_Intersect()
		{
			AssertEmits
			(
				TwoArmedQuery(TableOperator.Intersect),
				"select ",
				"\t\"ID\"",
				"\tfrom \"A\"",
				"intersect",
				"select ",
				"\t\"ID\"",
				"\tfrom \"B\";"
			);
		}

		/// <remarks>This dialect spells the difference "minus", not "except", although Keywords carries both.</remarks>
		[Test]
		public void TableOperator_Difference_IsSpelledMinus()
		{
			AssertEmits
			(
				TwoArmedQuery(TableOperator.Difference),
				"select ",
				"\t\"ID\"",
				"\tfrom \"A\"",
				"minus",
				"select ",
				"\t\"ID\"",
				"\tfrom \"B\";"
			);
		}

		/// <summary>Two selects under one table operator, distinct so that the already-covered "all" suffix stays out of the way.</summary>
		private static SelectStatement TwoArmedQuery(TableOperator tableOperator)
		{
			var statement = SelectStatementOver(SelectOver(From("A"), Field("ID")));
			statement.QueryExpression.TableOperators.Add(new TableOperatorExpression(tableOperator, true, SelectOver(From("B"), Field("ID"))));
			return statement;
		}

		[Test]
		public void AggregateCallExpression_DistinctOverTwoArguments()
		{
			var expression = new AggregateCallExpression { Identifier = "count", IsDistinct = true };
			expression.Expressions.Add(Field("A"));
			expression.Expressions.Add(Field("B"));

			AssertEmits(expression, "count(distinct \"A\", \"B\")");
		}

		/// <remarks>The one instruction this emitter spells differently from its base, which writes a "+" for it.</remarks>
		[Test]
		public void Concatenation_IsSpelledWithTwoPipes()
		{
			AssertEmits(new BinaryExpression(Field("A"), "iConcatenation", Field("B")), "(\"A\" || \"B\")");
		}

		[Test]
		public void AnInstructionWithNoKeyword_IsRefused()
		{
			AssertRefuses(new BinaryExpression(Field("A"), "iNoSuchInstruction", Field("B")), 107204); // LanguageException.Codes.UnknownInstruction
		}

		/// <remarks>
		/// A user expression's arguments are emitted by a clone of the emitter, and the clone has to carry the emitter's
		/// settings: a device definition that turns quoting off would otherwise get quoted identifiers inside every
		/// translated operator. This is the one behaviour in the file with a real failure mode behind it.
		///
		/// The clone's other setting, UseStatementTerminator, is not observable this way - a clone only ever emits
		/// expressions, and an expression carries no terminator - so it is pinned by the batch cases instead.
		/// </remarks>
		[TestCase(true, "coalesce(\"Name\", 'x')", TestName = "UserExpression_ArgumentsAreQuotedWhenTheEmitterQuotes")]
		[TestCase(false, "coalesce(Name, 'x')", TestName = "UserExpression_ArgumentsAreBareWhenTheEmitterDoesNotQuote")]
		public void UserExpression_ArgumentsAreEmittedWithTheEmittersOwnQuoting(bool useQuotedIdentifiers, string expected)
		{
			var expression = new UserExpression("coalesce({0}, {1})", new Expression[] { Field("Name"), new ValueExpression("x") });

			AssertEmits(new SQLTextEmitter { UseQuotedIdentifiers = useQuotedIdentifiers }, expression, expected);
		}

		/// <remarks>
		/// The text of a case expression comes from the shared base emitter rather than from this one, so it buys no
		/// coverage here. It is in because "case" is one of the forms a device can push down and nothing else pins it.
		/// </remarks>
		[Test]
		public void CaseExpression_WithASelectorOneWhenAndAnElse()
		{
			var expression = new CaseExpression
			(
				Field("Status"),
				new[] { new CaseItemExpression(new ValueExpression(1), new ValueExpression("open")) },
				new CaseElseExpression(new ValueExpression("other"))
			);

			AssertEmits(expression, "case \"Status\" when 1 then 'open' else 'other' end");
		}

		#endregion

		#region Quoting, stated once at this layer

		// Both quoting cases are device settings that a device definition written for an earlier release carries, which is
		// why they are pinned at this layer rather than left to the dialects.

		[Test]
		public void Identifiers_AreDelimitedWithDoubleQuotes_AndStarIsNot()
		{
			AssertEmits(new QualifiedFieldExpression("*", "T1"), "\"T1\".*");
		}

		[Test]
		public void Identifiers_AreBare_WhenQuotingIsOff()
		{
			AssertEmits
			(
				new SQLTextEmitter { UseQuotedIdentifiers = false },
				Delete("Employee", WhereIdIsSeven()),
				"delete from Employee",
				"\twhere (ID = 7);"
			);
		}

		/// <remarks>
		/// A device golden pins this too, through the SQL Server dialect; it is worth one line at the base layer because
		/// this is where the rule lives.
		/// </remarks>
		[Test]
		public void StringLiteral_DoublesAnApostrophe()
		{
			AssertEmits(new ValueExpression("O'Brien"), "'O''Brien'");
		}

		#endregion

		#region Keywords

		/// <remarks>
		/// Nothing in the repository calls this method; it is public on a type a custom device extension can reach, and
		/// its backing array is built by reflection over this class's own string constants in a static initializer, so
		/// this is the only thing that would notice if it broke. The comparison is not case-folded and the list is lower
		/// case, which is the half of the behaviour a caller is most likely to get wrong.
		/// </remarks>
		[Test]
		public void Keywords_AreMatchedExactlyAndInLowerCase()
		{
			Assert.That(Keywords.Contains("select"), Is.True, "The reflected list must hold the keyword constants of this class.");
			Assert.That(Keywords.Contains("Select"), Is.False, "The list is lower case and the comparison is not case-folded.");
			Assert.That(Keywords.Contains("Employee"), Is.False, "A name that is not a keyword must not match.");
		}

		#endregion
	}
}
