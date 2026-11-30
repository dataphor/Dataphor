/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Resources;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The Windows client's resources: the two tables it reads by hard-coded base name, the images its forms draw from,
	/// and every form's own resource set. Same subject and same reason as <see cref="ControlResourceTest"/>, one assembly
	/// over - nothing in a build notices a renamed resource, and the effect in a shipped client is a form whose captions
	/// and icons silently come back empty.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The names with no <c>.Forms.</c> or <c>.TextEditor.</c> in them are what the <c>DependentUpon</c> metadata in the
	/// project file buys: with <c>EmbeddedResourceUseDependentUponConvention</c> false, a resource takes the name of the
	/// first class in the file that metadata points at, and every form class here is in the root namespace rather than a
	/// <c>.Forms</c> one. Drop the metadata and those eleven resources are renamed, no
	/// <c>ComponentResourceManager(typeof(TheForm))</c> finds one, and nothing fails until a form opens. That is the
	/// thing a future project-file edit can break silently, and this list is what makes it a failure here instead.
	/// </para>
	/// <para>
	/// One of the twenty-four names is not a resx of this project: <c>...Windows.g.resources</c> is the WPF build's own,
	/// holding the compiled <c>schedule.baml</c> that <c>Schedule.cs</c> loads over a pack URI. It is in the list because
	/// losing <c>UseWPF</c> would take it away, and the scheduler with it.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class WindowsClientResourceTest
	{
		private const string Prefix = "Alphora.Dataphor.Frontend.Client.Windows.";

		/// <summary>The 24 names the legacy project produced, sorted ordinal.</summary>
		private static readonly string[] _expectedManifestResourceNames =
		{
			Prefix + "ApplicationListForm.resources",
			Prefix + "BaseForm.resources",
			Prefix + "DialogForm.resources",
			Prefix + "EditAliasForm.resources",
			Prefix + "EditFilterForm.resources",
			Prefix + "EditInstanceForm.resources",
			Prefix + "ErrorListForm.resources",
			Prefix + "ErrorListView.resources",
			Prefix + "ExceptionForm.resources",
			Prefix + "FindReplaceForm.resources",
			Prefix + "General.resources",
			Prefix + "ImageCaptureForm.resources",
			Prefix + "Images.Accept.png",
			Prefix + "Images.Close.png",
			Prefix + "Images.Collapse.png",
			Prefix + "Images.Expand.png",
			Prefix + "Images.Reject.png",
			Prefix + "Images.Stop.ico",
			Prefix + "Images.Warning.ico",
			Prefix + "ServerConnectForm.resources",
			Prefix + "StatusForm.resources",
			Prefix + "Strings.resources",
			Prefix + "WinClient.ico",
			Prefix + "g.resources"
		};

		/// <summary>
		/// Entries per resource set, measured on the converted assembly. The five empty ones are the forms whose resx
		/// holds nothing but the standard header. Three of the others carry binary content the modern resx reader has to
		/// accept: <c>ErrorListView</c> and <c>ServerConnectForm</c> each hold an <c>ImageList.ImageStream</c>, and
		/// <c>Strings</c> holds the file reference to <c>Images\NoPhoto.png</c>.
		/// </summary>
		private static readonly Dictionary<string, int> _expectedResourceSetEntryCounts =
			new Dictionary<string, int>(StringComparer.Ordinal)
			{
				{ Prefix + "ApplicationListForm", 0 },
				{ Prefix + "BaseForm", 2 },
				{ Prefix + "DialogForm", 0 },
				{ Prefix + "EditAliasForm", 1 },
				{ Prefix + "EditFilterForm", 1 },
				{ Prefix + "EditInstanceForm", 0 },
				{ Prefix + "ErrorListForm", 1 },
				{ Prefix + "ErrorListView", 1 },
				{ Prefix + "ExceptionForm", 2 },
				{ Prefix + "FindReplaceForm", 0 },
				{ Prefix + "General", 1 },
				{ Prefix + "ImageCaptureForm", 0 },
				{ Prefix + "ServerConnectForm", 5 },
				{ Prefix + "StatusForm", 1 },
				{ Prefix + "Strings", 24 },
				{ Prefix + "g", 1 }
			};

		private static Assembly WindowsClientAssembly
		{
			get { return typeof(Session).Assembly; }
		}

		[Test]
		public void TheManifestResourceNamesAreTheLegacyOnes()
		{
			Assert.That(WindowsClientAssembly.GetManifestResourceNames(), Is.EquivalentTo(_expectedManifestResourceNames));
		}

		/// <summary>
		/// Reads every entry of every resource set. A resx the modern reader rejects, or one quietly emptied, fails here;
		/// constructing the forms reaches only the entries their designer files ask for.
		/// </summary>
		[Test]
		public void EveryResourceSetReadsEveryEntry()
		{
			List<string> baseNames =
				WindowsClientAssembly.GetManifestResourceNames()
					.Where(name => name.EndsWith(".resources", StringComparison.Ordinal))
					.Select(name => name.Substring(0, name.Length - ".resources".Length))
					.ToList();

			Assert.That(baseNames, Is.EquivalentTo(_expectedResourceSetEntryCounts.Keys));

			foreach (string baseName in baseNames)
			{
				ResourceManager manager = new ResourceManager(baseName, WindowsClientAssembly);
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
		/// The two tables the client reads at run time are reached by the base names
		/// <c>Alphora.Dataphor.Frontend.Client.Windows.Strings</c> and <c>...General</c>, hard-coded in
		/// Strings.Designer.cs and General.Designer.cs. Both generated classes are <c>internal</c>, which is why the
		/// names are spelled here rather than their properties called - and spelling them is the point: these are the
		/// names the client asks by, so a resource renamed out from under one of them makes every caption in the client
		/// empty and every built-in picture null, with nothing in a build to say so.
		/// </summary>
		[Test]
		public void TheTablesAnswerToTheNamesTheClientAsksBy()
		{
			ResourceManager strings = new ResourceManager(Prefix + "Strings", WindowsClientAssembly);
			Assert.That(strings.GetString("CloseButtonText"), Is.EqualTo("&Close"));
			// NoPhoto is a ResXFileRef, read off disk at build time from beside the resx rather than stored in it as a
			// byte array, so what it needs is the file at Images\NoPhoto.png and not an item naming it: measured
			// 2026-11-29, a project carrying the reference and no <None> item for the file still embeds the Bitmap.
			// Moving or deleting the file is the change that would leave this null.
			Assert.That(strings.GetObject("NoPhoto"), Is.InstanceOf<Bitmap>());

			ResourceManager general = new ResourceManager(Prefix + "General", WindowsClientAssembly);
			Assert.That(general.GetObject("cogwheel"), Is.InstanceOf<Bitmap>());
		}

		/// <summary>
		/// The other direction, per key rather than per set, and the counterpart of
		/// DataphoriaResourceTest.EveryAccessorOfATableResolves. Strings.Designer.cs and General.Designer.cs are checked
		/// in and maintained by hand - no Generator metadata in the project file regenerates either from its resx - so an
		/// accessor can name a key its resx does not hold. A ResourceManager answers a missing name with null rather than
		/// throwing, so what reaches the user is an empty caption or a null picture and nothing in a build says why.
		/// Reflection, because both classes are internal.
		/// </summary>
		[TestCase("Strings")]
		[TestCase("General")]
		public void EveryAccessorOfATableResolves(string tableName)
		{
			Type table = WindowsClientAssembly.GetType(Prefix + tableName, true);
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
