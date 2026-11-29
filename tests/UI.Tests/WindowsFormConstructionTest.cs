/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Constructs every control and form the Windows client ships and creates its window handle.
	/// <see cref="ControlConstructionTest"/>'s subject, one assembly over: on .NET 10 a control can compile and then fail
	/// at run time, so this is the pass that asks whether the client's screens can be put on screen at all rather than
	/// only whether they build.
	/// </summary>
	/// <remarks>
	/// Four of these matter more than the rest, because they are the surface every other failure is seen through:
	/// <see cref="ErrorListView"/>, <see cref="ExceptionForm"/>, <see cref="ErrorListForm"/> and <see cref="BaseForm"/>.
	/// A broken error dialog hides every defect the rest of the Windows client work is trying to find, and the tray
	/// configuration utility reaches the same path.
	/// </remarks>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class WindowsFormConstructionTest
	{
		/// <summary>
		/// The public concrete controls with no public parameterless constructor, recorded with their signatures rather
		/// than silently skipped so that a control losing its constructor is a diff here. Both are forms that take what
		/// they are opened for.
		/// </summary>
		private static readonly string[] _controlsWithoutAParameterlessConstructor =
		{
			"Alphora.Dataphor.Frontend.Client.Windows.FindReplaceForm(Alphora.Dataphor.Frontend.Client.Windows.FindAction)",
			"Alphora.Dataphor.Frontend.Client.Windows.StatusForm(System.String)"
		};

		[Test]
		public void EveryControlConstructsAndCreatesItsHandle()
		{
			List<Type> controls =
				typeof(Session).Assembly.GetTypes()
					.Where(type => type.IsPublic && !type.IsAbstract && typeof(Control).IsAssignableFrom(type))
					.OrderBy(type => type.FullName, StringComparer.Ordinal)
					.ToList();

			Assert.That
			(
				controls.Where(type => type.GetConstructor(Type.EmptyTypes) == null).Select(Signature),
				Is.EquivalentTo(_controlsWithoutAParameterlessConstructor)
			);

			using (Form host = NewOffscreenForm())
			{
				foreach (Type type in controls.Where(type => type.GetConstructor(Type.EmptyTypes) != null))
				{
					Control control = null;
					try
					{
						Assert.DoesNotThrow(() => { control = (Control)Activator.CreateInstance(type); }, type.FullName);
						if (!(control is Form))
							host.Controls.Add(control);
						else
							MoveOffscreen((Form)control);

						// Forcing the handle first is what makes CreateControl do its work: CreateControl is a no-op while
						// the control's visible chain is false, which it is under a host form that is never shown, and it
						// ignores that only once the handle exists. Together they run the handle, layout and paint setup.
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
			}
		}

		/// <summary>The type and the parameters of its one constructor, as the recorded list spells them.</summary>
		private static string Signature(Type type)
		{
			return
				type.FullName + "("
					+ String.Join(", ", type.GetConstructors().Single().GetParameters().Select(parameter => parameter.ParameterType.FullName))
					+ ")";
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
