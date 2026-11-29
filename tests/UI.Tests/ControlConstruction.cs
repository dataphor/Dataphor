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
			List<Type> controls =
				assembly.GetTypes()
					.Where(type => type.IsPublic && !type.IsAbstract && typeof(Control).IsAssignableFrom(type))
					.OrderBy(type => type.FullName, StringComparer.Ordinal)
					.ToList();

			Assert.That
			(
				controls.Where(type => type.GetConstructor(Type.EmptyTypes) == null).Select(Signature),
				Is.EquivalentTo(withoutAParameterlessConstructor)
			);

			using (Form host = NewOffscreenForm())
				foreach (Type type in controls.Where(type => type.GetConstructor(Type.EmptyTypes) != null))
					AssertConstructsAndCreatesItsHandle(type, host);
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
