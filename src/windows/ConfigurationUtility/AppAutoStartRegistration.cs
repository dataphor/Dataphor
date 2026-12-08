/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Windows.Forms;

using Microsoft.Win32;

namespace Alphora.Dataphor.DAE.Service.ConfigurationUtility
{
	/// <summary>What has to happen to the machine-wide Run value for it to agree with the stored setting.</summary>
	public enum AppAutoStartAction
	{
		/// <summary>The two already agree.</summary>
		None,

		/// <summary>The value has to be written.</summary>
		Register,

		/// <summary>The value has to be removed.</summary>
		Unregister,

		/// <summary>The two disagree and this process has not the rights to write the value.</summary>
		CannotChange
	}

	/// <summary>
	/// The <em>Run Configuration Utility at Startup</em> setting, and the machine-wide registry value that implements
	/// it: what the value holds, what it would have to hold, and what to do about the difference.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A class of its own so that the decision can be checked without a registry and without an elevated session - the
	/// forms take it from here, which is why no test constructs one.
	/// </para>
	/// <para>
	/// The value stays the machine-wide one under <c>HKEY_LOCAL_MACHINE</c>: it is a deployment surface an installer
	/// may also write, and moving it to the per-user Run key would change what the setting means and orphan any value
	/// already there.
	/// </para>
	/// </remarks>
	public static class AppAutoStartRegistration
	{
		// Do not localize. Both names are a deployment surface: an installer may write the same value, and a 3.1
		// installation's value is found by this name or not at all.
		public const string RegistryKeyName = @"Software\Microsoft\Windows\CurrentVersion\Run";
		public const string RegistryValueName = "Dataphor Service Manager";

		/// <summary>The command line the Run value holds when this program is registered to start at logon.</summary>
		/// <remarks>
		/// Built exactly as 3.1 built it, because an existing value written by 3.1 - or by an installer - must compare
		/// equal to this one rather than being rewritten.
		/// </remarks>
		public static string DesiredValue
		{
			get { return Application.ExecutablePath + " " + Program.SilentMode; }
		}

		/// <summary>What the Run key holds for this program, or null when the value - or the key - is absent.</summary>
		/// <remarks>
		/// Opened read-only, which needs no administrative rights. Opening it for write is what made an unelevated
		/// start fail: the write was unconditional, so even switching the setting off - whose registry side is the
		/// removal of a value that is usually not there - threw before the program had a window or an icon.
		/// </remarks>
		public static string ReadRegisteredValue()
		{
			using (RegistryKey key = Registry.LocalMachine.OpenSubKey(RegistryKeyName))
				return (key == null) ? null : key.GetValue(RegistryValueName) as string;
		}

		/// <summary>Whether the Run key holds a value for this program, that is, whether it will start at logon.</summary>
		public static bool IsRegistered()
		{
			return ReadRegisteredValue() != null;
		}

		/// <summary>What has to happen for the Run value to agree with the stored setting.</summary>
		/// <param name="settingIsOn">The stored <em>Run Configuration Utility at Startup</em> setting.</param>
		/// <param name="registeredValue">What the Run key holds, or null when the value is absent.</param>
		/// <param name="desiredValue">What the value would hold, that is, <see cref="DesiredValue"/>.</param>
		/// <param name="isElevated">Whether this process may write the value.</param>
		/// <remarks>
		/// The comparison is exact, so that a value which is already right is never rewritten - its name, its location
		/// and the command line it holds are a surface an installer may also own.
		/// <para>
		/// The reconciliation exists because an uninstall and reinstall can leave the stored setting on with no
		/// registry value behind it; asking the key first is what lets that case be told from the far commoner one
		/// where there is nothing to do at all.
		/// </para>
		/// </remarks>
		public static AppAutoStartAction Decide(bool settingIsOn, string registeredValue, string desiredValue, bool isElevated)
		{
			if (settingIsOn)
			{
				if (String.Equals(registeredValue, desiredValue, StringComparison.Ordinal))
					return AppAutoStartAction.None;
			}
			else
			{
				if (registeredValue == null)
					return AppAutoStartAction.None;
			}

			if (!isElevated)
				return AppAutoStartAction.CannotChange;

			return settingIsOn ? AppAutoStartAction.Register : AppAutoStartAction.Unregister;
		}

		/// <summary>Carries out <paramref name="action"/>; does nothing for None and CannotChange.</summary>
		/// <remarks>Throws where the key cannot be opened for write, which is what an unelevated session gets.</remarks>
		public static void Apply(AppAutoStartAction action, string desiredValue)
		{
			if ((action != AppAutoStartAction.Register) && (action != AppAutoStartAction.Unregister))
				return;

			using (RegistryKey key = Registry.LocalMachine.OpenSubKey(RegistryKeyName, true))
			{
				// The Run key is present on every Windows installation. Were it not, there would be nothing registered
				// to remove - and nowhere to register, which is a failure the caller reports rather than swallows.
				if (key == null)
				{
					if (action == AppAutoStartAction.Register)
						throw new InvalidOperationException(String.Format("The registry key {0} does not exist, so this program cannot be registered to start at logon.", RegistryKeyName));
					return;
				}

				if (action == AppAutoStartAction.Register)
					key.SetValue(RegistryValueName, desiredValue);
				else
					key.DeleteValue(RegistryValueName, false);
			}
		}

		/// <summary>Reads the Run value, decides and acts; answers what it decided.</summary>
		/// <remarks>
		/// <see cref="AppAutoStartAction.CannotChange"/> is answered and nothing else happens. Start-up says nothing
		/// about it on purpose: a message box at every logon would be worse than the failure it replaces, and the main
		/// window is where the user is told that this setting needs administrative rights.
		/// </remarks>
		public static AppAutoStartAction Reconcile(bool settingIsOn, bool isElevated)
		{
			string desiredValue = DesiredValue;
			AppAutoStartAction action = Decide(settingIsOn, ReadRegisteredValue(), desiredValue, isElevated);
			Apply(action, desiredValue);
			return action;
		}
	}
}
