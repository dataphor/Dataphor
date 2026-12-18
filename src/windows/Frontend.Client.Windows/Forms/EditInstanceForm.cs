/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Collections;
using System.ComponentModel;
using System.Reflection;
using System.Windows.Forms;

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.Frontend.Client;
using Alphora.Dataphor.Frontend.Client.Windows;
using Alphora.Dataphor.DAE.Server;
using System.Text;
using System.IO;
using Alphora.Dataphor.DAE.Schema;
using System.Collections.Generic;
using System.Security.Cryptography.X509Certificates;


namespace Alphora.Dataphor.Frontend.Client.Windows
{
	/// <summary> Form for adding and editing ServerAlias instances. </summary>
	public partial class EditInstanceForm : BaseForm
	{

		public EditInstanceForm()
		{
			InitializeComponent();
            FCatalogStoreClassNameTextBox.AutoCompleteCustomSource.AddRange(GetCatalogStoreClassNames());
                //= GetCatalogStoreClassNames();
			FStatusBar.Visible = false;
			SetAcceptReject(true, false);
			// The longer of the two sentences a refused accept shows, so that the label is as wide as the wider of them
			// from the moment it is built - which is the width the UI.Tests geometry pass measures against the group box
			// drawing it, and the label is hidden rather than empty for exactly that reason. Set from the constant rather
			// than written into the designer region so that the sentence has one spelling.
			FCertificateMessageLabel.Text = CertificateNotNamedMessage;
		}

        
		/// <summary>
		/// Clean up any resources being used.
		/// </summary>
		protected override void Dispose( bool disposing )
		{
			if( disposing )
			{
				if(components != null)
				{
					components.Dispose();
				}
			}
			base.Dispose( disposing );
		}

		
		/// <summary>Collects the settings of an instance that does not exist yet, with the notice that says what its
		/// administrator account will be.</summary>
		// NOTE: accepted tradeoff - this dialog creates an instance-list entry, not a catalog, so it cannot set an
		// administrator password as it creates the instance: the first start of the instance's server is what creates
		// the Admin account. Writing the password into the instance list (a world-readable file) or into a protected
		// one-shot file for the first start to consume were both weighed and declined with security-admin-default's
		// Option A, 2026-12-17. Revisit if the configuration utility ever gains a way to start a server of its own.
		public static ServerConfiguration ExecuteAdd()
		{
			return Execute(new ServerConfiguration(), true);
		}
		
		public static ServerConfiguration ExecuteEdit(ServerConfiguration configuration)
		{
			return Execute(configuration, false);
		}
		
		private static ServerConfiguration Execute(ServerConfiguration configuration, bool creatingInstance)
		{
			using (EditInstanceForm form = new EditInstanceForm())
			{
				if (!creatingInstance)
					form.HideNewInstanceNotice();
				form.SetFromConfiguration(configuration);
				if (form.ShowDialog() != DialogResult.OK)
					throw new AbortException();
				form.ApplyToConfiguration(configuration);
				return configuration;
			}
		}
		
		/// <summary>Takes the new-instance notice off an edit, and gives the window back the band the designer
		/// reserved for it.</summary>
		/// <remarks>
		/// <para>An instance being edited already exists and its administrator account already is what it is, so there
		/// is nothing here for the notice to say.</para>
		/// <para>The band given back is everything from the notice's top edge to the bottom of the content panel, read
		/// live rather than converted from a design dot count. That is deliberately not arithmetic on a constant: the
		/// two numbers are in the same dots whether or not this form's resolution scaling has run - BaseForm.OnLayout
		/// gates the layout that performs it on the form being visible, and both of these come from the same layout -
		/// so whatever the display's resolution the content panel ends up exactly as tall as the notice's own top,
		/// which is the room the group boxes above it were drawn for.</para>
		/// </remarks>
		private void HideNewInstanceNotice()
		{
			int band = FContentPanel.Height - FNewInstanceNoticeLabel.Top;
			FNewInstanceNoticeLabel.Visible = false;
			ClientSize = new Size(ClientSize.Width, ClientSize.Height - band);
		}
		
		public void SetFromConfiguration(ServerConfiguration configuration)
		{
			FInstanceNameTextBox.Text = configuration.Name;
			FPortNumberTextBox.Text = configuration.PortNumber.ToString();
			FRequireSecureConnectionComboBox.Checked = configuration.RequireSecureConnection;
			FSecureTransportCheckBox.Checked = configuration.SecureTransport;
			FCertificateStoreLocationComboBox.SelectedItem = configuration.CertificateStoreLocation;
			FCertificateStoreNameTextBox.Text = configuration.CertificateStoreName;
			FCertificateThumbprintTextBox.Text = configuration.CertificateThumbprint;
			FCertificateSubjectNameTextBox.Text = configuration.CertificateSubjectName;
			FShouldListenComboBox.Checked = configuration.ShouldListen;
			FOverrideListenerPortNumberTextBox.Text = configuration.OverrideListenerPortNumber.ToString();
			FRequireSecureListenerConnectionComboBox.Checked = configuration.RequireSecureListenerConnection;
			FInstanceDirectoryTextBox.Text = configuration.InstanceDirectory;
			FLibraryDirectoriesListBox.Items.Clear();
            if (configuration.LibraryDirectories != null)
            {
                string[] libraryDirectories = configuration.LibraryDirectories.Split(';');
                for (int index = 0; index < libraryDirectories.Length; index++)
                    FLibraryDirectoriesListBox.Items.Add(libraryDirectories[index]);
            }
		    FCatalogStoreClassNameTextBox.Text = configuration.CatalogStoreClassName;
			FCatalogStoreConnectionStringTextBox.Text = configuration.CatalogStoreConnectionString;
			FDeviceSettingsListBox.Items.Clear();
			foreach (DeviceSetting deviceSetting in configuration.DeviceSettings)
				FDeviceSettingsListBox.Items.Add(deviceSetting);
		}
		
		/// <summary>Writes this dialog's fields onto <paramref name="result"/>, leaving every other setting on it as it was.</summary>
		/// <remarks>
		/// <para>
		/// Applied onto the configuration the dialog was opened on, rather than a fresh one built from the fields, and
		/// that is the whole point of the method: a <see cref="ServerConfiguration"/> setting this dialog does not
		/// represent used to be silently dropped the moment an operator edited that instance here. Nothing was lost while
		/// every setting had a field, which was true until an instance gained its certificate settings; the fix is the
		/// representation rather than a field per setting, so that the next setting added inherits it.
		/// </para>
		/// <para>
		/// The caller's own object is what is written, so an operator who cancels gets a configuration untouched - the
		/// cancel is reported before this is called - and one who accepts gets the same object back, renamed if they
		/// renamed it. Both callers take the instance out of the list before opening the dialog and add the result back,
		/// which is what makes a rename work either way.
		/// </para>
		/// </remarks>
		public void ApplyToConfiguration(ServerConfiguration result)
		{
			result.Name = FInstanceNameTextBox.Text;
			result.PortNumber = Int32.Parse(FPortNumberTextBox.Text);
			result.RequireSecureConnection = FRequireSecureConnectionComboBox.Checked;
			result.SecureTransport = FSecureTransportCheckBox.Checked;
			// The list holds both values of the enumeration and the designer selects one, so there is no state in which
			// this box has nothing selected for this setting to come out of.
			result.CertificateStoreLocation = (StoreLocation)FCertificateStoreLocationComboBox.SelectedItem;
			result.CertificateStoreName = FCertificateStoreNameTextBox.Text;
			result.CertificateThumbprint = FCertificateThumbprintTextBox.Text;
			result.CertificateSubjectName = FCertificateSubjectNameTextBox.Text;
			result.ShouldListen = FShouldListenComboBox.Checked;
			result.OverrideListenerPortNumber = Int32.Parse(FOverrideListenerPortNumberTextBox.Text);
			result.RequireSecureListenerConnection = FRequireSecureListenerConnectionComboBox.Checked;
			result.InstanceDirectory = FInstanceDirectoryTextBox.Text;
			StringBuilder libraryDirectories = new StringBuilder();
			for (int index = 0; index < FLibraryDirectoriesListBox.Items.Count; index++)
			{
				if (index > 0)
					libraryDirectories.Append(Path.PathSeparator);
				libraryDirectories.Append(FLibraryDirectoriesListBox.Items[index] as String);
			}
			result.LibraryDirectories = libraryDirectories.ToString();
			result.CatalogStoreClassName = FCatalogStoreClassNameTextBox.Text;
			result.CatalogStoreConnectionString = FCatalogStoreConnectionStringTextBox.Text;
			// Cleared first: the list box was filled from this same collection, so appending to it would double every
			// setting the operator did not touch. The collection is read-only as a property and mutable as a list, which
			// is why it is emptied rather than replaced.
			result.DeviceSettings.Clear();
			for (int index = 0; index < FDeviceSettingsListBox.Items.Count; index++)
				result.DeviceSettings.Add((DeviceSetting)FDeviceSettingsListBox.Items[index]);
		}

		/// <summary>What a refused accept says where secure transport is asked for and no certificate is named.</summary>
		private const string CertificateNotNamedMessage = "Secure transport needs a certificate thumbprint or subject name.";

		/// <summary>What a refused accept says where the thumbprint field holds something that is not a thumbprint.</summary>
		private const string ThumbprintNotHexadecimalMessage = "The certificate thumbprint is not a hexadecimal value.";

		/// <summary>Refuses an accept that would save a transport-security configuration the instance cannot start with.</summary>
		/// <remarks>
		/// <para>
		/// Refused here rather than by disabling the accept button, for the reason recorded at
		/// <see cref="SetAdministratorPasswordForm"/>: this is the one place every route to OK passes through - the accept
		/// button, the Form menu's accept item and its F9 shortcut all close without consulting <c>AcceptEnabled</c> - and
		/// a cancelled close resets <c>DialogResult</c> to None, so the dialog stays open with its fields as they were.
		/// It is the obsolete half of the close pair - the platform now wants <c>OnFormClosing</c> - and deliberately so:
		/// every close override in this product is on the obsolete pair, the <c>BaseForm</c> this derives from included,
		/// and one dialog answering the other event would be the only one. The two warnings it carries are that
		/// override's own.
		/// </para>
		/// <para>
		/// The first refusal is the one that matters: an instance that sets <c>securetransport</c> and names no certificate
		/// does not start at all, so letting it be saved only moves the failure to the next service start, where an
		/// operator reads it out of a log instead of out of a dialog.
		/// </para>
		/// <para>
		/// NOTE: these two refusals are everything this dialog says about a certificate - it deliberately does not look in
		/// the certificate store to see whether the one being named is there. Three reasons. The certificate may not be
		/// imported yet, which is an ordinary order of work for an administrator setting an instance up. This utility runs
		/// as the administrator while the service runs as the computer, so a certificate this dialog can read is no
		/// evidence that the service can read it - and the one difference between the two that an operator actually hits,
		/// a private key the service's account has no permission on, is invisible from here. And <c>LocalMachine</c>, the
		/// store this is normally pointed at, is one this dialog could read a certificate out of that it has no business
		/// confirming. The server resolves the certificate as it starts and says exactly what is wrong, in five messages
		/// that each name a remedy, which is where that check belongs.
		/// </para>
		/// <para>
		/// NOTE: accepted tradeoff - <strong>Require Secure Connection</strong> with <strong>Secure Transport</strong>
		/// cleared is not refused, although such an instance does not start either
		/// (<c>DataphorServiceHost.CheckSecuritySettingsCanBeHonoured</c>), which reads against the principle above. It is
		/// the one combination that is <em>correct</em> for a site whose own host application supplies the connection
		/// through <c>DataphorServiceHostHooks.BuildBindingCall</c>, and this dialog has no way to know that a site does:
		/// refusing it would stop a working deployment from editing its own instance. Said instead in the operator's guide,
		/// under Service Configuration Utility. Revisit if the server ever grows a setting that records the site's own
		/// channel, which this dialog could then read.
		/// </para>
		/// </remarks>
		protected override void OnClosing(CancelEventArgs args)
		{
			base.OnClosing(args);
			if (DialogResult != DialogResult.OK)
				return;

			if
			(
				FSecureTransportCheckBox.Checked
					&& (FCertificateThumbprintTextBox.Text.Trim().Length == 0)
					&& (FCertificateSubjectNameTextBox.Text.Trim().Length == 0)
			)
				RefuseTheAccept(args, CertificateNotNamedMessage);
			else if (!IsThumbprint(FCertificateThumbprintTextBox.Text))
				RefuseTheAccept(args, ThumbprintNotHexadecimalMessage);
		}

		/// <summary>Keeps the dialog open, with <paramref name="message"/> under the certificate fields and the thumbprint
		/// selected - the field both messages are about.</summary>
		private void RefuseTheAccept(CancelEventArgs args, string message)
		{
			FCertificateMessageLabel.Text = message;
			FCertificateMessageLabel.Visible = true;
			System.Media.SystemSounds.Beep.Play();
			FCertificateThumbprintTextBox.Focus();
			FCertificateThumbprintTextBox.SelectAll();
			args.Cancel = true;
		}

		/// <summary>Whether the thumbprint field holds something that could be a thumbprint at all.</summary>
		/// <remarks>
		/// <para>
		/// An empty field is one: naming no thumbprint is how the subject name comes to be used instead. What is allowed
		/// between the digits is what a pasted value carries - the Windows certificate dialog puts a space between every
		/// byte pair and an invisible left-to-right mark in front of the first, and other tools separate the pairs with
		/// colons or hyphens.
		/// </para>
		/// <para>
		/// The server strips every character that is not a hexadecimal digit before it compares
		/// (<c>InstanceCertificate.NormalizeThumbprint</c>), so it is the more permissive of the two and this is
		/// deliberately the narrower rule rather than the same one written twice: a value carrying a character no tool
		/// that prints a thumbprint emits is refused here, where the server would quietly drop that character and compare
		/// whatever hexadecimal digits were left. That narrowing is what the refusal is for: a sentence typed into the
		/// field is read by the server as a thumbprint made of whatever hexadecimal letters it happens to contain, which
		/// it then reports as a certificate the store has not got - where this says what is wrong while the operator is
		/// still looking at the field they typed in. Length is deliberately not checked: that a thumbprint is forty
		/// digits is a property of the hash the platform computes, not of this setting.
		/// </para>
		/// </remarks>
		private static bool IsThumbprint(string thumbprint)
		{
			bool anyDigit = false;
			foreach (char character in thumbprint)
				if (Uri.IsHexDigit(character))
					anyDigit = true;
				else if (!IsThumbprintSeparator(character))
					return false;
			return anyDigit || (thumbprint.Trim().Length == 0);
		}

		/// <summary>Whether a character is one of the things that separate - or precede - the byte pairs of a pasted thumbprint.</summary>
		private static bool IsThumbprintSeparator(char character)
		{
			return
				Char.IsWhiteSpace(character)
					|| (character == ':')
					|| (character == '-')
					|| (Char.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.Format);
		}

		/// <summary>Takes the refusal message away as soon as one of the settings it is about is changed, so that it is
		/// never left standing over fields it is no longer true of.</summary>
		private void CertificateSettingChanged(object sender, EventArgs args)
		{
			FCertificateMessageLabel.Visible = false;
		}

		private void tbPortNumber_TextChanged(object sender, EventArgs e)
		{
			Int32.Parse(((System.Windows.Forms.TextBox)sender).Text);
		}

		private void LibraryDirectoriesListBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			FLibraryDirectoriesTextBox.Text = FLibraryDirectoriesListBox.SelectedItem as String;
		}

		private void AddLibraryDirectoryButton_Click(object sender, EventArgs e)
		{
			FLibraryDirectoriesListBox.Items.Add(FLibraryDirectoriesTextBox.Text);
		}

		private void UpdateLibraryDirectoryButton_Click(object sender, EventArgs e)
		{
			if (FLibraryDirectoriesListBox.SelectedIndex >= 0)
				FLibraryDirectoriesListBox.Items[FLibraryDirectoriesListBox.SelectedIndex] = FLibraryDirectoriesTextBox.Text;
		}

		private void RemoveLibraryDirectoryButton_Click(object sender, EventArgs e)
		{
			if (FLibraryDirectoriesListBox.SelectedIndex >= 0)
				FLibraryDirectoriesListBox.Items.RemoveAt(FLibraryDirectoriesListBox.SelectedIndex);
		}

		private void MoveLibraryDirectoryUpButton_Click(object sender, EventArgs e)
		{
			int index = FLibraryDirectoriesListBox.SelectedIndex;
			if (index >= 1)
			{
				string tempValue = FLibraryDirectoriesListBox.Items[index] as String;
				FLibraryDirectoriesListBox.Items.RemoveAt(index);
				FLibraryDirectoriesListBox.Items.Insert(index - 1, tempValue);
			}
		}

		private void MoveLibraryDirectoryDownButton_Click(object sender, EventArgs e)
		{
			int index = FLibraryDirectoriesListBox.SelectedIndex;
			if ((index >= 0) && (index < FLibraryDirectoriesListBox.Items.Count - 1))
			{
				string tempValue = FLibraryDirectoriesListBox.Items[index] as String;
				FLibraryDirectoriesListBox.Items.RemoveAt(index);
				FLibraryDirectoriesListBox.Items.Insert(index + 1, tempValue);
			}
		}
		
		private void PushSetting(DeviceSetting setting)
		{
			setting.DeviceName = FDeviceNameTextBox.Text;
			setting.SettingName = FSettingNameTextBox.Text;
			setting.SettingValue = FSettingValueTextBox.Text;
		}

		private void DeviceSettingsListBox_SelectedIndexChanged(object sender, EventArgs e)
		{
			DeviceSetting setting = FDeviceSettingsListBox.SelectedItem as DeviceSetting;
			if (setting != null)
			{
				FDeviceNameTextBox.Text = setting.DeviceName;
				FSettingNameTextBox.Text = setting.SettingName;
				FSettingValueTextBox.Text = setting.SettingValue;
			}
		}

		private void AddDeviceSettingButton_Click(object sender, EventArgs e)
		{
			DeviceSetting setting = new DeviceSetting();
			PushSetting(setting);
			FDeviceSettingsListBox.Items.Add(setting);
		}

		private void UpdateDeviceSettingButton_Click(object sender, EventArgs e)
		{
			if (FDeviceSettingsListBox.SelectedIndex >= 0)
			{
				DeviceSetting setting = new DeviceSetting();
				PushSetting(setting);
				FDeviceSettingsListBox.Items[FDeviceSettingsListBox.SelectedIndex] = setting;
			}
		}

		private void RemoveDeviceSettingButton_Click(object sender, EventArgs e)
		{
			if (FDeviceSettingsListBox.SelectedIndex >= 0)
				FDeviceSettingsListBox.Items.RemoveAt(FDeviceSettingsListBox.SelectedIndex);
		}

		private void SelectInstanceDirectoryButton_Click(object sender, EventArgs e)
		{
			try
			{
				FInstanceDirectoryTextBox.Text = FolderUtility.GetDirectory(FInstanceDirectoryTextBox.Text);
			}
			catch (AbortException) { }
		}

		private void SelectLibraryDirectoryButton_Click(object sender, EventArgs e)
		{
			try
			{
				FLibraryDirectoriesTextBox.Text = FolderUtility.GetDirectory(FLibraryDirectoriesTextBox.Text);
			}
			catch (AbortException) { }
        }

        // Loads by path, not by name: on .NET 10 there is no app-local probing, so Assembly.Load with a simple name
        // fails for a file this scan just found on disk unless the running program names it in its own .deps.json.
        // That threw FileNotFoundException, which the per-file catch below did not cover, so the catch around the
        // whole loop abandoned the folder at the first such file - and in the Windows client that file sorts before
        // every store, so the list came back empty rather than short (measured 2026-11-29: 13 of the 66 .dll files
        // in the runtime layout's bin\ are outside the client's own dependency list). LoadFrom restores what .NET
        // Framework did here, and a file's own failure is now caught per file.
        //
        // NOTE: loading by path also suggests stores from assemblies the running program does not name in its own
        // .deps.json, and Type.GetType - how CatalogStore.CreateStore resolves the setting - finds one of those only in
        // a process where this scan has already run, so such a choice would fail with error 115107 in a client started
        // without opening this dialog. Not reachable today: every catalog store the runtime layout ships is referenced
        // by the client. If an unreferenced store assembly ever ships beside a program that shows this form, limit the
        // list to assemblies that were already loaded.
        //
        // NOTE: accepted tradeoff - this loads every managed assembly in the program's folder into the process when the
        // dialog opens, which is what .NET Framework's probing did too, and in a client folder that now carries Roslyn
        // that is tens of megabytes mapped for a list of autocomplete suggestions. Weighed against reading each file's
        // metadata without loading it (System.Reflection.MetadataLoadContext, a package, plus walking base types across
        // files by hand) and kept, because the cost falls once on a modal dialog a user opens rarely and the behaviour
        // is then exactly 3.1's. Revisit if opening this dialog becomes slow, or if anything else in the client needs a
        // metadata-only reader anyway.
        private string[] GetCatalogStoreClassNames()
        {
            string path = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            DirectoryInfo directory = new DirectoryInfo(path);
            FileInfo[] files = directory.GetFiles("*.dll", SearchOption.TopDirectoryOnly);
            List<string> catalogStoreClassNames = new List<string>();

			try
			{
				foreach (FileInfo file in files)
				{
					// Load the file into the application domain.
					try
					{
						Assembly assembly = Assembly.LoadFrom(file.FullName);
						AssemblyName assemblyName = assembly.GetName();
						foreach (var type in assembly.GetTypes())
						{
							if (type.IsSubclassOf(typeof(Alphora.Dataphor.DAE.Store.SQLStore)))
							{
								catalogStoreClassNames.Add(type.FullName + "," + assemblyName.Name);
							}
						}
					}
					catch (BadImageFormatException)
					{
						//HACK: How do I know if a .dll file is (or not) a .NET assembly?
						// BTR: According to Microsoft, this hack is the correct way to determine whether you have a .NET assembly.
						// See the FileUtility.IsAssembly
					}
					catch (Exception)
					{
						// Any other failure of this one file - it will not load because a dependency of its own is missing or
						// a different version is already loaded (FileLoadException), GetTypes cannot resolve the base type of
						// something in it (ReflectionTypeLoadException), it is unreadable, it was deleted since the folder was
						// listed. Caught whatever it is, deliberately: this list is a convenience, and the bug being fixed here
						// was one file's exception escaping to the catch around the loop and costing the folder, so naming
						// types one at a time would leave the next unnamed one to reproduce it.
					}
				}
			}
			catch
			{
				// Eat the exception here, do not let this stop the configuration utility from loading.
			}
			
            return catalogStoreClassNames.ToArray();
        }
	}
}
