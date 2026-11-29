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

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The control library looks every message up at run time, by a manifest resource name hard-coded in
	/// <see cref="Strings"/> and <see cref="ControlsException"/>, so a renamed or dropped resource would not break the
	/// build - it would make every message in the library come back empty in a shipped form. These cases are what makes
	/// such a change a diff in this file instead.
	/// </summary>
	[TestFixture]
	public class ControlResourceTest
	{
		/// <summary>
		/// The 39 names the legacy project produced. Two are not the file names: Design\Editor.resx and
		/// Design\AdornExpressionDesigner.resx each take the first class in the file their DependentUpon metadata names,
		/// which is GridColumnNameEditor and TagCollectionEditor. That is the legacy MSBuild rule, kept by
		/// EmbeddedResourceUseDependentUponConvention=false in Directory.Build.props.
		/// </summary>
		private static readonly string[] _expectedManifestResourceNames =
		{
			"Alphora.Dataphor.DAE.Client.Controls.ControlsException.resources",
			"Alphora.Dataphor.DAE.Client.Controls.DBFileForm.resources",
			"Alphora.Dataphor.DAE.Client.Controls.Design.DesignException.resources",
			"Alphora.Dataphor.DAE.Client.Controls.Design.DownArrow.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Design.GridColumnNameEditor.resources",
			"Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditForm.resources",
			"Alphora.Dataphor.DAE.Client.Controls.Design.PasswordEdit.resources",
			"Alphora.Dataphor.DAE.Client.Controls.Design.TagCollectionEditor.resources",
			"Alphora.Dataphor.DAE.Client.Controls.Design.UpArrow.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBCheckBox.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBDateTextBox.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBGrid.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBGridColumn.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBImageAspect.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBLookup.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBLookupTextBox.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBNumericScrollBox.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBNumericTextBox.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBRadioButtonGroup.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBText.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBTextBox.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.DBTreeView.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.ImageAspect.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.IncrementalSearch.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.LookupPanel.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.RadioButtonGroup.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.ToolBar.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Icons.ToolBarButton.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Images.Calendar.png",
			"Alphora.Dataphor.DAE.Client.Controls.Images.Clip.png",
			"Alphora.Dataphor.DAE.Client.Controls.Images.DownButton.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Images.File.png",
			"Alphora.Dataphor.DAE.Client.Controls.Images.FileActive.png",
			"Alphora.Dataphor.DAE.Client.Controls.Images.Lookup.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Images.ScrollButton.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Images.SortBy.png",
			"Alphora.Dataphor.DAE.Client.Controls.Images.ThinGripper.png",
			"Alphora.Dataphor.DAE.Client.Controls.Images.UpButton.bmp",
			"Alphora.Dataphor.DAE.Client.Controls.Strings.resources"
		};

		/// <summary>
		/// Entries per resource set, measured on the converted assembly. The three empty ones are the forms whose resx
		/// holds nothing but the standard header; the rest are the message tables the library reads at run time, so an
		/// entry quietly disappearing from one of them is a message a user never sees.
		/// </summary>
		private static readonly Dictionary<string, int> _expectedResourceSetEntryCounts =
			new Dictionary<string, int>(StringComparer.Ordinal)
			{
				{ "Alphora.Dataphor.DAE.Client.Controls.ControlsException", 29 },
				{ "Alphora.Dataphor.DAE.Client.Controls.DBFileForm", 2 },
				{ "Alphora.Dataphor.DAE.Client.Controls.Design.DesignException", 13 },
				{ "Alphora.Dataphor.DAE.Client.Controls.Design.GridColumnNameEditor", 2 },
				{ "Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditForm", 0 },
				{ "Alphora.Dataphor.DAE.Client.Controls.Design.PasswordEdit", 0 },
				{ "Alphora.Dataphor.DAE.Client.Controls.Design.TagCollectionEditor", 0 },
				{ "Alphora.Dataphor.DAE.Client.Controls.Strings", 35 }
			};

		private static Assembly ControlsAssembly
		{
			get { return typeof(DBFile).Assembly; }
		}

		[Test]
		public void TheManifestResourceNamesAreTheLegacyOnes()
		{
			Assert.That(ControlsAssembly.GetManifestResourceNames(), Is.EquivalentTo(_expectedManifestResourceNames));
		}

		/// <summary>
		/// Reads every entry of every resource set. A resx the modern reader rejects, or one quietly emptied, fails here;
		/// constructing the controls does not reach them, the only resx with binary content belonging to DBFileForm,
		/// which has no parameterless constructor.
		/// </summary>
		[Test]
		public void EveryResourceSetReadsEveryEntry()
		{
			List<string> baseNames =
				ControlsAssembly.GetManifestResourceNames()
					.Where(name => name.EndsWith(".resources", StringComparison.Ordinal))
					.Select(name => name.Substring(0, name.Length - ".resources".Length))
					.ToList();

			Assert.That(baseNames, Is.EquivalentTo(_expectedResourceSetEntryCounts.Keys));

			foreach (string baseName in baseNames)
			{
				ResourceManager manager = new ResourceManager(baseName, ControlsAssembly);
				int entries = 0;
				using (ResourceSet set = manager.GetResourceSet(CultureInfo.InvariantCulture, true, true))
				{
					Assert.That(set, Is.Not.Null, baseName);
					foreach (DictionaryEntry entry in set)
					{
						// Enumerating a ResourceSet deserializes each value, which is where a resource the modern reader
						// cannot read throws; touching the value as well leaves nothing to a lazy reader.
						Assert.That(entry.Key, Is.Not.Null, baseName);
						Assert.DoesNotThrow(() => { object unused = entry.Value; }, baseName + " / " + entry.Key);
						entries++;
					}
				}
				Assert.That(entries, Is.EqualTo(_expectedResourceSetEntryCounts[baseName]), baseName);
			}
		}

		/// <summary>
		/// ControlsException looks its text up by the hard-coded base name
		/// Alphora.Dataphor.DAE.Client.Controls.ControlsException, so a renamed resource would leave every error in the
		/// library carrying the missing-resource fallback rather than its message.
		/// </summary>
		[Test]
		public void AControlsExceptionCarriesItsMessage()
		{
			Assert.That(new ControlsException(ControlsException.Codes.ViewNotActive).Message, Is.EqualTo("View not active."));
			Assert.That(Strings.Get("DBFile.Menu.OpenText"), Is.EqualTo("&Open"));
		}
	}
}
