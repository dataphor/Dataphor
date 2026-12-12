/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Collections;
using System.ComponentModel;
using System.IO;
using System.Windows.Forms;
using System.Reflection;

using Alphora.Dataphor.Windows;

namespace Alphora.Dataphor.Dataphoria
{
	/// <summary> Dataphoria "about" form. </summary>
	public partial class AboutForm : System.Windows.Forms.Form
	{
		/// <summary>
		/// The file the installer puts at the root of the installation folder, listing every component the product
		/// installs that this project did not write. It is also what the link label below the third caption shows, so
		/// that a reader who has to find the file by hand knows its name.
		/// </summary>
		private const string ThirdPartyNoticesFileName = "THIRD-PARTY-NOTICES.txt";

		/// <summary> Where that file is, or null where it is not installed beside this program. </summary>
		private readonly string _thirdPartyNoticesPath;

		public AboutForm()
		{
			//
			// Required for Windows Form Designer support
			//
			InitializeComponent();

			// A ListView's column widths are the one piece of this window the scale pass does not reach: measured
			// 2026-11-30, both stay 230 and 89 at 192 dots per inch while the list grows from 392 to 726 wide and the
			// font doubles, so the module names were cut off in half a column with 407 dots of the list left empty.
			// Converted here rather than in the designer file, which a designer would rewrite; same hand conversion
			// ErrorListView and the twelve design-time dialogs make, and the identity at 96.  NOTE: those are
			// AutoScaleMode.Dpi windows, where the display's factor is exactly the factor their list grew by; this one
			// scales by font, which measured 1.85 against the display's 2.0 at 192 - so the two columns take 88 % of the
			// list's width there against 81 % at 96.  Left on the display's factor because the ratio of the two is what
			// bounds that, not the scaling, so the columns cannot grow into the list however far the display is scaled;
			// if they ever look crowded, the form's own CurrentAutoScaleDimensions is the factor to use, from
			// OnHandleCreated rather than here, as BaseForm.ScaleStatusBarToDisplay does.
			FColumnHeader1.Width = DAE.Client.Controls.DisplayScale.Dots(FColumnHeader1.Width);
			FColumnHeader2.Width = DAE.Client.Controls.DisplayScale.Dots(FColumnHeader2.Width);

			// typeof(AboutForm).Assembly, not GetType().Assembly: the version wanted here is this program's, so a
			// subclass of this form declared in another assembly must not report that assembly's version instead.
			FTxtVersion.Text = typeof(AboutForm).Assembly.GetName(false).Version.ToString();

			// The third-party notice sits one level above the program folder - what GetInstallationDirectory returns,
			// and where the install image puts it beside LICENSE.  Setting the text here rather than trusting the
			// designer's keeps one spelling of the file name for the label and the path; it also puts the label's single
			// default link back, which is what Links.Clear below then takes away.
			//
			// A Dataphoria run from the build's runtime layout has no such file, and that is the ordinary case for a
			// developer rather than an error: the caption and the file name still say what to look for, and only the
			// link goes.  A LinkLabel with no links draws its text plainly and raises no LinkClicked, so nothing can be
			// clicked into a file that is not there.
			FLinkLabel2.Text = ThirdPartyNoticesFileName;
			_thirdPartyNoticesPath = Path.Combine(PathUtility.GetInstallationDirectory(), ThirdPartyNoticesFileName);
			if (!File.Exists(_thirdPartyNoticesPath))
			{
				_thirdPartyNoticesPath = null;
				FLinkLabel2.Links.Clear();
			}

            
            string path = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);            
            DirectoryInfo directory = new DirectoryInfo(path);
            FileInfo[] files = directory.GetFiles("*.dll", SearchOption.TopDirectoryOnly);

            foreach (FileInfo file in files)
            {
                // Load the file into the application domain.
                try
                {
                    AssemblyName assemblyName = AssemblyName.GetAssemblyName(file.FullName);
                    FLvModules.Items.Add(new ListViewItem(new string[] { assemblyName.Name, assemblyName.Version.ToString() }));
                }
                catch (BadImageFormatException badImageFormatException)
                {
                    //HACK: How do I know if a .dll file is (or not) a .NET assembly?                   
                }                                                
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
		

		/// <summary> Opens a link, or a file, with whatever application the machine associates with it. </summary>
		/// <remarks> UseShellExecute defaulted to true on .NET Framework and is false on .NET, where starting a URL
		/// without it throws Win32Exception ("not a valid application for this OS platform"). Shell execution is what
		/// opening a link means: the browser the machine is configured with, or - for the notice file below - whatever
		/// opens a .txt. Same fix as ShowLinkAction's in Frontend.Client.Windows; the two link labels below share it
		/// rather than repeat it. </remarks>
		private static void OpenLink(string url)
		{
			var info = new System.Diagnostics.ProcessStartInfo(url);
			info.UseShellExecute = true;
			System.Diagnostics.Process.Start(info);
		}

		private void linkLabel1_LinkClicked(object sender, System.Windows.Forms.LinkLabelLinkClickedEventArgs e)
		{
			OpenLink(Dataphoria.WebDocumentationUrl);
		}

		private void linkLabel2_LinkClicked(object sender, System.Windows.Forms.LinkLabelLinkClickedEventArgs e)
		{
			// Null only if a link survived a notice file that is not there, which the constructor's Links.Clear rules
			// out; checked anyway rather than letting the About box throw at a click.
			if (_thirdPartyNoticesPath != null)
				OpenLink(_thirdPartyNoticesPath);
		}
		
		protected override bool ProcessDialogKey(Keys keyData)
		{
			if (keyData == Keys.Escape)
			{
				Close();
				return true;
			}
			else
				return base.ProcessDialogKey(keyData);
		}
	}
}
