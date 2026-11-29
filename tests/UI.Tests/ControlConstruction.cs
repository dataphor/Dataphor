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
	/// own assembly and their own recorded list and nothing else. The handle dance below is the part that must not
	/// drift between them: its correctness is not obvious from reading it, and a copy that lost the <c>Handle</c> read
	/// would still pass while testing almost nothing.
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
			List<Type> controls = ConcreteControls(assembly);

			Assert.That
			(
				controls.Where(type => type.GetConstructor(Type.EmptyTypes) == null).Select(Signature),
				Is.EquivalentTo(withoutAParameterlessConstructor)
			);

			using (Form host = NewOffscreenForm())
				foreach (Type type in Constructible(controls))
					AssertConstructsAndCreatesItsHandle(type, host);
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
		/// Measuring a caption is not <see cref="TextRenderer.MeasureText(string, Font)"/> on its own: a label wraps,
		/// so a long explanatory caption needs the width it has and as many lines as that takes, and the ampersand that
		/// marks a keyboard mnemonic is not drawn. Measured 2026-11-29, taking the width of one unwrapped line instead
		/// calls three wrapped labels of <c>EditAliasForm</c> clipped when none of them is.
		/// </para>
		/// </remarks>
		public static void AssertEveryChildFitsWhereItIsDrawn(Assembly assembly, string[] childrenOutsideTheirParent, string[] captionsNarrowerThanTheirText)
		{
			List<string> outside = new List<string>();
			List<string> narrower = new List<string>();

			using (Form host = NewOffscreenForm())
				foreach (Type type in Constructible(ConcreteControls(assembly)))
				{
					Control control = (Control)Activator.CreateInstance(type);
					try
					{
						if (!(control is Form))
							host.Controls.Add(control);
						else
							MoveOffscreen((Form)control);

						// The same handle dance AssertConstructsAndCreatesItsHandle explains: it is what runs the
						// layout, and without it every child here would still be at its constructed coordinates.
						IntPtr unused = control.Handle;
						control.CreateControl();

						Collect(type.Name, control, outside, narrower);
					}
					finally
					{
						if (!(control is Form))
							host.Controls.Remove(control);
						control.Dispose();
					}
				}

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
			foreach (Control child in control.Controls)
			{
				// A parent with no client area has nothing to be inside and has not been laid out: the property grid's
				// own editors are built that way, and reporting them would bury the forms this pass is about.
				Rectangle available = child.Parent.ClientRectangle;
				if ((available.Width > 0) && (available.Height > 0) && !available.Contains(child.Bounds))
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

		private static bool CaptionFits(Control control)
		{
			Size needed =
				TextRenderer.MeasureText
				(
					WithoutMnemonicMarkers(control.Text),
					control.Font,
					new Size(control.Width, Int32.MaxValue),
					TextFormatFlags.WordBreak
				);
			return needed.Height <= control.Height;
		}

		/// <summary> The text as the control draws it: a single ampersand marks the mnemonic and is not drawn, a doubled one draws as one. </summary>
		private static string WithoutMnemonicMarkers(string text)
		{
			return String.Join("&", text.Split("&&").Select(part => part.Replace("&", String.Empty)));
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

		private static void AssertConstructsAndCreatesItsHandle(Type type, Form host)
		{
			Control control = null;
			try
			{
				Assert.DoesNotThrow(() => { control = (Control)Activator.CreateInstance(type); }, type.FullName);
				if (!(control is Form))
					host.Controls.Add(control);
				else
					MoveOffscreen((Form)control);

				// Forcing the handle first is what makes CreateControl do its work: CreateControl is a no-op while the
				// control's visible chain is false, which it is under a host form that is never shown, and it ignores
				// that only once the handle exists. Together they run the handle, layout and paint setup.
				Assert.DoesNotThrow(() => { IntPtr unused = control.Handle; }, type.FullName);
				Assert.DoesNotThrow(() => control.CreateControl(), type.FullName);
				Assert.That(control.IsHandleCreated, Is.True, type.FullName);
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
