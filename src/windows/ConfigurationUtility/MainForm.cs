/*
	Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/
using System;
using System.Drawing;
using System.Collections;
using System.ComponentModel;
using System.Windows.Forms;
using System.ServiceProcess;
using System.Reflection;

using Alphora.Dataphor;
using Alphora.Dataphor.BOP;
using Alphora.Dataphor.DAE.Server;
using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.DAE.Service.ConfigurationUtility
{
	// This must be the 1st class
	public class MainForm : System.Windows.Forms.Form
	{
		// Localize these strings
		public const string CatalogBrowseTitle = "Catalog Directory";
		public const string LibraryBrowseTitle = "Library Directory";
		public const string StartupScriptBrowseTitle = "Open Startup Script";
		public const string StartupScriptBrowseFilter = "D4 Script Files (*.d4)|*.d4|All Files (*.*)|*.*";
		public const string RestartToApply = "The new settings will not apply until the service has been re-started.";
		public const string AdministratorRightsNeeded = "Administrator rights are needed to install, start or stop the service.";
		public const string AdministratorRightsTitle = "Administrator Rights Needed";

		// Do not localize
		public const string WindowIconName = "Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.ConfigUtil-big.ico";
		public const string StartupScriptDefaultExtension = ".d4";

		// ERROR_ACCESS_DENIED (winerror.h): what the service control manager answers to a process without
		// administrative rights.
		private const int ErrorAccessDenied = 5;

		public System.Windows.Forms.CheckBox ServiceAutoStart;
		public System.Windows.Forms.PictureBox ServerStatusPicture;
		public System.Windows.Forms.Button StartStopButton;
		private System.Windows.Forms.GroupBox ServiceStatus;
		private System.Windows.Forms.Button configureButton;
		private System.Windows.Forms.MenuStrip mainMenu1;
		private System.Windows.Forms.ToolStripMenuItem menuItem1;
		private System.Windows.Forms.ToolStripMenuItem ShowTrayIcon;
		private System.Windows.Forms.ToolStripMenuItem AppAutoStart;
		private ComboBox cbInstance;
		private Button NewInstanceButton;
		private Label label1;
		public Button InstallButton;
		private System.Windows.Forms.Label _elevationNotice;
		private IContainer components;

		#region Windows Form Designer generated code
		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>
		private void InitializeComponent()
		{
			this.components = new System.ComponentModel.Container();
			System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(MainForm));
			this.ServiceStatus = new System.Windows.Forms.GroupBox();
			this.StartStopButton = new System.Windows.Forms.Button();
			this.configureButton = new System.Windows.Forms.Button();
			this.ServiceAutoStart = new System.Windows.Forms.CheckBox();
			this.ServerStatusPicture = new System.Windows.Forms.PictureBox();
			this.mainMenu1 = new System.Windows.Forms.MenuStrip();
			this.menuItem1 = new System.Windows.Forms.ToolStripMenuItem();
			this.ShowTrayIcon = new System.Windows.Forms.ToolStripMenuItem();
			this.AppAutoStart = new System.Windows.Forms.ToolStripMenuItem();
			this.cbInstance = new System.Windows.Forms.ComboBox();
			this.NewInstanceButton = new System.Windows.Forms.Button();
			this.label1 = new System.Windows.Forms.Label();
			this.InstallButton = new System.Windows.Forms.Button();
			this._elevationNotice = new System.Windows.Forms.Label();
			this.ServiceStatus.SuspendLayout();
			((System.ComponentModel.ISupportInitialize)(this.ServerStatusPicture)).BeginInit();
			this.SuspendLayout();
			// 
			// ServiceStatus
			// 
			this.ServiceStatus.Controls.Add(this.InstallButton);
			this.ServiceStatus.Controls.Add(this.StartStopButton);
			this.ServiceStatus.Controls.Add(this.configureButton);
			this.ServiceStatus.Controls.Add(this.ServiceAutoStart);
			this.ServiceStatus.Controls.Add(this.ServerStatusPicture);
			this.ServiceStatus.FlatStyle = System.Windows.Forms.FlatStyle.System;
			this.ServiceStatus.Location = new System.Drawing.Point(10, 44);
			this.ServiceStatus.Name = "ServiceStatus";
			this.ServiceStatus.Size = new System.Drawing.Size(225, 122);
			this.ServiceStatus.TabIndex = 12;
			this.ServiceStatus.TabStop = false;
			this.ServiceStatus.Text = "Service Status";
			// 
			// StartStopButton
			// 
			this.StartStopButton.Location = new System.Drawing.Point(103, 19);
			this.StartStopButton.Name = "StartStopButton";
			this.StartStopButton.Size = new System.Drawing.Size(93, 26);
			this.StartStopButton.TabIndex = 17;
			this.StartStopButton.Text = "Start";
			this.StartStopButton.Click += new System.EventHandler(this.StartStopButton_Click);
			// 
			// configureButton
			// 
			this.configureButton.FlatStyle = System.Windows.Forms.FlatStyle.System;
			this.configureButton.Location = new System.Drawing.Point(9, 84);
			this.configureButton.Name = "configureButton";
			this.configureButton.Size = new System.Drawing.Size(97, 28);
			this.configureButton.TabIndex = 16;
			this.configureButton.Text = "&Configure...";
			this.configureButton.Click += new System.EventHandler(this.configureButton_Click);
			// 
			// ServiceAutoStart
			// 
			this.ServiceAutoStart.FlatStyle = System.Windows.Forms.FlatStyle.System;
			this.ServiceAutoStart.Location = new System.Drawing.Point(103, 56);
			this.ServiceAutoStart.Name = "ServiceAutoStart";
			this.ServiceAutoStart.Size = new System.Drawing.Size(113, 19);
			this.ServiceAutoStart.TabIndex = 10;
			this.ServiceAutoStart.Text = "Auto Start Service";
			this.ServiceAutoStart.Click += new System.EventHandler(this.ServiceAutoStart_Click);
			// 
			// ServerStatusPicture
			// 
			this.ServerStatusPicture.Location = new System.Drawing.Point(18, 19);
			this.ServerStatusPicture.Name = "ServerStatusPicture";
			this.ServerStatusPicture.Size = new System.Drawing.Size(57, 56);
			this.ServerStatusPicture.TabIndex = 0;
			this.ServerStatusPicture.TabStop = false;
			// 
			// mainMenu1
			// 
			this.mainMenu1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.menuItem1});
			// 
			// menuItem1
			// 
			this.menuItem1.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.ShowTrayIcon,
            this.AppAutoStart});
			this.menuItem1.Text = "&Options";
			// 
			// ShowTrayIcon
			// 
			this.ShowTrayIcon.Text = "Show &Icon in the System Tray";
			this.ShowTrayIcon.Click += new System.EventHandler(this.ShowTrayIcon_Click);
			// 
			// AppAutoStart
			// 
			this.AppAutoStart.Text = "&Run Configuration Utility at Startup";
			this.AppAutoStart.Click += new System.EventHandler(this.AppAutoStart_Click);
			// 
			// cbInstance
			// 
			this.cbInstance.FormattingEnabled = true;
			this.cbInstance.Location = new System.Drawing.Point(63, 12);
			this.cbInstance.Name = "cbInstance";
			this.cbInstance.Size = new System.Drawing.Size(123, 21);
			this.cbInstance.TabIndex = 13;
			this.cbInstance.SelectedIndexChanged += new System.EventHandler(this.cbInstance_SelectedIndexChanged);
			// 
			// NewInstanceButton
			// 
			this.NewInstanceButton.Location = new System.Drawing.Point(189, 12);
			this.NewInstanceButton.Name = "NewInstanceButton";
			this.NewInstanceButton.Size = new System.Drawing.Size(46, 22);
			this.NewInstanceButton.TabIndex = 14;
			this.NewInstanceButton.Text = "New...";
			this.NewInstanceButton.UseVisualStyleBackColor = true;
			this.NewInstanceButton.Click += new System.EventHandler(this.NewInstanceButton_Click);
			// 
			// label1
			// 
			this.label1.AutoSize = true;
			this.label1.Location = new System.Drawing.Point(12, 15);
			this.label1.Name = "label1";
			this.label1.Size = new System.Drawing.Size(48, 13);
			this.label1.TabIndex = 15;
			this.label1.Text = "Instance";
			// 
			// InstallButton
			// 
			this.InstallButton.Location = new System.Drawing.Point(112, 84);
			this.InstallButton.Name = "InstallButton";
			this.InstallButton.Size = new System.Drawing.Size(104, 28);
			this.InstallButton.TabIndex = 18;
			this.InstallButton.Text = "Install...";
			this.InstallButton.UseVisualStyleBackColor = true;
			this.InstallButton.Click += new System.EventHandler(this.InstallButton_Click);
			// 
			// _elevationNotice
			// 
			this._elevationNotice.Location = new System.Drawing.Point(12, 170);
			this._elevationNotice.Name = "_elevationNotice";
			this._elevationNotice.Size = new System.Drawing.Size(222, 36);
			this._elevationNotice.TabIndex = 19;
			this._elevationNotice.Text = AdministratorRightsNeeded;
			this._elevationNotice.Visible = false;
			// 
			// MainForm
			// 
			//this.AutoScaleBaseSize = new System.Drawing.Size(5, 13);
			this.ClientSize = new System.Drawing.Size(244, 178);
			this.Controls.Add(this.label1);
			this.Controls.Add(this.NewInstanceButton);
			this.Controls.Add(this.cbInstance);
			this.Controls.Add(this.ServiceStatus);
			this.Controls.Add(this.mainMenu1);
			// Last, so that the menu strip keeps the accessible name it has always had. Windows Forms names a control
			// with no name of its own - a MenuStrip has none - after the nearest Label before it in this collection, so
			// the menu bar is announced as "Instance" either way; added above the strip, this notice became its name.
			this.Controls.Add(this._elevationNotice);
			this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedSingle;
			this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
			this.MainMenuStrip = this.mainMenu1;
			this.MaximizeBox = false;
			this.Name = "MainForm";
			this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
			this.Text = "Dataphor Status";
			this.ServiceStatus.ResumeLayout(false);
			((System.ComponentModel.ISupportInitialize)(this.ServerStatusPicture)).EndInit();
			this.ResumeLayout(false);
			this.PerformLayout();

		}
		#endregion

		private ApplicationForm _appForm;

		public MainForm(ApplicationForm LAppForm)
		{
			//
			// Required for Windows Form Designer support
			//
			InitializeComponent();
			MakeRoomForTheMenuStrip();

			_appForm = LAppForm;

			if (!_appForm.IsElevated)
				ShowAdministratorRightsNotice();

			LoadInstances(InstanceManager.LoadConfiguration());
			cbInstance.Text = _appForm.SelectedInstanceName;
			ShowTrayIcon.Checked = _appForm._configurationUtilitySettings.ShowTrayIcon;
			ShowAppAutoStartState();
		}
	
		/// <summary> Grows the form by the menu strip's height and moves everything else down by the same amount. </summary>
		/// <remarks>
		/// 3.1 set Form.Menu, which put the menu bar in the window's non-client area, so the designer's ClientSize
		/// measured the space below it. A MenuStrip is a child control docked to the top of the client area instead:
		/// without this the menu would sit over the instance row and the window would be a menu bar shorter than it
		/// was. Call once, after InitializeComponent has placed every control at its designed position.
		/// <para>
		/// NOTE: every other control on this form is positioned absolutely, which is what makes moving them all down by
		/// one offset right; a docked or anchored control added later must not be shifted with them.
		/// </para>
		/// </remarks>
		private void MakeRoomForTheMenuStrip()
		{
			int menuHeight = mainMenu1.PreferredSize.Height;
			foreach (Control control in Controls)
				if (control != mainMenu1)
					control.Top += menuHeight;
			ClientSize = new Size(ClientSize.Width, ClientSize.Height + menuHeight);
		}

		/// <summary> Shows the administrator-rights notice and grows the window by exactly the room it needs. </summary>
		/// <remarks>
		/// A disabled control gives no reason and Windows Forms shows no tooltip on one, so the reason is a line of its
		/// own below the Service Status group. Called only where the process is not elevated, so that an elevated window
		/// is exactly the size it has always been.
		/// <para>
		/// Separate from <see cref="MakeRoomForTheMenuStrip"/> and called after it, and the label is positioned
		/// absolutely like every other control here so that that method moves it down with the rest. The growth is the
		/// notice's own height plus the gap the designed window already leaves below the group.
		/// </para>
		/// </remarks>
		private void ShowAdministratorRightsNotice()
		{
			_elevationNotice.Visible = true;
			int bottomMargin = ClientSize.Height - ServiceStatus.Bottom;
			ClientSize = new Size(ClientSize.Width, _elevationNotice.Bottom + bottomMargin);
		}

		/// <summary> Sets the Run-at-startup menu item from what the registry holds and from this process's rights. </summary>
		/// <remarks>
		/// Checked comes from the registry rather than from the stored setting, which is the only honest answer: the
		/// setting can say on while nothing will start at logon - the drift the start-up reconciliation exists to
		/// repair - and an unelevated process cannot repair it. Where the two agree, as they do once a reconciliation
		/// has run, it is the same answer either way.
		/// <para>
		/// Public because this window is built <em>before</em> start-up's reconciliation, which is the last thing
		/// <see cref="ApplicationForm"/>'s constructor does: that step calls this again so a window opened over drift
		/// does not go on showing the value as it was before the repair.
		/// </para>
		/// </remarks>
		public void ShowAppAutoStartState()
		{
			AppAutoStart.Enabled = _appForm.IsElevated;
			AppAutoStart.Checked = AppAutoStartRegistration.IsRegistered();
		}

		/// <summary> Whether this process may carry out an operation that needs administrative rights; says so if not. </summary>
		/// <remarks>
		/// Defence in depth: the four controls these operations hang off are disabled without those rights, but a
		/// mnemonic can still reach a disabled item's handler in some shells, and rights can differ by policy rather
		/// than by elevation. A refused click on the Auto Start Service box leaves its tick where the click put it; the
		/// next five-second status tick sets it back from the service.
		/// </remarks>
		private bool CheckAdministratorRights()
		{
			if (_appForm.IsElevated)
				return true;

			MessageBox.Show(AdministratorRightsNeeded, AdministratorRightsTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return false;
		}

		/// <summary> Reports a failed service or registry operation. </summary>
		/// <remarks>
		/// A rights failure arrives as the operating system's own wording - "Access is denied", or "Requested registry
		/// access is not allowed" - which names no remedy and was most of what made an unelevated session unreadable,
		/// so it is reported as the same sentence the window's notice carries. Everything else goes to the usual
		/// exception dialog, which has the detail.
		/// </remarks>
		private static void ReportOperationFailure(Exception exception)
		{
			if (IsAccessDenied(exception))
				MessageBox.Show(AdministratorRightsNeeded, AdministratorRightsTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
			else
				Application.OnThreadException(exception);
		}

		/// <summary> Whether <paramref name="exception"/> is the operating system refusing for want of rights. </summary>
		/// <remarks>
		/// The chain is walked rather than one level unwrapped, because how deeply a failure is wrapped is the
		/// framework's business and not a contract: ServiceController, for one, wraps the service control manager's
		/// Win32Exception in an InvalidOperationException.
		/// </remarks>
		private static bool IsAccessDenied(Exception exception)
		{
			for (Exception cause = exception; cause != null; cause = cause.InnerException)
			{
				if ((cause is System.Security.SecurityException) || (cause is UnauthorizedAccessException))
					return true;

				Win32Exception win32 = cause as Win32Exception;
				if ((win32 != null) && (win32.NativeErrorCode == ErrorAccessDenied))
					return true;
			}

			return false;
		}

		private void ShowTrayIcon_Click(object sender, System.EventArgs args)
		{
			_appForm._configurationUtilitySettings.ShowTrayIcon = !_appForm._configurationUtilitySettings.ShowTrayIcon;
			ShowTrayIcon.Checked = _appForm._configurationUtilitySettings.ShowTrayIcon;

			_appForm.Serialize();

			_appForm._trayIcon.Visible = ShowTrayIcon.Checked;
		}

		private void AppAutoStart_Click(object sender, System.EventArgs args)
		{
			if (!CheckAdministratorRights())
				return;

			try
			{
				// The new setting is the inverse of what the item shows, and the item shows the registry. Toggling the
				// stored setting instead would do the opposite of what the user sees wherever the two have drifted:
				// setting on with no value registered shows unticked, and a click on it would then unregister.
				_appForm._configurationUtilitySettings.AppAutoStart = !AppAutoStart.Checked;
				_appForm.Serialize();

				AppAutoStartRegistration.Reconcile(_appForm._configurationUtilitySettings.AppAutoStart, _appForm.IsElevated);
			}
			catch (Exception exception)
			{
				ReportOperationFailure(exception);
			}

			// Outside the handler above, so that a write which failed leaves the item showing what the registry really
			// holds rather than what was asked for.
			ShowAppAutoStartState();
		}

		protected override void OnClosing(CancelEventArgs args)
		{
			_appForm._mainFormIsShowing = false;

			if (_appForm._configurationUtilitySettings.ShowTrayIcon == false)
				Application.Exit();

			base.OnClosing(args);
		}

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
		
		private void ServiceAutoStart_Click(object sender, System.EventArgs args)
		{
			if (!CheckAdministratorRights())
				return;

			try
			{
				ServiceUtility.SetServiceAutoStart(_appForm.SelectedInstanceName, ServiceAutoStart.Checked);
			}
			catch (Exception exception)
			{
				ReportOperationFailure(exception);
			}
		}

		private void StartStopButton_Click(object sender, System.EventArgs e)
		{
			if (!CheckAdministratorRights())
				return;

			if (_appForm._serviceStatus == DAE.Service.ServiceStatus.Stopped)
				StartService();
			else
				StopService();
		}

		private void StartService()
		{
			if ((_appForm._serviceStatus == DAE.Service.ServiceStatus.Running) || (_appForm._serviceStatus == DAE.Service.ServiceStatus.Unavailable))
				return;

			System.ServiceProcess.ServiceController serviceController = new System.ServiceProcess.ServiceController(ServiceUtility.GetServiceName(_appForm.SelectedInstanceName));
			try
			{				
				using(StatusForm statusForm = new StatusForm("Starting...", this))
				{
					// Start the service
					Cursor.Current = Cursors.WaitCursor;
					_appForm._timer.Stop();
					serviceController.Start(new string[] { "-n", _appForm.SelectedInstanceName });
					// Wait for the service to start...give it 30 seconds
					serviceController.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, new TimeSpan(0, 0, 30));
					_appForm.CheckServiceStatus();
				}
			}
			catch (Exception AException)
			{
				ReportOperationFailure(AException);
			}
			finally
			{
				Cursor.Current = Cursors.Default;
				_appForm._timer.Start();
			}		
		}

		private void StopService()
		{
			if ((_appForm._serviceStatus == DAE.Service.ServiceStatus.Stopped) || (_appForm._serviceStatus == DAE.Service.ServiceStatus.Unavailable))
				return;

			System.ServiceProcess.ServiceController serviceController = new System.ServiceProcess.ServiceController(ServiceUtility.GetServiceName(_appForm.SelectedInstanceName));

			try
			{
				using(StatusForm statusForm = new StatusForm("Stopping...", this))
				{
					// Stop the service
					Cursor.Current = Cursors.WaitCursor;
					_appForm._timer.Stop();
					serviceController.Stop();
					// Wait for the service to start...give it 30 seconds
					serviceController.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, new TimeSpan(0, 0, 30));
					_appForm.CheckServiceStatus();
				}
			}
			catch (Exception AException)
			{
				ReportOperationFailure(AException);
			}
			finally
			{
				Cursor.Current = Cursors.Default;
				_appForm._timer.Start();
			}		
		}
		
		private void LoadInstances(InstanceConfiguration configuration)
		{
			cbInstance.Items.Clear();
			foreach (ServerConfiguration instance in configuration.Instances.Values)
				cbInstance.Items.Add(instance.Name);
		}

		private void NewInstanceButton_Click(object sender, EventArgs e)
		{
			// NOTE: this and Configure... below write the machine's instance list under %ProgramData%\Alphora\Dataphor\,
			// so they share the folder-writability question recorded at ApplicationForm.Serialize. Both are left enabled
			// without administrative rights on purpose: writing that file is not an elevation question, and it succeeds
			// wherever the folder is writable by the user.
			InstanceConfiguration configuration = InstanceManager.LoadConfiguration();
			try
			{
				ServerConfiguration instance = EditInstanceForm.ExecuteAdd();
				configuration.Instances.Add(instance);
				InstanceManager.SaveConfiguration(configuration);
				LoadInstances(configuration);
				cbInstance.SelectedItem = instance.Name;
			}
			catch (AbortException)
			{
			}
		}

		private void configureButton_Click(object sender, System.EventArgs args)
		{
			InstanceConfiguration configuration = InstanceManager.LoadConfiguration();
			ServerConfiguration instance = configuration.Instances[cbInstance.Text];
			if (instance == null)
				instance = ServerConfiguration.DefaultInstance(cbInstance.Text);
			else
				configuration.Instances.Remove(instance.Name);
			try
			{
				instance = EditInstanceForm.ExecuteEdit(instance);
				configuration.Instances.Add(instance);
				InstanceManager.SaveConfiguration(configuration);
				LoadInstances(configuration);
				cbInstance.SelectedItem = instance.Name;
			}
			catch (AbortException)
			{
			}
		}

		private void cbInstance_SelectedIndexChanged(object sender, EventArgs e)
		{
			_appForm.SelectedInstanceName = cbInstance.SelectedItem as String;
			_appForm.Serialize();
		}

		private void InstallButton_Click(object sender, EventArgs e)
		{
			if (!CheckAdministratorRights())
				return;

			switch (_appForm._serviceStatus)
			{
				case DAE.Service.ServiceStatus.Running:
					MessageBox.Show("Service must be stopped before it can be uninstalled.", "Service Running", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				break;
					
				case DAE.Service.ServiceStatus.Stopped:
					if (MessageBox.Show("Are you sure you want to uninstall the service?", "Uninstall Service?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
					{
						Cursor.Current = Cursors.WaitCursor;
						try
						{
							_appForm._timer.Stop();
							ServiceUtility.Uninstall(_appForm.SelectedInstanceName);
							_appForm.CheckServiceStatus();
						}
						catch (Exception exception)
						{
							ReportOperationFailure(exception);
						}
						finally
						{
							Cursor.Current = Cursors.Default;
							_appForm._timer.Start();
						}
					}
				break;
					
				case DAE.Service.ServiceStatus.Unavailable:
					if (MessageBox.Show("Are you sure you want to install the service?", "Install Service?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
					{
						Cursor.Current = Cursors.WaitCursor;
						try
						{
							_appForm._timer.Stop();
							ServiceUtility.Install(_appForm.SelectedInstanceName);
							_appForm.CheckServiceStatus();
						}
						catch (Exception exception)
						{
							ReportOperationFailure(exception);
						}
						finally
						{
							Cursor.Current = Cursors.Default;
							_appForm._timer.Start();
						}
					}
				break;
				
				case DAE.Service.ServiceStatus.Unassigned:
					MessageBox.Show("There is no currently selected instance to install. Please create and configure a new instance.");
				break;
			}
		}
	}
}