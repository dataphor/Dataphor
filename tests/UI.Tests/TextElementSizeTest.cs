/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client.Windows;

// The button class a trigger builds, by alias: Alphora.Dataphor.Frontend.Client.Windows holds several names that
// collide with the control library's own, so only the one type wanted is named here.
using ExtendedButton = Alphora.Dataphor.DAE.Client.Controls.ExtendedButton;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// The one invariant a text-bearing element has to keep: an element that measures its own text is laid out big
	/// enough to draw that text, even inside a container with less room than its children together asked for. A
	/// <see cref="StaticText"/> and a <see cref="Trigger"/> are the two cases, because those are the two that were
	/// reported drawn short - a label 11 dots high for a 13-dot font, and a caption cut to "Assign Gri".
	/// </summary>
	/// <remarks>
	/// <para>
	/// Neither symptom reproduced. The probe form was driven in a hosted client session on 2026-12-09 and every
	/// element's three sizes read beside the bounds of the control it was handed: at 96 dots per inch the label was
	/// given 22 dots of height for text 18 dots tall and the trigger 127 dots of width for a caption 106 dots wide, and
	/// the same held at 192 dots per inch and in a window narrower than the form asked for. This fixture is what makes
	/// that answer cheap to get again, since the suite held the invariant nowhere:
	/// <see cref="ScheduleElementSizeTest"/> pins the opposite case, an element whose minimum size is deliberately
	/// <em>below</em> its natural size so that a short container may squeeze it.
	/// </para>
	/// <para>
	/// Each case asserts the room the element ended up with against the element's own measurement of its own text,
	/// taken from a real control of the fixture's own, rather than against a dot count written in here - so
	/// the case is a statement about the code and not about the font or the display of the machine running it, for the
	/// reason <see cref="CharacterWidthTest"/> gives at more length.
	/// </para>
	/// <para>
	/// Both elements need a host for one thing, which the fixture hands them instead: the control they draw on, which
	/// activation creates. The sizes under test are the shipped <c>InternalNaturalSize</c>, <c>MinSize</c> and
	/// <c>MaxSize</c>, and the allocation is the shipped <c>Column.InternalLayout</c>, <c>Row.InternalLayout</c> and
	/// <c>ContainerElement.AllocateProportionally</c>. The trigger's own <c>InternalLayout</c> - which aligns within
	/// the space it was given and clamps the height back to its natural height before assigning to the button - runs
	/// too, and the case reads the button's resulting bounds, so what is asserted is what would be drawn. The static
	/// text's <c>InternalLayout</c> is the assignment alone and is overridden to record the rectangle instead, the same
	/// shape as <c>ScheduleElementSizeTest.RecordingSchedule</c>: a label left at the <c>AutoSize</c> that activation
	/// turns off would size itself to its text whatever it was assigned, which would make the assertion true by
	/// construction.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class TextElementSizeTest
	{
		/// <summary> A static text drawing on a label of the fixture's own, measured by the shipped
		/// <c>SetLabelText</c>, with its one host-dependent member replaced by a recorder. </summary>
		private class RecordingStaticText : StaticText
		{
			public Rectangle LaidOutTo;

			/// <param name="label"> The label the element draws on; the caller owns it, because the shipped
			/// <c>DisposeLabel</c> runs only on deactivation and asks the host session to unregister the control.
			/// </param>
			public RecordingStaticText(ExtendedLabel label, string text)
			{
				_label = label;
				_text = text;
				SetLabelText(text);
			}

			/// <summary> What the element measured its own text at - the dots it must be given to draw it. </summary>
			public Size MeasuredText
			{
				get { return _labelSize; }
			}

			protected override void InternalLayout(Rectangle bounds)
			{
				LaidOutTo = bounds;
			}
		}

		/// <summary> A trigger drawing on a button of the fixture's own - the one piece of activation state it is given
		/// rather than making. Its layout is the shipped one, so the case reads the button's bounds. </summary>
		private class DormantTrigger : Trigger
		{
			// The button is the one piece of activation state a subclass cannot reach: Trigger keeps it in a private
			// field whose only setter registers the control with the host session, and its natural size reads that
			// button's text and image, so the field has to be filled. Renaming the field fails this fixture loudly,
			// which is the intent.
			private static readonly FieldInfo _buttonField =
				typeof(Trigger).GetField("_button", BindingFlags.Instance | BindingFlags.NonPublic)
					?? throw new InvalidOperationException("Trigger no longer holds its button in a private field named _button");

			/// <param name="button"> The button the element draws on, with its caption already set; the caller owns it.
			/// </param>
			public DormantTrigger(ExtendedButton button)
			{
				_buttonField.SetValue(this, button);

				// The two lines of InternalUpdateText that do the measuring. The rest of that method allocates the
				// caption's accelerator through the parent form, which a dormant node has none of.
				using (Graphics graphics = button.CreateGraphics())
					_textPixelSize = Size.Ceiling(graphics.MeasureString(button.Text, button.Font));
			}
		}

		/// <summary> A sibling that can be squeezed: its minimum size is below its natural size, which is what makes a
		/// container short of room run the allocator's shrinking rounds rather than settle on its first pass.
		/// </summary>
		private class Filler : Element
		{
			protected override Size InternalNaturalSize
			{
				get { return new Size(100, 400); }
			}

			protected override Size InternalMinSize
			{
				get { return new Size(100, 50); }
			}

			protected override Size InternalMaxSize
			{
				get { return new Size(10000, 10000); }
			}

			protected override void InternalLayout(Rectangle bounds)
			{
			}
		}

		/// <summary>
		/// A column with less height than its children together asked for still hands the static text enough room for
		/// the text the static text measured, rather than taking the shortfall out of it. The column is also given
		/// exactly the width the static text asked for, so the horizontal half of the claim is tight too.
		/// </summary>
		[Test]
		public void AColumnShortOfRoomStillFitsAStaticTextsOwnText()
		{
			using (ExtendedLabel label = new ExtendedLabel())
			using (Column column = new Column())
			{
				RecordingStaticText staticText = new RecordingStaticText(label, "Nothing has run yet.");
				column.Children.Add(staticText);
				column.Children.Add(new Filler());

				Size asked = staticText.NaturalSize;

				// Less than the two children together ask for, and more than the static text alone does, so the
				// shortfall has to come out of one of them.
				int squeezed = asked.Height + 40;
				Assert.That(column.NaturalSize.Height, Is.GreaterThan(squeezed), "the column was given as much height as it asked for, so this case says nothing about a container short of room");

				column.Layout(new Rectangle(0, 0, asked.Width, squeezed));

				Assert.That(staticText.LaidOutTo.Height, Is.GreaterThanOrEqualTo(staticText.MeasuredText.Height), "the static text was laid out shorter than the text it measured, so its text is clipped vertically");
				Assert.That(staticText.LaidOutTo.Width, Is.GreaterThanOrEqualTo(staticText.MeasuredText.Width), "the static text was laid out narrower than the text it measured, so its text is clipped horizontally");
			}
		}

		/// <summary>
		/// A row with half the width its triggers together asked for still hands each of them enough room for its own
		/// caption. Four captions of different lengths, because the allocator divides what there is in proportion to
		/// each child's natural size and one child alone would never show that.
		/// </summary>
		[Test]
		public void ARowShortOfRoomStillFitsEveryTriggersOwnCaption()
		{
			string[] captions = new string[] { "Assign &Grid Menus", "Run", "Clear the status line", "&Close" };
			List<ExtendedButton> buttons = new List<ExtendedButton>();
			try
			{
				using (Row row = new Row())
				{
					foreach (string caption in captions)
					{
						ExtendedButton button = new ExtendedButton();
						buttons.Add(button);
						button.Text = caption;

						// So that a button the layout never reached fails rather than passing on the default size a
						// Windows Forms button is born with, which is wide enough for the shorter captions here.
						button.Size = Size.Empty;

						row.Children.Add(new DormantTrigger(button));
					}

					Size asked = row.NaturalSize;
					row.Layout(new Rectangle(0, 0, asked.Width / 2, asked.Height));

					for (int i = 0; i < captions.Length; i++)
					{
						// What the button actually draws: a Windows Forms button renders its caption through
						// TextRenderer rather than through Graphics.MeasureString, and NoPadding asks for the glyphs'
						// own extent. The accelerator marker is measured as a glyph, which only makes the expectation
						// stricter than what reaches the screen.
						Size drawn =
							TextRenderer.MeasureText
							(
								captions[i],
								buttons[i].Font,
								new Size(Int32.MaxValue, Int32.MaxValue),
								TextFormatFlags.SingleLine | TextFormatFlags.NoPadding
							);

						Assert.That(buttons[i].Width, Is.GreaterThanOrEqualTo(drawn.Width), "the trigger captioned \"" + captions[i] + "\" was laid out narrower than its caption, so the caption is cut");
						Assert.That(buttons[i].Height, Is.GreaterThanOrEqualTo(drawn.Height), "the trigger captioned \"" + captions[i] + "\" was laid out shorter than its caption");
					}
				}
			}
			finally
			{
				foreach (ExtendedButton button in buttons)
					button.Dispose();
			}
		}
	}
}
