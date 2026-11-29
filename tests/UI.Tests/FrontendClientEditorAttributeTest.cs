/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using System.Reflection;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;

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
	}
}
