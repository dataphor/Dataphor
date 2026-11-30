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

namespace Alphora.Dataphor.Dataphoria
{
	/// <summary> Dataphoria "about" form. </summary>
	public partial class AboutForm : System.Windows.Forms.Form
	{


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
			// ErrorListView and the twelve design-time dialogs make, and the identity at 96.
			FColumnHeader1.Width = DAE.Client.Controls.DisplayScale.Dots(FColumnHeader1.Width);
			FColumnHeader2.Width = DAE.Client.Controls.DisplayScale.Dots(FColumnHeader2.Width);

			FTxtVersion.Text = this.GetType().Assembly.GetName(false).Version.ToString();

            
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
		

		/// <summary> Opens a link with whatever application the machine associates with it. </summary>
		/// <remarks> UseShellExecute defaulted to true on .NET Framework and is false on .NET, where starting a URL
		/// without it throws Win32Exception ("not a valid application for this OS platform"). Shell execution is what
		/// opening a link means: the browser, or the news reader, the machine is configured with. Same fix as
		/// ShowLinkAction's in Frontend.Client.Windows; the three link labels below share it rather than repeat it. </remarks>
		private static void OpenLink(string url)
		{
			var info = new System.Diagnostics.ProcessStartInfo(url);
			info.UseShellExecute = true;
			System.Diagnostics.Process.Start(info);
		}

		private void linkLabel1_LinkClicked(object sender, System.Windows.Forms.LinkLabelLinkClickedEventArgs e)
		{
			OpenLink("http://www.alphora.com");
		}

		private void linkLabel2_LinkClicked(object sender, System.Windows.Forms.LinkLabelLinkClickedEventArgs e)
		{
			OpenLink("http://www.icsharpcode.net");
		}

		private void linkLabel3_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
		{
			OpenLink("news://news.alphora.com");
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
