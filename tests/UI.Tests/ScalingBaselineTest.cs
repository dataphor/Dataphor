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
	/// The 96-by-96 scaling baseline that the dialogs laid out by absolute pixel coordinates carry - the Windows
	/// client's own, and the design-time dialogs of the shared control library, which only the development environment
	/// opens - held as a source-text invariant because nothing observable at run time tells a working baseline from an
	/// inert one.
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
	/// Two forms are deliberately not in it, and <c>docs/architecture/high-resolution.md</c> says why for both.
	/// <c>BaseForm</c>'s contents are recomputed from live font metrics on every layout, so scaling them once would only
	/// do harm. <c>CalendarPopup</c> in <c>DBDateLookup.cs</c> takes its size from a <c>MonthCalendar</c> that has
	/// already sized itself for the display, which is a physical size, so a baseline would double it - do not put that
	/// file back in the list to make a diff here go away.
	/// </para>
	/// <para>
	/// The pairs are matched in order - the i-th <c>AutoScaleMode</c> assignment must come before the i-th baseline -
	/// because a file can hold more than one form: <c>DAE.Client.Controls/Design/Editor.cs</c> holds twelve, eight of
	/// which carry a baseline of their own - the other four are browse dialogs deriving from the first and inheriting
	/// its. Taking the first of each would have asked only whether the file's first form is right.
	/// Matching in order is correct as long as each form in a file assigns both, and still catches a designer that
	/// reordered any one pair; a form that carries a baseline and assigns no mode at all shifts the pairing and is
	/// reported too.
	/// </para>
	/// </remarks>
	[TestFixture]
	public class ScalingBaselineTest
	{
		/// <summary>The sources carrying the baseline, repository-relative. Matched both ways.</summary>
		private static readonly string[] _carryingAScalingBaseline =
		{
			"src/windows/DAE.Client.Controls/DBFileForm.cs",
			// The design-time dialogs the development environment's property grid opens, by file rather than by form:
			// the twelve of them are two forms in AdornExpressionDesigner.cs, eight in Editor.cs and one each in the
			// other two. The client opens none of them - it has no property grid - which is why they were left alone
			// until ui-dataphoria-dpi-mode made the development environment resolution-aware.
			"src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs",
			"src/windows/DAE.Client.Controls/Design/Editor.cs",
			"src/windows/DAE.Client.Controls/Design/MultiLineEditForm.cs",
			"src/windows/DAE.Client.Controls/Design/PasswordEdit.cs",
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

		/// <summary>
		/// The sources above that state a window's size with <c>Size</c> rather than with <c>ClientSize</c>. One entry,
		/// and it is a <c>UserControl</c> rather than a form: a user control has no non-client chrome, so there is nothing
		/// for an outer size to include and the two spellings mean the same thing there. Matched both ways, so a form that
		/// takes up the outer spelling is a diff here; see
		/// <see cref="EveryFormCarryingABaselineStatesItsClientSize"/> for why the distinction matters.
		/// </summary>
		private static readonly string[] _statingAnOuterSize =
		{
			"src/windows/Frontend.Client.Windows/ErrorListView.cs"
		};

		/// <summary>Every Windows source, which is every place a Windows Forms dialog of this product is laid out.</summary>
		private const string SourceRoot = "src/windows";

		/// <remarks>
		/// Only the 96-by-96 pair, not every <c>AutoScaleDimensions</c>: the development environment's own windows carry
		/// 6-by-13 <em>font</em> baselines, written in the designer's order, and they are deliberately outside this pass
		/// twice over. The order is correct there, because the mode they replace is <c>Inherit</c> or is already
		/// <c>Font</c>; and the value is deliberately not 96-by-96, because that program scales by font while the client
		/// scales by resolution and neither convention may be carried into the other's assembly
		/// (<c>docs/architecture/high-resolution.md</c>, and the <c>NOTE:</c> at
		/// <c>src/windows/Dataphoria/BaseForm.Designer.cs</c>). <c>ui-dataphoria-dpi-awareness</c> owns what is still
		/// owed in that program - the fixed dot counts its own layout code computes with.
		/// </remarks>
		private static readonly Regex _baseline = new Regex(@"AutoScaleDimensions\s*=\s*new\s+(System\.Drawing\.)?SizeF\(\s*96F\s*,\s*96F\s*\)", RegexOptions.Compiled);

		private static readonly Regex _mode = new Regex(@"AutoScaleMode\s*=\s*(System\.Windows\.Forms\.)?AutoScaleMode\.", RegexOptions.Compiled);

		/// <remarks>
		/// <para>
		/// Line-anchored, and with no receiver but <c>this.</c> or <c>base.</c>, so that a child control's own
		/// <c>_someControl.Size</c> assignment is not a hit: what is looked for is a window stating its own size.
		/// </para>
		/// <para>
		/// NOTE: this matches the one spelling, and a window can state an outer size in several others that go straight
		/// past it - <c>Width</c>, <c>Height</c>, <c>Bounds</c>, <c>SetBounds</c>, <c>MinimumSize</c>, <c>MaximumSize</c>,
		/// and a <c>Size</c> assignment continued from the line above. It is a guard against the spelling that was
		/// actually got wrong, not a proof that no other reaches the same end. Two of those spellings are in the tree and
		/// are both correct: <c>ExceptionForm</c> computes a <c>Bounds</c> from live font metrics, which already carry the
		/// display's resolution, and <c>Dataphoria</c> restores a <c>Bounds</c> saved in device coordinates.
		/// <c>ServerConnectForm</c>'s <c>MinimumSize</c> is the one that is not - <c>bug-minimum-size-stated-as-design-dots</c>
		/// carries it, and widening this regex is that ticket's second arm, to be done when the site it would report is
		/// fixed rather than before.
		/// </para>
		/// </remarks>
		private static readonly Regex _outerSize = new Regex(@"^\s*(this\.|base\.)?Size\s*=", RegexOptions.Compiled);

		[Test]
		public void EveryScalingBaselineIsRecordedAndSetsItsModeFirst()
		{
			List<string> carrying = new List<string>();
			List<string> modeNotFirst = new List<string>();

			foreach (string path in WindowsSources())
			{
				string[] lines = File.ReadAllLines(path);
				List<int> baselines = LinesMatching(lines, _baseline);
				if (baselines.Count == 0)
					continue;

				string source = RepositoryRelative(path);
				carrying.Add(source);

				List<int> modes = LinesMatching(lines, _mode);
				for (int index = 0; index < baselines.Count; index++)
					if ((index >= modes.Count) || (modes[index] > baselines[index]))
						modeNotFirst.Add(source + ":" + (baselines[index] + 1));
			}

			Assert.Multiple
			(
				() =>
				{
					Assert.That(carrying, Is.EquivalentTo(_carryingAScalingBaseline), "sources carrying a 96-by-96 scaling baseline");
					Assert.That(modeNotFirst, Is.Empty, "baselines, by source and line, whose AutoScaleMode is not assigned before them");
				}
			);
		}

		/// <summary>
		/// A form carrying the baseline states how big it is with <c>ClientSize</c>, never with <c>Size</c>.
		/// </summary>
		/// <remarks>
		/// <para>
		/// <c>Size</c> is the <em>outer</em> size, with the non-client chrome inside it - the window border and the
		/// caption bar - and Windows has already sized that chrome for the display by the time a constructor assigns it.
		/// So the same number leaves a smaller drawable area at a higher resolution, and that smaller area is what the one
		/// scale pass then multiplies: the dialog comes out smaller than its own children have been scaled for. Measured
		/// 2026-12-08 on a 192-dot-per-inch display, that is what put the tag editor's OK and Cancel buttons 2 dots past
		/// the right edge of its client area and the metadata editor's below the bottom of its own altogether.
		/// <c>Alphora.Dataphor.DAE.Client.Controls.DisplayScale.ClientSizeForWindow</c> is the conversion from the outer
		/// size a dialog was drawn for to the client size it assigns.
		/// </para>
		/// <para>
		/// This is the reproduction of <c>bug-design-dialog-sized-by-its-outer-size</c>, and the only thing that holds it:
		/// at the 96 dots per inch this assembly is pinned at (<see cref="WindowsFormsSetUp"/>) the two spellings are
		/// indistinguishable, so no geometry a fixture here records would ever separate them. Because it runs over the
		/// files the baseline list is built from rather than over a list of its own, a dialog added later is covered by it
		/// for free.
		/// </para>
		/// </remarks>
		[Test]
		public void EveryFormCarryingABaselineStatesItsClientSize()
		{
			List<string> statingAnOuterSize = new List<string>();

			foreach (string path in WindowsSources())
			{
				string[] lines = File.ReadAllLines(path);
				if (LinesMatching(lines, _baseline).Count == 0)
					continue;

				// One entry per source rather than one per line: a line number would move with every edit above it, and the
				// list is a thing a reader keeps.
				if (LinesMatching(lines, _outerSize).Count > 0)
					statingAnOuterSize.Add(RepositoryRelative(path));
			}

			Assert.That(statingAnOuterSize, Is.EquivalentTo(_statingAnOuterSize), "sources carrying a baseline that state a size with Size rather than with ClientSize");
		}

		private static List<int> LinesMatching(string[] lines, Regex pattern)
		{
			List<int> found = new List<int>();
			for (int index = 0; index < lines.Length; index++)
				if (pattern.IsMatch(lines[index]))
					found.Add(index);
			return found;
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
