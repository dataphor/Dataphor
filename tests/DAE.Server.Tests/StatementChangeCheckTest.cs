/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Reflection;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The engine's statement-change check itself: that it sees an edit made to a statement, and that each of the three writes it
	/// exempts is exempted narrowly rather than blinding it to the statement around them.
	/// </summary>
	/// <remarks>
	/// <para>
	/// These cases drive the check's comparison, not its recording. The comparison is what the exemptions live in, and driving
	/// it directly costs none of the process-wide state the recording keeps - which matters because StatementChangeCheckSetUp
	/// turns the check on for the whole run and fails the run from that state, so a case that recorded a deliberate difference
	/// would fail the run rather than itself.
	/// </para>
	/// <para>
	/// Most cases compare two parsed statements rather than mutating one, which asks exactly the question the check asks: the
	/// check compares one statement printed at two times, and the printing of the "before" statement is the printing of
	/// whatever it said then. One case does mutate in place, so that the live edit the engine actually makes is covered too.
	/// </para>
	/// <para>
	/// Reflection reaches the comparison because it is internal to the engine assembly and the repository has no
	/// InternalsVisibleTo convention to use instead - the precedent MSSQLBinaryParameterTest, CompiledScalarExpressionTest and
	/// ClientFileNamesTest all cite. The check's own switch and failure list are public, because the test assembly turns the
	/// switch on from outside the engine.
	/// </para>
	/// </remarks>
	// Not [Parallelizable]: nothing here starts a server, but the cases read the engine's own statics through reflection and
	// the fixture is cheap enough that running it alone buys nothing.
	[TestFixture]
	public class StatementChangeCheckTest
	{
		// A create statement carrying both the tag the check exempts and an ordinary one, with the exempt tag first so that
		// removing it leaves the other tag where it was.
		private const string CreateWithObjectID =
			"create table TheTable { ID : Integer, key { ID } } tags { DAE.ObjectID = \"17\", Frontend.Title = \"Own\" };";
		private const string CreateWithoutObjectID =
			"create table TheTable { ID : Integer, key { ID } } tags { Frontend.Title = \"Own\" };";
		private const string CreateWithoutTitle =
			"create table TheTable { ID : Integer, key { ID } } tags { DAE.ObjectID = \"17\" };";

		[Test]
		public void AStatementNothingTouchedDoesNotFire()
		{
			Statement statement = Parse(CreateWithoutObjectID);
			Assert.That(ComparedTextOf(statement), Is.EqualTo(ComparedTextOf(statement)));
		}

		/// <summary>An edit made to the statement in place - which is what every defect this check guards against does - is seen.</summary>
		[Test]
		public void AStatementEditedInPlaceFires()
		{
			CreateTableStatement statement = (CreateTableStatement)Parse(CreateWithoutObjectID);
			string before = ComparedTextOf(statement);

			statement.MetaData.Tags.AddOrUpdate("Frontend.Title", "Altered");

			Assert.That(ComparedTextOf(statement), Is.Not.EqualTo(before), "the check did not see the tag value change under it.");
		}

		/// <summary>
		/// The first exemption: Plan.GetObjectID takes the DAE.ObjectID tag out of a create statement's metadata as it reads it,
		/// which is how a catalog rebuild gives an object the identifier it had.
		/// </summary>
		[Test]
		public void TheObjectIDTagRemovedDoesNotFire()
		{
			Assert.That(ComparedTextOf(Parse(CreateWithoutObjectID)), Is.EqualTo(ComparedTextOf(Parse(CreateWithObjectID))));
		}

		/// <summary>And that exemption is for that one tag: any other tag going missing is a difference.</summary>
		[Test]
		public void ADifferentTagRemovedFires()
		{
			Assert.That(ComparedTextOf(Parse(CreateWithoutTitle)), Is.Not.EqualTo(ComparedTextOf(Parse(CreateWithObjectID))));
		}

		/// <summary>
		/// The second exemption: Compiler.CompileIndexerExpression resolves a table indexer in place, writing the resolved key in
		/// as a "by" clause and the resolved table in as the target.
		/// </summary>
		[Test]
		public void AResolvedTableIndexerDoesNotFire()
		{
			string asWritten = ComparedTextOf(Parse("TheTable[1].Data;"));
			Assert.That(ComparedTextOf(Parse("TheTable[1 by { ID }].Data;")), Is.EqualTo(asWritten), "a resolved by clause fired.");
			Assert.That(ComparedTextOf(Parse(".General.TheTable[1 by { ID }].Data;")), Is.EqualTo(asWritten), "a resolved target fired.");
		}

		/// <summary>
		/// And that exemption reaches no further than the indexer's own target, terms and clause: the statement around it is still
		/// compared, and so is the number of terms. The remarks on StatementChangeCheck.Scrub say what the exemption does cover.
		/// </summary>
		[Test]
		public void AChangeAroundATableIndexerFires()
		{
			string asWritten = ComparedTextOf(Parse("TheTable[1].Data;"));
			Assert.That(ComparedTextOf(Parse("TheTable[1].Other;")), Is.Not.EqualTo(asWritten), "the column read off the indexed row changed.");
			Assert.That(ComparedTextOf(Parse("TheTable[1, 2].Data;")), Is.Not.EqualTo(asWritten), "the indexer gained a term.");
		}

		/// <summary>
		/// The third exemption: AdornNode replaces the target table name of a reference an adorn clause creates with the rooted
		/// name of the object it resolved, so that a later compilation does not depend on the session's current library.
		/// </summary>
		[Test]
		public void AResolvedReferenceTargetDoesNotFire()
		{
			Assert.That(
				ComparedTextOf(Parse(AdornedView(".General.TheTarget", "ID"))),
				Is.EqualTo(ComparedTextOf(Parse(AdornedView("TheTarget", "ID")))));
		}

		/// <summary>And that exemption is for the target name alone: the rest of the reference definition is still compared.</summary>
		[Test]
		public void AChangeBesideAResolvedReferenceTargetFires()
		{
			Assert.That(
				ComparedTextOf(Parse(AdornedView("TheTarget", "Other"))),
				Is.Not.EqualTo(ComparedTextOf(Parse(AdornedView("TheTarget", "ID")))),
				"the key column the reference targets changed.");
		}

		private static string AdornedView(string targetName, string targetColumnName)
		{
			return String.Format(
				"create view TheView TheSource adorn {{ reference TheReference {{ TID }} references {0} {{ {1} }} }};",
				targetName, targetColumnName);
		}

		private static Statement Parse(string script)
		{
			ParserMessages messages = new ParserMessages();
			Statement statement = new Parser().ParseScript(script, messages);
			Assert.That(messages.Count, Is.EqualTo(0), String.Format("the case's own D4 does not parse: {0}", messages.Count > 0 ? messages[0].Message : String.Empty));
			// ParseScript wraps the script in a statement list; these cases are each one statement, and the statements the engine
			// hands the check are the individual ones.
			return ((Block)statement).Statements[0];
		}

		/// <summary>What the check would compare the given statement by: printed, re-read, scrubbed of the three deliberate writes, printed again.</summary>
		private static string ComparedTextOf(Statement statement)
		{
			Type check = typeof(StatementChangeCheck);
			MethodInfo take = check.GetMethod("Take", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(take, Is.Not.Null, "StatementChangeCheck.Take is gone or has been renamed, so these cases are comparing nothing.");

			object snapshot = take.Invoke(null, new object[] { statement });
			Assert.That(snapshot, Is.Not.Null, "the check could not round-trip this case's statement, so the case proves nothing.");

			PropertyInfo comparedText = snapshot.GetType().GetProperty("ComparedText");
			Assert.That(comparedText, Is.Not.Null, "StatementSnapshot.ComparedText is gone or has been renamed.");
			return (string)comparedText.GetValue(snapshot);
		}
	}
}
