/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using WeifenLuo.WinFormsUI.Docking;

namespace Alphora.Dataphor.Dataphoria
{
	/// <summary> The one docking theme every <see cref="DockPanel"/> in this program is given. </summary>
	/// <remarks>
	/// <para>
	/// A theme is not a matter of appearance here. DockPanel Suite 3.x moved the pane captions and skins out of the main
	/// assembly into theme packages of their own and left <see cref="DockPanel.Theme"/> defaulting to a
	/// <c>DefaultTheme</c> that is not a usable one, so a panel that is never given a theme throws
	/// <see cref="System.ArgumentException"/>, "DockPanel.Theme must be set to a valid theme", from the first
	/// <see cref="DockContent.Show(DockPanel)"/>. Every panel needs this - the shell's, the script editor's and the form
	/// designer's - not only the shell's, and the panel must have it before any content is shown, which is why each of
	/// the three designer files assigns it inside InitializeComponent.
	/// </para>
	/// <para>
	/// One instance serves them all because a panel neither mutates nor disposes the theme it is given: disposing one
	/// panel leaves another sharing the same theme working, with its skin intact (measured 2026-11-29). So this states
	/// the program's theme choice in one place and keeps one set of the theme's two dozen bitmaps rather than one set per
	/// open editor window. VS2005 is the theme the vendored 2.2 assembly drew with, which makes it the choice that
	/// changes what a user sees least; ui-docking-replace records why the library became a package.
	/// </para>
	/// </remarks>
	internal static class DockingTheme
	{
		public static readonly ThemeBase Shared = new VS2005Theme();
	}
}
