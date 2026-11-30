/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.Dataphoria;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The development environment's resources: every form's own resource set, the two message tables, and the four
	/// images it loads by hard-coded manifest name. Same subject and same reason as <see cref="ControlResourceTest"/>
	/// and <see cref="WindowsClientResourceTest"/> - nothing in a build notices a renamed resource, and the effect in
	/// the shipped environment is a window whose captions and icons silently come back empty.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The names are what the <c>DependentUpon</c> metadata in the project file buys: with
	/// <c>EmbeddedResourceUseDependentUponConvention</c> false a resource takes the namespace and name of the first
	/// class in the file that metadata points at, rather than its own folder. Drop the metadata and twenty-one
	/// resources are renamed, no <c>ComponentResourceManager(typeof(TheForm))</c> finds one, and nothing fails until a
	/// window opens.
	/// </para>
	/// <para>
	/// The five debugger views are where that matters most, and where ui-dataphoria-project's own planning measurement
	/// was wrong: <c>Debug\StackView.cs</c> and its four siblings declare their classes in
	/// <c>Alphora.Dataphor.Dataphoria</c>, not in <c>...Dataphoria.Debug</c>, so their resources carry no
	/// <c>Debug.</c> segment even though the files sit in a <c>Debug</c> folder. That is exactly what their designer
	/// files ask for, and exactly what the folder-based convention would get wrong.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class DataphoriaResourceTest
	{
		private const string Prefix = "Alphora.Dataphor.Dataphoria.";

		/// <summary>The 25 names the legacy project produced, sorted ordinal.</summary>
		private static readonly string[] _expectedManifestResourceNames =
		{
			Prefix + "AboutForm.resources",
			Prefix + "Analyzer.Analyzer.resources",
			Prefix + "BaseForm.resources",
			// The five debugger views, named after their classes rather than their folder; see the remarks above.
			Prefix + "CallStackView.resources",
			Prefix + "Dataphoria.resources",
			Prefix + "DataphoriaException.resources",
			Prefix + "DebugProcessesView.resources",
			Prefix + "FormDesigner.CustomFormDesigner.resources",
			Prefix + "FormDesigner.DesignerTree.DesignerTree.resources",
			Prefix + "FormDesigner.FormDesigner.resources",
			Prefix + "FormDesigner.ToolBox.ToolBox.resources",
			Prefix + "General.resources",
			Prefix + "Images.Customize.bmp",
			Prefix + "Images.Edit.bmp",
			Prefix + "Images.EditCopy.bmp",
			Prefix + "Images.Rider.gif",
			Prefix + "MenuImages.resources",
			Prefix + "ProcessesView.resources",
			Prefix + "SessionsView.resources",
			Prefix + "StackView.resources",
			Prefix + "Strings.resources",
			Prefix + "TextEditor.D4CompletionDataProvider.resources",
			Prefix + "TextEditor.D4Editor.resources",
			Prefix + "TextEditor.ResultPanel.resources",
			Prefix + "TextEditor.TextEditor.resources"
		};

		/// <summary>
		/// Entries per resource set, measured on the converted assembly, as ControlResourceTest and
		/// WindowsClientResourceTest carry them: a per-set count is what notices one set quietly emptied, which a total
		/// over all 21 would miss whenever another set gained the same number of entries. The eleven zeroes are the
		/// windows whose resx holds nothing but the standard header; Strings and MenuImages are the two big ones, the
		/// message table the environment reads at run time and the toolbar bitmaps its designer files ask for.
		/// </summary>
		private static readonly Dictionary<string, int> _expectedResourceSetEntryCounts =
			new Dictionary<string, int>(StringComparer.Ordinal)
			{
				{ Prefix + "AboutForm", 3 },
				{ Prefix + "Analyzer.Analyzer", 1 },
				{ Prefix + "BaseForm", 0 },
				{ Prefix + "CallStackView", 0 },
				{ Prefix + "Dataphoria", 2 },
				{ Prefix + "DataphoriaException", 12 },
				{ Prefix + "DebugProcessesView", 0 },
				{ Prefix + "FormDesigner.CustomFormDesigner", 0 },
				{ Prefix + "FormDesigner.DesignerTree.DesignerTree", 0 },
				{ Prefix + "FormDesigner.FormDesigner", 4 },
				{ Prefix + "FormDesigner.ToolBox.ToolBox", 2 },
				{ Prefix + "General", 4 },
				{ Prefix + "MenuImages", 51 },
				{ Prefix + "ProcessesView", 1 },
				{ Prefix + "SessionsView", 0 },
				{ Prefix + "StackView", 0 },
				{ Prefix + "Strings", 118 },
				{ Prefix + "TextEditor.D4CompletionDataProvider", 1 },
				{ Prefix + "TextEditor.D4Editor", 0 },
				{ Prefix + "TextEditor.ResultPanel", 0 },
				{ Prefix + "TextEditor.TextEditor", 2 }
			};

		/// <summary>
		/// The image lists the toolbars and trees draw from, across all the sets: an ImageList.ImageStream is
		/// binary-serialized content the modern resource reader has to accept, so the count is worth holding on its own.
		/// </summary>
		private const int ExpectedImageListStreamCount = 8;

		private static Assembly DataphoriaAssembly
		{
			get { return typeof(BaseTree).Assembly; }
		}

		[Test]
		public void TheManifestResourceNamesAreTheLegacyOnes()
		{
			Assert.That(DataphoriaAssembly.GetManifestResourceNames(), Is.EquivalentTo(_expectedManifestResourceNames));
		}

		/// <summary>
		/// Reads every entry of every resource set. A resx the modern reader rejects, or one quietly emptied, fails
		/// here; constructing the windows reaches only the entries their designer files ask for, and most of them need a
		/// server.
		/// </summary>
		[Test]
		public void EveryResourceSetReadsEveryEntry()
		{
			List<string> baseNames =
				DataphoriaAssembly.GetManifestResourceNames()
					.Where(name => name.EndsWith(".resources", StringComparison.Ordinal))
					.Select(name => name.Substring(0, name.Length - ".resources".Length))
					.ToList();

			Assert.That(baseNames, Is.EquivalentTo(_expectedResourceSetEntryCounts.Keys));

			int imageListStreams = 0;
			foreach (string baseName in baseNames)
			{
				ResourceManager manager = new ResourceManager(baseName, DataphoriaAssembly);
				int entries = 0;
				using (ResourceSet set = manager.GetResourceSet(CultureInfo.InvariantCulture, true, true))
				{
					Assert.That(set, Is.Not.Null, baseName);
					foreach (DictionaryEntry entry in set)
					{
						// Enumerating a ResourceSet deserializes each value, which is where a resource the modern reader
						// cannot read throws; touching the value as well leaves nothing to a lazy reader.
						Assert.That(entry.Key, Is.Not.Null, baseName);
						object value = null;
						Assert.DoesNotThrow(() => { value = entry.Value; }, baseName + " / " + entry.Key);
						if (((string)entry.Key).EndsWith(".ImageStream", StringComparison.Ordinal))
						{
							Assert.That(value, Is.InstanceOf<ImageListStreamer>(), baseName + " / " + entry.Key);
							imageListStreams++;
						}
						entries++;
					}
				}
				Assert.That(entries, Is.EqualTo(_expectedResourceSetEntryCounts[baseName]), baseName);
			}

			Assert.That(imageListStreams, Is.EqualTo(ExpectedImageListStreamCount));
		}

		/// <summary>
		/// The four images the environment loads by manifest name rather than through a resource set: the three toolbar
		/// bitmaps <c>Dataphoria.LoadBitmap</c> asks for, and the animation <c>D4Editor</c> shows while a script runs.
		/// A renamed or moved file leaves those null, and the script editor's one is an outright assertion failure at
		/// run time.
		/// </summary>
		[TestCase("Images.Customize.bmp")]
		[TestCase("Images.Edit.bmp")]
		[TestCase("Images.EditCopy.bmp")]
		[TestCase("Images.Rider.gif")]
		public void TheImagesReadByManifestNameAreThere(string name)
		{
			using (System.IO.Stream stream = DataphoriaAssembly.GetManifestResourceStream(Prefix + name))
			{
				Assert.That(stream, Is.Not.Null);
				Assert.That(stream.Length, Is.GreaterThan(0));
			}
		}

		/// <summary>
		/// The two tables the environment reads at run time are reached by the base names
		/// <c>Alphora.Dataphor.Dataphoria.Strings</c> and <c>...General</c>, hard-coded in Strings.Designer.cs and
		/// General.Designer.cs. Both generated classes are <c>internal</c>, which is why the names are spelled here
		/// rather than their properties called - and spelling them is the point: these are the names the environment
		/// asks by, so a resource renamed out from under one of them makes every caption in it empty, with nothing in a
		/// build to say so.
		/// </summary>
		[Test]
		public void TheTablesAnswerToTheNamesTheEnvironmentAsksBy()
		{
			ResourceManager strings = new ResourceManager(Prefix + "Strings", DataphoriaAssembly);
			Assert.That(strings.GetString("ObjectTree.RefreshMenuText"), Is.EqualTo("&Refresh"));

			ResourceManager general = new ResourceManager(Prefix + "General", DataphoriaAssembly);
			Assert.That(general.GetResourceSet(CultureInfo.InvariantCulture, true, true), Is.Not.Null);
		}

		/// <summary>
		/// The other direction, per key rather than per set. The three tables' accessor classes are checked in and
		/// maintained by hand - no Generator metadata in the project file regenerates Strings.Designer.cs,
		/// General.Designer.cs or DataphoriaException.Designer.cs from their resx - so an accessor can name a key its
		/// resx does not hold. A ResourceManager answers a missing name with null rather than throwing, so what reaches
		/// the user is an empty caption or an empty message and nothing in a build says why. The counts above hold the
		/// resx side of each table; this calls every accessor on the other side. Reflection, because all three classes
		/// are internal.
		/// </summary>
		[TestCase("Strings")]
		[TestCase("General")]
		[TestCase("DataphoriaException")]
		public void EveryAccessorOfATableResolves(string tableName)
		{
			Type table = DataphoriaAssembly.GetType(Prefix + tableName, true);
			int accessors = 0;

			Assert.Multiple
				(
					() =>
					{
						foreach (PropertyInfo property in table.GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
						{
							// ResourceManager and Culture are the class's own plumbing, not entries of the table.
							if ((property.Name == "ResourceManager") || (property.Name == "Culture"))
								continue;

							accessors++;
							object value = null;
							string name = tableName + "." + property.Name;
							Assert.DoesNotThrow(() => { value = property.GetValue(null); }, name);
							Assert.That(value, Is.Not.Null, name + " names a resource its resx does not hold");
						}
					}
				);

			// So that a reflection change which stops seeing the accessors fails rather than passes vacuously.
			Assert.That(accessors, Is.GreaterThan(0), tableName + " exposes no accessors to call");
		}
	}
}
