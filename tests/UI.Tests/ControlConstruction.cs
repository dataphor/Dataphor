/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

using NUnit.Framework;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Constructs every control an assembly ships and creates its window handle. On .NET 10 a control can compile and
	/// then fail at run time - the removed Windows Forms types throw from their constructors - so this is the pass that
	/// asks whether an assembly's controls are usable at all rather than only whether they build.
	/// </summary>
	/// <remarks>
	/// Shared by <see cref="ControlConstructionTest"/>, <see cref="WindowsFormConstructionTest"/> and
	/// <see cref="DataphoriaFormConstructionTest"/>, which bring their own assembly and their own recorded lists and
	/// nothing else. Both passes here go through the one <see cref="ForEachConstructedControl"/> below, because the
	/// handle dance it holds must not be copied: its correctness is not obvious from reading it, and a copy that lost
	/// the <c>Handle</c> read would still pass while testing almost nothing.
	/// </remarks>
	internal static class ControlConstruction
	{
		/// <summary>
		/// Every public concrete <see cref="Control"/> in <paramref name="assembly"/> that has a parameterless
		/// constructor is constructed and made to create its window handle; the rest must be exactly
		/// <paramref name="withoutAParameterlessConstructor"/>, which is asserted both ways so that a control losing or
		/// changing its constructor is a diff in the calling fixture rather than a silent skip.
		/// </summary>
		public static void AssertEveryControlConstructsAndCreatesItsHandle(Assembly assembly, string[] withoutAParameterlessConstructor)
		{
			AssertEveryControlConstructsAndCreatesItsHandle(assembly, withoutAParameterlessConstructor, NoTypes, NoFailures);
		}

		/// <summary>
		/// The same pass over an assembly that has exceptions to record: <paramref name="notConstructedHere"/> are the
		/// types this pass must not construct at all, and <paramref name="stillFailing"/> the types whose construction
		/// is known to fail, each against a substring its failure must carry.
		/// </summary>
		/// <remarks>
		/// Both lists are asserted in both directions, which is the point of recording them rather than skipping the
		/// types: an entry naming a type the assembly no longer has fails the run, a recorded failure that starts
		/// constructing fails the run as loudly as a new failure does, and the error *text* is matched rather than only
		/// the name, so a type that fails for a different reason than the one recorded is a diff. The shape is the one
		/// <c>FormCustomizationTest</c>'s exclusions and the coverage manifest's known-failure entries already use here.
		/// </remarks>
		public static void AssertEveryControlConstructsAndCreatesItsHandle
		(
			Assembly assembly,
			string[] withoutAParameterlessConstructor,
			string[] notConstructedHere,
			IDictionary<string, string> stillFailing
		)
		{
			Assert.That
			(
				ConcreteControls(assembly).Where(type => type.GetConstructor(Type.EmptyTypes) == null).Select(Signature),
				Is.EquivalentTo(withoutAParameterlessConstructor)
			);

			ForEachConstructedControl(assembly, notConstructedHere, stillFailing, (type, control) => Assert.That(control.IsHandleCreated, Is.True, type.FullName));
		}

		/// <summary>No type is held back and no failure is expected: what an assembly with nothing to record passes.</summary>
		private static readonly string[] NoTypes = new string[0];

		private static readonly IDictionary<string, string> NoFailures = new Dictionary<string, string>();

		/// <summary>
		/// The two ways a form laid out by absolute coordinates comes out wrong, over the same controls
		/// <see cref="AssertEveryControlConstructsAndCreatesItsHandle"/> covers: a child that falls outside the parent
		/// that has to draw it, and a fixed-size caption too narrow for the text it carries. Each is reported as
		/// <c>Control.Child</c> and matched against a recorded list both ways, so that a layout that comes right fails
		/// the run as loudly as one that comes wrong.
		/// </summary>
		/// <remarks>
		/// <para>
		/// This is the pass that pins the geometry of the client's own dialogs, which carry a 96-dot-per-inch scaling
		/// baseline so that they grow with the screen's real resolution. It runs in a resolution-unaware process, where
		/// that baseline is the identity, so what it records is the geometry the client has always had; the same two
		/// assertions are what catch a dialog whose baseline is missing or wrong on a high-resolution screen, where its
		/// coordinates would stay at 96 while the font inside it grew.
		/// </para>
		/// <para>
		/// Measuring a caption is not <see cref="TextRenderer.MeasureText(string, Font)"/> on its own: a label wraps, so
		/// a long explanatory caption needs the width it has and as many lines as that takes. Measured 2026-11-29, taking
		/// the width of one unwrapped line instead calls three wrapped labels of <c>EditAliasForm</c> clipped when none of
		/// them is - those three size themselves to their text now, but the next such caption will not - and on a
		/// 192-dot-per-inch display eight buttons whose captions fit on the one line they have.
		/// </para>
		/// </remarks>
		public static void AssertEveryChildFitsWhereItIsDrawn(Assembly assembly, string[] childrenOutsideTheirParent, string[] captionsNarrowerThanTheirText)
		{
			AssertEveryChildFitsWhereItIsDrawn(assembly, childrenOutsideTheirParent, captionsNarrowerThanTheirText, NoTypes);
		}

		/// <summary>
		/// The same geometry pass over an assembly that holds a type back: <paramref name="notConstructedHere"/> are the
		/// types this pass must not construct at all, spelled and asserted exactly as the construction pass above spells
		/// and asserts them. A fixture that holds a type back from one pass has to hold it back from the other, because
		/// the reason for holding it back is a property of the type rather than of what is being measured about it -
		/// Dataphoria's shell is held back because constructing it writes to the user's profile, which is as true here.
		/// </summary>
		/// <remarks>
		/// NOTE: there is no still-failing equivalent, because no assembly records one for this pass. A type recorded as
		/// failing to construct would be reported here as a plain construction failure, which says the same thing twice
		/// but hides nothing; give this pass the dictionary as well if an assembly ever records one.
		/// </remarks>
		public static void AssertEveryChildFitsWhereItIsDrawn
		(
			Assembly assembly,
			string[] childrenOutsideTheirParent,
			string[] captionsNarrowerThanTheirText,
			string[] notConstructedHere
		)
		{
			List<string> outside = new List<string>();
			List<string> narrower = new List<string>();

			ForEachConstructedControl(assembly, notConstructedHere, NoFailures, (type, control) => Collect(type.Name, control, outside, narrower));

			Assert.Multiple
			(
				() =>
				{
					Assert.That(outside, Is.EquivalentTo(childrenOutsideTheirParent), "children outside their parent");
					Assert.That(narrower, Is.EquivalentTo(captionsNarrowerThanTheirText), "captions narrower than their text");
				}
			);
		}

		private static void Collect(string owner, Control control, List<string> outside, List<string> narrower)
		{
			// A parent with no client area has nothing to be inside and has not been laid out: the property grid's own
			// editors are built that way, and reporting them would bury the forms this pass is about.
			Rectangle available = control.ClientRectangle;
			bool laidOut = (available.Width > 0) && (available.Height > 0);

			foreach (Control child in control.Controls)
			{
				if (laidOut && !available.Contains(child.Bounds))
					outside.Add(owner + "." + Name(child));

				if (IsFixedCaption(child) && !CaptionFits(child))
					narrower.Add(owner + "." + Name(child));

				Collect(owner, child, outside, narrower);
			}
		}

		/// <summary> A caption whose own control sizes itself, or carries no text, cannot be cut off by its width. </summary>
		private static bool IsFixedCaption(Control control)
		{
			return
				(control is Label || control is Button || control is System.Windows.Forms.CheckBox || control is RadioButton)
					&& !control.AutoSize
					&& !String.IsNullOrEmpty(control.Text);
		}

		/// <summary>
		/// Whether the control's text fits the height it has, wrapped to the width it has - and, for a check box or a
		/// radio button, whether the control is wide enough for its glyph and its caption side by side.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The height measure wraps the text to the whole control's width, where a check box or radio button spends its
		/// leftmost dozen-odd pixels on the glyph and a button its border, so each of those has rather less room for text
		/// than that allows: it finds clipping without proving its absence, which is the right way round for a recorded
		/// list. The width measure below is what covers the two whose glyph is the larger share of that difference.
		/// <see cref="Control.GetPreferredSize"/> asked for no constraint is the width a check box needs to draw its
		/// caption beside its glyph on one line, and one narrower than that clips: <c>EditAliasForm</c>'s
		/// <c>cbClientSideLogging</c> read "Client-Side Logging Enabl" at 168 pixels against the 178 it needed, until
		/// <c>bug-dialog-captions-drawn-for-the-old-font</c> widened it.
		/// </para>
		/// <para>
		/// NOTE: an unconstrained preferred size is one unwrapped line, so a check box whose caption is meant to wrap
		/// would be reported here even where it does not clip. None in these assemblies wraps - every one is a single
		/// line beside its glyph - so constrain the measure to the control's width if one ever does.
		/// </para>
		/// <para>
		/// Buttons are deliberately out of the width measure, though their border raises the same question. Measured
		/// 2026-12-08 over every public concrete control of the three assemblies these fixtures cover, including them
		/// would report three buttons that draw their captions in full - <c>EditAliasForm.NewInstanceButton</c> at 45
		/// pixels against 47 preferred, <c>EditAliasForm.AdvancedButton</c> at 88 against 89, and
		/// <c>EditInstanceForm.FRemoveLibraryDirectoryButton</c> at 58 against 59 - the one or two pixels being padding
		/// a button's preferred size reserves beyond what it draws.
		/// </para>
		/// </remarks>
		private static bool CaptionFits(Control control)
		{
			// No NoPrefix flag, so the ampersand that marks the keyboard mnemonic is left out of the measurement exactly
			// as the control leaves it out of what it draws - measured 2026-11-29, "&Cancel" and "Cancel" both come back 43
			// pixels wide in the default font, and 53 with NoPrefix. Stripping the marker here as well would be the same
			// answer written twice.
			Size needed =
				TextRenderer.MeasureText
				(
					control.Text,
					control.Font,
					new Size(control.Width, Int32.MaxValue),
					TextFormatFlags.WordBreak
				);
			if (needed.Height > control.Height)
				return false;

			if ((control is System.Windows.Forms.CheckBox) || (control is RadioButton))
				return control.GetPreferredSize(Size.Empty).Width <= control.Width;

			return true;
		}

		private static string Name(Control control)
		{
			return (String.IsNullOrEmpty(control.Name) ? control.GetType().Name : control.Name);
		}

		private static List<Type> ConcreteControls(Assembly assembly)
		{
			return
				assembly.GetTypes()
					.Where(type => type.IsPublic && !type.IsAbstract && typeof(Control).IsAssignableFrom(type))
					.OrderBy(type => type.FullName, StringComparer.Ordinal)
					.ToList();
		}

		private static IEnumerable<Type> Constructible(List<Type> controls)
		{
			return controls.Where(type => type.GetConstructor(Type.EmptyTypes) != null);
		}

		/// <summary>
		/// Constructs each control of <paramref name="assembly"/> that can be constructed, gives it a window handle and
		/// so runs its layout, hands it to <paramref name="examine"/> and disposes it. The types named in
		/// <paramref name="notConstructedHere"/> are left alone; those named in <paramref name="stillFailing"/> must
		/// fail, carrying the text recorded against them.
		/// </summary>
		/// <remarks>
		/// <para>
		/// Reading the handle is what does the work: creating a control's window runs its layout, which is what puts the
		/// children a geometry pass reads at the coordinates their parent computed rather than the ones they were
		/// constructed with. <see cref="Control.CreateControl"/> adds nothing under a host form that is never shown - it
		/// needs the control's visible chain, which is false there, and reading the handle does not change that. Measured
		/// 2026-12-08 with this sequence exactly: <c>DateLookup</c> comes back with a window of its own and its
		/// <c>SpeedButton</c> and <c>DBDateTextBox</c> with none, and a <c>MonthCalendar</c> on a form treated the same
		/// way keeps its 178-by-155 placeholder size. The call stays because it is what would do the work if anything
		/// here were ever shown, and it is held to not throwing like the step before it.
		/// </para>
		/// <para>
		/// NOTE: so this pass does not see a child whose size is decided by its own native window, no child here getting
		/// one. A <c>MonthCalendar</c> is the worked example - it reports a placeholder until it has a window and then
		/// resizes itself to a real month, and <c>PreferredSize</c> and <c>GetPreferredSize</c> report the placeholder
		/// too - and that is the second reason the calendar popup's size was wrong for as long as it was: had
		/// <c>CalendarPopup</c> carried the parameterless constructor this pass needs, the pass would have read its
		/// calendar at the placeholder size inside a client area with room for it and called it a fit.
		/// <see cref="CalendarPopupGeometryTest"/> covers that one popup by showing it, and
		/// <c>debt-geometry-pass-reads-children-before-they-have-windows</c> in <c>tickets/backlog</c> is making this
		/// pass see the class.
		/// </para>
		/// <para>
		/// The loop is inside a multiple-assertion block so that one run names every control that fails rather than
		/// stopping at the first: these assemblies hold dozens of controls that nothing had ever constructed, and a pass
		/// that reports them one run at a time costs a build each. That is why the construction result is read back
		/// (<c>control == null</c>) rather than relied upon - inside such a block a failed assertion records itself and
		/// carries on.
		/// </para>
		/// </remarks>
		private static void ForEachConstructedControl(Assembly assembly, string[] notConstructedHere, IDictionary<string, string> stillFailing, Action<Type, Control> examine)
		{
			List<Type> constructible = Constructible(ConcreteControls(assembly)).ToList();
			IEnumerable<string> names = constructible.Select(type => type.FullName);

			using (Form host = NewOffscreenForm())
				Assert.Multiple
				(
					() =>
					{
						// The stale-entry direction of both recorded lists: a name that no longer belongs to a
						// constructible control of this assembly is a list the calling fixture has to be told about
						// rather than one that quietly covers nothing. The other direction is in the loop below.
						Assert.That(names, Is.SupersetOf(notConstructedHere), "recorded as not constructed here, but no longer a constructible control of this assembly");
						Assert.That(names, Is.SupersetOf(stillFailing.Keys), "recorded as still failing, but no longer a constructible control of this assembly");

						// The lists are read in order below, so a type in both would be skipped and its recorded
						// failure would cover nothing - the one thing recording a type instead of skipping it is for.
						Assert.That(stillFailing.Keys.Intersect(notConstructedHere), Is.Empty, "recorded both as not constructed here and as still failing");

						foreach (Type type in constructible)
						{
							if (Array.IndexOf(notConstructedHere, type.FullName) >= 0)
								continue;

							string expectedFailure;
							if (stillFailing.TryGetValue(type.FullName, out expectedFailure))
							{
								AssertStillFails(host, type, expectedFailure);
								continue;
							}

							Control control = null;
							try
							{
								Assert.DoesNotThrow(() => { control = (Control)Activator.CreateInstance(type); }, type.FullName);
								if (control == null)
									continue;

								// NOTE: parenting and moving are the two steps here not held by an assertion of their
								// own, so a control that threw from one of them would abandon the rest of the pass
								// rather than be recorded as a case; nothing in three assemblies does. Wrap them the
								// way the three steps below are wrapped if one ever does.
								if (!(control is Form))
									host.Controls.Add(control);
								else
									MoveOffscreen((Form)control);

								Assert.DoesNotThrow(() => { IntPtr unused = control.Handle; }, type.FullName);
								Assert.DoesNotThrow(() => control.CreateControl(), type.FullName);

								examine(type, control);
							}
							finally
							{
								if (control != null)
								{
									if (!(control is Form))
										host.Controls.Remove(control);

									// Held to disposing: a control that cannot be disposed is as unusable as one that
									// cannot be constructed, and D4Editor threw out of Dispose here until
									// ui-docking-replace fixed it. Asserted rather than left to throw, so that the one
									// control whose Dispose fails is recorded as a case and the controls after it are
									// still reached - an exception raised here, inside the multiple-assertion block,
									// would abandon the rest of the pass.
									Assert.DoesNotThrow(() => control.Dispose(), type.FullName);

									// And held to having actually been disposed, which is the other half of the same thing: a
									// Dispose override that returns early never reaches Control.Dispose(bool), so the window
									// handle and the child controls are never released and nothing throws to say so.
									Assert.That(control.IsDisposed, Is.True, type.FullName + " was disposed without reaching Control.Dispose(bool)");
								}
							}
						}
					}
				);
		}

		/// <summary>
		/// A type recorded as still failing, run through the same three steps as any other and held to failing in one of
		/// them with the recorded text. <paramref name="expectedFailure"/> is matched against the whole exception chain's
		/// messages, because the cause is typically a resource or a nested control two frames below the constructor.
		/// </summary>
		private static void AssertStillFails(Form host, Type type, string expectedFailure)
		{
			Control control = null;
			try
			{
				Exception failure =
					Assert.Catch
					(
						() =>
						{
							control = (Control)Activator.CreateInstance(type);
							if (!(control is Form))
								host.Controls.Add(control);
							else
								MoveOffscreen((Form)control);

							IntPtr unused = control.Handle;
							control.CreateControl();
						},
						"{0} is recorded as still failing but now constructs; drop its entry",
						type.FullName
					);
				if (failure != null)
					Assert.That(Messages(failure), Does.Contain(expectedFailure), type.FullName + " fails for a reason other than the one recorded against it");
			}
			finally
			{
				if (control != null)
				{
					if (!(control is Form))
						host.Controls.Remove(control);
					DisposeWhatIsLeftOf(control);
				}
			}
		}

		/// <summary>
		/// A control left half-built by a construction sequence that threw part-way may not survive its own
		/// <see cref="Control.Dispose()"/>, and the failure such a case is about would be replaced by one raised while
		/// cleaning up after it - so only the recorded-failure path goes through this, and it reports what it swallowed
		/// rather than hiding it. The ordinary path disposes outright, which is what holds a control to being disposable.
		/// </summary>
		private static void DisposeWhatIsLeftOf(Control control)
		{
			try
			{
				control.Dispose();
			}
			catch (Exception exception)
			{
				TestContext.Out.WriteLine("disposing the remains of " + control.GetType().FullName + " threw: " + exception.Message);
			}
		}

		private static string Messages(Exception exception)
		{
			string messages = String.Empty;
			for (Exception current = exception; current != null; current = current.InnerException)
				messages += current.Message + Environment.NewLine;
			return messages;
		}

		/// <summary>The type and the parameters of each of its public constructors, as a recorded list spells them.</summary>
		private static string Signature(Type type)
		{
			return
				type.FullName
					+ String.Join
					(
						String.Empty,
						type.GetConstructors()
							.Select(constructor => "(" + String.Join(", ", constructor.GetParameters().Select(parameter => parameter.ParameterType.FullName)) + ")")
					);
		}

		private static Form NewOffscreenForm()
		{
			Form form = new Form();
			try
			{
				MoveOffscreen(form);
				form.Size = new Size(800, 600);
				IntPtr unused = form.Handle;
				return form;
			}
			catch
			{
				form.Dispose();
				throw;
			}
		}

		/// <summary> Off every plausible screen, so a form left here is out of the way whether or not anything shows it. </summary>
		public static void MoveOffscreen(Form form)
		{
			form.ShowInTaskbar = false;
			form.StartPosition = FormStartPosition.Manual;
			form.Location = new Point(-32000, -32000);
		}
	}
}
