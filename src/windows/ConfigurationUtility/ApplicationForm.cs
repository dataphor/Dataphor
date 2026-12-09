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
using System.Threading;
using Alphora.Dataphor.Windows;
using Alphora.Dataphor.Frontend.Client.Windows;

namespace Alphora.Dataphor.DAE.Service.ConfigurationUtility
{
	public class ApplicationForm : System.Windows.Forms.Form
	{
		// Do not localize
		public const string TrayDisplayText = "Dataphor Configuration Utility";		
		private const string ProcessName = "DAE.Service.ConfigurationUtility";
		private const string RunningBMPName = "Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Running.gif";
		private const string StoppedBMPName = "Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Stopped.gif";
		private const string RunningIconName = "Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Running.ico";
		private const string StoppedIconName = "Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Stopped.ico";
		private const string UnavailableBMPName = "Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Unavailable.gif";
		private const string UnavailableIconName = "Alphora.Dataphor.DAE.Service.ConfigurationUtility.Images.Unavailable.ico";
		private const string ConfigurationUtilitySettingsFileName = @"DAEConfigurationUtility.config";
		public bool _mainFormIsShowing = false;
		private const int ServicePollingInterval = 5000;

		public ConfigurationUtilitySettings _configurationUtilitySettings = new ConfigurationUtilitySettings();

		/// <summary>Whether this process may do the half of what this program offers that needs administrative rights.</summary>
		/// <remarks>Asked once, because the answer cannot change inside a process.</remarks>
		private readonly bool _isElevated = Elevation.IsAdministrator();

		public ServiceStatus _serviceStatus = ServiceStatus.Unassigned;
		public NotifyIcon _trayIcon = new NotifyIcon();
		private ContextMenuStrip _menu = new ContextMenuStrip();
		private MainForm _mainForm;
		
		public string SelectedInstanceName
		{
			get { return _configurationUtilitySettings.SelectedInstanceName; }
			set
			{
				_configurationUtilitySettings.SelectedInstanceName = value;
				Timer_Tick(this, null);
			}
		}

		public enum ImageStatus { Running, Stopped, Unavailable };

		public System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();

		private System.ComponentModel.Container components = null;

		/// <summary>Whether a program in this state has anything the user can see or reach.</summary>
		/// <remarks>
		/// Static, and taking the two states rather than reading them, so that the start-up decision can be checked
		/// without a message loop: constructing this form creates a real notification icon and a real status timer.
		/// <see cref="HasVisibleUI"/> is the same question asked of the running program.
		/// </remarks>
		public static bool IsAnythingVisible(bool trayIconIsVisible, bool mainFormIsShowing)
		{
			return trayIconIsVisible || mainFormIsShowing;
		}

		/// <summary>Whether this program has anything the user can see or reach: its notification icon, or its window.</summary>
		public bool HasVisibleUI
		{
			get { return IsAnythingVisible(_trayIcon.Visible, _mainFormIsShowing); }
		}

		public bool IsElevated
		{
			get { return _isElevated; }
		}

		public ApplicationForm(bool silentModeSetting)
		{
			// Start-up is a sequence of steps that fail independently, so each step that can fail carries its own
			// handler and the program comes up with whatever the other steps produced. Before, one try around the whole
			// of start-up meant the first failure skipped the notification icon, its menu, the status timer and the
			// window alike, and Program.Main then ran a message loop with none of them.
			try
			{
				DeserializeSettings();
			}
			catch (Exception exception)
			{
				// The defaults this object was constructed with are a usable program.
				Session.HandleException(exception);
			}

			// No handler from here to the timer below: without the notification icon and its menu there is no user
			// interface at all, and that is Program.Main's to see rather than a message box's to report over a process
			// the user cannot reach.
			_trayIcon.Text = TrayText();
			_trayIcon.Visible = _configurationUtilitySettings.ShowTrayIcon;
			_trayIcon.DoubleClick += new System.EventHandler(this.TrayIcon_DoubleClick);
			// Set up the context pop-up menu
			_menu.Items.Add(new ToolStripMenuItem("Open", null, new System.EventHandler(this.TrayIcon_DoubleClick)));
			_menu.Items.Add(new ToolStripMenuItem("Exit", null, new System.EventHandler(this.TrayIcon_PopupMenu_Exit)));
			_trayIcon.ContextMenuStrip = _menu;

			// The notification icon, its menu and the status timer below belong to this form and nothing else would
			// dispose them: the form is never shown, so its Dispose is never reached, and a ContextMenuStrip on a
			// NotifyIcon has no parent form. Disposing the icon is also what takes it out of the notification area,
			// whichever of the two exit paths got here.
			Application.ApplicationExit += new System.EventHandler(this.Application_ApplicationExit);

			// Check every n second(s) to see if the service status has been changed by some other program
			_timer.Tick += new System.EventHandler(this.Timer_Tick);
			_timer.Interval = ServicePollingInterval;
			_timer.Start();

			if (silentModeSetting == false)
			{
				try
				{
					ShowMainForm();
				}
				catch (Exception exception)
				{
					// The notification icon is up, so the program is still reachable without its window.
					Session.HandleException(exception);
				}
			}

			// Run this once so that when the app starts we don't see the controls enabled for the 1/2 second
			// until the timer fires.
			Timer_Tick(this, null);

			// Last, and the only step that writes anything. An unelevated session cannot, and the icon and the window
			// built above are what tell the user so - which is the whole reason this step is no longer first.
			try
			{
				AppAutoStartRegistration.Reconcile(_configurationUtilitySettings.AppAutoStart, _isElevated);

				// The window, built above, read the Run value before this step; where the two had drifted - the case
				// the reconciliation exists for - its Run-at-startup item is now one write out of date. Inside this
				// handler with the write, because a reconciliation that threw wrote nothing and left the item right.
				if (_mainFormIsShowing)
					_mainForm.ShowAppAutoStartState();
			}
			catch (Exception exception)
			{
				Session.HandleException(exception);
			}
		}

		/// <summary>Reads the settings file over the defaults this form was constructed with.</summary>
		private void DeserializeSettings()
		{
			string fileName = PathUtility.CommonAppDataPath() + ConfigurationUtilitySettingsFileName;
			if (System.IO.File.Exists(fileName))
			{
				using (System.IO.FileStream stream = new System.IO.FileStream(fileName, System.IO.FileMode.Open, System.IO.FileAccess.Read))
				{
					new BOP.Deserializer().Deserialize(stream, _configurationUtilitySettings);
				}
			}
		}

		/// <summary>The notification icon's tooltip: the product name, and why half the window is disabled.</summary>
		/// <remarks>
		/// The icon has no disabled controls of its own, but in silent mode it is all there is to see, so it carries the
		/// same sentence the window's notice does. Measured 2026-12-08 against .NET 10: NotifyIcon.Text accepts up to
		/// 127 characters and throws above that, and the two strings together are 103.
		/// </remarks>
		private string TrayText()
		{
			if (_isElevated)
				return TrayDisplayText;
			return TrayDisplayText + " - " + MainForm.AdministratorRightsNeeded;
		}


		private void Application_ApplicationExit(object sender, System.EventArgs args)
		{
			_timer.Dispose();
			_trayIcon.Dispose();
			_menu.Dispose();
		}

		private void TrayIcon_DoubleClick(object sender, System.EventArgs args)
		{
			ShowMainForm();
		}

		private void TrayIcon_PopupMenu_Exit(object sender, System.EventArgs args)
		{
			if (_mainFormIsShowing == true)
			{
				Serialize();
				_trayIcon.Visible = false;

				_mainForm.Close();
				_mainFormIsShowing = false;
			}

			_trayIcon.Visible = false;
			Application.Exit();
		}

		private void Timer_Tick(object sender, System.EventArgs args)
		{
			try
			{
				if (_mainFormIsShowing == true)
				{
					_mainForm.ServiceAutoStart.Checked = ServiceUtility.GetServiceAutoStart(SelectedInstanceName);
				}
			}
			catch (Exception exception)
			{
				Session.HandleException(exception);
			}

			CheckServiceStatus();
		}

		public void SetImageStatus(ImageStatus imageStatus)
		{
			string iconName = string.Empty;
			string bMPName = string.Empty;

			switch (imageStatus)
			{
				case ImageStatus.Running:
					iconName = RunningIconName;
					bMPName = RunningBMPName;
					break;
				case ImageStatus.Stopped:
					iconName = StoppedIconName;
					bMPName = StoppedBMPName;
					break;
				case ImageStatus.Unavailable:
					iconName = UnavailableIconName;
					bMPName = UnavailableBMPName;
					break;
			}

			// NOTE: CheckServiceStatus calls this on every five-second tick whether or not the status changed, and the
			// icon - and, with the window open, the bitmap - it replaces is not disposed; the finalizer releases the
			// native handle, so this is handle churn rather than a leak. If it ever shows up in a handle count, set the
			// images only when _serviceStatus has changed.
			// typeof(ApplicationForm).Assembly, not GetType().Assembly, here and for the bitmap below: both images
			// live in this assembly only, so a subclass declared in another assembly would get a null stream and
			// throw. No application can be such a subclass - DAEConfigUtil is a program, referenced by nothing but
			// this repository's own test project, where these public unsealed forms could still be derived from - so
			// this follows the rule the rest of the product follows rather than fixing a fault anyone has hit.
			Icon icon = new Icon(typeof(ApplicationForm).Assembly.GetManifestResourceStream(iconName));
			_trayIcon.Icon = icon;

			if (_mainFormIsShowing == true)
			{
				Bitmap bitmap = new Bitmap(typeof(ApplicationForm).Assembly.GetManifestResourceStream(bMPName));
				bitmap.MakeTransparent(System.Drawing.Color.White);
				_mainForm.ServerStatusPicture.Image = bitmap;
			}
		}

		/// <summary>Writes the settings file.</summary>
		/// <remarks>
		/// NOTE: this writes under %ProgramData%\Alphora\Dataphor\, and whether a plain user may write there depends
		/// on who created the folder. Measured 2026-12-08 on a machine where the current user had created it: the write
		/// succeeds unelevated. A folder an installer created there normally is not writable by a plain user, in which
		/// case this fails and Application.OnThreadException shows a dialog. If that turns up, these settings belong in
		/// the per-user application data folder, which PathUtility.UserAppDataPath already provides - and that is a
		/// behaviour change with a migration note of its own, not a bug fix.
		/// </remarks>
		public void Serialize()
		{
			try
			{
				using (System.IO.FileStream stream = new System.IO.FileStream(PathUtility.CommonAppDataPath() + ConfigurationUtilitySettingsFileName, System.IO.FileMode.Create, System.IO.FileAccess.Write))
				{
					new BOP.Serializer().Serialize(stream, _configurationUtilitySettings);
				}
			}
			catch (Exception exception)
			{
				Application.OnThreadException(exception);
			}
		}

		/// <summary>Reads the service's status and sets the window's picture, button captions and enabled state from it.</summary>
		/// <remarks>
		/// The three controls below need administrative rights to act, so their Enabled state is the per-status answer
		/// and the elevation answer together. The gating belongs here rather than in a constructor because this runs on
		/// every status tick and is the single owner of those three states: a one-off disable elsewhere would be undone
		/// within five seconds. The check box's Checked still comes from the service, in Timer_Tick - a disabled check
		/// box should show the truth.
		/// </remarks>
		public void CheckServiceStatus()
		{
			_serviceStatus = ServiceUtility.GetServiceStatus(SelectedInstanceName);

			switch (_serviceStatus)
			{
				case ServiceStatus.Running:
					SetImageStatus(ApplicationForm.ImageStatus.Running);
					if (_mainFormIsShowing == true)
					{
						_mainForm.StartStopButton.Text = "Stop";
						_mainForm.StartStopButton.Enabled = _isElevated;
						_mainForm.InstallButton.Text = "Uninstall";
						_mainForm.InstallButton.Enabled = false;
						_mainForm.ServiceAutoStart.Enabled = _isElevated;
					}
				break;

				case ServiceStatus.Stopped:
					SetImageStatus(ApplicationForm.ImageStatus.Stopped);
					if (_mainFormIsShowing == true)
					{
						_mainForm.StartStopButton.Text = "Start";
						_mainForm.StartStopButton.Enabled = _isElevated;
						_mainForm.InstallButton.Text = "Uninstall";
						_mainForm.InstallButton.Enabled = _isElevated;
						_mainForm.ServiceAutoStart.Enabled = _isElevated;
					}
				break;

				case ServiceStatus.Unavailable:
				default:
					SetImageStatus(ApplicationForm.ImageStatus.Unavailable);
					if (_mainFormIsShowing == true)
					{
						_mainForm.StartStopButton.Text = "Not-Available";
						_mainForm.StartStopButton.Enabled = false;
						_mainForm.InstallButton.Text = "Install";
						_mainForm.InstallButton.Enabled = _isElevated;
						_mainForm.ServiceAutoStart.Enabled = false;
					}
				break;
			}
		}

		private void ShowMainForm()
		{
			if (!_mainFormIsShowing)
			{
				_mainForm = new MainForm(this);
				_mainFormIsShowing = true;
				Timer_Tick(this, null);
				_mainForm.Show();
				_mainForm.ShowInTaskbar = true;
			}
			else
			{
				_mainForm.WindowState = FormWindowState.Normal;
				_mainForm.BringToFront();
			}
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

		#region Windows Form Designer generated code
		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>
		private void InitializeComponent()
		{
			System.Resources.ResourceManager resources = new System.Resources.ResourceManager(typeof(ApplicationForm));
			// 
			// ApplicationForm
			// 
			//this.AutoScaleBaseSize = new System.Drawing.Size(5, 13);
			this.ClientSize = new System.Drawing.Size(292, 273);
			this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
			this.Name = "ApplicationForm";
			this.Text = "ApplicationForm";

		}
		#endregion

		

		
	}
}
