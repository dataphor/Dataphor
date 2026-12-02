/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;

using NUnit.Framework;

using DataphoriaWindow = Alphora.Dataphor.Dataphoria.Dataphoria;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Which documentation the development environment's Help menu and F1 choose to open, for each of the machine
	/// states a deployment is actually in. Before this, both opened whatever <c>HelpFileName</c> named, whose default
	/// was a compiled help file no installer in this tree has ever installed - so out of the box the menu item could
	/// only report "unable to open help" and F1 was dead everywhere. The product's documentation is now the Markdown
	/// the installer lays down beside <c>bin\</c>, and the choice between that, the copy on the web, and the error is
	/// the behaviour worth pinning.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The two methods under test are the ones that make the choice; the shell call and <c>Help.ShowHelp</c> stay with
	/// their callers, so nothing here can start a process or open a window. Each case passes its own existence
	/// predicate rather than writing temporary files, which keeps the fixture free of file-system setup.
	/// </para>
	/// <para>
	/// One machine state is deliberately not reachable from here: an installation whose <c>.md</c> files have no
	/// association, where leg 1 is chosen and the shell call then throws, and the fallback to the web happens in
	/// <c>OpenDocumentation</c>'s catch. Exercising that would mean launching something. The chooser's answer for it is
	/// the same as for any installation, which is what <see cref="TheInstalledIndexIsPreferred"/> covers; the catch
	/// itself is covered by reading the code.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class DataphoriaHelpTargetTest
	{
		/// <summary>What GetHelpFileName returns in an installation, where the executable runs from ...\Dataphor 4\bin.</summary>
		private const string InstalledIndex = @"C:\Program Files\Alphora\Dataphor 4\bin\..\docs\README.md";

		/// <summary>What it returns in a build tree, where no docs folder is or ever will be beside the binaries.</summary>
		private const string BuildTreeIndex = @"C:\src\artifacts\bin\Dataphoria\debug\..\docs\README.md";

		/// <summary>What a site that configured a compiled help file of its own gets.</summary>
		private const string SiteHelpFile = @"C:\Program Files\Alphora\Dataphor 4\bin\..\help\TheSite.chm";

		private static Func<string, bool> Only(params string[] existing)
		{
			var set = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
			return name => set.Contains(name);
		}

		/// <summary>An installation with the Documentation feature installed opens the index that was installed with it.</summary>
		[Test]
		public void TheInstalledIndexIsPreferred()
		{
			Assert.That(DataphoriaWindow.ResolveHelpTarget(InstalledIndex, Only(InstalledIndex)), Is.EqualTo(InstalledIndex));
			Assert.That(DataphoriaWindow.UsesKeywordIndex(InstalledIndex, Only(InstalledIndex)), Is.False, "Markdown has no keyword index");
		}

		/// <summary>
		/// A build tree, and an installation with the Documentation feature deselected, both arrive here: no file, so the
		/// documentation on the web rather than the error box the old default always produced.
		/// </summary>
		[TestCase(BuildTreeIndex)]
		[TestCase(InstalledIndex)]
		public void WithNoInstalledDocumentationTheWebIsUsed(string helpFileName)
		{
			Assert.That(DataphoriaWindow.ResolveHelpTarget(helpFileName, Only()), Is.EqualTo(DataphoriaWindow.WebDocumentationUrl));
			Assert.That(DataphoriaWindow.UsesKeywordIndex(helpFileName, Only()), Is.False);
		}

		/// <summary>
		/// A site that pointed HelpFileName at a compiled help file of its own keeps both legs it has today: the file is
		/// what opens, and F1 still navigates to the keyword it was given.
		/// </summary>
		[Test]
		public void AConfiguredCompiledHelpFileKeepsKeywordNavigation()
		{
			Assert.That(DataphoriaWindow.ResolveHelpTarget(SiteHelpFile, Only(SiteHelpFile)), Is.EqualTo(SiteHelpFile));
			Assert.That(DataphoriaWindow.UsesKeywordIndex(SiteHelpFile, Only(SiteHelpFile)), Is.True);
		}

		/// <summary>
		/// A HelpFileName that names a file which is no longer there. Deliberately the web rather than the error box, and
		/// deliberately no keyword navigation - there is no index to navigate. The migration note says so.
		/// </summary>
		[Test]
		public void AConfiguredHelpFileThatIsGoneFallsBackToTheWeb()
		{
			Assert.That(DataphoriaWindow.ResolveHelpTarget(SiteHelpFile, Only()), Is.EqualTo(DataphoriaWindow.WebDocumentationUrl));
			Assert.That(DataphoriaWindow.UsesKeywordIndex(SiteHelpFile, Only()), Is.False);
		}
	}
}
