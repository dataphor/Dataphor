/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using NUnit.Framework;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The 96-by-96 scaling baseline that the dialogs the Windows client lays out by absolute pixel coordinates carry,
	/// held as a source-text invariant because nothing observable at run time tells a working baseline from an inert
	/// one.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>AutoScaleMode</c>'s setter discards dimensions already recorded unless the mode it replaces is
	/// <c>Inherit</c>, so the mode has to be assigned <em>before</em> the dimensions; the other way round the baseline
	/// is a no-op and the dialog is drawn at 96-dot-per-inch coordinates with a font sized for the real resolution,
	/// which clips its text. Measured 2026-11-29 on a 192-dot-per-inch display: both orders leave
	/// <c>AutoScaleDimensions</c> reading 192-by-192 afterwards, so no property separates them, and at 96 dots per
	/// inch neither order moves anything. The only observable difference is child geometry on a high-resolution
	/// display, which this assembly deliberately never has (<see cref="WindowsFormsSetUp"/> fixes it at 96 so that a
	/// recorded geometry list is a statement about the code rather than about the machine).
	/// </para>
	/// <para>
	/// That is worth a pass of its own because the order is the opposite of the one a Windows Forms designer writes:
	/// opening one of these files in a designer and moving a control rewrites the pair in the designer's order and
	/// silently undoes the change. The list is matched both ways as well, so a dialog that gains absolute coordinates
	/// without a baseline - or loses the one it had - is a diff here rather than a surprise on someone's screen.
	/// <c>BaseForm</c> is deliberately not in it: its contents are recomputed from live font metrics on every layout,
	/// and <c>docs/architecture/frontend.md</c> says why scaling them once would only do harm.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class ScalingBaselineTest
	{
		/// <summary>The sources carrying the baseline, repository-relative. Matched both ways.</summary>
		private static readonly string[] _carryingAScalingBaseline =
		{
			"src/windows/DAE.Client.Controls/DBDateLookup.cs",
			"src/windows/DAE.Client.Controls/DBFileForm.cs",
			"src/windows/Frontend.Client.Windows/ErrorListView.cs",
			"src/windows/Frontend.Client.Windows/Forms/ApplicationListForm.cs",
			"src/windows/Frontend.Client.Windows/Forms/EditAliasForm.cs",
			"src/windows/Frontend.Client.Windows/Forms/EditFilterForm.cs",
			"src/windows/Frontend.Client.Windows/Forms/EditInstanceForm.Designer.cs",
			"src/windows/Frontend.Client.Windows/Forms/ErrorListForm.cs",
			"src/windows/Frontend.Client.Windows/Forms/ExceptionForm.cs",
			"src/windows/Frontend.Client.Windows/Forms/ImageCaptureForm.Designer.cs",
			"src/windows/Frontend.Client.Windows/Forms/ServerConnectForm.cs",
			"src/windows/Frontend.Client.Windows/Forms/StatusForm.cs",
			"src/windows/Frontend.Client.Windows/TextEditor/FindReplaceForm.cs"
		};

		/// <summary>Every Windows source, which is every place a Windows Forms dialog of this product is laid out.</summary>
		private const string SourceRoot = "src/windows";

		/// <remarks>
		/// Only the 96-by-96 pair, not every <c>AutoScaleDimensions</c>: Dataphoria's designers carry font baselines of
		/// their own, written in the designer's order on forms whose mode is still <c>Inherit</c>, where that order is
		/// correct. <c>ui-dataphoria-dpi-awareness</c> owns those.
		/// </remarks>
		private static readonly Regex _baseline = new Regex(@"AutoScaleDimensions\s*=\s*new\s+(System\.Drawing\.)?SizeF\(\s*96F\s*,\s*96F\s*\)", RegexOptions.Compiled);

		private static readonly Regex _mode = new Regex(@"AutoScaleMode\s*=\s*(System\.Windows\.Forms\.)?AutoScaleMode\.", RegexOptions.Compiled);

		[Test]
		public void EveryScalingBaselineIsRecordedAndSetsItsModeFirst()
		{
			List<string> carrying = new List<string>();
			List<string> modeNotFirst = new List<string>();

			foreach (string path in WindowsSources())
			{
				string[] lines = File.ReadAllLines(path);
				int baseline = Array.FindIndex(lines, line => _baseline.IsMatch(line));
				if (baseline < 0)
					continue;

				string source = RepositoryRelative(path);
				carrying.Add(source);

				int mode = Array.FindIndex(lines, line => _mode.IsMatch(line));
				if ((mode < 0) || (mode > baseline))
					modeNotFirst.Add(source);
			}

			Assert.Multiple
			(
				() =>
				{
					Assert.That(carrying, Is.EquivalentTo(_carryingAScalingBaseline), "sources carrying a 96-by-96 scaling baseline");
					Assert.That(modeNotFirst, Is.Empty, "sources whose AutoScaleMode is not assigned before its AutoScaleDimensions");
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
