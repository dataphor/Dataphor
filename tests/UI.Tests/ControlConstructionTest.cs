/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

using NUnit.Framework;

using Alphora.Dataphor.DAE.Client.Controls;

namespace Alphora.Dataphor.UI.Tests
{
	/// <summary>
	/// Constructs every control the library ships and creates its window handle. On .NET 10 a control can compile and
	/// then fail at run time - the removed Windows Forms types throw from their constructors - so this is the pass that
	/// asks whether the library is usable at all, rather than only whether it builds.
	/// </summary>
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	public class ControlConstructionTest
	{
		/// <summary>
		/// The public concrete controls with no public parameterless constructor, recorded rather than silently skipped so
		/// that a control losing its constructor is a diff here. All fourteen are forms that take the object they edit.
		/// </summary>
		private static readonly string[] _controlsWithoutAParameterlessConstructor =
		{
			"Alphora.Dataphor.DAE.Client.Controls.CalendarPopup",
			"Alphora.Dataphor.DAE.Client.Controls.DBFileForm",
			"Alphora.Dataphor.DAE.Client.Controls.Design.AdornColumnExpressionBrowse",
			"Alphora.Dataphor.DAE.Client.Controls.Design.ConstraintEdit",
			"Alphora.Dataphor.DAE.Client.Controls.Design.ConstraintsBrowse",
			"Alphora.Dataphor.DAE.Client.Controls.Design.DefaultDefinitionEditForm",
			"Alphora.Dataphor.DAE.Client.Controls.Design.KeyColumnDefinitionEdit",
			"Alphora.Dataphor.DAE.Client.Controls.Design.KeyDefinitionEdit",
			"Alphora.Dataphor.DAE.Client.Controls.Design.KeyDefinitionsBrowse",
			"Alphora.Dataphor.DAE.Client.Controls.Design.MetaDataEditForm",
			"Alphora.Dataphor.DAE.Client.Controls.Design.MultiLineEditForm",
			"Alphora.Dataphor.DAE.Client.Controls.Design.OrderColumnDefinitionEdit",
			"Alphora.Dataphor.DAE.Client.Controls.Design.OrderDefinitionEdit",
			"Alphora.Dataphor.DAE.Client.Controls.Design.OrderDefinitionsBrowse"
		};

		[Test]
		public void EveryControlConstructsAndCreatesItsHandle()
		{
			List<Type> controls =
				typeof(DBFile).Assembly.GetTypes()
					.Where(type => type.IsPublic && !type.IsAbstract && typeof(Control).IsAssignableFrom(type))
					.OrderBy(type => type.FullName, StringComparer.Ordinal)
					.ToList();

			Assert.That
			(
				controls.Where(type => type.GetConstructor(Type.EmptyTypes) == null).Select(type => type.FullName),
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
