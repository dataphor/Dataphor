/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.IO;
using System.Linq;
using System.Reflection;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

// The document-expression parser and its parts, by alias: the Windows client's namespace is not opened here because
// several of its type names collide with this fixture's own vocabulary.
using DocumentArgs = Alphora.Dataphor.Frontend.Client.Windows.DocumentArgs;
using DocumentExpression = Alphora.Dataphor.Frontend.Client.Windows.DocumentExpression;
using DocumentExpressionType = Alphora.Dataphor.Frontend.Client.Windows.DocumentType;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The design-time editors the two Frontend client assemblies ask for, which is what Dataphoria's property grid opens
	/// when someone edits a form. An <c>[Editor]</c> attribute that names a type nothing can find is not a build error:
	/// <see cref="System.ComponentModel.TypeDescriptor"/> silently falls back to the default editor, so a property that
	/// should offer a multi-line box offers a one-line one and nobody is told. These cases are what makes that a failure.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The same class of defect in the other attributes those assemblies carry for the designers belongs here too: an
	/// attribute that names something nothing can find costs the user a feature and tells nobody. <c>[DesignerImage]</c>
	/// is the second of them, below.
	/// </para>
	/// <para>
	/// The two assemblies spell their attributes differently and both spellings have to work.
	/// <c>Alphora.Dataphor.Frontend.Client</c> names every editor as a string, because the editors live in assemblies it
	/// must not reference; a string is resolved through <see cref="Type.GetType(string)"/>, which searches only the
	/// calling assembly and the core library, so a name that omits its assembly resolves to nothing.
	/// <c>Alphora.Dataphor.Frontend.Client.Windows</c> does reference the control library and names them with
	/// <c>typeof</c>, whose <c>EditorTypeName</c> comes back assembly-qualified with a version - which is why the
	/// assembly is compared by simple name below rather than by the end of the string.
	/// </para>
	/// <para>
	/// Each assembly also has attributes naming Dataphoria's own <c>DocumentExpressionUIEditor</c>, which no test process
	/// can load. Those are recorded per assembly and asserted both ways, so that a tenth unresolvable attribute in the
	/// Windows client is a failure rather than a quiet pass.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class FrontendClientEditorAttributeTest
	{
		private const string ControlsAssemblyName = "Alphora.Dataphor.DAE.Client.Controls";

		/// <summary>One assembly under test: what to call it, where its types are, and which of its attributes cannot resolve here.</summary>
		public sealed class EditedAssembly
		{
			public EditedAssembly(Type marker, string[] unresolvable)
			{
				Assembly = marker.Assembly;
				Unresolvable = unresolvable;
			}

			public Assembly Assembly { get; }

			/// <summary>The properties whose editor is in an assembly this process cannot load, as "DeclaringType.Property".</summary>
			public string[] Unresolvable { get; }

			public override string ToString() => Assembly.GetName().Name;
		}

		public static IEnumerable<EditedAssembly> EditedAssemblies()
		{
			// The four here and the nine below all name Alphora.Dataphor.Dataphoria.DocumentExpressionUIEditor, the editor
			// that opens a document expression. Dataphoria is the only assembly that has it, and it is a program rather
			// than a library this suite can reference, so these are the attributes no test can resolve.
			yield return new EditedAssembly
			(
				typeof(INode),
				new[]
				{
					"LookupAction.Document",
					"ScriptAction.ScriptDocument",
					"SetNextRequestAction.Document",
					"ShowFormAction.Document"
				}
			);
			yield return new EditedAssembly
			(
				typeof(Alphora.Dataphor.Frontend.Client.Windows.Session),
				new[]
				{
					"Frame.Document",
					"FrameInterface.BackgroundImage",
					"FrameInterface.IconImage",
					"FormInterface.BackgroundImage",
					"FormInterface.IconImage",
					"LookupBase.Document",
					"NotebookFramePage.Document",
					"SequenceColumn.Image",
					"StaticImage.Image"
				}
			);
		}

		/// <summary>Every property in the assembly that asks for a design-time editor, by declaring type.</summary>
		private static IEnumerable<KeyValuePair<Type, PropertyInfo>> EditedProperties(Assembly assembly)
		{
			foreach (Type type in assembly.GetTypes())
				foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
					if (Attribute.IsDefined(property, typeof(EditorAttribute), false))
						yield return new KeyValuePair<Type, PropertyInfo>(type, property);
		}

		private static EditorAttribute EditorOf(PropertyInfo property)
		{
			return (EditorAttribute)Attribute.GetCustomAttribute(property, typeof(EditorAttribute), false);
		}

		private static string Name(KeyValuePair<Type, PropertyInfo> edited)
		{
			return edited.Key.Name + "." + edited.Value.Name;
		}

		/// <summary>The simple name of the assembly the editor's type name names, or null where it names none.</summary>
		private static string EditorAssemblyName(PropertyInfo property)
		{
			string[] parts = EditorOf(property).EditorTypeName.Split(',');
			return parts.Length < 2 ? null : parts[1].Trim();
		}

		/// <summary>
		/// The editor name must carry its assembly. Three attributes in the client-neutral assembly did not -
		/// Source.BeginScript, Source.EndScript and ShowFormAction.Filter named MultiLineEditor on its own while their
		/// siblings named it with the control library - and two in the Windows client did, Frame.Filter and
		/// NotebookFramePage.Filter, which now name it with <c>typeof</c> as their siblings there always did. Each of
		/// those five got the default single-line editor in a property grid rather than the multi-line one asked for.
		/// </summary>
		[TestCaseSource(nameof(EditedAssemblies))]
		public void EveryEditorNamesItsAssembly(EditedAssembly edited)
		{
			Assert.That
			(
				EditedProperties(edited.Assembly)
					.Where(property => EditorAssemblyName(property.Value) == null)
					.Select(property => Name(property) + ": " + EditorOf(property.Value).EditorTypeName),
				Is.Empty
			);
		}

		/// <summary>
		/// And every attribute whose editor this process can load resolves through <see cref="TypeDescriptor"/> to the
		/// type it names. The complement - the attributes naming Dataphoria - is asserted against the recorded list, so
		/// the two together account for every attribute in the assembly.
		/// </summary>
		[TestCaseSource(nameof(EditedAssemblies))]
		public void EveryControlLibraryEditorResolves(EditedAssembly edited)
		{
			List<KeyValuePair<Type, PropertyInfo>> properties = EditedProperties(edited.Assembly).ToList();

			Assert.That
			(
				properties.Where(property => EditorAssemblyName(property.Value) != ControlsAssemblyName).Select(Name),
				Is.EquivalentTo(edited.Unresolvable)
			);

			List<KeyValuePair<Type, PropertyInfo>> resolvable =
				properties.Where(property => EditorAssemblyName(property.Value) == ControlsAssemblyName).ToList();
			Assert.That(resolvable, Is.Not.Empty, "no property names an editor in " + ControlsAssemblyName);

			foreach (KeyValuePair<Type, PropertyInfo> property in resolvable)
			{
				string name = Name(property);
				PropertyDescriptor descriptor = TypeDescriptor.GetProperties(property.Key)[property.Value.Name];
				Assert.That(descriptor, Is.Not.Null, name);
				object editor = descriptor.GetEditor(typeof(UITypeEditor));
				Assert.That(editor, Is.Not.Null, name);
				Assert.That(editor.GetType().FullName, Is.EqualTo(EditorOf(property.Value).EditorTypeName.Split(',')[0]), name);
				Assert.That(editor.GetType().Assembly.GetName().Name, Is.EqualTo(ControlsAssemblyName), name);
			}
		}

		#region DesignerImage

		/// <summary>The one operator a node picture is named with, and the only document expression this test understands.</summary>
		private const string ImageOperatorName = "Image";

		/// <summary>The prefix every node picture's document name carries, which is what makes the reverse direction below a closed set.</summary>
		private const string NodeImagePrefix = "Nodes.";

		/// <summary>
		/// Node pictures the Frontend library ships that no <c>[DesignerImage]</c> names, each with why it is not a
		/// failure. Both have been unclaimed for the whole of this repository's history - no revision names either of
		/// them in an expression - so they are leftovers of node types that never shipped here rather than pictures a
		/// rename lost: the notebook's framed page is <c>Nodes.NotebookFramePage</c> and the grid's is <c>Nodes.Grid</c>.
		/// They stay because an application's own node class may name a library document, which is the whole point of
		/// naming pictures as documents rather than as resources.
		/// </summary>
		// NOTE: this list is compared against every library that names a picture, because only the Frontend library
		// ships any today. A second library shipping its own Nodes.* documents will fail the check below even with
		// every one of its pictures claimed; give each exception a library name then.
		private static readonly string[] _unclaimedNodeImages = new[] { "Nodes.FramePage", "Nodes.Table" };

		/// <summary>Every type in the assembly that names a designer picture, and the expression it names it with.</summary>
		private static IEnumerable<KeyValuePair<Type, string>> ImagedTypes(Assembly assembly)
		{
			foreach (Type type in assembly.GetTypes())
				foreach (DesignerImageAttribute attribute in type.GetCustomAttributes(typeof(DesignerImageAttribute), false))
					yield return new KeyValuePair<Type, string>(type, attribute.ImageExpression);
		}

		/// <summary>
		/// The library and document an expression names, or null where it is not a document expression naming
		/// <see cref="ImageOperatorName"/>. Parsed with the client's own <c>DocumentExpression</c>, which is the D4
		/// parser - so a malformed expression is a parse failure here rather than a silently blank icon at run time.
		/// </summary>
		private static DocumentArgs ImageDocument(string expression)
		{
			var parsed = new DocumentExpression(expression);
			if ((parsed.Type != DocumentExpressionType.Document) || (parsed.DocumentArgs.OperatorName != ImageOperatorName))
				return null;
			return parsed.DocumentArgs;
		}

		/// <summary>
		/// Whether the library ships that document, by the server's own rule: a document named <c>Nodes.Action</c> of
		/// type <c>png</c> is the file <c>Nodes.Action.png</c> in the library's <c>Documents</c> folder
		/// (<c>Document.GetFileName</c> in the Frontend device). The expression does not say the type, so any extension
		/// counts - it is the document name that has to be there.
		/// </summary>
		private static bool LibraryHasDocument(string libraryName, string documentName)
		{
			string directory = TestRepository.Resolve("libraries/" + libraryName + "/Documents");
			if (!Directory.Exists(directory))
				return false;
			return
				Directory.EnumerateFiles(directory, documentName + ".*")
					.Any(file => String.Equals(Path.GetFileNameWithoutExtension(file), documentName, StringComparison.OrdinalIgnoreCase));
		}

		/// <summary>The node pictures a library ships, as document names.</summary>
		private static IEnumerable<string> NodeImageDocuments(string libraryName)
		{
			string directory = TestRepository.Resolve("libraries/" + libraryName + "/Documents");
			if (!Directory.Exists(directory))
				return new string[0];
			return
				Directory.EnumerateFiles(directory, NodeImagePrefix + "*")
					.Select(Path.GetFileNameWithoutExtension)
					.Where(name => name.StartsWith(NodeImagePrefix, StringComparison.Ordinal))
					.Distinct(StringComparer.OrdinalIgnoreCase);
		}

		/// <summary>
		/// The pictures the designer draws beside a node - in the palette and in the node tree - are named as document
		/// expressions rather than as resources, so that an application's own node classes can name their own. Nothing
		/// resolves them until a designer is open against a server, and nothing reports a failure when it does: a
		/// picture that is not there leaves the row blank, with no exception and no warning. So the two sides are
		/// counted against each other here instead, where neither a server nor an eye is needed.
		/// </summary>
		/// <remarks>
		/// Both directions. Forward catches a renamed or deleted picture, which costs every node of that type its icon.
		/// Reverse catches a picture no node type claims, which is a library shipping bytes nobody asks for; the two
		/// that are deliberately unclaimed are recorded in <see cref="_unclaimedNodeImages"/> with their reason, and a
		/// third one appearing is a failure rather than a quiet pass.
		/// </remarks>
		[Test]
		public void EveryDesignerImageNamesADocumentTheLibraryShips()
		{
			List<KeyValuePair<Type, string>> imaged =
				EditedAssemblies().SelectMany(edited => ImagedTypes(edited.Assembly)).ToList();
			Assert.That(imaged, Is.Not.Empty, "no type in either client assembly names a designer picture");

			var named = new List<DocumentArgs>();
			var failures = new List<string>();
			foreach (KeyValuePair<Type, string> entry in imaged)
			{
				DocumentArgs document;
				try
				{
					document = ImageDocument(entry.Value);
				}
				catch (Exception exception)
				{
					failures.Add(entry.Key.Name + ": " + entry.Value + " does not parse: " + exception.Message);
					continue;
				}
				if (document == null)
					failures.Add(entry.Key.Name + ": " + entry.Value + " is not an " + ImageOperatorName + "() document expression");
				else if (!LibraryHasDocument(document.LibraryName, document.DocumentName))
					failures.Add(entry.Key.Name + ": " + entry.Value + " names no document in library " + document.LibraryName);
				else
					named.Add(document);
			}
			Assert.That(failures, Is.Empty);

			foreach (string libraryName in named.Select(document => document.LibraryName).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
			{
				string library = libraryName;
				IEnumerable<string> claimed =
					named.Where(document => String.Equals(document.LibraryName, library, StringComparison.OrdinalIgnoreCase))
						.Select(document => document.DocumentName);
				Assert.That
				(
					NodeImageDocuments(library).Except(claimed, StringComparer.OrdinalIgnoreCase),
					Is.EquivalentTo(_unclaimedNodeImages),
					"the node pictures library " + library + " ships that no [DesignerImage] names"
				);
			}
		}

		#endregion

		#region ListInDesigner

		/// <summary>
		/// The palette lists a node type unless <c>[ListInDesigner(false)]</c> says not to, which
		/// <c>ToolBox.IsTypeListed</c> reads. Its setter assigned the property rather than the field until 2026-11-30
		/// and recursed until the stack ran out - and a stack overflow cannot be caught, so anything that set it took
		/// the process down rather than raising. Nothing in the program sets it, which is why no run ever found it;
		/// this is the reproduction.
		/// </summary>
		[Test]
		public void ListInDesignerIsSettable()
		{
			var attribute = new ListInDesignerAttribute(false);
			attribute.IsListed = true;
			Assert.That(attribute.IsListed, Is.True);
		}

		#endregion
	}
}
