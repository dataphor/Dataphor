/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.IO;
using System.Linq;
using System.Xml;

using ICSharpCode.TextEditor.Document;

using NUnit.Framework;

using Alphora.Dataphor.TestFixtures;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The script editor's syntax-highlighting definitions: that the runtime layout holds exactly the .xshd files the
	/// development environment's source tree does, beside the program under their bare names, and that every one of them
	/// loads through the editor under the name it declares.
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

		[Test]
		public void TheRuntimeLayoutHoldsEverySyntaxModeDefinition()
		{
			string[] inTheTree = DefinitionNames(TestRepository.Resolve(ModesDirectory));
			// Guards the case itself: a renamed or moved folder would otherwise make it pass by comparing nothing.
			Assert.That(inTheTree, Is.Not.Empty, String.Format("there are no .xshd files in {0}; this case is looking in the wrong place", ModesDirectory));

			string[] inTheLayout = DefinitionNames(TestFixtureEnvironment.BinDirectory);
			Assert.That
			(
				inTheLayout,
				Is.EquivalentTo(inTheTree),
				"the runtime layout's bin folder does not hold the same syntax-mode definitions as " + ModesDirectory
					+ "; give each one a Content item with CopyToOutputDirectory and a Link of its bare file name in"
					+ " src/windows/Dataphoria/Dataphoria.csproj, which GetDataphorLayoutItems' Content branch carries into the layout"
			);
		}

		/// <remarks>
		/// The reproduction of the one defect 37.5-ui-editor-and-docking met: Text-Mode.xshd carried an &lt;Cursor&gt; and a
		/// &lt;BookMarks&gt; colour, neither of which is in the thirteen the editor's own Mode.xsd allows, so it failed schema
		/// validation and asking for "Text" threw - from its first day in this tree, against the vendored binary and against
		/// the package alike. Nothing in the product asks for "Text" by name today, which is why it went unnoticed for years.
		///
		/// It is also the characterization of the editor seam that ticket moved, and of the quieter failure: FindHighlighter
		/// answers an unknown name with the default strategy rather than failing, so a definition whose declared name stops
		/// matching - or a future editor that reads a different definition format - loses its colouring with no error
		/// anywhere. Asserting the resolved strategy's name, not merely that the call returns, is what catches that.
		/// </remarks>
		[Test]
		public void EverySyntaxModeDefinitionLoadsUnderTheNameItDeclares()
		{
			string modesDirectory = TestRepository.Resolve(ModesDirectory);
			string[] files = Directory.GetFiles(modesDirectory, "*.xshd");
			Assert.That(files, Is.Not.Empty, String.Format("there are no .xshd files in {0}; this case is looking in the wrong place", ModesDirectory));

			// As Dataphoria's constructor does it, over the source folder rather than the program's own: the manager is a
			// process-wide singleton and the provider added last wins, so these are the definitions that get read even if
			// another fixture has already registered the runtime layout's copies of them.
			HighlightingManager.Manager.AddSyntaxModeFileProvider(new FileSyntaxModeProvider(modesDirectory));

			foreach (string file in files)
			{
				string declaredName = DeclaredName(file);
				IHighlightingStrategy strategy = null;
				Assert.DoesNotThrow
				(
					() => strategy = HighlightingManager.Manager.FindHighlighter(declaredName),
					"the editor cannot load " + Path.GetFileName(file) + "; check it against the editor assembly's own"
						+ " ICSharpCode.TextEditor.Resources.Mode.xsd, which is what the parser validates against"
				);
				Assert.That
				(
					strategy.Name,
					Is.EqualTo(declaredName),
					Path.GetFileName(file) + " declares the highlighting name " + declaredName + ", which the editor resolves to"
						+ " something else - FindHighlighter answers an unknown name with the default strategy instead of failing,"
						+ " so a document asking for " + declaredName + " would open with no colouring and no error"
				);
			}
		}

		private static string[] DefinitionNames(string directory)
		{
			return Directory.GetFiles(directory, "*.xshd").Select(Path.GetFileName).ToArray();
		}

		/// <summary>The highlighting name a definition file declares, which is what a document asks for - not the file name.</summary>
		private static string DeclaredName(string file)
		{
			XmlDocument document = new XmlDocument();
			document.Load(file);
			return document.DocumentElement.GetAttribute("name");
		}
	}
}
