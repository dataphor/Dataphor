/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// That constructing <see cref="ImageCaptureForm"/> reaches no capture device.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The one form this assembly ships whose construction used to touch hardware, and the reason this case exists on
	/// its own rather than inside <see cref="WindowsFormConstructionTest"/>, which constructs it among all the others:
	/// connecting to a capture device reached through the Video for Windows compatibility layer opens that driver's
	/// capture-source property page - a modal native window titled "Video Source" - and nothing in a test run closes
	/// one. A hang costs the whole run rather than the case, the same hazard <see cref="WindowsFormsSetUp"/> exists
	/// for one layer up, and it is invisible: the run simply sits there.
	/// </para>
	/// <para>
	/// Measured 2026-11-29 on a machine reporting exactly one device, the "Microsoft WDM Image Capture (Win32)" shim
	/// that is present without any camera: constructing the form opened the dialog and the run stopped until it was
	/// closed by hand. Exactly one is the trigger - 3.1 auto-selected a lone device as a convenience, and selecting is
	/// what connects - so zero devices and two or more both leave it shut, which is why a machine or a continuous-
	/// integration image without a camera never sees it and why this cannot be left to be noticed.
	/// </para>
	/// <para>
	/// The assertions read private state because the form exposes none of this: the invariant is about what the
	/// constructor did, not about what it returns. On a machine reporting other than one device they hold either way,
	/// so the device count is recorded with any failure to say whether this run was in a position to tell.
	/// </para>
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class ImageCaptureFormTest
	{
		/// <summary> Int32.MinValue is what the form's two capture handles hold while it is connected to nothing. </summary>
		private const int NotConnected = Int32.MinValue;

		[Test]
		public void ConstructingReachesNoCaptureDevice()
		{
			using (ImageCaptureForm form = new ImageCaptureForm())
			{
				ComboBox devices = (ComboBox)Field(form, "FDevices");
				string reportedDevices = devices.Items.Count + " device(s) reported";

				Assert.That(devices.SelectedIndex, Is.EqualTo(-1), "a device was selected by the constructor; " + reportedDevices);
				Assert.That(Field(form, "_videoHandle"), Is.EqualTo(NotConnected), "a capture window was created by the constructor; " + reportedDevices);
				Assert.That(Field(form, "_currentDevice"), Is.EqualTo(NotConnected), "a driver was connected by the constructor; " + reportedDevices);

				// Creating the handle is what WindowsFormConstructionTest does to every form, and it dispatches messages
				// to this one; none of them may reach a device either.
				IntPtr unused = form.Handle;
				form.CreateControl();

				Assert.That(devices.SelectedIndex, Is.EqualTo(-1), "a device was selected while the handle was created; " + reportedDevices);
				Assert.That(Field(form, "_videoHandle"), Is.EqualTo(NotConnected), "a capture window was created while the handle was created; " + reportedDevices);
				Assert.That(Field(form, "_currentDevice"), Is.EqualTo(NotConnected), "a driver was connected while the handle was created; " + reportedDevices);
			}
		}

		private static object Field(object instance, string name)
		{
			FieldInfo field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
			Assert.That(field, Is.Not.Null, "ImageCaptureForm no longer has a field named " + name);
			return field.GetValue(instance);
		}
	}
}
