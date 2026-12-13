/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Reflection;

using Alphora.Dataphor.Frontend.Client.Windows;

using WinForms = System.Windows.Forms;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Puts a <see cref="TitledElement"/> into the state its size members read, without a host, a session or a form.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Every width member of every element under <see cref="TitledElement"/> reads two pieces of activation state, and
	/// neither has a setter a dormant node can use: <c>ControlElement.Control</c>'s registers the control with the host
	/// session, and the character widths are measured inside <c>TitledElement.Activate</c>. Driving an element dormant
	/// instead is what makes a sweep over sixty widths cheap, and this is the whole of what it takes.
	/// </para>
	/// <para>
	/// Shared by <see cref="AlignedElementWidthTest"/> and <see cref="TextEditorWidthTest"/>, which between them cover
	/// both branches of <see cref="TitledElement"/>. Renaming either field fails those fixtures with a sentence naming
	/// it rather than with a NullReferenceException sixty assertions later, which is the intent - the same shape as
	/// <c>TextElementSizeTest.DormantTrigger</c>.
	/// </para>
	/// </remarks>
	internal static class ElementActivation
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
}
