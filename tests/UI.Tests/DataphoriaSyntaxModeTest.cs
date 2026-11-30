/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Linq;

using NUnit.Framework;

using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The script editor's syntax-highlighting definitions, as deployment files: that the runtime layout holds exactly the
	/// .xshd files the development environment's source tree does, beside the program, under their bare names.
	/// </summary>
	/// <remarks>
	/// Dataphoria's constructor registers a <c>FileSyntaxModeProvider</c> over <c>PathUtility.GetBinDirectory()</c>
	/// (<c>AppContext.BaseDirectory</c>), which scans that one folder for <c>*.xshd</c>. A definition that is not there is
	/// not an error - the editor opens with no colouring at all - and nothing in a build notices, which is why this is
	/// asserted both ways: a definition the layout is missing is a broken editor, and one the layout holds that the tree no
	/// longer has is a stale file a mirrored layout should have deleted. Until ui-dataphoria-layout the only thing that put
	/// these five anywhere was a hand-written list of them in the installer.
	/// </remarks>
	[TestFixture]
	public class DataphoriaSyntaxModeTest
	{
		/// <summary>Where the definitions live in the tree; the project file copies each one to the output folder's root.</summary>
		private const string ModesDirectory = "src/windows/Dataphoria/TextEditor/Modes";

		private const string LayoutBinFolderName = "bin";

		[Test]
		public void TheRuntimeLayoutHoldsEverySyntaxModeDefinition()
		{
			string[] inTheTree = DefinitionNames(TestRepository.Resolve(ModesDirectory));
			// Guards the case itself: a renamed or moved folder would otherwise make it pass by comparing nothing.
			Assert.That(inTheTree, Is.Not.Empty, String.Format("there are no .xshd files in {0}; this case is looking in the wrong place", ModesDirectory));

			string[] inTheLayout = DefinitionNames(Path.Combine(TestFixtureEnvironment.LayoutDirectory, LayoutBinFolderName));
			Assert.That
			(
				inTheLayout,
				Is.EquivalentTo(inTheTree),
				"the runtime layout's bin folder does not hold the same syntax-mode definitions as " + ModesDirectory
					+ "; give each one a Content item with CopyToOutputDirectory and a Link of its bare file name in"
					+ " src/windows/Dataphoria/Dataphoria.csproj, which GetDataphorLayoutItems' Content branch carries into the layout"
			);
		}

		private static string[] DefinitionNames(string directory)
		{
			return Directory.GetFiles(directory, "*.xshd").Select(Path.GetFileName).ToArray();
		}
	}
}
