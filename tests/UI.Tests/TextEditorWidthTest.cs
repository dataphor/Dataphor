/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Reflection;
using System.Threading;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client;
using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The same question <see cref="AlignedElementWidthTest"/> asks, one branch of <see cref="TitledElement"/> over: a
	/// <c>texteditor</c> that declares its width as a count of characters is given a control whose text area holds that
	/// many characters. It answered <em>no width at all</em> before this fixture existed - the element overrode the
	/// three height members and none of the three width ones - so the whole of its natural width was whatever its title
	/// label needed, and a container could squeeze it below the width of its own scroll bar.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Each case is the worst case a container can hand an element: the control is pinned to exactly the dots the
	/// element computes, with no room to grow into, which is what an element gets when it is the widest thing in its
	/// container. The width is the shipped <c>GetControlNaturalWidth</c> and the sizing is the shipped
	/// <c>LayoutControl</c>, so what is asserted is what would be drawn. The discipline is
	/// <see cref="AlignedElementWidthTest"/>'s and its remarks explain it at more length.
	/// </para>
	/// <para>
	/// The need is measured with the control's own metric rather than with <c>CharacterWidths</c>, so that the two
	/// sides of each assertion stay independent. This editor draws in a fixed-pitch font and publishes its own advance
	/// - <c>TextView.WideSpaceWidth</c>, measured 8 dots at 96 dots per inch and 16 at 192, which is exactly the width
	/// of one digit at each - while the client's character arithmetic is calibrated with GDI+ and answers 5 dots more
	/// than that at one character and 19 more at sixty. Crossing the two deliberately is the same choice
	/// <see cref="AlignedElementWidthTest"/> makes: what the element asked for is compared against what the control
	/// says it needs, and neither number is written down here.
	/// </para>
	/// <para>
	/// The drawn area is read as <c>TextView.DrawingPosition</c>, which the control fills in when it lays its text area
	/// out - so each case forces one paint first, into a throwaway bitmap, with no form and no window shown; without it
	/// the rectangle is empty. <c>TextArea.Width</c> less the visible margins is the same number and needs no paint,
	/// but it is the element's own arithmetic read back rather than what the control decided.
	/// </para>
	/// <para>
	/// The element class is internal - which <see cref="NodeTypeRegistrationTest"/> records as a deliberate
	/// compatibility fact - so it is reached the way the shipped node-type table reaches it, by name through its
	/// assembly, and its two protected width members by reflection. <see cref="ElementActivation"/> fills the two
	/// pieces of activation state every width member reads; the row height is left unset, being height-only.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class TextEditorWidthTest
	{
		/// <summary> Every count a form document plausibly declares, which is the range
		/// <see cref="AlignedElementWidthTest"/> and <see cref="CharacterWidthTest"/> sweep too. </summary>
		private const int MaxCharacters = 60;

		/// <summary> The reproduction: against the shipped code every count fails, the natural width having been zero
		/// whatever the element declared. </summary>
		[Test]
		public void ATextEditorDrawsTheCharactersItWasSizedFor()
		{
			// One multiple-assertion block, so that a run names every count that fails rather than only the narrowest -
			// which is what says whether a failure is the bottom of the range or the whole of it.
			Assert.Multiple
			(
				() =>
				{
					for (int characters = 1; characters <= MaxCharacters; characters++)
						using (DBTextEdit control = new DBTextEdit())
						{
							DormantTextEditor element = new DormantTextEditor(control, characters);
							int computed = element.NaturalWidth;
							int drawnIn = element.PinToAndMeasure(computed);
							int needed = characters * element.CharacterAdvance;
							Assert.That
							(
								drawnIn,
								Is.GreaterThanOrEqualTo(needed),
								"a texteditor declared " + characters + " characters wide is computed at " + computed
									+ " dots and draws its text in " + drawnIn + ", where that many characters need " + needed
							);
						}
				}
			);
		}

		/// <summary> The other half of the change, and the floor a container short of room squeezes the element to: at
		/// the minimum width the element answers, there is still a character's room to draw in. Against the shipped
		/// code the minimum was one average character and nothing else, which leaves the drawing rectangle narrower
		/// than nothing. </summary>
		[Test]
		public void ATextEditorSqueezedToItsMinimumStillDrawsACharacter()
		{
			using (DBTextEdit control = new DBTextEdit())
			{
				DormantTextEditor element = new DormantTextEditor(control, 1);
				int minimum = element.MinWidth;
				int drawnIn = element.PinToAndMeasure(minimum);
				Assert.That
				(
					drawnIn,
					Is.GreaterThanOrEqualTo(element.CharacterAdvance),
					"a texteditor laid out at the " + minimum + " dots it answers as its minimum draws its text in " + drawnIn
						+ ", where one character needs " + element.CharacterAdvance
				);
			}
		}

		/// <summary> A <c>texteditor</c> element built with no host, no session and no form, and what a case needs from
		/// it: the two shipped width answers, the shipped control sizing, and the control's own character advance. </summary>
		private class DormantTextEditor
		{
			private const string ElementTypeName = "Alphora.Dataphor.Frontend.Client.Windows.TextEditor";

			private static readonly Type _elementType =
				typeof(DBTextEdit).Assembly.GetType(ElementTypeName)
					?? throw new InvalidOperationException("the Windows client no longer carries a class named " + ElementTypeName);

			private static readonly MethodInfo _naturalWidth = ProtectedMethod("GetControlNaturalWidth");
			private static readonly MethodInfo _minWidth = ProtectedMethod("GetControlMinWidth");
			private static readonly MethodInfo _layoutControl = ProtectedMethod("LayoutControl");

			private static MethodInfo ProtectedMethod(string name)
			{
				return
					_elementType.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
						?? throw new InvalidOperationException(_elementType.Name + " no longer has a protected method named " + name);
			}

			public DormantTextEditor(DBTextEdit control, int characters)
			{
				_control = control;
				_element = Activator.CreateInstance(_elementType, true);
				ElementActivation.Fill((TitledElement)_element, control);
				// Through the published interface, which is what a form document writes and the one width member a
				// custom C# extension can reach.
				((ITextEditor)_element).Width = characters;
			}

			private readonly DBTextEdit _control;
			private readonly object _element;

			public int NaturalWidth
			{
				get { return (int)_naturalWidth.Invoke(_element, null); }
			}

			public int MinWidth
			{
				get { return (int)_minWidth.Invoke(_element, null); }
			}

			/// <summary> What one character of this control's fixed-pitch font advances the pen, as the control itself
			/// reports it. </summary>
			public int CharacterAdvance
			{
				get { return _control.ActiveTextAreaControl.TextArea.TextView.WideSpaceWidth; }
			}

			/// <summary>
			/// Lays the control out at exactly the given width - the rectangle <c>TitledElement.InternalLayout</c> hands
			/// <c>LayoutControl</c> once it has taken the title out of the element's own bounds - and answers the width
			/// of the rectangle the control then draws text in. The height is the control's own, nothing here being
			/// about height.
			/// </summary>
			public int PinToAndMeasure(int width)
			{
				_layoutControl.Invoke(_element, new object[] { new Rectangle(0, 0, width, _control.Height) });
				// The control fills DrawingPosition in as it paints, and nothing here is shown, so ask for one paint
				// into a bitmap that is thrown away. Without it the rectangle is empty whatever the control's size.
				// A control laid out at no width at all cannot be painted - DrawToBitmap refuses an empty rectangle -
				// and the drawing position of a control that never painted is the empty one it was built with, which
				// is the right answer and is what keeps the reproduction a number rather than an exception.
				if ((_control.Width > 0) && (_control.Height > 0))
					using (Bitmap bitmap = new Bitmap(_control.Width, _control.Height))
						_control.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
				return _control.ActiveTextAreaControl.TextArea.TextView.DrawingPosition.Width;
			}
		}
	}
}
