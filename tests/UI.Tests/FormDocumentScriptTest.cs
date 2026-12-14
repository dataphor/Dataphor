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
using System.Threading;
using System.Xml.Linq;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Every C# a form document this repository ships carries is compiled, through the three steps the client takes:
	/// the field declaration per named node from <see cref="ScriptAction.ComposeNodeFieldDeclarations"/>, the source
	/// from <see cref="ScriptAction.ComposeSource"/>, and that source through <see cref="ScriptCompiler"/>. Before this
	/// fixture nothing compiled any of them: a member renamed anywhere in the client could break a shipped form's
	/// script, and the first sign of it was a compiler error when a user pressed the button.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <strong>No server and no session</strong>, like its three siblings over the same corpus -
	/// <see cref="FormDocumentNodeTreeTest"/>, <see cref="FormDocumentRoundTripTest"/> and
	/// <see cref="FormDocumentSettingsInventoryTest"/>. The node-field walk takes the node to start at, so the
	/// deserialized form root serves where a running form passes its host node.
	/// </para>
	/// <para>
	/// <strong>The walk root is the one difference from a running form.</strong> A form's own compile walks from the
	/// host, whose children are the form root, so the fields are the same unless a document gives its own
	/// <c>&lt;interface&gt;</c> element a <c>bop:name</c> - which no document in this corpus does, and which would
	/// leave this pass one field short of the client rather than one too many. A document that named its root would
	/// want this fixture to wrap the tree the way a host does.
	/// </para>
	/// <para>
	/// <strong>What a pass here does not prove.</strong> <see cref="ScriptCompiler"/> adds every assembly the host
	/// process was started with to the reference set, and a test host's set is wider than the shipped client's - so a
	/// snippet that compiles here could in principle fail in a client that had stopped adding some node's assembly.
	/// Narrow in practice: the shipped client's own <c>bin\</c> carries every node assembly in the shipped table, so
	/// its platform list covers them too, and the walk's own additions matter only for a node class from an
	/// application's own library, which no shipped document uses. Nor does a compile prove a script <em>runs</em>:
	/// that needs a server, a form and a message loop, and is <c>ui-windows-client-runs</c>' pass by hand.
	/// </para>
	/// <para>
	/// <see cref="ScriptCompilerTest"/> is the other half: it holds the compiler and the preprocessor to their contract
	/// with scripts written for the fixture, where this holds the real documents to compiling at all. One overlap is
	/// worth naming - that fixture's <c>AScriptCompilesOnAFormCarryingANodeWhoseClassIsNotPublic</c> asserts that
	/// <c>texteditor</c>'s class really is the non-public one, which is the point of its reproduction, and
	/// <c>tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd</c> is a real document carrying both a
	/// <c>texteditor</c> and four snippets, so the corpus now exercises <see cref="ScriptAction.ScriptVisibleType"/>
	/// as well.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class FormDocumentScriptTest
	{
		/// <summary>The class the table has for a form document's root, which the deserializer is handed rather than finding.</summary>
		private const string RootClassName = "FormInterface";

		/// <summary>
		/// The scripted corpus as it is today: the documents carrying at least one client-compiled script, and the
		/// snippets in them. Both halves are counted, the customizations being named in the tripwire below rather than
		/// compiled, so that a scripted customization arriving is noticed even though it is not a case here.
		/// </summary>
		private const int ExpectedScriptedFormCount = 14;

		private const int ExpectedFormScriptCount = 25;

		// NOTE: the 14 snippets in the 11 scripted customizations are unchecked. A .dfdx names elements of the *merged*
		// form, so composing its declarations needs the merge, and the merge needs a server to resolve the ancestor
		// expression; 10 of the 11 are of a library FormCustomizationTest.LibrariesNotCarried records as unregisterable
		// on a test server anyway, and the eleventh (samples/Sample.DetailAdd/Documents/DetailBrowse.dfdx) derives its
		// ancestor rather than loading it from disk. A scripted customization appearing in a library
		// FormCustomizationTest does carry is what would make a server-backed arm worth building; the two counts below
		// are what makes that visible.
		private const int ExpectedScriptedCustomizationCount = 11;

		private const int ExpectedCustomizationScriptCount = 14;

		private NodeTypeTable _nodeTypes;

		[OneTimeSetUp]
		public void LoadTheNodeTypeTable()
		{
			_nodeTypes = NodeTypes.Load();
		}

		public static IEnumerable<TestCaseData> ScriptedFormDocuments()
		{
			foreach (string path in FormDocumentCorpus.EnumerateForms().Where(FormDocumentCorpus.CarriesScript))
				yield return new TestCaseData(path).SetName(path);
		}

		/// <summary>
		/// One form document's scripts all compile. The declarations are composed once from the tree - once per
		/// language the document uses, which for every document here is one - and every snippet is compiled against
		/// them, with the failures collected so that a document with four snippets reports all four rather than the
		/// first.
		/// </summary>
		[TestCaseSource(nameof(ScriptedFormDocuments))]
		public void CompilesEveryScript(string relativePath)
		{
			Deserializer deserializer = new Deserializer(_nodeTypes);

			// Read the bytes as text and deserialize from there, never an XML reader over the path: all but two documents
			// in the tree declare encoding="utf-16" while holding UTF-8 bytes, so a reader that honours the declaration
			// refuses the file. FormDocumentNodeTreeTest.Deserializes says the same and is where this walk comes from.
			string text = File.ReadAllText(TestRepository.Resolve(relativePath));

			object root = null;
			try
			{
				root = deserializer.Deserialize(text, _nodeTypes.CreateInstance(RootClassName));
				Assert.That(root, Is.InstanceOf<IFormInterface>(), relativePath);

				// Deliberately not asserted here: that the deserializer collected no errors. FormDocumentNodeTreeTest
				// owns that question for the whole corpus and carries the exclusions for it. What is asserted instead is
				// that the tree carries a snippet for every one the document does: a dropped node of any other class
				// only loses a field, which fails the compile below as it would in the client, but a dropped script
				// action would leave its own snippet uncompiled and this case green.
				List<Snippet> snippets = new List<Snippet>();
				CollectSnippets((INode)root, snippets);
				Assert.That(snippets.Count, Is.EqualTo(CarriedScriptCount(relativePath)), String.Format("\"{0}\" carries more scripts than its node tree does. A script action the deserializer could not build would do this.", relativePath));

				// The same list for every language: the walk order is the same whichever language spells the
				// declarations, so the repeats this collects cost nothing but a skipped duplicate in ReferencePaths.
				List<Assembly> nodeAssemblies = new List<Assembly>();
				Dictionary<ScriptLanguages, string> declarations = new Dictionary<ScriptLanguages, string>();
				foreach (ScriptLanguages language in snippets.Select(snippet => snippet.Language).Distinct())
					declarations.Add(language, ScriptAction.ComposeNodeFieldDeclarations(language, (INode)root, nodeAssemblies));

				List<string> paths = ReferencePaths(nodeAssemblies);
				List<string> failures = new List<string>();
				foreach (Snippet snippet in snippets)
				{
					string source = ScriptAction.ComposeSource(snippet.Language, snippet.Namespace, snippet.Script, declarations[snippet.Language]);
					try
					{
						ScriptCompiler.Compile(snippet.Language, source, paths, snippet.CompileWithDebug);
					}
					catch (ClientException exception)
					{
						failures.Add(String.Format("\"{0}\" in \"{1}\" does not compile: {2}", snippet.Name, relativePath, exception.Message));
					}
				}

				if (failures.Count > 0)
					Assert.Fail(String.Join(Environment.NewLine + Environment.NewLine, failures));
			}
			finally
			{
				((IDisposable)root)?.Dispose();
			}
		}

		/// <summary>
		/// The scripted corpus is the size it was. A document that stops being scripted, or a snippet that disappears,
		/// shrinks this pass silently otherwise - and a scripted customization arriving is a decision for a person,
		/// the tripwire above saying what it would cost to cover.
		/// </summary>
		/// <remarks>
		/// The census matches element <em>local</em> names exactly, which a substring search cannot: a
		/// <c>dataconditionalaction</c> ends in <c>conditionalaction</c>, and both it and <c>datascriptaction</c> carry
		/// D4 that a server process prepares rather than C# the client compiles. <see cref="FormDocumentCorpus"/> owns
		/// the predicate.
		/// </remarks>
		[Test]
		public void TheScriptedCorpusIsTheSizeItWas()
		{
			List<string> documents = FormDocumentCorpus.Enumerate();
			List<string> forms = documents.Where(path => !FormDocumentCorpus.IsCustomization(path)).ToList();
			List<string> customizations = documents.Where(FormDocumentCorpus.IsCustomization).ToList();

			Assert.Multiple(() =>
			{
				Assert.That(forms.Count(FormDocumentCorpus.CarriesScript), Is.EqualTo(ExpectedScriptedFormCount), "scripted form documents");
				Assert.That(forms.Sum(FormDocumentCorpus.CountScripts), Is.EqualTo(ExpectedFormScriptCount), "scripts in form documents");
				Assert.That(customizations.Count(FormDocumentCorpus.CarriesScript), Is.EqualTo(ExpectedScriptedCustomizationCount), "scripted customizations");
				Assert.That(customizations.Sum(FormDocumentCorpus.CountScripts), Is.EqualTo(ExpectedCustomizationScriptCount), "scripts in customizations");
			});
		}

		/// <summary>
		/// No script in the corpus lives in a document of its own. A <c>scriptdocument</c> setting is a document
		/// expression the client resolves through <c>HostNode.Pipe</c>, which needs a session, so such a snippet would
		/// be skipped here rather than compiled - which this asserts instead of letting it pass silently.
		/// </summary>
		[Test]
		public void NoScriptLivesInADocument()
		{
			List<string> carried = new List<string>();
			foreach (string path in FormDocumentCorpus.Enumerate())
				foreach (XElement element in FormDocumentCorpus.ScriptElements(path))
					if (!String.IsNullOrEmpty(Setting(element, "scriptdocument")))
						carried.Add(String.Format("{0} ({1})", path, Setting(element, "name")));

			Assert.That
			(
				carried,
				Is.Empty,
				"These scripts live in a document of their own, which this fixture cannot fetch without a session. Either give the fixture a document pipe, or record the snippet as out of scope with a reason."
			);
		}

		/// <remarks>
		/// By local name, because <c>bop:name</c> is qualified and a document's own settings are not. A document's
		/// attribute names are lower case: BOP writes them that way.
		/// </remarks>
		private static string Setting(XElement element, string name)
		{
			return
				element.Attributes()
					.Where(attribute => String.Equals(attribute.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))
					.Select(attribute => attribute.Value)
					.FirstOrDefault();
		}

		/// <summary>
		/// How many snippets a document's own text carries, which is what <see cref="CollectSnippets"/> must find in its
		/// tree. An element with nothing in it is not counted, matching the skip that walk makes for the reason recorded
		/// there; a <c>scriptdocument</c> would be one of those, and <see cref="NoScriptLivesInADocument"/> is what holds
		/// the corpus to having none.
		/// </summary>
		private static int CarriedScriptCount(string relativePath)
		{
			return
				FormDocumentCorpus.ScriptElements(relativePath)
					.Count(element => !String.IsNullOrEmpty(Setting(element, "script")) || !String.IsNullOrEmpty(Setting(element, "condition")));
		}

		/// <summary>One snippet a form document carries, as the three composition steps need it.</summary>
		private sealed class Snippet
		{
			public Snippet(string name, ScriptLanguages language, string nodeNamespace, string script, bool compileWithDebug)
			{
				Name = name;
				Language = language;
				Namespace = nodeNamespace;
				Script = script;
				CompileWithDebug = compileWithDebug;
			}

			/// <summary>The <c>bop:name</c> of the element carrying it, which is how a failure names it.</summary>
			public string Name { get; }

			public ScriptLanguages Language { get; }

			/// <summary>The namespace the template imports, which is the action class's own.</summary>
			public string Namespace { get; }

			/// <summary>The C# or Visual Basic itself - for a condition, the condition already wrapped in its template.</summary>
			public string Script { get; }

			public bool CompileWithDebug { get; }
		}

		/// <remarks>
		/// <c>ConditionalAction</c> is the type to look for, never <c>IConditionalAction</c>: <c>DataConditionalAction</c>
		/// implements that interface too and its condition is D4. <c>IScriptAction</c> is safe as an interface because
		/// <c>DataScriptAction</c> implements <c>IDataScriptAction</c>, which derives from <c>IAction</c> and not from it.
		/// A snippet with nothing in it is skipped rather than failed, because the client compiles nothing for it either
		/// - <c>ScriptAction.HasScript()</c> and the empty-condition guard in <c>EvaluateCondition</c>; no document in
		/// the corpus has one, and the size case is what notices the first.
		/// </remarks>
		private static void CollectSnippets(INode node, List<Snippet> snippets)
		{
			foreach (INode child in node.Children)
			{
				IScriptAction scriptAction = child as IScriptAction;
				if (scriptAction != null && !String.IsNullOrEmpty(scriptAction.Script))
					snippets.Add(new Snippet(child.Name, scriptAction.Language, child.GetType().Namespace, scriptAction.Script, scriptAction.CompileWithDebug));

				ConditionalAction conditionalAction = child as ConditionalAction;
				if (conditionalAction != null && !String.IsNullOrEmpty(conditionalAction.Condition))
					snippets.Add
					(
						new Snippet
						(
							child.Name,
							conditionalAction.Language,
							// The conditional action compiles through a ScriptAction of its own, so the namespace the
							// template imports is that class's, not this node's.
							typeof(ScriptAction).Namespace,
							ConditionalAction.ComposeConditionScript(child.Name, conditionalAction.Condition),
							conditionalAction.CompileWithDebug
						)
					);

				CollectSnippets(child, snippets);
			}
		}

		/// <summary>
		/// What <see cref="ScriptAction"/> computes for a form, less the part that needs a session: the client
		/// assembly and the assemblies it references, the shipped node-type table's assemblies, and the assembly of
		/// every node the walk declared a field for with its references.
		/// </summary>
		/// <remarks>
		/// The <c>References</c> setting of a script action is the one input not honoured here - it names assemblies by
		/// fully qualified name, one per line, and no document in the corpus sets it. One that did would see its
		/// snippet compiled without them, which fails the case rather than passing it silently.
		/// </remarks>
		private List<string> ReferencePaths(IEnumerable<Assembly> nodeAssemblies)
		{
			List<string> paths = new List<string>();
			AddReferencedAssemblies(paths, typeof(ScriptAction).Assembly);
			foreach (Assembly nodeAssembly in nodeAssemblies)
				AddReferencedAssemblies(paths, nodeAssembly);
			return paths;
		}

		/// <summary>The same additions <c>ScriptAction.AddReferencedAssemblies</c> makes for one assembly.</summary>
		private void AddReferencedAssemblies(List<string> paths, Assembly assembly)
		{
			foreach (AssemblyName name in assembly.GetReferencedAssemblies())
				AddPath(paths, Assembly.Load(name).Location);
			AddPath(paths, assembly.Location);
			foreach (NodeTypeEntry entry in (IEnumerable)_nodeTypes.Entries)
				AddPath(paths, Assembly.Load(entry.Assembly).Location);
		}

		private static void AddPath(List<string> paths, string path)
		{
			if (!paths.Contains(path))
				paths.Add(path);
		}
	}
}
