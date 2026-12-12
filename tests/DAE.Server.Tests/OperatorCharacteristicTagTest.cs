/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// A "DAE.Is..." tag on an operator declaration is a switch, not documentation: the compiler reads it off the operator's
	/// metadata straight after compiling the operator and overrides the characteristic it had computed. So the contract is
	/// that every characteristic an operator <em>declares</em> is the one its <see cref="Schema.Operator"/> ends up
	/// carrying, and this fixture holds a running catalog to it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// That contract is what a misspelled tag name breaks, and breaks silently: the engine keeps a tag whose name it does
	/// not recognise and never looks at it - right for an application's own tags - so a declaration reading
	/// DAE.Functional = "False" left its operator functional and nothing said so. Six declarations were in that state until
	/// debt-misspelled-metadata-tags-are-silently-ignored corrected them, and not one of them had ever been applied: five
	/// were already declared through an unread name in the 2008 open-source import at 361ebd83 - the three list operators
	/// through DAE.IsLocallyFunctional, which became the misspelling DAE.Functional during 3.x - and System.EvaluateOn was
	/// added during 3.x with its typo from the start.
	/// </para>
	/// <para>
	/// The two cases here are different claims, and only the second one failed before that correction.
	/// <see cref="EveryDeclaredCharacteristicIsApplied"/> is the general contract and could not have caught this defect at
	/// all: a tag whose name is misspelled declares nothing under the name the engine reads, so the operator looked to that
	/// walk like one declaring no characteristic. It is worth its keep for the next defect rather than this one - a reader
	/// deleted, a reader wired up and doing nothing, a characteristic the compiler computes and then forgets to override -
	/// and it covers every operator and all six characteristics rather than the six declarations this ticket corrected.
	/// <see cref="TheOnceMisspelledDeclarationsAreAppliedNow"/> is this defect's reproduction, which has to name the six:
	/// what is wrong with a tag nothing reads is invisible to any general walk until someone says what the declaration was
	/// meant to mean.
	/// </para>
	/// <para>
	/// <see cref="MetadataTagNameTest"/> is the third guard and the one that found these, coming at the same thing from the
	/// source side: it fails on a "DAE." tag name in this project's own D4 that no engine reader recognises. It cannot see
	/// a tag correctly named and never applied, and neither case here can see a tag deleted outright, which is why all
	/// three are kept.
	/// </para>
	/// <para>
	/// One legitimate disagreement is possible in the first case and does not arise today. The compiler turns two
	/// characteristics off after reading the tags: a non-repeatable operator cannot be deterministic, and a
	/// non-deterministic one cannot be literal (Compiler.cs, straight after the six tag reads). An operator declaring
	/// DAE.IsLiteral = "True" beside DAE.IsDeterministic = "False" would therefore disagree with its own declaration by
	/// design. Nothing in this project's D4 declares either of those two positively - measured 2026-12-12, the only
	/// positive characteristic claims in the tree are DAE.IsFunctional and DAE.IsNilable - so a failure is a defect rather
	/// than that case. If such a declaration ever lands, this is where it will surface, and the fix is to exempt that pair
	/// with the reason, not to stop asking.
	/// </para>
	/// </remarks>
	// SimpleDevice because one of the six corrected declarations is on its LoadTable operator; the System set needs no
	// library, being a function of the engine, which is what ReferenceSignatureGoldenTest relies on too. SimpleDevice
	// requires only System and needs no database server, so registering it costs one library copy.
	[TestFixture]
	public class OperatorCharacteristicTagTest : InProcessTestFixture
	{
		protected override string[] Libraries => ["SimpleDevice"];

		protected override string[] LibrariesToRegister => ["SimpleDevice"];

		/// <summary>The six characteristics a declaration can switch, each beside the property the compiler assigns it to.</summary>
		private static readonly (string TagName, Func<Schema.Operator, bool> Read)[] Characteristics =
		[
			("DAE.IsLiteral", operatorValue => operatorValue.IsLiteral),
			("DAE.IsFunctional", operatorValue => operatorValue.IsFunctional),
			("DAE.IsDeterministic", operatorValue => operatorValue.IsDeterministic),
			("DAE.IsRepeatable", operatorValue => operatorValue.IsRepeatable),
			("DAE.IsNilable", operatorValue => operatorValue.IsNilable),
			("DAE.IsRemotable", operatorValue => operatorValue.IsRemotable)
		];

		/// <summary>
		/// A floor under the number of declarations compared, so that a pass cannot mean the walk found nothing. Measured
		/// 2026-12-12: 750 declared characteristics over the 1,095 operators of this fixture's catalog. Round and well below
		/// that, because the figure moves whenever an operator is added and this assertion is about vacuity.
		/// </summary>
		private const int DeclarationFloor = 400;

		/// <summary>
		/// The declarations the engine ignored for twenty years because their tag name was misspelled, by the operator's
		/// display name - which carries the signature, because in both families the overload that was wrong sits beside
		/// ones that were right.
		/// </summary>
		private static readonly (string DisplayName, string TagName)[] OnceMisspelled =
		[
			// "DAE.Functional" for "DAE.IsFunctional", on three of the five list mutators.
			("System.Insert(var list, System.Generic, System.Integer)", "DAE.IsFunctional"),
			("System.Remove(var list, System.Generic)", "DAE.IsFunctional"),
			("System.RemoveAt(var list, System.Integer)", "DAE.IsFunctional"),
			// "DAE.IsRemotabe" for "DAE.IsRemotable", on one overload of each of the two dynamic-evaluation families.
			("System.Evaluate(System.Integer, System.String)", "DAE.IsRemotable"),
			("System.EvaluateOn(System.Name, System.String)", "DAE.IsRemotable"),
			// "DAE.IsFuntional" for "DAE.IsFunctional", on SimpleDevice's table loader.
			("SimpleDevice.LoadTable(System.Name, System.Name)", "DAE.IsFunctional")
		];

		/// <summary>Every operator in this fixture's catalog, by display name; the catalog is read once per case.</summary>
		private Dictionary<string, Schema.Operator> Operators()
		{
			Schema.Catalog catalog = ((ServerProcess)Process).Catalog;
			Dictionary<string, Schema.Operator> result = new Dictionary<string, Schema.Operator>(StringComparer.Ordinal);
			// The catalog is the server's, shared by every session; ConcurrentDDLTest reads it under the same lock.
			lock (catalog)
			{
				for (int index = 0; index < catalog.Count; index++)
					if (catalog[index] is Schema.Operator operatorValue)
						result[operatorValue.DisplayName] = operatorValue;
			}
			return result;
		}

		/// <summary>What the operator declares for one characteristic, or null where it declares nothing.</summary>
		/// <remarks>
		/// Convert.ToBoolean is what the compiler reads the tag with, so it is what reads it here: a value it cannot read
		/// is a declaration the engine would have thrown on rather than one this fixture may interpret, and "false" and
		/// "False" are both truth values because that is how the compiler sees them.
		/// </remarks>
		private static bool? Declared(Schema.Operator operatorValue, string tagName, List<string> malformed)
		{
			string value = MetaData.GetTag(operatorValue.MetaData, tagName, null);
			if (value == null)
				return null;
			try
			{
				return Convert.ToBoolean(value);
			}
			catch (FormatException exception)
			{
				malformed.Add(String.Format("{0} declares {1} = \"{2}\", which is not a truth value: {3}", operatorValue.DisplayName, tagName, value, exception.Message));
				return null;
			}
		}

		/// <summary>
		/// Every characteristic every operator in the catalog declares, held against what the operator carries. One case
		/// over the whole catalog rather than one per operator: the catalog is one object graph read in a few
		/// milliseconds, and a disagreement is only legible beside the others - several of one kind is a misspelled or
		/// unread tag name, one of a kind is something else.
		/// </summary>
		[Test]
		public void EveryDeclaredCharacteristicIsApplied()
		{
			List<string> disagreements = new List<string>();
			List<string> malformed = new List<string>();
			int declarations = 0;
			Dictionary<string, Schema.Operator> operators = Operators();
			foreach (Schema.Operator operatorValue in operators.Values)
				foreach ((string TagName, Func<Schema.Operator, bool> Read) characteristic in Characteristics)
				{
					bool? declared = Declared(operatorValue, characteristic.TagName, malformed);
					if (declared == null)
						continue;
					declarations++;
					// NOTE: a declared True that the compiler's own forcing rules then turn off would fail here by design;
					// nothing in the tree declares the two affected characteristics positively today. The remarks above say
					// what to do if one ever does.
					bool applied = characteristic.Read(operatorValue);
					if (applied != declared.Value)
						disagreements.Add(String.Format("{0} declares {1} = \"{2}\" and the catalog carries {3}", operatorValue.DisplayName, characteristic.TagName, declared.Value, applied));
				}

			TestContext.WriteLine("{0} operators, {1} declared characteristics.", operators.Count, declarations);

			Assert.Multiple(() =>
			{
				Assert.That
				(
					disagreements.OrderBy(line => line, StringComparer.Ordinal),
					Is.Empty,
					"These operators declare a characteristic the engine did not apply. Each line is the operator, what it declares, and what the catalog carries:"
				);

				Assert.That(malformed.OrderBy(line => line, StringComparer.Ordinal), Is.Empty, "These declarations do not name a truth value, which the compiler reads with Convert.ToBoolean:");

				Assert.That(declarations, Is.GreaterThan(DeclarationFloor), "Too few declared characteristics were found for this pass to mean anything: the walk is reading the wrong objects, or the tags have gone.");
			});
		}

		/// <summary>
		/// The reproduction of debt-misspelled-metadata-tags-are-silently-ignored: each of the six declarations whose tag
		/// name was misspelled is applied now. It fails on all six before that correction - every one of them declared its
		/// characteristic False and the engine carried True - and it is what still fails if one of the six tags is deleted
		/// rather than misspelled again, which no general walk and no source-side name check can see.
		/// </summary>
		[Test]
		public void TheOnceMisspelledDeclarationsAreAppliedNow()
		{
			Dictionary<string, Schema.Operator> operators = Operators();
			List<string> malformed = new List<string>();
			List<string> missing = new List<string>();
			List<string> notDeclared = new List<string>();
			List<string> notApplied = new List<string>();
			foreach ((string DisplayName, string TagName) expected in OnceMisspelled)
			{
				Schema.Operator operatorValue;
				if (!operators.TryGetValue(expected.DisplayName, out operatorValue))
				{
					missing.Add(expected.DisplayName);
					continue;
				}
				bool? declared = Declared(operatorValue, expected.TagName, malformed);
				if (declared == null)
					notDeclared.Add(String.Format("{0} declares no {1}", expected.DisplayName, expected.TagName));
				else if (declared.Value)
					notDeclared.Add(String.Format("{0} declares {1} = \"True\", where every one of these six declares it False", expected.DisplayName, expected.TagName));
				else
				{
					bool applied = Characteristics.Single(characteristic => characteristic.TagName == expected.TagName).Read(operatorValue);
					if (applied)
						notApplied.Add(String.Format("{0} declares {1} = \"False\" and the catalog carries True", expected.DisplayName, expected.TagName));
				}
			}

			Assert.Multiple(() =>
			{
				// Without this the case would pass vacuously on a renamed overload - the signature is part of the key here,
				// because the overload that was wrong sits beside ones that were always right.
				Assert.That(missing, Is.Empty, "No operator in this fixture's catalog has these display names, so nothing was checked for them. A signature changed, or SimpleDevice is no longer registered:");

				Assert.That(notDeclared, Is.Empty, String.Format("These declarations have gone or been weakened. Each was a misspelled tag corrected by debt-misspelled-metadata-tags-are-silently-ignored; restore it, or - if the characteristic is now meant to be the engine's computed one - delete the entry from {0} and say why in the same commit:", nameof(OnceMisspelled)));

				Assert.That(notApplied, Is.Empty, "These operators declare a characteristic the engine did not apply, which is this defect itself: the tag name is misspelled again, or the compiler has stopped reading it:");

				Assert.That(malformed, Is.Empty, "These declarations do not name a truth value, which the compiler reads with Convert.ToBoolean:");
			});
		}
	}
}
