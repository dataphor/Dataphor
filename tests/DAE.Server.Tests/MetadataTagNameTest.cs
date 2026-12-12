/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Language;
using Alphora.Dataphor.DAE.Language.D4;

namespace Alphora.Dataphor.DAE.Server.Tests
{
	/// <summary>
	/// Every metadata tag in this project's own D4 whose name begins "DAE." is one the engine really reads. The engine
	/// keeps a tag it does not recognise and never looks at it - right for an application's own tags, and the reason a
	/// misspelled "DAE." name in one of our own scripts does nothing at all, silently, for ever.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This cannot be a text search. "DAE." appears in a .d4 file for three unrelated reasons - a tag name, a .NET class
	/// name the engine loads (<c>class "Alphora.Dataphor.DAE.Diagnostics.TestIndexNode"</c>) and prose in a comment - and
	/// only the first is a tag. Measured 2026-12-12 over the 323 .d4 files in the trees below: 94 distinct "DAE."-prefixed
	/// strings, of which 27 are tag names. A grep would report the other 67, and a check that cries wolf 67 times is a
	/// check someone turns off. So this fixture parses the D4 and looks at tag names only, which also means it never sees
	/// the one in a comment - correct, because a comment is not a tag.
	/// </para>
	/// <para>
	/// Asking a running server which tag names it recognises would be more robust than reading the engine's own source,
	/// but the engine exposes no such set, and inventing a public surface on it so that a test can ask is a larger and
	/// more permanent change than this check is worth. If the engine ever grows that set for a reason of its own, point
	/// <see cref="DeriveRecognizedTagNames"/> at it.
	/// </para>
	/// <para>
	/// It needs no server and no database: like <see cref="ParserRoundTripCorpusTest"/>,
	/// <see cref="FormDocumentCorpusTest"/> and <see cref="SamplesCorpusTest"/> it reads repository source through
	/// <see cref="TestEnvironment.RepositoryDirectory"/> and parses it with the shipped <see cref="Parser"/>.
	/// </para>
	/// <para>
	/// <see cref="OperatorCharacteristicTagTest"/> is the other half of this guard and asks a running engine instead: that
	/// every characteristic an operator declares is the one the catalog carries. Neither subsumes the other - a name this
	/// check accepts could still have a reader that does nothing, and a tag deleted rather than misspelled is invisible to
	/// both.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class MetadataTagNameTest
	{
		// The tag namespace the engine reserves for itself. The dot is part of the test: a tag named "DAE" or "DAEThing"
		// is an application's own, not the engine's.
		private const string EngineTagPrefix = "DAE.";

		// The repository trees holding the D4 this project owns, and the only ones walked. Three kinds of .d4 are
		// deliberately outside them. The parked trees (legacy/): nobody owns the D4 in them, and ParserRoundTripCorpusTest
		// already treats a parked document it cannot read as Ignored rather than failed. The reference goldens
		// (tests/goldens/reference): ReferenceSignatureGoldenTest generates them from a running catalog, so every tag in
		// them was declared by a script in one of these trees - covering them would report the same misspelling twice and
		// name the generated file rather than the script that caused it. And .d4l library descriptors are BOP XML, not D4,
		// and carry no tags at all; the five "DAE." names in them are assembly and namespace names.
		private static readonly string[] OwnedTrees = { "src/engine", "libraries", "samples", "tests/libraries" };

		// The trees scanned for quoted "DAE.<name>" tag names in the engine's own C#. src/client, src/windows and
		// src/hosts are deliberately not scanned: their three quoted DAE. strings are two <see cref="DAE...."/>
		// documentation references and a process name, and tests/ holds three assembly names - none a tag name. Every
		// quoted DAE. string in these two trees is a genuine tag name, with no false positive to filter (measured
		// 2026-12-12: 48 of them).
		private static readonly string[] EngineSourceTrees = { "src/engine", "libraries" };

		// Build outputs. The four trees above hold no submodule, no .git and no tickets/.logs, so unlike
		// ParserRoundTripCorpusTest's own walk these three names are the whole exclusion.
		private static readonly HashSet<string> ExcludedDirectoryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			"artifacts", "obj", "bin",
		};

		private static readonly Regex QuotedEngineTagName = new Regex("\"(DAE\\.[A-Za-z0-9_]+(?:\\.[A-Za-z0-9_]+)*)\"", RegexOptions.Compiled);

		/// <summary>
		/// Tag names this project's D4 declares on purpose that nothing in the engine reads, each with why it is not a
		/// fourth misspelling. A name here is part of the recognised set, so the corpus pass accepts it.
		/// </summary>
		private static readonly Dictionary<string, string> TagsDeclaredAndDeliberatelyNotRead = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{
				"DAE.IsBuiltin",
				"Descriptive of a characteristic the compiler computes, not a switch it reads: the compiler sets " +
				"Schema.Operator.IsBuiltin itself, from Instructions.Contains(Schema.Object.Unqualify(operatorName)), in " +
				"src/engine/DAE/Compiling/Compiler.cs. The tag agrees with what it computes, which is what " +
				"EveryIsBuiltinTagNamesAnInstruction asserts; 265 operator declarations in the shipped catalog scripts carry " +
				"it (measured 2026-12-12; a text search finds 276 occurrences, the other 11 inside commented-out declarations " +
				"in libraries/SQLDevice/Documents/Register.d4), so recording it is the right answer rather than deleting them."
			},
		};

		/// <summary>
		/// The tag names this check accepts: the ones the engine reads, plus the few declared on purpose that it does not.
		/// Recorded rather than derived so that the set is readable here and a change to it is a change someone made on purpose. <see cref="TheRecognizedSetIsTheEngines"/> holds it against
		/// <see cref="DeriveRecognizedTagNames"/> in both directions, so it cannot rot and cannot quietly widen.
		/// </summary>
		/// <remarks>
		/// NOTE: nothing holds this set against docs/reference/tags.md, which the failure messages below tell an author to
		/// edit: that page is the ported 3.x reference and documents 9 of these 68 names (measured 2026-12-12), so asserting
		/// the two agree would fail on a gap this check did not make. If the page is ever completed, that assertion belongs here.
		/// </remarks>
		private static readonly string[] RecognizedTagNames =
		{
			// Quoted "DAE.<name>" literals in the engine's own C#, 48 of them. DAE.Initialization.StackDisplacement is the
			// one three-segment name, read at src/engine/DAE/Compiling/Compiler.cs CompileCreateOperatorStatement.
			"DAE.ATHandlerName",
			"DAE.ComparerID",
			"DAE.ComparisonOperatorID",
			"DAE.DefaultOrder",
			"DAE.Enforced",
			"DAE.EqualityOperatorID",
			"DAE.EqualitySortID",
			"DAE.GeneratorID",
			"DAE.GlobalObjectName",
			"DAE.Initialization.StackDisplacement",
			"DAE.IsChangeRemotable",
			"DAE.IsClustered",
			"DAE.IsComputed",
			"DAE.IsDefaultConveyor",
			"DAE.IsDefaultRemotable",
			"DAE.IsDeferred",
			"DAE.IsDeletedTable",
			"DAE.IsDeprecated",
			"DAE.IsDeterministic",
			"DAE.IsFunctional",
			"DAE.IsGenerated",
			"DAE.IsLiteral",
			"DAE.IsNilable",
			"DAE.IsOrderDependent",
			"DAE.IsOrderPreserving",
			"DAE.IsRemotable",
			"DAE.IsRepeatable",
			"DAE.IsSparse",
			"DAE.IsSpecialOperatorID",
			"DAE.IsSystem",
			"DAE.IsUniquePreserving",
			"DAE.IsValidateRemotable",
			"DAE.Locator",
			"DAE.Message",
			"DAE.ObjectID",
			"DAE.ReadAccessorID",
			"DAE.Registered",
			"DAE.RootedIdentifier",
			"DAE.SelectorID",
			"DAE.ShouldTranslate",
			"DAE.SimpleMessage",
			"DAE.SortID",
			"DAE.SourceObjectName",
			"DAE.SourceOperatorName",
			"DAE.SourceTableName",
			"DAE.StaticByteSize",
			"DAE.UniqueSortID",
			"DAE.WriteAccessorID",

			// Composed at run time as String.Format("DAE.{0}", nativeAccessor.Name) in src/engine/DAE/Schema/ScalarType.cs,
			// one per public static NativeAccessor of Runtime.Data.NativeAccessors. A literal scan cannot find these.
			"DAE.AsBoolean",
			"DAE.AsByte",
			"DAE.AsByteArray",
			"DAE.AsDateTime",
			"DAE.AsDecimal",
			"DAE.AsDisplayString",
			"DAE.AsException",
			"DAE.AsGuid",
			"DAE.AsInt16",
			"DAE.AsInt32",
			"DAE.AsInt64",
			"DAE.AsString",
			"DAE.AsTimeSpan",

			// Composed as String.Format("DAE.{0}.Message", transition) in src/engine/DAE/Schema/Constraint.cs
			// GetCustomMessage, one pair per Schema.Transition - the DAE.[<transition>.]Message form that
			// docs/reference/tags.md documents for transition constraints.
			"DAE.Delete.Message",
			"DAE.Delete.SimpleMessage",
			"DAE.Insert.Message",
			"DAE.Insert.SimpleMessage",
			"DAE.Update.Message",
			"DAE.Update.SimpleMessage",

			// Declared on purpose and deliberately not read; see TagsDeclaredAndDeliberatelyNotRead for why.
			"DAE.IsBuiltin",
		};

		/// <summary>
		/// The "DAE."-named tags already in this project's D4 that the engine does not read, recorded per file and not by name
		/// alone so that an entry cannot outlive the text it excuses: <see cref="NoTagNamesAnUnknownEngineSwitch"/> fails on an
		/// entry whose file no longer carries that name. One entry today, and it is nobody's mistake, so it has no owner.
		/// </summary>
		/// <remarks>
		/// The three misspellings this list was written for are gone: DAE.Functional and DAE.IsRemotabe in
		/// src/engine/DAE/Schema/SystemCatalog.d4 and DAE.IsFuntional in libraries/SimpleDevice/Documents/Register.d4 were
		/// corrected by debt-misspelled-metadata-tags-are-silently-ignored and their entries drained in the same commit -
		/// which the second arm of this check is what forced. Not one of the six declarations they sat on had ever been
		/// applied; two of the three names were already in the tree at the 2008 open-source import. The Owner field is
		/// kept for the next one: a misspelling whose correction belongs to another ticket is recorded here with that ticket's
		/// slug, and that ticket then cannot land without draining its entry.
		/// </remarks>
		private static readonly (string RelativePath, string TagName, string Owner)[] RecordedTagsTheEngineDoesNotRead =
		{
			// Not a misspelling: a placeholder on the representation, the default and the special of one type, in a coverage
			// script whose subject is where metadata can hang rather than what any switch does. No DAE. switch has a name close
			// to it, so it misleads nobody, and renaming it would edit a pre-3.1 coverage document - test-pre-3-1-scripts-policy
			// owns those and asks the owner before changing one. The same name is in SerializationDomains.d4, which this fixture
			// passes over because the parser cannot read it; if that document is ever repaired, this check will ask for its entry.
			("tests/libraries/TestFramework.Coverage.Scripts/Documents/SerializationTypes.d4", "DAE.Test", null),
		};

		/// <summary>One tag found in one file, with the declaration it sits on.</summary>
		private sealed class TagOccurrence
		{
			public TagOccurrence(string relativePath, string tagName, string tagValue, Statement declaration)
			{
				RelativePath = relativePath;
				TagName = tagName;
				TagValue = tagValue;
				Declaration = declaration;
			}

			public readonly string RelativePath;
			public readonly string TagName;
			public readonly string TagValue;

			/// <summary>The innermost declaration the tag hangs on - the operator, column, key, reference or table variable.</summary>
			public readonly Statement Declaration;

			/// <summary>The line <see cref="Declaration"/> starts at; the parser records no position for a tag itself.</summary>
			// NOTE: a declaration whose tag list runs over several lines is reported at the line it starts on, not at the tag.
			// Parser.MetaDataTag already reads the tag's own line and column into locals it then discards, and MetaData carries
			// Line and LinePos fields the parser never sets; if a report ever needs to be exact, that is where to start.
			public int Line { get { return Declaration == null ? -1 : Declaration.Line; } }

			public override string ToString()
			{
				return String.Format("{0}({1}): {2}", RelativePath, Line, TagName);
			}
		}

		/// <summary>One pass over the owned trees, shared by every test here so the corpus is parsed once per process.</summary>
		private sealed class CorpusScan
		{
			public readonly List<TagOccurrence> Occurrences = new List<TagOccurrence>();

			/// <summary>Files not parsed because <see cref="ParserRoundTripCorpusTest.AllowList"/> names them.</summary>
			public readonly List<string> Skipped = new List<string>();

			/// <summary>Files the parser would not read that nothing excuses; each is news.</summary>
			public readonly List<string> Unreadable = new List<string>();

			/// <summary>How many .d4 files each of <see cref="OwnedTrees"/> contributed.</summary>
			public readonly Dictionary<string, int> FilesPerTree = new Dictionary<string, int>(StringComparer.Ordinal);
		}

		private static readonly Lazy<CorpusScan> _corpus = new Lazy<CorpusScan>(ScanOwnedTrees);

		/// <summary>
		/// The check: no tag name in this project's D4 begins "DAE." unless the engine reads it. A name that does is dead
		/// text - the engine keeps the tag and never looks at it - so a typo costs nothing at the time and everything later.
		/// </summary>
		[Test]
		public void NoTagNamesAnUnknownEngineSwitch()
		{
			CorpusScan corpus = _corpus.Value;
			HashSet<string> recognized = new HashSet<string>(RecognizedTagNames, StringComparer.Ordinal);
			Dictionary<string, string> recorded = RecordedTagsTheEngineDoesNotRead.ToDictionary(entry => entry.RelativePath + " " + entry.TagName, entry => entry.Owner, StringComparer.Ordinal);

			List<string> unrecognized = new List<string>();
			HashSet<string> recordedSeen = new HashSet<string>(StringComparer.Ordinal);
			foreach (TagOccurrence occurrence in corpus.Occurrences)
			{
				// Ordinal, case included: tag lookup in the engine is case-sensitive - Tags.IndexOfName compares with "=="
				// in src/engine/DAE/Language.D4/MetaData.cs - so "DAE.isfunctional" is exactly as dead as "DAE.IsFuntional".
				if (occurrence.TagName == null || !occurrence.TagName.StartsWith(EngineTagPrefix, StringComparison.Ordinal))
					continue;
				if (recognized.Contains(occurrence.TagName))
					continue;
				string key = occurrence.RelativePath + " " + occurrence.TagName;
				if (recorded.ContainsKey(key))
				{
					recordedSeen.Add(key);
					continue;
				}
				unrecognized.Add(occurrence.ToString());
			}

			Assert.Multiple(() =>
			{
				Assert.That
				(
					corpus.Unreadable,
					Is.Empty,
					String.Format("The parser would not read these files, so their tags went unchecked. Fix the file, or - if it is not a whole D4 script - add it to {0}.{1} with the line the parser stops at:",
						nameof(ParserRoundTripCorpusTest), nameof(ParserRoundTripCorpusTest.AllowList))
				);

				// Without this the check passes vacuously if a tree is renamed out from under it, the way
				// ParserRoundTripCorpusTest.TheParkedTreeIsNoLessReadableThanItWas guards its own walk.
				Assert.That
				(
					OwnedTrees.Where(tree => corpus.FilesPerTree[tree] == 0),
					Is.Empty,
					String.Format("These trees contributed no .d4 file. If one of them moved, {0} has to move with it.", nameof(OwnedTrees))
				);

				// The only files this fixture may pass over are the ones that are not whole D4 scripts, and that list is
				// ParserRoundTripCorpusTest's, held against the tree there. Every entry of it is inside the four trees this
				// fixture walks today.
				// NOTE: an AllowList entry that lands outside those four trees fails this arm, since the set skipped here can
				// then no longer equal the whole list; narrow it to the entries inside them rather than widening the walk.
				Assert.That
				(
					corpus.Skipped,
					// Case-insensitively, because the allow list's own keys are: a path spelled differently there is still that file.
					Is.EquivalentTo(ParserRoundTripCorpusTest.AllowList.Keys).Using<string>((IEqualityComparer<string>)StringComparer.OrdinalIgnoreCase),
					String.Format("The files skipped here are no longer exactly the keys of {0}.{1}.",
						nameof(ParserRoundTripCorpusTest), nameof(ParserRoundTripCorpusTest.AllowList))
				);

				Assert.That
				(
					unrecognized,
					Is.Empty,
					String.Format("These tags name a \"{0}\" switch the engine never reads, so they do nothing at all. Correct the name; or, if the engine has grown a reader for it, add the name to {1} and document the tag in docs/reference/tags.md; or, if the name is deliberate and no reader is wanted, record it in {2} with why. Each line is file(line of the declaration): tag name.",
						EngineTagPrefix, nameof(RecognizedTagNames), nameof(RecordedTagsTheEngineDoesNotRead))
				);

				// The other direction on the recorded list: an entry whose file no longer carries that name has been drained,
				// most likely by the ticket that owns it, and the entry has to go in the same commit.
				Assert.That
				(
					recorded.Keys.Except(recordedSeen).Select(key => String.Format("{0} (owner: {1})", key, recorded[key] ?? "none")),
					Is.Empty,
					String.Format("These {0} entries name a tag their file no longer carries. Delete each entry.", nameof(RecordedTagsTheEngineDoesNotRead))
				);
			});
		}

		/// <summary>
		/// The recorded set is the engine's: equal to what a scan of the engine's own C# and reflection over its own public
		/// types produce. Without this arm the list rots silently - a reader added later would make a correct tag look like
		/// a misspelling, a reader deleted would leave a dead name accepted for ever. With the derivation alone, a quoted
		/// "DAE." string that lands in a comment one day would quietly widen what the check accepts.
		/// </summary>
		[Test]
		public void TheRecognizedSetIsTheEngines()
		{
			SortedSet<string> derived = DeriveRecognizedTagNames();
			SortedSet<string> recorded = new SortedSet<string>(RecognizedTagNames, StringComparer.Ordinal);

			Assert.Multiple(() =>
			{
				Assert.That(RecognizedTagNames.Length, Is.EqualTo(recorded.Count), String.Format("{0} lists a name twice.", nameof(RecognizedTagNames)));

				Assert.That
				(
					derived.Except(recorded),
					Is.Empty,
					String.Format("The engine reads these tag names and {0} does not list them. A tag reader has landed since: add each name there, and document the tag in docs/reference/tags.md in the same commit.", nameof(RecognizedTagNames))
				);

				Assert.That
				(
					recorded.Except(derived),
					Is.Empty,
					String.Format("{0} lists these names and nothing in the engine reads them any more. A reader was deleted: take each name out of {0}, out of docs/reference/tags.md, and out of the D4 that still declares it - unless it belongs on {1}, which is for names declared on purpose and deliberately unread.", nameof(RecognizedTagNames), nameof(TagsDeclaredAndDeliberatelyNotRead))
				);
			});
		}

		/// <summary>
		/// The evidence for DAE.IsBuiltin's place on <see cref="TagsDeclaredAndDeliberatelyNotRead"/>: every operator
		/// carrying it is one the compiler would call builtin anyway, so the tag is documentation of a computed
		/// characteristic and not a switch whose reader nobody can find. A divergence shows up here rather than as a
		/// mystery.
		/// </summary>
		[Test]
		public void EveryIsBuiltinTagNamesAnInstruction()
		{
			List<string> notAnInstruction = new List<string>();
			List<string> notTrue = new List<string>();
			List<string> notAnOperator = new List<string>();
			int operators = 0;
			foreach (TagOccurrence occurrence in _corpus.Value.Occurrences)
			{
				if (!String.Equals(occurrence.TagName, "DAE.IsBuiltin", StringComparison.Ordinal))
					continue;
				CreateOperatorStatementBase declaration = occurrence.Declaration as CreateOperatorStatementBase;
				if (declaration == null)
				{
					notAnOperator.Add(occurrence.ToString());
					continue;
				}
				operators++;
				if (!String.Equals(occurrence.TagValue, "True", StringComparison.OrdinalIgnoreCase))
					notTrue.Add(String.Format("{0}: {1} = \"{2}\"", occurrence, declaration.OperatorName, occurrence.TagValue));
				if (!Instructions.Contains(Alphora.Dataphor.DAE.Schema.Object.Unqualify(declaration.OperatorName)))
					notAnInstruction.Add(String.Format("{0}: {1}", occurrence, declaration.OperatorName));
			}

			Assert.Multiple(() =>
			{
				Assert.That(operators, Is.GreaterThan(0), "No operator declaration in the owned trees carries DAE.IsBuiltin; if they have all gone, this arm and the tag's entry can go with them.");

				Assert.That
				(
					notAnOperator,
					Is.Empty,
					"DAE.IsBuiltin hangs on something that is not an operator declaration here. The compiler only computes Schema.Operator.IsBuiltin for operators, so on anything else the tag is dead text whatever it says."
				);

				Assert.That
				(
					notTrue,
					Is.Empty,
					"These DAE.IsBuiltin tags do not say True. The tag describes what the compiler computes and nothing reads it, so a False one says nothing and misleads a reader."
				);

				Assert.That
				(
					notAnInstruction,
					Is.Empty,
					String.Format("These operators carry DAE.IsBuiltin but their unqualified names are not in Alphora.Dataphor.DAE.Language.D4.Instructions, which is what the compiler builds Schema.Operator.IsBuiltin from. The tag and the compiler disagree, so the tag is no longer merely descriptive and its entry in {0} no longer holds.", nameof(TagsDeclaredAndDeliberatelyNotRead))
				);
			});
		}

		/// <summary>
		/// The cases the corpus cannot show, over one short script: that the walk reaches a tag on a column, on a key and
		/// in a "drop tag"; that a dotted name is matched whole and not by its first segments; that case matters; that
		/// "DAE" and "DAEThing" are not names in the engine's namespace; and that an application's own tag is left alone,
		/// which is the whole reason an unknown tag is not an error in the first place.
		/// </summary>
		[Test]
		public void TheWalkReachesEveryKindOfTagAndMatchesWholeNames()
		{
			const string script = @"
create table HandWritten
{
	ID : Integer tags { DAE.NotAColumnTag = ""x"" },
	Name : String,
	key { ID } tags { DAE.NotAKeyTag = ""x"" }
}
	tags
	{
		DAE.IsSystem = ""False"",
		DAE.isfunctional = ""False"",
		DAE = ""x"",
		DAEThing = ""x"",
		MyApp.Whatever = ""x""
	};
alter table HandWritten alter tags { drop DAE.NotADropTag };
create operator HandWritten() class ""X"" static tags { DAE.Initialization.StackDisplacement = ""1"", DAE.Initialization.NotARealTag = ""1"" };
";
			ParserMessages messages = new ParserMessages();
			Statement parsed = new Parser().ParseScript(script, messages);
			Assert.That(messages.Count, Is.EqualTo(0), String.Format("The hand-written script is this fixture's own input and has to parse. The parser said: {0}", messages.Count > 0 ? messages[0].Message : String.Empty));

			HashSet<string> recognized = new HashSet<string>(RecognizedTagNames, StringComparer.Ordinal);
			List<TagOccurrence> occurrences = TagsIn("hand-written", parsed);
			IEnumerable<string> reported = occurrences
				.Where(occurrence => occurrence.TagName != null && occurrence.TagName.StartsWith(EngineTagPrefix, StringComparison.Ordinal))
				.Where(occurrence => !recognized.Contains(occurrence.TagName))
				.Select(occurrence => occurrence.TagName);

			Assert.Multiple(() =>
			{
				Assert.That
				(
					reported,
					Is.EquivalentTo(new[] { "DAE.NotAColumnTag", "DAE.NotAKeyTag", "DAE.isfunctional", "DAE.NotADropTag", "DAE.Initialization.NotARealTag" })
				);

				// Not a tautology against the line above: this says the walk saw the tags it is meant to leave alone, so a
				// walk that simply missed them could not pass the arm above.
				Assert.That
				(
					occurrences.Select(occurrence => occurrence.TagName),
					Is.SupersetOf(new[] { "DAE.IsSystem", "DAE", "DAEThing", "MyApp.Whatever", "DAE.Initialization.StackDisplacement" })
				);
			});
		}

		/// <summary>
		/// The tag names the engine reads, from three sources. The first two are derived, so a reader added later needs no
		/// edit here; the third is <see cref="TagsDeclaredAndDeliberatelyNotRead"/>, which nothing can derive.
		/// </summary>
		private static SortedSet<string> DeriveRecognizedTagNames()
		{
			SortedSet<string> names = new SortedSet<string>(StringComparer.Ordinal);

			string repoRoot = TestEnvironment.RepositoryDirectory;
			foreach (string tree in EngineSourceTrees)
				foreach (string path in EnumerateFiles(Path.Combine(repoRoot, tree), "*.cs"))
					foreach (Match match in QuotedEngineTagName.Matches(File.ReadAllText(path, Encoding.UTF8)))
						names.Add(match.Groups[1].Value);

			// DAE.<native accessor name>, composed in src/engine/DAE/Schema/ScalarType.cs.
			foreach (FieldInfo field in typeof(Alphora.Dataphor.DAE.Runtime.Data.NativeAccessors).GetFields(BindingFlags.Public | BindingFlags.Static))
				if (field.FieldType == typeof(Alphora.Dataphor.DAE.Runtime.Data.NativeAccessor))
					names.Add(EngineTagPrefix + ((Alphora.Dataphor.DAE.Runtime.Data.NativeAccessor)field.GetValue(null)).Name);

			// DAE.<transition>.Message and DAE.<transition>.SimpleMessage, composed in src/engine/DAE/Schema/Constraint.cs.
			foreach (string transition in Enum.GetNames(typeof(Alphora.Dataphor.DAE.Schema.Transition)))
			{
				names.Add(String.Format("DAE.{0}.Message", transition));
				names.Add(String.Format("DAE.{0}.SimpleMessage", transition));
			}

			foreach (string name in TagsDeclaredAndDeliberatelyNotRead.Keys)
				names.Add(name);

			return names;
		}

		private static CorpusScan ScanOwnedTrees()
		{
			CorpusScan scan = new CorpusScan();
			string repoRoot = TestEnvironment.RepositoryDirectory;
			foreach (string tree in OwnedTrees)
			{
				int files = 0;
				foreach (string path in EnumerateFiles(Path.Combine(repoRoot, tree), "*.d4"))
				{
					files++;
					string relative = Path.GetRelativePath(repoRoot, path).Replace('\\', '/');
					if (ParserRoundTripCorpusTest.AllowList.ContainsKey(relative))
					{
						scan.Skipped.Add(relative);
						continue;
					}

					ParserMessages messages = new ParserMessages();
					Statement parsed;
					try
					{
						// Through ParserRoundTripCorpusTest's reader, so that the two SQL device SystemCatalog resources that are
						// String.Format templates are formatted here as they are there - between them they carry over 1,300 "DAE."
						// occurrences, so leaving them unparsed would leave most of the libraries tree unchecked.
						parsed = new Parser().ParseScript(ParserRoundTripCorpusTest.ReadSourceForParsing(path, relative), messages);
					}
					catch (Exception exception)
					{
						scan.Unreadable.Add(String.Format("{0}: {1}", relative, exception.Message));
						continue;
					}
					if (messages.Count > 0)
					{
						scan.Unreadable.Add(String.Format("{0}: {1}", relative, messages[0].Message));
						continue;
					}

					scan.Occurrences.AddRange(TagsIn(relative, parsed));
				}
				scan.FilesPerTree.Add(tree, files);
			}
			return scan;
		}

		/// <summary>Every tag in one parse tree, with the declaration each hangs on.</summary>
		private static List<TagOccurrence> TagsIn(string relativePath, Statement script)
		{
			List<TagOccurrence> occurrences = new List<TagOccurrence>();
			// The framework's comparer, named in full: Alphora.Dataphor has one of its own whose GetHashCode is the object's
			// own, which is not a reference hash.
			Collect(script, null, relativePath, occurrences, new HashSet<object>(System.Collections.Generic.ReferenceEqualityComparer.Instance));
			return occurrences;
		}

		/// <summary>
		/// Walks the parse tree reflectively, in the shape <c>ParserRoundTripCorpusTest.CompareNode</c> uses, collecting
		/// every <see cref="Tags"/> it meets. Reflection rather than a list of node types because a tag can hang on any
		/// object kind - operator, column, key, reference, representation, table variable, view, device map - and on both
		/// halves of an alter: <see cref="AlterMetaData"/> holds CreateTags, AlterTags and DropTags, so a misspelled name
		/// in a "drop tag", as much a no-op as a misspelled "create tag", is collected too.
		/// </summary>
		private static void Collect(object node, Statement declaration, string relativePath, List<TagOccurrence> occurrences, HashSet<object> visited)
		{
			if (node == null)
				return;

			// Tags is not IEnumerable and its backing array is oversized (doubling growth, unused slots holding Tag.None),
			// so it is read through the indexer over [0, Count) rather than walked as a field.
			if (node is Tags tags)
			{
				for (int index = 0; index < tags.Count; index++)
					occurrences.Add(new TagOccurrence(relativePath, tags[index].Name, tags[index].Value, declaration));
				return;
			}

			if (node is string || node is LineInfo)
				return;
			Type type = node.GetType();
			if (IsLeaf(type))
				return;

			// A struct is copied rather than referenced, so it cannot close a cycle and there is nothing to deduplicate.
			if (!type.IsValueType && !visited.Add(node))
				return;

			if (node is IList list)
			{
				// Through the indexer, not the enumerator: the language's own list types grow by doubling too.
				for (int index = 0; index < list.Count; index++)
					Collect(list[index], declaration, relativePath, occurrences, visited);
				return;
			}

			if (node is IEnumerable sequence)
			{
				foreach (object item in sequence)
					Collect(item, declaration, relativePath, occurrences, visited);
				return;
			}

			// Only the language assembly's own nodes are walked reflectively. Everything a parse tree holds that can carry
			// a tag is declared there, and the bound keeps the walk out of framework objects a field happens to point at.
			if (type.Assembly != typeof(Statement).Assembly)
				return;

			Statement inner = node as Statement ?? declaration;
			foreach (FieldInfo field in WalkableFields(type))
				Collect(field.GetValue(node), inner, relativePath, occurrences, visited);
		}

		private static readonly Dictionary<Type, FieldInfo[]> FieldCache = new Dictionary<Type, FieldInfo[]>();

		private static FieldInfo[] WalkableFields(Type type)
		{
			lock (FieldCache)
			{
				if (FieldCache.TryGetValue(type, out FieldInfo[] cached))
					return cached;
				List<FieldInfo> accumulator = new List<FieldInfo>();
				for (Type current = type; current != null && current != typeof(object); current = current.BaseType)
					foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
						if (!field.IsStatic)
							accumulator.Add(field);
				FieldInfo[] result = accumulator.ToArray();
				FieldCache[type] = result;
				return result;
			}
		}

		private static bool IsLeaf(Type type)
		{
			if (type.IsPrimitive) return true;
			if (type.IsEnum) return true;
			if (type == typeof(string)) return true;
			if (type == typeof(decimal)) return true;
			if (type == typeof(DateTime) || type == typeof(TimeSpan) || type == typeof(Guid)) return true;
			return false;
		}

		/// <summary>
		/// Files of one extension under <paramref name="root"/>, skipping build outputs. The directory-exclusion shape is
		/// <c>ParserRoundTripCorpusTest.EnumerateD4Files</c>'s; this one takes an extension because the recognised set is
		/// derived from .cs and checked against .d4.
		/// </summary>
		/// <remarks>
		/// NOTE: accepted tradeoff - the second copy of that walk, kept because the two prune different things (that one
		/// excludes .git, node_modules, external and tickets/.logs across the whole repository; this one walks four trees
		/// that hold none of them) and parameterizing one walk over both policies reads worse than two short ones. The
		/// suite's rule for a duplicated helper is <c>ReferenceSignatureGoldenTest.Excerpt</c>'s: unify at the third caller.
		/// </remarks>
		private static IEnumerable<string> EnumerateFiles(string root, string pattern)
		{
			// System.Collections.Generic.Stack in full: Alphora.Dataphor.DAE.Stack<T> is the engine's runtime stack and wins
			// the bare name here, as it does in ParserRoundTripCorpusTest.
			System.Collections.Generic.Stack<string> stack = new System.Collections.Generic.Stack<string>();
			stack.Push(root);
			while (stack.Count > 0)
			{
				string current = stack.Pop();
				IEnumerable<string> subdirectories;
				try { subdirectories = Directory.EnumerateDirectories(current); }
				catch (UnauthorizedAccessException) { continue; }
				catch (DirectoryNotFoundException) { continue; }
				foreach (string subdirectory in subdirectories)
					if (!ExcludedDirectoryNames.Contains(Path.GetFileName(subdirectory)))
						stack.Push(subdirectory);
				IEnumerable<string> files;
				try { files = Directory.EnumerateFiles(current, pattern); }
				catch (UnauthorizedAccessException) { continue; }
				catch (DirectoryNotFoundException) { continue; }
				foreach (string file in files)
					yield return file;
			}
		}
	}
}
