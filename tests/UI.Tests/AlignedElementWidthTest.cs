/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client.Windows;

using WinForms = System.Windows.Forms;

// The four controls the elements under test are drawn on, by alias rather than by importing the control library's
// namespace: it holds a Grid, a Tree and a Search whose names collide with the Frontend namespace imported above.
using DateLookup = Alphora.Dataphor.DAE.Client.Controls.DateLookup;
using DBText = Alphora.Dataphor.DAE.Client.Controls.DBText;
using DBTextBox = Alphora.Dataphor.DAE.Client.Controls.DBTextBox;
using NumericScrollBox = Alphora.Dataphor.DAE.Client.Controls.NumericScrollBox;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The step <see cref="CharacterWidthTest"/> stops one short of. That fixture pins the arithmetic - the dots
	/// answered for N characters are enough to draw N characters in - and this one pins the control: an element that
	/// declares its width as a count of characters is given a control whose <em>text area</em> holds that many
	/// characters. The count buys the control's <em>outer</em> width, and a control spends part of that on itself - a
	/// text box's frame, a numeric or date box's button - so the two numbers are not the same one, and the defect this
	/// fixture is about lived in exactly that gap.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Each case is the worst case a container can hand an element: the control is pinned to exactly the dots the
	/// element computes, with no room to grow into, which is what an element gets when it is the widest thing in its
	/// container. The width is the shipped <c>GetControlNaturalWidth</c> and the sizing is the shipped
	/// <c>LayoutControl</c>, so what is asserted is what would be drawn.
	/// </para>
	/// <para>
	/// The area is read as the area the control actually draws text in rather than as its client rectangle: for the
	/// three text-bearing controls that is the native edit control's formatting rectangle (<c>EM_GETRECT</c>), which is
	/// two dots narrower than the client area, and for <see cref="DBText"/> - a label, which formats its own text - it
	/// is the client width. Those two dots are the whole of the reproduction: against the shipped code a
	/// <c>textbox</c> declared one character wide drew in one dot less than a digit needs, and the same box measured by
	/// its client area would have looked like a fit.
	/// </para>
	/// <para>
	/// The need is measured with the engine that draws, which for a native edit control is GDI -
	/// <see cref="WinForms.TextRenderer"/>, with <c>NoPadding</c> for the glyphs' own extent - and not
	/// <see cref="Graphics.MeasureString"/>, which is GDI+ and lays the same digits out about 15 % wider. Crossing the
	/// two by accident is how this defect was first reported a character worse than it is: the client's whole
	/// character-count arithmetic is calibrated with GDI+, so an element asks for a GDI+ sized box and gets GDI drawn
	/// text, and the difference is slack that happens to cover the frame several times over. The label is the one
	/// element measured with GDI+ instead, deliberately: it has no chrome, so its text area is exactly what the
	/// arithmetic answered, and comparing that against the engine the arithmetic was calibrated with is the tight
	/// comparison - stricter than what reaches the screen, since a label draws with GDI as well.
	/// </para>
	/// <para>
	/// Digits, for the reason <see cref="CharacterWidthTest"/> gives at more length: a count of characters is a count
	/// of <em>average</em> characters, and digits in the fonts a Windows control is given are no wider than average, so
	/// a column of them is exactly the promise a form author makes by writing a width. No case asserts a dot count,
	/// for the reason <see cref="CalendarPopupGeometryTest"/> gives: both sides of every comparison are read from the
	/// same control at the same moment, so a case is a statement about the code and not about this machine's font or
	/// display.
	/// </para>
	/// <para>
	/// A composite element's text area is still a few dots below what its element computed, because the inner text box
	/// keeps its own frame inside the rectangle the outer control leaves it - see the <c>NOTE:</c> on
	/// <c>AlignedElement.GetControlChromeWidth</c>, which records why that is left alone. The digits fit regardless,
	/// which is what these cases assert; they do not assert that the fit is tight.
	/// </para>
	/// <para>
	/// Every element is driven dormant - no host, no session, no form - which is what makes the sweep cheap. Two
	/// pieces of activation state have to be filled in for a width member to run, and neither has a reachable setter;
	/// <see cref="Activation"/> fills them by reflection and says so loudly if either is renamed.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class AlignedElementWidthTest
	{
		/// <summary> Every count a form document plausibly declares, which is the range
		/// <see cref="CharacterWidthTest"/> sweeps too. </summary>
		private const int MaxCharacters = 60;

		/// <summary> A <c>textbox</c>, the element the defect was found in: the one of the four whose control's frame
		/// was unaccounted for. Fails at one character against the shipped code. </summary>
		[Test]
		public void APlainTextBoxDrawsTheCharactersItWasSizedFor()
		{
			AssertEveryCountIsDrawnWhole
			(
				"textbox",
				characters =>
				{
					using (DBTextBox control = new DBTextBox())
					{
						DormantTextBox element = new DormantTextBox(control, characters);
						int computed = PinToItsOwnWidth(element, control);
						return new Fit(computed, FormattingWidthOf(control), DigitsInGDI(control, characters));
					}
				}
			);
		}

		/// <summary> A <c>text</c> element, the read-only sibling of the one above. Its control is a label with no
		/// frame at all, so the element's answer and its text area are the same number. </summary>
		[Test]
		public void ATextElementDrawsTheCharactersItWasSizedFor()
		{
			AssertEveryCountIsDrawnWhole
			(
				"text",
				characters =>
				{
					using (DBText control = new DBText())
					{
						DormantText element = new DormantText(control, characters);
						int computed = PinToItsOwnWidth(element, control);
						return new Fit(computed, control.ClientSize.Width, DigitsInGDIPlus(control, characters));
					}
				}
			);
		}

		/// <summary> A <c>numerictextbox</c>, whose control is a borderless container holding a text box beside a pair
		/// of spin buttons. It allowed for that container's own chrome before this fixture existed; the case is here so
		/// that all four elements are held to one rule rather than three of them to it. </summary>
		[Test]
		public void ANumericTextBoxDrawsTheCharactersItWasSizedFor()
		{
			AssertEveryCountIsDrawnWhole
			(
				"numerictextbox",
				characters =>
				{
					using (NumericScrollBox control = new NumericScrollBox())
					{
						DormantNumericTextBox element = new DormantNumericTextBox(control, characters);
						int computed = PinToItsOwnWidth(element, control);
						return new Fit(computed, FormattingWidthOf(control.TextBox), DigitsInGDI(control.TextBox, characters));
					}
				}
			);
		}

		/// <summary> A <c>datetimebox</c>, the other composite: a text box beside the button that drops the calendar
		/// down. </summary>
		[Test]
		public void ADateTimeBoxDrawsTheCharactersItWasSizedFor()
		{
			AssertEveryCountIsDrawnWhole
			(
				"datetimebox",
				characters =>
				{
					using (DateLookup control = new DateLookup())
					{
						DormantDateTimeBox element = new DormantDateTimeBox(control, characters);
						int computed = PinToItsOwnWidth(element, control);
						return new Fit(computed, FormattingWidthOf(control.TextBox), DigitsInGDI(control.TextBox, characters));
					}
				}
			);
		}

		/// <summary> What one count's measurement answers: the dots the element computed, the dots the control draws
		/// text in, and the dots that many digits take. </summary>
		private struct Fit
		{
			public Fit(int computed, int drawnIn, int needed)
			{
				Computed = computed;
				DrawnIn = drawnIn;
				Needed = needed;
			}

			public readonly int Computed;
			public readonly int DrawnIn;
			public readonly int Needed;
		}

		/// <summary>
		/// Sweeps every count and holds each to drawing its digits whole. One multiple-assertion block, so that a run
		/// names every count that fails rather than only the narrowest - which is what says whether a failure is the
		/// bottom of the range or the whole of it.
		/// </summary>
		private static void AssertEveryCountIsDrawnWhole(string element, Func<int, Fit> measure)
		{
			Assert.Multiple
			(
				() =>
				{
					for (int characters = 1; characters <= MaxCharacters; characters++)
					{
						Fit fit = measure(characters);
						Assert.That
						(
							fit.DrawnIn,
							Is.GreaterThanOrEqualTo(fit.Needed),
							"a " + element + " declared " + characters + " characters wide is computed at " + fit.Computed
								+ " dots and draws its text in " + fit.DrawnIn + ", where " + characters + " digits need " + fit.Needed
						);
					}
				}
			);
		}

		/// <summary>
		/// Lays the element out at exactly the width it asked for and answers that width. The height is the control's
		/// own, nothing here being about height; the rectangle is the one <c>TitledElement.InternalLayout</c> hands
		/// <c>LayoutControl</c> once it has taken the title out of the element's own bounds.
		/// </summary>
		private static int PinToItsOwnWidth(IDormantElement element, WinForms.Control control)
		{
			int width = element.ComputedWidth;
			element.LayOutControl(new Rectangle(0, 0, width, control.Height));
			return width;
		}

		/// <summary> What a dormant element of any of the four classes lets a case reach: the shipped width answer and
		/// the shipped control sizing, both of which are protected on the element itself. </summary>
		private interface IDormantElement
		{
			int ComputedWidth { get; }

			void LayOutControl(Rectangle bounds);
		}

		private class DormantText : Text, IDormantElement
		{
			public DormantText(DBText control, int characters)
			{
				Activation.Fill(this, control);
				Width = characters;
			}

			public int ComputedWidth { get { return GetControlNaturalWidth(); } }

			public void LayOutControl(Rectangle bounds)
			{
				LayoutControl(bounds);
			}
		}

		private class DormantTextBox : TextBox, IDormantElement
		{
			public DormantTextBox(DBTextBox control, int characters)
			{
				Activation.Fill(this, control);
				Width = characters;
			}

			public int ComputedWidth { get { return GetControlNaturalWidth(); } }

			public void LayOutControl(Rectangle bounds)
			{
				LayoutControl(bounds);
			}
		}

		private class DormantNumericTextBox : NumericTextBox, IDormantElement
		{
			public DormantNumericTextBox(NumericScrollBox control, int characters)
			{
				Activation.Fill(this, control);
				Width = characters;
			}

			public int ComputedWidth { get { return GetControlNaturalWidth(); } }

			public void LayOutControl(Rectangle bounds)
			{
				LayoutControl(bounds);
			}
		}

		private class DormantDateTimeBox : DateTimeBox, IDormantElement
		{
			public DormantDateTimeBox(DateLookup control, int characters)
			{
				Activation.Fill(this, control);
				Width = characters;
			}

			public int ComputedWidth { get { return GetControlNaturalWidth(); } }

			public void LayOutControl(Rectangle bounds)
			{
				LayoutControl(bounds);
			}
		}

		/// <summary>
		/// The two pieces of activation state every width member here reads, filled in by reflection because neither
		/// has a setter a dormant node can use: <c>ControlElement.Control</c>'s registers the control with the host
		/// session, and the character widths are measured inside <c>TitledElement.Activate</c>. Renaming either field
		/// fails this fixture with a sentence naming it rather than with a NullReferenceException sixty assertions
		/// later, which is the intent - the same shape as <c>TextElementSizeTest.DormantTrigger</c>.
		/// </summary>
		private static class Activation
		{
			private static readonly FieldInfo _controlField = PrivateField(typeof(ControlElement), "_control");
			private static readonly FieldInfo _characterWidthsField = PrivateField(typeof(TitledElement), "_characterWidths");

			private static FieldInfo PrivateField(Type type, string name)
			{
				return
					type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
						?? throw new InvalidOperationException(type.Name + " no longer holds that state in a private field named " + name);
			}

			public static void Fill(TitledElement element, WinForms.Control control)
			{
				_controlField.SetValue(element, control);
				_characterWidthsField.SetValue(element, Element.GetCharacterWidths(control));
			}
		}

		/// <summary> That many digits as GDI lays them out, which is what a native edit control draws with.
		/// <c>NoPadding</c> asks for the glyphs' own extent rather than the few dots a measurement otherwise reserves
		/// for a caret and a margin. </summary>
		private static int DigitsInGDI(WinForms.Control control, int digits)
		{
			return
				WinForms.TextRenderer.MeasureText
				(
					new String('0', digits),
					control.Font,
					new Size(Int32.MaxValue, Int32.MaxValue),
					WinForms.TextFormatFlags.SingleLine | WinForms.TextFormatFlags.NoPadding
				).Width;
		}

		/// <summary> That many digits as GDI+ lays them out, which is the engine <c>CharacterWidths</c> is calibrated
		/// with; see the fixture's remarks for why the label alone is measured this way. </summary>
		private static int DigitsInGDIPlus(WinForms.Control control, int digits)
		{
			using (Graphics graphics = control.CreateGraphics())
				return (int)Math.Ceiling(graphics.MeasureString(new String('0', digits), control.Font).Width);
		}

		/// <summary>
		/// The width of the rectangle a native edit control formats its text in. Nothing in Windows Forms exposes it,
		/// so the native message is the only way to ask; it is a read, and changes no window state.
		/// </summary>
		/// <remarks>
		/// The rectangle belongs to the window, and a control here has one well before this runs - measuring the
		/// character widths creates a <see cref="Graphics"/> from the control, which realises it. It follows the
		/// control's size afterwards rather than being frozen at that moment, which is what the sweep demonstrates:
		/// the handle is created at the control's default width of about a hundred dots, and the sixty-character case
		/// passes needing over three hundred.
		/// </remarks>
		private static int FormattingWidthOf(WinForms.Control control)
		{
			RECT formatting = new RECT();
			SendMessage(control.Handle, EM_GETRECT, IntPtr.Zero, ref formatting);
			return formatting.Right - formatting.Left;
		}

		private const int EM_GETRECT = 0x00B2;

		[StructLayout(LayoutKind.Sequential)]
		private struct RECT
		{
			public int Left;
			public int Top;
			public int Right;
			public int Bottom;
		}

		[DllImport("user32.dll", CharSet = CharSet.Auto, CallingConvention = CallingConvention.Winapi)]
		private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, ref RECT lParam);
	}
}
