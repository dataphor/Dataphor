/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// A form's script action compiled and run, through the same two steps the client takes: the script composed into
	/// source by <see cref="ScriptAction.ComposeSource"/> and that source compiled by <see cref="ScriptCompiler"/>.
	/// This is the lowest layer the behaviour shows at - a script action inside a running form needs a server, a form
	/// and a message loop, and that pass is <c>ui-windows-client-runs</c>' over <c>samples/Sample.ScriptAction</c>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The compiler is Roslyn since <c>ui-scriptaction-roslyn</c>; it was <c>System.CodeDom</c>, which throws
	/// <c>PlatformNotSupportedException</c> on .NET 10 (known defect K8). What these cases hold is the part of the
	/// script contract that a different compiler could silently change: that the reference set a script is compiled
	/// against reaches past the client's own assemblies into the framework, that Visual Basic is compiled with
	/// <c>Option Strict Off</c> as the command-line compiler's defaults had it, that <c>CompileWithDebug</c> defines
	/// the <c>DEBUG</c> conditional compilation symbol as the old command line did, that a failed compile reports
	/// diagnostics in the shape it always did, and that the compiled-assembly cache tells two scripts apart by their
	/// reference lists as well as their text while still telling two equal ones together.
	/// </para>
	/// <para>
	/// The node-field walk and the preprocessor are covered beyond what the first case exercises by
	/// <see cref="FormDocumentScriptTest"/>, which composes the declarations from each shipped form document's own node
	/// tree and compiles every snippet in it. The declarations in the last case here are still written out rather than
	/// walked for, because what it reproduces is about one node class and not about a document.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class ScriptCompilerTest
	{
		/// <summary>
		/// The script of <c>samples/Sample.ScriptAction/Documents/BCLAccess.dfd</c>, which is the sample the product
		/// ships for this feature: it uses <c>#unit</c> for its imports, <c>#class</c> for a type of its own, and
		/// <c>DataContractJsonSerializer</c>, whose assembly nothing in the client's reference closure names - so it
		/// compiles only if the platform assemblies are in the reference set.
		/// </summary>
		/// <remarks>
		/// It differs from the sample only in where it puts its answer: the sample's last line assigns the text to the
		/// form's caption, which needs a form, so here the <c>#class</c> section declares a static field and the last
		/// line assigns to that instead, which the case reads back.
		/// </remarks>
		private const string BCLAccessScript =
@"#unit
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
#endunit

#class
	[DataContract]
	class Person
	{
		[DataMember]
		public string FirstName { get; set; }

		[DataMember]
		public string LastName { get; set; }

		[DataMember]
		public int Age { get; set; }
	}

	public static string Result;
#endclass

string jsonString = @""{ """"FirstName"""": """"Joe"""", """"LastName"""": """"Dee"""", """"Age"""": 40 }"";

var s = new DataContractJsonSerializer(typeof(Person));
var ms = new MemoryStream(Encoding.UTF8.GetBytes(jsonString));
var person = (Person)s.ReadObject(ms);

Result = String.Format(""{0} {1}, age {2}"", person.FirstName, person.LastName, person.Age);
";

		/// <summary>
		/// A script that takes one branch or the other on the <c>DEBUG</c> conditional compilation symbol, in each
		/// language's spelling of the directive.
		/// </summary>
		private const string DebugSymbolScript =
@"#class
	public static string Result;
#endclass

#if DEBUG
Result = ""debug"";
#else
Result = ""release"";
#endif
";

		private const string VisualBasicDebugSymbolScript =
@"#class
	Public Shared Result As String
#endclass

#If DEBUG Then
Result = ""debug""
#Else
Result = ""release""
#End If
";

		/// <summary>
		/// Two things no Visual Basic script compiles with <c>Option Strict On</c>: a narrowing assignment from
		/// <c>Object</c>, and a member called on an <c>Object</c>, which is late-bound through the Visual Basic runtime.
		/// </summary>
		private const string VisualBasicScript =
@"#class
	Public Shared Result As String
#endclass

Dim value As Object = ""7""
Dim number As Integer = value
Dim text As Object = ""abc""
Result = number.ToString() & text.Substring(1)
";

		/// <remarks>
		/// Run both ways round because <c>CompileWithDebug</c> is a published property of the action and the path it
		/// takes is a different one: an optimization level of its own, a portable program database emitted beside the
		/// assembly, and <c>Assembly.Load(byte[], byte[])</c> rather than the one-argument overload. On .NET 10 an API
		/// that compiles is not necessarily an API that runs, and that overload is reached nowhere else here.
		/// </remarks>
		[TestCase(false)]
		[TestCase(true)]
		public void CSharpScriptCompilesAndRuns(bool withDebug)
		{
			var source = ComposeCSharp(BCLAccessScript);

			var assembly = ScriptCompiler.Compile(ScriptLanguages.CSharp, source, ClientReferencePaths(), withDebug);
			ExecuteScript(assembly);

			Assert.That(ReadResult(assembly), Is.EqualTo("Joe Dee, age 40"));
		}

		[Test]
		public void VisualBasicScriptCompilesWithOptionStrictOff()
		{
			var source = ScriptAction.ComposeSource(ScriptLanguages.VisualBasic, ClientNamespace, VisualBasicScript, String.Empty);

			var assembly = ScriptCompiler.Compile(ScriptLanguages.VisualBasic, source, ClientReferencePaths(), false);
			ExecuteScript(assembly);

			Assert.That(ReadResult(assembly), Is.EqualTo("7bc"));
		}

		/// <summary>
		/// The error text a failed compile raises: one line per diagnostic naming the error number and its one-based
		/// position in the generated source, then the source with a caret and the error number under each position.
		/// </summary>
		/// <remarks>
		/// The position is the assertion that matters. Roslyn counts lines and characters from zero where CodeDom
		/// counted both from one, so a compiler swap that forgot to add one would move every position a script author
		/// is shown by a line and a column. It is computed from the composed source here rather than written out,
		/// because the template decides which line and column the script's first statement lands on.
		/// </remarks>
		[Test]
		public void FailedCompileReportsDiagnosticsAndAnnotatedSource()
		{
			var source = ComposeCSharp("NoSuchIdentifier = 1;");
			var position = source.IndexOf("NoSuchIdentifier");
			Assert.That(position, Is.GreaterThanOrEqualTo(0), "The composed source does not carry the script.");

			var line = 1;
			for (int index = 0; index < position; index++)
				if (source[index] == '\n')
					line++;
			var column = (position - (source.LastIndexOf('\n', position) + 1)) + 1;

			var exception =
				Assert.Throws<ClientException>
				(
					() => ScriptCompiler.Compile(ScriptLanguages.CSharp, source, ClientReferencePaths(), false)
				);

			Assert.That((int)exception.Code, Is.EqualTo((int)ClientException.Codes.ScriptCompilerError));
			Assert.That(exception.Message, Does.Contain(String.Format("Error CS0103 at line ({0}) column ({1}): ", line, column)));
			Assert.That(exception.Message, Does.Contain("^CS0103"));
			Assert.That(exception.Message, Does.Contain("----------End Script----------"));
		}

		/// <summary>
		/// <c>CompileWithDebug</c> defines the <c>DEBUG</c> conditional compilation symbol, in both languages.
		/// </summary>
		/// <remarks>
		/// The reproduction of a defect the review of <c>ui-scriptaction-roslyn</c> found: CodeDom built a command line
		/// carrying <c>/D:DEBUG</c> for csc and <c>/D:DEBUG=1</c> for vbc when <c>IncludeDebugInformation</c> was set,
		/// and Roslyn defines no symbol it is not told to, so a script with <c>#if DEBUG</c> in it silently took the
		/// other branch. Nothing else here would notice: the symbol changes which statements exist, not whether the
		/// compile succeeds.
		/// </remarks>
		[TestCase(ScriptLanguages.CSharp, false, "release")]
		[TestCase(ScriptLanguages.CSharp, true, "debug")]
		[TestCase(ScriptLanguages.VisualBasic, false, "release")]
		[TestCase(ScriptLanguages.VisualBasic, true, "debug")]
		public void CompileWithDebugDefinesTheDebugSymbol(ScriptLanguages language, bool withDebug, string expected)
		{
			var script = (language == ScriptLanguages.CSharp ? DebugSymbolScript : VisualBasicDebugSymbolScript);
			var source = ScriptAction.ComposeSource(language, ClientNamespace, script, String.Empty);

			var assembly = ScriptCompiler.Compile(language, source, ClientReferencePaths(), withDebug);
			ExecuteScript(assembly);

			Assert.That(ReadResult(assembly), Is.EqualTo(expected));
		}

		/// <summary>
		/// One source compiled twice with different reference lists is two compilations. Before the cache was keyed on
		/// the reference list, the language and the debug flag as well as the source, the second compilation here got
		/// the first one's cached *failure* - a failed compile being cached and re-raised - so a script action whose
		/// references were right never compiled, and reported an error about an assembly it did list.
		/// </summary>
		/// <remarks>
		/// The first list cannot satisfy the source because it shadows the client assembly: an entry the caller
		/// supplies wins over the platform's by simple assembly name, so a file of another assembly's bytes under the
		/// client's file name leaves the template's own base class <c>ScriptBase</c> unfindable. The second list is the
		/// real one.
		/// </remarks>
		[Test]
		public void CacheTellsScriptsApartByReferenceList()
		{
			// The script is beside the point here; what matters is that one source is compiled against two lists.
			var source = ComposeCSharp(String.Empty);

			var shadowed = new List<string> { ShadowedClientAssemblyPath() };
			shadowed.AddRange(ClientReferencePaths());

			Assert.Throws<ClientException>(() => ScriptCompiler.Compile(ScriptLanguages.CSharp, source, shadowed, false));

			var assembly = ScriptCompiler.Compile(ScriptLanguages.CSharp, source, ClientReferencePaths(), false);
			Assert.That(assembly.GetType("Script", false, false), Is.Not.Null);

			// The other direction of the same key, and the half a hand-written Equals and GetHashCode can get wrong
			// without any visible symptom: an equal source and an equal reference list are one compilation, not a fresh
			// assembly loaded on every execution.
			Assert.That
			(
				ScriptCompiler.Compile(ScriptLanguages.CSharp, source, ClientReferencePaths(), false),
				Is.SameAs(assembly)
			);
		}

		/// <summary>
		/// The reproduction of a defect <c>ui-windows-client-runs</c> met on a form carrying a <c>texteditor</c>: the
		/// node-field walk declared a field of each node's own class, that class is not public, and the whole script
		/// failed to compile with CS0122 - so one such element stopped every script action on the form from running.
		/// </summary>
		/// <remarks>
		/// Composed and compiled the way a form's own script is, because that is where the error came out; the field
		/// declaration is written out here rather than walked for, because what this reproduces is about one node class
		/// and holding it needs no document. Reverting <see cref="ScriptAction.ScriptVisibleType"/> to the node's own
		/// type fails this case, and in <see cref="FormDocumentScriptTest"/> the one shipped document that carries both
		/// a <c>texteditor</c> and a script.
		/// </remarks>
		[Test]
		public void AScriptCompilesOnAFormCarryingANodeWhoseClassIsNotPublic()
		{
			Type nodeType = NodeTypes.Load().GetClassType("texteditor");
			Assert.That(nodeType.IsVisible, Is.False, "texteditor's class is the non-public one this case is about");

			Type declaredType = ScriptAction.ScriptVisibleType(nodeType);
			Assert.That(declaredType.IsVisible, Is.True, declaredType.FullName);
			Assert.That(declaredType.IsAssignableFrom(nodeType), Is.True, "the declared type must hold the node");

			var declarations = String.Format("public {0} NotesEditor;\r\n", declaredType.FullName);
			var source = ScriptAction.ComposeSource(ScriptLanguages.CSharp, ClientNamespace, "NotesEditor.Title = \"set by the script\";", declarations);

			var paths = ClientReferencePaths();
			paths.Add(nodeType.Assembly.Location);
			foreach (var name in nodeType.Assembly.GetReferencedAssemblies())
				paths.Add(Assembly.Load(name).Location);

			Assert.DoesNotThrow(() => ScriptCompiler.Compile(ScriptLanguages.CSharp, source, paths, false));
		}

		/// <summary> The namespace the template imports, which for a form's own compile is the action class's own. </summary>
		private static string ClientNamespace
		{
			get { return typeof(ScriptAction).Namespace; }
		}

		private static string ComposeCSharp(string script)
		{
			return ScriptAction.ComposeSource(ScriptLanguages.CSharp, ClientNamespace, script, String.Empty);
		}

		/// <summary>
		/// What <see cref="ScriptAction"/> computes for itself, less the part that needs a form: the client assembly
		/// and the assemblies it references. A running form adds to that every assembly in the node-type table and the
		/// assembly of every node type it declared a field for.
		/// </summary>
		private static List<string> ClientReferencePaths()
		{
			var assembly = typeof(ScriptAction).Assembly;
			var paths = new List<string>();
			foreach (var name in assembly.GetReferencedAssemblies())
				paths.Add(Assembly.Load(name).Location);
			paths.Add(assembly.Location);
			return paths;
		}

		/// <summary>
		/// A copy of this test assembly under the client assembly's file name, for the case above. It is left behind:
		/// metadata is read through a memory-mapped file that stays open for the life of the process, so the copy
		/// cannot be deleted once it has been compiled against. The next run overwrites it.
		/// </summary>
		private static string ShadowedClientAssemblyPath()
		{
			var folder = Path.Combine(Path.GetTempPath(), "Dataphor.Tests", "ScriptCompilerTest");
			Directory.CreateDirectory(folder);
			var path = Path.Combine(folder, Path.GetFileName(typeof(ScriptAction).Assembly.Location));
			File.Copy(typeof(ScriptCompilerTest).Assembly.Location, path, true);
			return path;
		}

		/// <summary>
		/// Instantiates the generated class and runs it, as <c>ScriptAction.InternalExecute</c> does. The action handed
		/// to it is a <see cref="ScriptAction"/> with no owner, which is all <see cref="ScriptBase"/> asks for: it
		/// reads the action's host node and its parent form and interface, and an un-owned node has none of the three.
		/// </summary>
		private static void ExecuteScript(Assembly assembly)
		{
			using (var action = new ScriptAction())
			{
				var script = (ScriptBase)Activator.CreateInstance(assembly.GetType("Script", true, false), new object[] { action });
				script.Execute(null, null);
			}
		}

		private static string ReadResult(Assembly assembly)
		{
			var field = assembly.GetType("Script", true, false).GetField("Result", BindingFlags.Static | BindingFlags.Public);
			Assert.That(field, Is.Not.Null, "The script did not declare the field the case reads its result from.");
			return (string)field.GetValue(null);
		}
	}
}
