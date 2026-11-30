/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

using NUnit.Framework;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Every image this product loads by a manifest resource name written out in its source resolves in the assembly
	/// that asks for it.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The asking side, where <see cref="ControlResourceTest"/>, <see cref="DataphoriaResourceTest"/> and
	/// <see cref="WindowsClientResourceTest"/> each record the embedded side. Recording what an assembly embeds does not
	/// catch a caller asking for a name that assembly does not have, and nothing in a build does either: a
	/// <c>GetManifestResourceStream</c> that does not match answers null rather than failing, and the usual next
	/// statement is a <c>Bitmap</c> or <c>Icon</c> constructor, which throws <c>ArgumentNullException</c> the first time
	/// the window carrying the image is opened.
	/// </para>
	/// <para>
	/// Found by review of <c>ui-dataphoria-dpi-mode</c>, and this case is the reproduction: the order and key definition
	/// editors in <c>DAE.Client.Controls/Design/Editor.cs</c> asked for their two arrow bitmaps under
	/// <c>Alphora.Dataphor.DAE.Design.</c>, the root namespace of the legacy assembly that folder used to live in, and
	/// so neither dialog could be constructed at all. Those were the only four stale names in the tree; the pass stays
	/// because the next renamed folder or root namespace is silent in exactly the same way.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class HardCodedResourceNameTest
	{
		private const string SourceRoot = "src/windows";

		/// <summary>
		/// The assemblies this fixture can look in: the three Windows Forms assemblies <c>UI.Tests</c> references.
		/// </summary>
		private static readonly string[] _assemblies =
		{
			"Alphora.Dataphor.DAE.Client.Controls",
			"Alphora.Dataphor.Frontend.Client.Windows",
			"Dataphoria"
		};

		/// <summary>
		/// The names whose own assembly is not one of the three above, recorded rather than skipped so that a fourth
		/// program starting to load images this way is a diff here instead of going unchecked.
		/// </summary>
		/// <remarks>
		/// All six belong to the service configuration utility, which <c>UI.Tests</c> does not reference. Give this
		/// fixture that reference and the six move out of this list and into the pass.
		/// </remarks>
		private static readonly string[] _inAnAssemblyNotReferencedHere =
		{
			"Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Running.gif",
			"Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Running.ico",
			"Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Stopped.gif",
			"Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Stopped.ico",
			"Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Unavailable.gif",
			"Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Unavailable.ico"
		};

		/// <summary> A string literal that looks like one of this product's manifest resource names for an image. </summary>
		private static readonly Regex _resourceName =
			new Regex(@"""(Alphora\.Dataphor\.[A-Za-z0-9_.]+\.(?:bmp|png|ico|gif|jpg))""", RegexOptions.Compiled);

		[Test]
		public void EveryHardCodedResourceNameResolves()
		{
			List<string> embedded = new List<string>();
			foreach (string assembly in _assemblies)
				embedded.AddRange(Assembly.Load(assembly).GetManifestResourceNames());

			List<string> unresolved = new List<string>();
			List<string> elsewhere = new List<string>();

			foreach (string path in WindowsSources())
				foreach (string line in File.ReadAllLines(path))
				{
					// A line comment is prose rather than a lookup, and prose quoting a name it is explaining - the remarks on
					// OrderDefinitionEdit.LoadBitmap quote the stale name this pass was written for - would otherwise fail it. A
					// name inside a /* */ block is not skipped; nothing in this tree puts one there.
					if (line.TrimStart().StartsWith("//", StringComparison.Ordinal))
						continue;

					foreach (Match match in _resourceName.Matches(line))
					{
						string name = match.Groups[1].Value;
						if (embedded.Contains(name))
							continue;
						if (_inAnAssemblyNotReferencedHere.Contains(name))
							elsewhere.Add(name);
						else
							unresolved.Add(RepositoryRelative(path) + ": " + name);
					}
				}

			Assert.Multiple
			(
				() =>
				{
					Assert.That(unresolved, Is.Empty, "hard-coded resource names, by source, that no assembly here embeds");
					Assert.That(elsewhere.Distinct(), Is.EquivalentTo(_inAnAssemblyNotReferencedHere), "names whose assembly this fixture does not reference");
				}
			);
		}

		/// <summary> Sources as checked in: a build output under obj or bin is a copy and would be counted twice. </summary>
		private static IEnumerable<string> WindowsSources()
		{
			char separator = Path.DirectorySeparatorChar;
			return
				Directory.EnumerateFiles(TestRepository.Resolve(SourceRoot), "*.cs", SearchOption.AllDirectories)
					.Where(path => !path.Contains(separator + "obj" + separator) && !path.Contains(separator + "bin" + separator))
					.OrderBy(path => path, StringComparer.Ordinal);
		}

		private static string RepositoryRelative(string path)
		{
			return Path.GetRelativePath(TestRepository.Directory, path).Replace(Path.DirectorySeparatorChar, '/');
		}
	}
}
