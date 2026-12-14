/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// The live device fixtures' net under every D4 operator a SQL device answers with a piece of SQL computing 1 or 0:
	/// each of them, asked about a value the database holds as nothing, must answer what the engine answers about the
	/// same absent value.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A SQL condition over a null is neither true nor false, so a translation written as
	/// <c>case when &lt;condition&gt; then 1 else 0 end</c> sends that unknown to the <c>else</c> and answers a definite
	/// true or false where D4 answers nil. bug-a-device-boolean-map-answers-false-over-a-nil-value closed that hole in
	/// twenty-one of these maps by adding an <c>is null</c> test per argument, and nothing held them closed: of the
	/// twenty-four, exactly two were asked about an absent value by any test, and the device-coverage corpus asks none of
	/// them over a nil. Deriving the set mechanically rather than by reading found the three the sibling change missed -
	/// System.Compatible on both devices, and System.ToBoolean(System.String) on the SQL Server device, which did not
	/// answer wrongly but failed the query outright.
	/// </para>
	/// <para>
	/// The set is derived rather than listed, which is the whole value of the case: a reader who adds a map, or edits one,
	/// cannot leave the hole open quietly. Three steps, in <see cref="TruthValuedMaps"/>: read the device's shipped
	/// catalog script out of the repository and format it as the device does, parse it with the product's own parser and
	/// walk it for every operator map carrying a Storage.TranslationString tag, then ask the server for each mapped
	/// operator's own declaration and keep the maps whose operator returns a D4 Boolean. The parser rather than a text
	/// search, because the SQL Server script carries a commented-out System.IString block holding two malformed
	/// truth-valued maps that the lexer drops for free and a regular expression would pick up and then fail on. The
	/// declared result type rather than the shape of the SQL, because System.ToBoolean(System.String) is not written as a
	/// two-armed case at all - it is a nested case whose last arm casts a message to an integer on purpose - so a shape
	/// filter would have found System.Compatible and missed the worse of the two.
	/// </para>
	/// <para>
	/// No expectation is written here, for the reason <see cref="DeviceMapComparison"/> gives at length: the engine is
	/// the oracle at run time, which is what keeps this case from being a second oracle beside the device-coverage corpus
	/// (decision D2). Over an absent value the engine answers nil for every one of these maps, in every operand position,
	/// so both sides answer nil - which is exactly the shape DeviceMapComparison's own remark warns reads as a probe
	/// asking the wrong thing rather than as agreement. <c>Diagnostics.IsSupported</c> is what closes that: it is
	/// independent evidence that the expression really reaches the device, and a probe the device will not take is
	/// reported rather than compared, so a map the device does not actually claim cannot pass against the engine
	/// answering both sides.
	/// </para>
	/// <para>
	/// Only the absent value is asked. What these same operators owe about a <em>present</em> value drags in whether a
	/// comparison pushed into a server answers what the engine answers about letter case, which is the open ruling
	/// tickets/blocked/device-pushdown-comparison-and-order-semantics and must not be decided here by accident. Over nil
	/// there is no such question - no collation makes a null anything - so every probe's absent operand stays absent and
	/// no present-value arm belongs here.
	/// </para>
	/// <para>
	/// Three things make the derivation fail loudly rather than quietly go short, each reported as a line of its own: a
	/// walk that matched no truth-valued map at all, a kept map with an operand this probe has no value for, and a probe
	/// the device does not support. A map the running device lacks - one behind a server-version branch the walk takes
	/// both arms of, say - is caught by the third; a map whose shipped text has drifted from the built assembly's copy
	/// shows as a disagreement. Both want <c>dotnet build Dataphor.slnx</c> before the fixtures, as always.
	/// </para>
	/// </remarks>
	public static class DeviceNilTruthMapProbe
	{
		/// <summary>The tag a device's catalog script carries the SQL for an operator in.</summary>
		private const string TranslationStringTagName = "Storage.TranslationString";

		/// <summary>The declared result type that makes a map one of this probe's.</summary>
		private const string BooleanTypeName = "System.Boolean";

		/// <summary>The table the probe writes, on the device under test.</summary>
		private const string NilTruthTableName = "NilTruthMapTest";

		/// <summary>The column the probe reads each answer out of.</summary>
		private const string AnswerColumnName = "Answer";

		/// <summary>
		/// The operand types the derived maps are written over, each with the two columns the probe's table holds for it -
		/// one carrying a value, one carrying nothing - and the literal that selects the same value for the engine's side.
		/// </summary>
		/// <remarks>
		/// These three cover every truth-valued map either device ships today. A fourth is not passed over: a kept map
		/// whose operand type is not here is reported as a failure of the case rather than skipped, because a probe that
		/// quietly matches less than it should is the one failure mode that makes the whole net vacuous.
		/// </remarks>
		private static readonly (string TypeName, string ValueColumn, string NilColumn, string ValueLiteral)[] OperandTypes =
		[
			("System.String", "S", "SNil", "\"Alphora\""),
			("System.Integer", "I", "INil", "0"),
			("System.VersionNumber", "V", "VNil", "VersionNumber(1)")
		];

		/// <summary>
		/// Writes the table, asks every truth-valued translation string of the device under test about an absent value in
		/// each of its operand positions, and answers the lines on which the device and the engine disagreed - empty when
		/// every one of them answered what the engine answers. The table is dropped on every path.
		/// </summary>
		/// <param name="catalogScriptPath">
		/// The device's shipped catalog script, repository-relative: the probe derives its own list from that text rather
		/// than carrying one.
		/// </param>
		public static List<string> Disagreements(TestServerInstance instance, string libraryName, string deviceName, string catalogScriptPath)
		{
			var disagreements = new List<string>();
			List<OperatorSpecifier> maps = TruthValuedMaps(instance, disagreements, deviceName, catalogScriptPath);

			// Written to the run's output rather than asserted: the two counts are what tell a reader of a green run that
			// the walk is covering the script rather than quietly matching a handful of it, and that every operand
			// position of every map it found was asked.
			int probes = 0;
			foreach (OperatorSpecifier map in maps)
				probes += map.FormalParameterSpecifiers.Count;
			TestContext.Progress.WriteLine
			(
				"{0} maps {1} operator(s) returning {2} through a {3}; {4} probe(s), one per operand position.",
				catalogScriptPath,
				maps.Count,
				BooleanTypeName,
				TranslationStringTagName,
				probes
			);
			if (maps.Count == 0)
			{
				disagreements.Add
				(
					String.Format
					(
						"no operator map in {0} returns {1} through a {2}: the walk is matching nothing, so the case would prove nothing.",
						catalogScriptPath,
						BooleanTypeName,
						TranslationStringTagName
					)
				);
				return disagreements;
			}

			instance.ExecuteScript(TableCreation(libraryName, deviceName));
			try
			{
				foreach (OperatorSpecifier map in maps)
					Probe(instance, disagreements, libraryName, deviceName, map);
				return disagreements;
			}
			finally
			{
				instance.ExecuteScript(String.Format("SetLibrary('{0}');\r\ndrop table {1};\r\n", libraryName, NilTruthTableName));
			}
		}

		/// <summary>
		/// The maps of the device's catalog script whose operator returns a D4 Boolean: walked out of the script's own
		/// text, then held against the server's declaration of each mapped operator.
		/// </summary>
		private static List<OperatorSpecifier> TruthValuedMaps(TestServerInstance instance, List<string> disagreements, string deviceName, string catalogScriptPath)
		{
			// The arguments the device's own RegisterSystemObjectMaps passes, as ParserRoundTripCorpusTest.FormatTemplates
			// records them for these same two scripts: the device name and three Boolean flags. Both arms of the SQL Server
			// script's version test are walked whatever the flag says, so the values matter only to String.Format, which
			// throws if there are fewer of them than the template's highest placeholder.
			// NOTE: that is two readers of the same four arguments now, here and in that fixture's own list, which also
			// covers a third template this probe has no use for. Fine at two, and neither can inherit the other's list
			// without dragging a corpus walk into a device probe; if a third reader of these templates appears, give the
			// assembly one place that says what each device's script is formatted with and drain both into it.
			string text =
				String.Format
				(
					File.ReadAllText(Path.Combine(TestEnvironment.RepositoryDirectory, catalogScriptPath)),
					deviceName,
					"false",
					"false",
					"false"
				);

			var translated = new List<DeviceOperatorMap>();
			CollectTranslatedOperatorMaps(new Parser().ParseScript(text, null), translated);

			var truthValued = new List<OperatorSpecifier>();
			var seen = new HashSet<string>();
			foreach (DeviceOperatorMap map in translated)
			{
				string specifier = Specifier(map.OperatorSpecifier);
				if (specifier == null)
				{
					disagreements.Add
					(
						String.Format
						(
							"the map of {0} has an operand of a kind the probe cannot name, so it cannot ask the server what that operator returns.",
							map.OperatorSpecifier.OperatorName
						)
					);
					continue;
				}

				// The SQL Server script maps System.DayOfWeek(System.DateTime) in both arms of its version test, so one
				// signature can be met twice; the device registers a single map for it either way.
				if (!seen.Add(specifier) || !ReturnsABoolean(instance, disagreements, specifier))
					continue;
				truthValued.Add(map.OperatorSpecifier);
			}
			return truthValued;
		}

		/// <summary>
		/// Adds every operator map carrying a <see cref="TranslationStringTagName"/> tag, walking the three kinds of node
		/// these two scripts are built out of and no others.
		/// </summary>
		/// <remarks>
		/// Both arms of an <c>if</c> are walked, because the version test the SQL Server script wraps some of its maps in
		/// is the server's own and not this probe's to evaluate. A map registered only by an arm the running server is not
		/// is then probed against a server that does not have it, where <c>Diagnostics.IsSupported</c> reports it rather
		/// than the case skipping it quietly.
		/// </remarks>
		private static void CollectTranslatedOperatorMaps(Statement statement, List<DeviceOperatorMap> maps)
		{
			// NOTE: a map inside a compound statement of a kind this walk does not descend into - a loop, a try, a case -
			// would go unprobed and nothing would report it: the "no map matched at all" rule only fires at zero. Neither
			// script has such a statement today (both are one block of alter device statements and version tests). If
			// either grows one, descend into it here rather than leaving the derived set short.
			// Block covers DelimitedBlock, which is what a "begin ... end" of either script parses as.
			if (statement is Block block)
				foreach (Statement child in block.Statements)
					CollectTranslatedOperatorMaps(child, maps);
			else if (statement is IfStatement ifStatement)
			{
				if (ifStatement.TrueStatement != null)
					CollectTranslatedOperatorMaps(ifStatement.TrueStatement, maps);
				if (ifStatement.FalseStatement != null)
					CollectTranslatedOperatorMaps(ifStatement.FalseStatement, maps);
			}
			else if (statement is AlterDeviceStatement alterDevice)
				foreach (DeviceOperatorMap map in alterDevice.CreateDeviceOperatorMaps)
					// The same test SQLDevice.GetDefaultOperatorClassDefinition makes before it reads the tag, so this walk
					// keeps exactly the maps the device answers through a translation string rather than through a class.
					if ((map.MetaData != null) && map.MetaData.Tags.Contains(TranslationStringTagName))
						maps.Add(map);
		}

		/// <summary>
		/// The operator specifier as the catalog's own Script operator takes it - <c>System.IsDigit(System.String,
		/// System.Integer)</c> - or null where an operand is of a kind this probe cannot name.
		/// </summary>
		private static string Specifier(OperatorSpecifier specifier)
		{
			var operands = new string[specifier.FormalParameterSpecifiers.Count];
			for (int index = 0; index < operands.Length; index++)
			{
				operands[index] = TypeName(specifier.FormalParameterSpecifiers[index].TypeSpecifier);
				if (operands[index] == null)
					return null;
			}
			return String.Format("{0}({1})", specifier.OperatorName, String.Join(", ", operands));
		}

		/// <summary>
		/// The D4 text of an operand's type as Script takes it, or null for a kind of type specifier this probe cannot
		/// name - which is reported rather than passed over.
		/// </summary>
		/// <remarks>
		/// Two kinds are enough for both devices' scripts today, and the polymorphic one is not a formality: the
		/// PostgreSQL device maps System.IfNil(generic, generic) through a translation string, and the server answers for
		/// that specifier as readily as for a scalar one - <c>create operator .System.IfNil(const ANilableValue :
		/// generic, const AReplacementValue : generic) : generic</c> - which is what keeps a polymorphic map out of the
		/// kept set on its declared result type rather than on a special case here.
		/// </remarks>
		private static string TypeName(TypeSpecifier typeSpecifier)
		{
			if (typeSpecifier is ScalarTypeSpecifier scalar)
				return scalar.ScalarTypeName;
			return typeSpecifier is GenericTypeSpecifier ? "generic" : null;
		}

		/// <summary>
		/// Whether the operator the given specifier names is declared to return a D4 Boolean, read from the catalog's own
		/// emitted declaration of it rather than from the SQL the device sends.
		/// </summary>
		private static bool ReturnsABoolean(TestServerInstance instance, List<string> disagreements, string specifier)
		{
			string declaration;
			try
			{
				declaration = (string)instance.Evaluate(String.Format("Script('{0}')", specifier));
			}
			catch (Exception exception)
			{
				// Every mapped operator has to exist for the device to have registered the map at all, so a specifier the
				// server will not resolve is a defect rather than a map to pass over.
				disagreements.Add(String.Format("{0}: the server would not say what that operator returns - \"{1}\".", specifier, FrontendFixture.FlattenMessages(exception)));
				return false;
			}

			Statement parsed = new Parser().ParseScript(declaration, null);
			var statements = parsed as Block;
			if (statements != null)
			{
				foreach (Statement statement in statements.Statements)
					if (statement is CreateOperatorStatementBase declared)
						return ReturnTypeName(declared) == BooleanTypeName;
			}
			else if (parsed is CreateOperatorStatementBase single)
				return ReturnTypeName(single) == BooleanTypeName;

			disagreements.Add(String.Format("{0}: the server's own declaration of that operator does not read as a create operator statement - \"{1}\".", specifier, declaration));
			return false;
		}

		/// <summary>The scalar type the declaration returns, or null where it returns nothing or something not scalar.</summary>
		private static string ReturnTypeName(CreateOperatorStatementBase declared)
		{
			return declared.ReturnType is ScalarTypeSpecifier scalar ? scalar.ScalarTypeName : null;
		}

		/// <summary>
		/// Asks one map about an absent value in each of its operand positions - through the device, with the absent
		/// column at that position and the present columns elsewhere, and through the engine, with the same value written
		/// as a literal - and records a line where the two disagree.
		/// </summary>
		/// <remarks>
		/// The present operands come from columns rather than from literals on the device's side: a call over literals
		/// alone is constant and the engine folds it, and then nothing proves the device answered at all.
		/// </remarks>
		private static void Probe(TestServerInstance instance, List<string> disagreements, string libraryName, string deviceName, OperatorSpecifier map)
		{
			string specifier = Specifier(map);
			for (int absent = 0; absent < map.FormalParameterSpecifiers.Count; absent++)
			{
				var columns = new string[map.FormalParameterSpecifiers.Count];
				var literals = new string[columns.Length];
				for (int index = 0; index < columns.Length; index++)
				{
					string typeName = TypeName(map.FormalParameterSpecifiers[index].TypeSpecifier);
					int operandType = IndexOfOperandType(typeName);
					if (operandType < 0)
					{
						disagreements.Add
						(
							String.Format
							(
								"{0}: the probe holds no value of type {1}, so it cannot ask that map about an absent one; add the type to DeviceNilTruthMapProbe.OperandTypes.",
								specifier,
								typeName
							)
						);
						return;
					}
					columns[index] = absent == index ? OperandTypes[operandType].NilColumn : OperandTypes[operandType].ValueColumn;
					literals[index] = absent == index ? String.Format("nil as {0}", typeName) : OperandTypes[operandType].ValueLiteral;
				}

				string throughTheDevice =
					String.Format
					(
						"({0}.{1} add {{ {2}({3}) {4} }})[1 by {{ ID }}].{4}",
						libraryName,
						NilTruthTableName,
						map.OperatorName,
						String.Join(", ", columns),
						AnswerColumnName
					);
				string what = String.Format("{0} with operand {1} absent", specifier, absent + 1);
				if (!IsSupported(instance, disagreements, deviceName, what, throughTheDevice))
					continue;

				DeviceMapComparison.CompareWithTheEngine
				(
					instance,
					disagreements,
					what,
					throughTheDevice,
					String.Format("{0}({1})", map.OperatorName, String.Join(", ", literals)),
					// The engine answers nil for every one of these, in every operand position; that it does is the
					// question, so nil is an answer here rather than a failure.
					allowNil: true
				);
			}
		}

		/// <summary>
		/// Whether the device under test will take the probe's own expression, which is the independent evidence that
		/// makes two nils agreement rather than the engine answering both sides.
		/// </summary>
		private static bool IsSupported(TestServerInstance instance, List<string> disagreements, string deviceName, string what, string throughTheDevice)
		{
			object supported;
			try
			{
				supported = instance.Evaluate(String.Format("Diagnostics.IsSupported('{0}', 'select {1}')", deviceName, throughTheDevice));
			}
			catch (Exception exception)
			{
				disagreements.Add(String.Format("{0}: asking whether the device supports the probe raised \"{1}\".", what, FrontendFixture.FlattenMessages(exception)));
				return false;
			}
			bool isSupported = Equals(supported, true);
			if (!isSupported)
				disagreements.Add
				(
					String.Format("{0}: the device does not support \"{1}\", so the engine would answer both sides and the probe would prove nothing.", what, throughTheDevice)
				);
			return isSupported;
		}

		/// <summary>The entry of <see cref="OperandTypes"/> for the given D4 type name, or -1 where there is none.</summary>
		private static int IndexOfOperandType(string typeName)
		{
			for (int index = 0; index < OperandTypes.Length; index++)
				if (OperandTypes[index].TypeName == typeName)
					return index;
			return -1;
		}

		/// <summary>
		/// Creates the probe's table - one column carrying a value and one carrying nothing, for each operand type - and
		/// writes the single row every probe reads its answer out of.
		/// </summary>
		private static string TableCreation(string libraryName, string deviceName)
		{
			var columns = new List<string> { "ID : Integer" };
			var values = new List<string> { "1 ID" };
			foreach (var operandType in OperandTypes)
			{
				// "{ nil }" rather than the plain type: a plain column refuses the insert with "Value required for column"
				// before any SQL is sent, which reads like a device limitation and is not one.
				columns.Add(String.Format("{0} : {1} {{ nil }}", operandType.ValueColumn, operandType.TypeName));
				columns.Add(String.Format("{0} : {1} {{ nil }}", operandType.NilColumn, operandType.TypeName));
				values.Add(String.Format("{0} {1}", operandType.ValueLiteral, operandType.ValueColumn));
				values.Add(String.Format("nil as {0} {1}", operandType.TypeName, operandType.NilColumn));
			}
			return
				String.Format
				(
					"SetLibrary('{0}');\r\n" +
						"create table {1} in {2} {{ {3}, key {{ ID }} }};\r\n" +
						"insert table {{ row {{ {4} }} }} into {1};\r\n",
					libraryName,
					NilTruthTableName,
					deviceName,
					String.Join(", ", columns),
					String.Join(", ", values)
				);
		}
	}
}
