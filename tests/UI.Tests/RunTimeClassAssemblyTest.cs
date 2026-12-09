/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using NUnit.Framework;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The product names the assembly holding one of its own packaged files - an icon, a bitmap, a seed script - or its
	/// own version through a class known to live in that assembly, and asks the run-time class only where every derived
	/// class is expected to bring a copy of the file.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>GetManifestResourceStream</c> has to be called on an assembly, and <c>GetType().Assembly</c> is the assembly
	/// of <em>this object's run-time class</em>. That is the right answer only while nobody derives from the class.
	/// Derive from it in another assembly, as a custom C# extension does, and the lookup goes to that assembly, which
	/// does not carry the file; the call answers null and the next statement - a <c>Bitmap</c> or <c>Icon</c>
	/// constructor, a <c>StreamReader</c> - throws, naming the reader rather than the missing file. So the fault reads
	/// as a broken picture rather than as a wrong assembly, and it behaves identically on .NET Framework: it is not a
	/// port regression. The same mistake made about a version reports the extension's version as the product's, which is
	/// wrong rather than fatal.
	/// </para>
	/// <para>
	/// A source assertion rather than a case per site, because most of the sites cannot be reached by a test at all: the
	/// two SQL devices need a live back end <em>and</em> a registered derived device, the tray configuration utility
	/// creates a notification icon and writes under <c>%ProgramData%</c>, and the development environment is a whole
	/// program. A case per site would cover the two cheapest and leave the exposed ones bare. What covers all of them,
	/// and anything added later, is the recorded list below.
	/// </para>
	/// <para>
	/// Same shape and same reason as <see cref="HardCodedResourceNameTest"/> and <see cref="RetiredDomainTest"/>: the
	/// sources as checked in, with the exceptions recorded and asserted both ways, so that one appearing <em>or
	/// disappearing</em> is a diff here. It lives beside those two because <c>TestRepository</c>, the repository's
	/// source-reading helper, is in this project - most of what this fixture reads is not user-interface code.
	/// </para>
	/// <para>
	/// NOTE: this sees one spelling of the mistake, the one the product used. The same wrong assembly reached another
	/// way - <c>Assembly.GetAssembly(GetType())</c>, <c>GetType().Module.Assembly</c>, a type handed to a helper that
	/// reads its <c>Assembly</c> - would go unseen, and so would this spelling split across two lines, the scan
	/// being line by line. If one of those ever turns up, widen <see cref="_runTimeClass"/> - over the whole file
	/// rather than a line, if it is a split - rather than adding a second fixture.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class RunTimeClassAssemblyTest
	{
		/// <summary>
		/// The product's own C#, which is not all under <c>src</c>: the two SQL devices, the most exposed sites of the
		/// set, are compiled from <c>libraries/</c>. The test projects are deliberately outside the scan - a fixture
		/// asking a store object for its own assembly is doing the right thing and is itself the evidence for the
		/// <c>CatalogStore</c> entry below.
		/// </summary>
		private static readonly string[] _sourceRoots = { "src", "libraries" };

		/// <summary>
		/// A lookup against the run-time class's assembly. Anchored so that it does not match
		/// <c>GetType().AssemblyQualifiedName</c>, which is a different thing and appears three times in
		/// <c>Compiling/Compiler.cs</c>.
		/// </summary>
		private static readonly Regex _runTimeClass =
			new Regex(@"GetType\(\)\.Assembly(?![A-Za-z])", RegexOptions.Compiled);

		/// <summary>
		/// The two places where the run-time class is deliberately the answer, by repository-relative path, each with
		/// the one-line reason. The reason is the whole value of this list: a reader adding a third entry has to write
		/// down why the run-time class is what they mean.
		/// </summary>
		/// <remarks>
		/// Paths rather than line numbers, which churn with every edit above them; a second occurrence in a listed file
		/// still fails, the found occurrences being compared to this list one for one.
		/// </remarks>
		private static readonly string[] _runTimeClassIsTheAnswer =
		{
			// Each catalog store - SQLite, SQL Server, PostgreSQL - embeds its own copy of the seed script this reads, and a
			// store brought by an extension is expected to bring one too, so the store object's own assembly is exactly the
			// one to ask. StoreContractTests.SeedCatalogSchema asserts that, per store.
			"src/engine/DAE/Device.Catalog/CatalogStore.cs",
			// A script action collects the assemblies its own nodes came from, where the run-time class of each node is the
			// entire point.
			"src/client/Frontend.Client/ScriptAction.cs"
		};

		[Test]
		public void TheRunTimeClassNamesTheAssemblyOnlyWhereEveryDerivedClassBringsTheFile()
		{
			List<string> recorded = new List<string>();
			List<string> unrecorded = new List<string>();

			foreach (string path in TestRepository.CheckedInSources(_sourceRoots))
			{
				string relative = TestRepository.RelativePath(path);
				string[] lines = File.ReadAllLines(path);
				for (int index = 0; index < lines.Length; index++)
				{
					// A line comment is prose rather than a lookup, and the comment at each fixed site quotes the wrong spelling
					// while explaining it - DBFile.InitializeImages and BaseForm.EmbedErrors were the first two - which would
					// otherwise fail this pass. A name inside a /* */ block is not skipped; nothing in this tree puts one there.
					if (lines[index].TrimStart().StartsWith("//", StringComparison.Ordinal))
						continue;

					foreach (Match match in _runTimeClass.Matches(lines[index]))
						if (_runTimeClassIsTheAnswer.Contains(relative))
							recorded.Add(relative);
						else
							unrecorded.Add(relative + ":" + (index + 1));
				}
			}

			Assert.Multiple
			(
				() =>
				{
					Assert.That
					(
						unrecorded,
						Is.Empty,
						"GetType().Assembly outside the recorded list, by source line. Name the assembly through a class known to live in it - typeof(SomeClassInThisAssembly).Assembly - because in a subclass declared in another assembly the run-time class's assembly is that other assembly, the lookup answers null and the next statement throws. If the run-time class really is what you mean, because every derived class brings its own copy of the file, add the site to RunTimeClassAssemblyTest's list with the one-line reason"
					);
					Assert.That(recorded, Is.EquivalentTo(_runTimeClassIsTheAnswer), "the recorded sites where the run-time class is deliberately the answer");
				}
			);
		}
	}
}
