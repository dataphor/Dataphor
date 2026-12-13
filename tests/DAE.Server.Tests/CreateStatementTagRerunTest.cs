/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Linq;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What running the same create statement a second time applies to the tags it is written with. A D4 object can carry tags -
	/// named string settings given by the statement that creates it - and eleven of the compiler's create statements used to hand
	/// the object they built the statement's own tag collection rather than a copy. Altering a tag afterwards edits the live
	/// object's collection in place, so the edit landed in the create statement as well and the next run of that statement created
	/// the object with the altered value instead of the one the statement is written with.
	/// </summary>
	/// <remarks>
	/// The statement has to be run through a plan the caller prepares and executes twice, not through a loop or through the same
	/// text executed twice. A create node executed again inside one program re-registers the catalog object the compiler already
	/// built, so a loop would report the altered value whether or not the statement was edited; and the same text executed twice
	/// no longer reaches a cached plan, because a drop evicts it and the second run recompiles from the text
	/// (SchemaCacheInvalidationTest.DropRoleInvalidatesCachedPlans is that route, and it is green either way). A prepared plan
	/// whose statement changes the catalog recompiles before each execution after the first, and it recompiles the *parsed
	/// statement* the plan holds - which is the tree the alteration wrote into. DeviceClassAttributeRerunTest makes the same
	/// three-way distinction for the class-definition half of this defect.
	/// </remarks>
	[TestFixture]
	public class CreateStatementTagRerunTest : DeviceClassAttributeFixture
	{
		[Test]
		public void TestPreparedCreateStatementExecutedAgainAppliesItsOwnTags()
		{
			IServerStatementPlan plan =
				Process.PrepareStatement("create table TagRerunTable { ID : Integer, key { ID } } tags { Frontend.Title = \"Own\" };", null);
			try
			{
				plan.Execute(null);
				Process.Execute("alter table TagRerunTable alter tags { alter Frontend.Title = \"Altered\" };", null);
				Process.Execute("drop table TagRerunTable;", null);
				plan.Execute(null);
			}
			finally
			{
				Process.UnprepareStatement(plan);
			}

			// Both the live object and the emitted create statement: the first is what the running engine holds, the second is what
			// a catalog rebuild would replay.
			Assert.That(
				CatalogObject<Schema.BaseTableVar>("TagRerunTable").GetMetaDataTag("Frontend.Title").Value,
				Is.EqualTo("Own"),
				"the second execution created the table with the tag the alteration wrote into the statement");
			Assert.That(Script("TagRerunTable"), Does.Contain("Frontend.Title = \"Own\""));
		}

		/// <summary>
		/// The tags on a table's key, which a key definition inside the create statement gives rather than the statement's own
		/// tags clause. The same defect one level down: CompileKeyDefinition handed the key the key definition's own collection.
		/// </summary>
		[Test]
		public void TestPreparedCreateStatementExecutedAgainAppliesItsOwnKeyTags()
		{
			IServerStatementPlan plan =
				Process.PrepareStatement("create table KeyTagRerunTable { ID : Integer, key { ID } tags { Frontend.Title = \"Own\" } };", null);
			try
			{
				plan.Execute(null);
				Process.Execute("alter table KeyTagRerunTable { alter key { ID } alter tags { alter Frontend.Title = \"Altered\" } };", null);
				Process.Execute("drop table KeyTagRerunTable;", null);
				plan.Execute(null);
			}
			finally
			{
				Process.UnprepareStatement(plan);
			}

			Assert.That(
				KeyOn("KeyTagRerunTable", "ID").GetMetaDataTag("Frontend.Title").Value,
				Is.EqualTo("Own"),
				"the second execution created the key with the tag the alteration wrote into the statement");
			Assert.That(Script("KeyTagRerunTable"), Does.Contain("Frontend.Title = \"Own\""));
		}

		/// <summary>
		/// The tags on a table's sort order, from CompileOrderColumnDefinitions, which has the same defect as the key definition
		/// above.
		/// </summary>
		[Test]
		public void TestPreparedCreateStatementExecutedAgainAppliesItsOwnOrderTags()
		{
			IServerStatementPlan plan =
				Process.PrepareStatement("create table OrderTagRerunTable { ID : Integer, key { ID }, order { ID } tags { Frontend.Title = \"Own\" } };", null);
			try
			{
				plan.Execute(null);
				Process.Execute("alter table OrderTagRerunTable { alter order { ID } alter tags { alter Frontend.Title = \"Altered\" } };", null);
				Process.Execute("drop table OrderTagRerunTable;", null);
				plan.Execute(null);
			}
			finally
			{
				Process.UnprepareStatement(plan);
			}

			Assert.That(
				OrderOn("OrderTagRerunTable", "ID").GetMetaDataTag("Frontend.Title").Value,
				Is.EqualTo("Own"),
				"the second execution created the order with the tag the alteration wrote into the statement");
			Assert.That(Script("OrderTagRerunTable"), Does.Contain("Frontend.Title = \"Own\""));
		}

		/// <summary>
		/// An adorn clause that creates a reference with tags and then alters that same reference's tags, which is the one arm of
		/// this defect that made the second execution <b>fail outright</b> rather than quietly build the wrong thing - so it is
		/// not a duplicate of the two arms above. Both halves happen inside one compile, so the create handed the reference the
		/// clause's own collection and the alter's drop then removed the tag from the statement; the next compile of that
		/// statement built a reference with no such tag and the drop had nothing to find.
		/// </summary>
		[Test]
		public void TestPreparedAdornCreatingAndAlteringAReferenceExecutesAgain()
		{
			Process.Execute("create table AdornTarget { ID : Integer, key { ID } };", null);
			Process.Execute("create table AdornSource { ID : Integer, TID : Integer, key { ID } };", null);

			IServerStatementPlan plan =
				Process.PrepareStatement("create view AdornProbeView AdornSource adorn { reference APRef { TID } references AdornTarget { ID } tags { Frontend.Title = \"Own\", Frontend.Priority = \"1\" }, alter reference APRef alter tags { drop Frontend.Title } };", null);
			try
			{
				plan.Execute(null);
				Process.Execute("drop view AdornProbeView;", null);
				plan.Execute(null);
			}
			finally
			{
				Process.UnprepareStatement(plan);
			}

			// What the clause asks for, either time: the reference keeps the tag the drop left alone and has lost the dropped one.
			Schema.ReferenceBase reference = CatalogObject<Schema.DerivedTableVar>("AdornProbeView").References["APRef"];
			Assert.That(reference.GetMetaDataTag("Frontend.Priority").Value, Is.EqualTo("1"));
			Assert.That(reference.GetMetaDataTag("Frontend.Title"), Is.EqualTo(Language.D4.Tag.None));
		}

		/// <summary>
		/// The one behaviour this fix changes rather than restores: a key written with a deprecated tag spelling keeps that
		/// spelling in the statement, so the compiler's deprecation warning is reported on every compile of the statement instead
		/// of only the first. Pinned here because the accepted-tradeoff NOTE above Compiler.GetEnforced weighed and kept exactly
		/// this, and a later pass reading the repeated warning as a defect would "fix" it back into a statement edit.
		/// </summary>
		[Test]
		public void TestPreparedCreateStatementReportsADeprecatedKeyTagOnEachCompile()
		{
			IServerStatementPlan plan =
				Process.PrepareStatement("create table ClusteredKeyRerunTable { ID : Integer, key { ID } tags { Storage.IsClustered = \"true\" } };", null);
			try
			{
				Assert.That(DeprecationWarningCount(plan), Is.EqualTo(1), "the prepare did not report the deprecated tag");
				plan.Execute(null);
				Process.Execute("drop table ClusteredKeyRerunTable;", null);
				plan.Execute(null);
				Assert.That(DeprecationWarningCount(plan), Is.EqualTo(1), "the recompile did not warn, so the statement no longer says Storage.IsClustered");
			}
			finally
			{
				Process.UnprepareStatement(plan);
			}

			// The object the statement builds is unaffected: the compiler still rewrites the tag, on the key's own collection.
			Schema.Key key = KeyOn("ClusteredKeyRerunTable", "ID");
			Assert.That(key.GetMetaDataTag("DAE.IsClustered").Value, Is.EqualTo("true"));
			Assert.That(key.GetMetaDataTag("Storage.IsClustered"), Is.EqualTo(Language.D4.Tag.None));
		}

		/// <summary>
		/// A table rule written with the deprecated Storage.Enforced spelling. The compiler translates that spelling to the current
		/// one, DAE.Enforced, in whichever tag collection it is handed, and for a row constraint it was handed the statement's -
		/// which left the rewrite in the statement and the live constraint with the old spelling and no new one. A transition
		/// constraint, the other kind of table rule, was already handed the constraint's own collection; both are asserted together,
		/// because the fix is to make the one read like the other.
		/// </summary>
		/// <remarks>
		/// Whether the rule is policed is read off the rewritten collection either way, so both kinds policed correctly before and
		/// after; what differs is the tag spelling the live constraint carries and the one the catalog emits in the table's create
		/// script, which is what a catalog rebuild would replay.
		/// </remarks>
		[Test]
		public void TestADeprecatedEnforcedTagOnATableRuleIsRewrittenOnTheRuleItself()
		{
			Process.Execute
			(
				"create table EnforcedTagTable { ID : Integer, key { ID }, "
					+ "constraint RowRule ID > 0 tags { Storage.Enforced = \"false\" }, "
					+ "transition constraint TransitionRule on insert (new.ID > 0) tags { Storage.Enforced = \"false\" } };",
				null
			);

			foreach (string constraintName in new string[] { "RowRule", "TransitionRule" })
			{
				Schema.TableVarConstraint constraint = ConstraintOn("EnforcedTagTable", constraintName);
				Assert.That
				(
					constraint.GetMetaDataTag("DAE.Enforced").Value,
					Is.EqualTo("True"),
					String.Format("{0} did not get the current spelling of the deprecated tag", constraintName)
				);
				Assert.That
				(
					constraint.GetMetaDataTag("Storage.Enforced"),
					Is.EqualTo(Language.D4.Tag.None),
					String.Format("{0} kept the deprecated spelling as well", constraintName)
				);
				Assert.That(constraint.Enforced, Is.True, String.Format("{0} is not policed by the engine", constraintName));
			}

			// The row constraint is the one the table's own create statement carries; a transition constraint is emitted separately.
			string script = Script("EnforcedTagTable");
			Assert.That(script, Does.Contain("DAE.Enforced = \"True\""));
			Assert.That(script, Does.Not.Contain("Storage.Enforced"));
		}

		/// <summary>The named table's key whose columns are exactly the given ones, as the running server's catalog holds it.</summary>
		private Schema.Key KeyOn(string tableName, params string[] columnNames)
		{
			return
				CatalogObject<Schema.BaseTableVar>(tableName).Keys
					.Single(key => key.Columns.Cast<Schema.TableVarColumn>().Select(column => column.Name).SequenceEqual(columnNames));
		}

		/// <summary>
		/// The named table's sort order beginning with the given columns. By leading columns rather than by equality, because a
		/// declared order that is not already unique is completed with the clustering key's columns (Compiler.EnsureOrderUnique).
		/// </summary>
		private Schema.Order OrderOn(string tableName, params string[] leadingColumnNames)
		{
			return
				CatalogObject<Schema.BaseTableVar>(tableName).Orders
					.Single
					(
						order =>
							order.Columns.Select(column => column.Column.Name)
								.Take(leadingColumnNames.Length)
								.SequenceEqual(leadingColumnNames)
					);
		}

		/// <summary>The named table's rule of that name, as the running server's catalog holds it.</summary>
		private Schema.TableVarConstraint ConstraintOn(string tableName, string constraintName)
		{
			return CatalogObject<Schema.BaseTableVar>(tableName).Constraints[constraintName];
		}

		/// <summary>How many deprecated-tag warnings the plan's current compilation reported.</summary>
		private static int DeprecationWarningCount(IServerStatementPlan plan)
		{
			return
				plan.Messages.Count
				(
					message =>
						(message is DataphorException error)
							&& (error.Code == (int)Compiling.CompilerException.Codes.DeprecatedTag)
				);
		}
	}
}
