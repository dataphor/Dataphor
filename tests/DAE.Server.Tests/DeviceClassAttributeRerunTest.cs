/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;

using NUnit.Framework;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// What running the same class-definition statement a second time applies. A statement that creates one of an object's class
	/// attributes used to put its own attribute - the object holding the name and the text of the value - straight into the live
	/// class definition, so a later statement that altered that setting wrote the new value into the first statement as well, and
	/// the next run of the first statement applied the altered value instead of the one it is written with.
	/// </summary>
	/// <remarks>
	/// Nothing here opens a transaction: every statement commits, and what is under test is only what the statement still carries
	/// afterwards. Three cases, over the three ways one statement runs more than once: the engine's cache of compiled plans, a plan
	/// the caller prepared and holds, and a loop inside one script, which is a single compiled program executing one node twice.
	/// Two of the three still reproduce the attribute-sharing defect; the first no longer does, and each case says what it covers.
	/// Every case runs over an operator, because each needs to drop the attribute to put the definition back to the state the
	/// second run is to meet, and a drop is refused on an object with a live instance (DeviceClassAttributeDropTest). The defect
	/// is in the class definition the catalog holds rather than in any instance, so an operator - whose class is instantiated
	/// afresh on every compilation, leaving nothing live - shows it as well as a device did; there is no live property to read
	/// back, so each case reads the attribute out of the create statement the catalog emits for the operator.
	/// </remarks>
	[TestFixture]
	public class DeviceClassAttributeRerunTest : DeviceClassAttributeFixture
	{
		/// <summary>The statement text that creates the attribute, run twice; the engine recompiles it for the second run.</summary>
		// NOTE: this case no longer reaches a cached plan, and it is no longer a reproduction of the attribute-sharing defect. It
		// reached one only because neither the alter nor the drop of the object advanced the plan cache's timestamp;
		// bug-recreated-device-comes-back-as-the-one-that-was-dropped added that bump to alter device and drop device, and alter
		// operator and drop operator have always carried it, so the second run recompiles from the text. What it covers is what a
		// client (and the Dataphor IDE) sees when it runs one statement twice through the plan cache's path, and it fails if the
		// recompilation and the clone ever go at once. The clone's own reproduction is
		// TestOneProgramRunningTheSameAlterTwiceAppliesItsOwnValue below.
		[Test]
		public void TestStatementRunAgainFromThePlanCacheAppliesItsOwnValue()
		{
			Process.Execute("create operator CachedPlanOp() : Guid class \"System.NewGuidNode\";", null);

			string createAttribute = "alter operator CachedPlanOp() alter class { create \"Nonesuch\" = \"100\" };";
			Process.Execute(createAttribute, null);
			Process.Execute("alter operator CachedPlanOp() alter class { alter \"Nonesuch\" = \"200\" };", null);
			Process.Execute("alter operator CachedPlanOp() alter class { drop \"Nonesuch\" };", null);
			Process.Execute(createAttribute, null);

			Assert.That(OperatorScript("CachedPlanOp()"), Does.Contain("\"Nonesuch\" = \"100\""));
		}

		/// <summary>A plan the caller prepared and executes twice, which reaches the same statement without the plan cache.</summary>
		// NOTE: this case still reproduces the attribute-sharing defect, which bug-prepared-create-statement-executes-twice
		// expected it to stop doing. That ticket made a plan whose statement changes the catalog compile afresh before each
		// execution after the first, and an alter operator plan is one - but the recompilation compiles the *parsed statement* the
		// plan holds, and this defect is the alteration writing its new value into that very statement, so the second compilation
		// reads 200 out of it and applies 200. Measured both ways on 2026-12-17: red with the clone at
		// AlterNode.AlterClassDefinition reverted (the operator scripts out with "Nonesuch" = "200"), green with it in place. The loop case below is the reproduction that does not
		// depend on where a recompilation reads its statement from.
		[Test]
		public void TestPreparedPlanExecutedAgainAppliesItsOwnValue()
		{
			Process.Execute("create operator PreparedPlanOp() : Guid class \"System.NewGuidNode\";", null);

			IServerStatementPlan plan = Process.PrepareStatement("alter operator PreparedPlanOp() alter class { create \"Nonesuch\" = \"100\" };", null);
			try
			{
				plan.Execute(null);
				Process.Execute("alter operator PreparedPlanOp() alter class { alter \"Nonesuch\" = \"200\" };", null);
				Process.Execute("alter operator PreparedPlanOp() alter class { drop \"Nonesuch\" };", null);
				plan.Execute(null);
			}
			finally
			{
				Process.UnprepareStatement(plan);
			}

			Assert.That(OperatorScript("PreparedPlanOp()"), Does.Contain("\"Nonesuch\" = \"100\""));
		}

		/// <summary>The attribute-sharing reproduction, at the layer that still shows it: one compiled program, one node, two executions.</summary>
		/// <remarks>
		/// A loop body is compiled once and its nodes run once per iteration, so neither of the two mechanisms that neutralized the
		/// cases above can reach this one - there is no second preparation to recompile and no cached plan to evict. The first
		/// iteration creates the attribute as 100, alters it to 200 and drops it again; without the clone in
		/// AlterNode.AlterClassDefinition that alteration writes 200 into the create statement's own attribute, and the second
		/// iteration's run of that same node applies 200. The operator is created by a statement of its own because a block is
		/// compiled before any of it runs, so an alter cannot name an object a create earlier in the same block makes. Measured
		/// both ways on 2026-12-17: red with the clone reverted (the operator scripts out with "Nonesuch" = "200"), green with it
		/// in place.
		/// </remarks>
		[Test]
		public void TestOneProgramRunningTheSameAlterTwiceAppliesItsOwnValue()
		{
			Process.Execute("create operator LoopOp() : Guid class \"System.NewGuidNode\";", null);
			Process.Execute
			(
				@"
					begin
						var LIteration := 0;
						while LIteration < 2 do
						begin
							alter operator LoopOp() alter class { create ""Nonesuch"" = ""100"" };
							if LIteration = 0 then
							begin
								alter operator LoopOp() alter class { alter ""Nonesuch"" = ""200"" };
								alter operator LoopOp() alter class { drop ""Nonesuch"" };
							end;
							LIteration := LIteration + 1;
						end;
					end;
				",
				null
			);

			Assert.That(OperatorScript("LoopOp()"), Does.Contain("\"Nonesuch\" = \"100\""));
		}
	}
}
