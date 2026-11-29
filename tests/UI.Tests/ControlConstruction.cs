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
	/// Shared by <see cref="ControlConstructionTest"/> and <see cref="WindowsFormConstructionTest"/>, which bring their
	/// own assembly and their own recorded list and nothing else. Both passes here go through the one
	/// <see cref="ForEachConstructedControl"/> below, because the handle dance it holds must not be copied: its
	/// correctness is not obvious from reading it, and a copy that lost the <c>Handle</c> read would still pass while
	/// testing almost nothing.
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
			Assert.That
			(
				ConcreteControls(assembly).Where(type => type.GetConstructor(Type.EmptyTypes) == null).Select(Signature),
				Is.EquivalentTo(withoutAParameterlessConstructor)
			);

			ForEachConstructedControl(assembly, (type, control) => Assert.That(control.IsHandleCreated, Is.True, type.FullName));
		}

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
		/// them is, and on a 192-dot-per-inch display eight buttons whose captions fit on the one line they have.
		/// </para>
		/// </remarks>
		public static void AssertEveryChildFitsWhereItIsDrawn(Assembly assembly, string[] childrenOutsideTheirParent, string[] captionsNarrowerThanTheirText)
		{
			List<string> outside = new List<string>();
			List<string> narrower = new List<string>();

			ForEachConstructedControl(assembly, (type, control) => Collect(type.Name, control, outside, narrower));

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
		/// Whether the control's text fits the height it has, wrapped to the width it has. NOTE: the width used is the
		/// whole control's, where a check box or radio button spends its leftmost dozen-odd pixels on the glyph and a
		/// button its border, so each of those has rather less room for text than this allows. The measure finds clipping
		/// without proving its absence, which is the right way round for a recorded list.
		/// </summary>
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
			return needed.Height <= control.Height;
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
		/// so runs its layout, hands it to <paramref name="examine"/> and disposes it.
		/// </summary>
		/// <remarks>
		/// Forcing the handle first is what makes <see cref="Control.CreateControl"/> do its work: CreateControl is a
		/// no-op while the control's visible chain is false, which it is under a host form that is never shown, and it
		/// ignores that only once the handle exists. Together they run the handle, layout and paint setup - so without
		/// both, a geometry pass would read every child at the coordinates it was constructed with.
		/// </remarks>
		private static void ForEachConstructedControl(Assembly assembly, Action<Type, Control> examine)
		{
			using (Form host = NewOffscreenForm())
				foreach (Type type in Constructible(ConcreteControls(assembly)))
				{
					Control control = null;
					try
					{
						Assert.DoesNotThrow(() => { control = (Control)Activator.CreateInstance(type); }, type.FullName);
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
							control.Dispose();
						}
					}
				}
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

		/// <summary> No form here is ever shown; the position keeps one off every plausible screen even if one were. </summary>
		private static void MoveOffscreen(Form form)
		{
			form.ShowInTaskbar = false;
			form.StartPosition = FormStartPosition.Manual;
			form.Location = new Point(-32000, -32000);
		}
	}
}
