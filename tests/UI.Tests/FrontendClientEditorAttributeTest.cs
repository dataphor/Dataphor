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
	/// The design-time editors the client-neutral Frontend assembly asks for. Every one of its <c>[Editor]</c> attributes
	/// names its editor as a string rather than with <c>typeof</c>, because the editors live in assemblies this one must
	/// not reference: a Windows control library and Dataphoria. A string is resolved by
	/// <see cref="System.ComponentModel.TypeDescriptor"/> at run time through <see cref="Type.GetType(string)"/>, which
	/// searches only the calling assembly and the core library - so a name that omits its assembly resolves to nothing and
	/// the property grid silently shows the default editor instead. Nothing in a build notices; these cases do.
	/// </summary>
	[TestFixture]
	public class FrontendClientEditorAttributeTest
	{
		private const string ControlsAssemblyName = "Alphora.Dataphor.DAE.Client.Controls";

		/// <summary>Every property in the assembly that asks for a design-time editor, by declaring type.</summary>
		private static IEnumerable<KeyValuePair<Type, PropertyInfo>> EditedProperties()
		{
			foreach (Type type in typeof(INode).Assembly.GetTypes())
				foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
					if (Attribute.IsDefined(property, typeof(EditorAttribute), false))
						yield return new KeyValuePair<Type, PropertyInfo>(type, property);
		}

		private static EditorAttribute EditorOf(PropertyInfo property)
		{
			return (EditorAttribute)Attribute.GetCustomAttribute(property, typeof(EditorAttribute), false);
		}

		/// <summary>
		/// The editor name must carry its assembly. Three attributes did not - Source.BeginScript, Source.EndScript and
		/// ShowFormAction.Filter named MultiLineEditor on its own while their siblings named it with the control library -
		/// so those three properties got the default single-line editor in Dataphoria's property grid rather than the
		/// multi-line one the attribute asks for.
		/// </summary>
		[Test]
		public void EveryEditorNamesItsAssembly()
		{
			List<string> unqualified =
				EditedProperties()
					.Where(edited => EditorOf(edited.Value).EditorTypeName.Split(',').Length < 2)
					.Select(edited => edited.Key.Name + "." + edited.Value.Name + ": " + EditorOf(edited.Value).EditorTypeName)
					.ToList();
			Assert.That(unqualified, Is.Empty);
		}

		/// <summary>
		/// And the ones whose editor is in the control library resolve to it. The rest name Dataphoria's document-expression
		/// editor, which only Dataphoria can load, so the case above is all that can be asserted of those.
		/// </summary>
		[Test]
		public void EveryControlLibraryEditorResolves()
		{
			List<KeyValuePair<Type, PropertyInfo>> edited =
				EditedProperties()
					.Where(property => EditorOf(property.Value).EditorTypeName.EndsWith("," + ControlsAssemblyName, StringComparison.Ordinal))
					.ToList();
			Assert.That(edited, Is.Not.Empty, "no property names an editor in " + ControlsAssemblyName);

			foreach (KeyValuePair<Type, PropertyInfo> property in edited)
			{
				string name = property.Key.Name + "." + property.Value.Name;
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
