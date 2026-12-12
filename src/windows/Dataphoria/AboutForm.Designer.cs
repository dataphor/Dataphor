/*
	Alphora Dataphor
	© Copyright 2000-2008 Alphora
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

using System;
using System.Drawing;
using System.Collections;
using System.ComponentModel;
using System.Windows.Forms;
using System.Reflection;

namespace Alphora.Dataphor.Dataphoria
{
	/// <summary> Dataphoria "about" form. </summary>
	partial class AboutForm 
	{
		private System.Windows.Forms.PictureBox FPictureBox1;
		private System.Windows.Forms.Label FLabel1;
		private System.Windows.Forms.LinkLabel FLinkLabel1;
		private System.Windows.Forms.Label FLabel3;
		private System.Windows.Forms.Label FLabel4;
		private System.Windows.Forms.LinkLabel FLinkLabel2;
		private System.Windows.Forms.GroupBox FGroupBox1;
		private System.Windows.Forms.ListView FLvModules;
		private System.Windows.Forms.ColumnHeader FColumnHeader1;
		private System.Windows.Forms.ColumnHeader FColumnHeader2;
		private System.Windows.Forms.ToolTip FToolTip;
		private TextBox FTxtVersion;
		private System.ComponentModel.IContainer components;



		#region Windows Form Designer generated code
		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>
		private void InitializeComponent()
		{
            this.components = new System.ComponentModel.Container();
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(AboutForm));
            this.FPictureBox1 = new System.Windows.Forms.PictureBox();
            this.FLabel1 = new System.Windows.Forms.Label();
            this.FLinkLabel1 = new System.Windows.Forms.LinkLabel();
            this.FLabel3 = new System.Windows.Forms.Label();
            this.FLabel4 = new System.Windows.Forms.Label();
            this.FLinkLabel2 = new System.Windows.Forms.LinkLabel();
            this.FGroupBox1 = new System.Windows.Forms.GroupBox();
            this.FTxtVersion = new System.Windows.Forms.TextBox();
            this.FLvModules = new System.Windows.Forms.ListView();
            this.FColumnHeader1 = new System.Windows.Forms.ColumnHeader();
            this.FColumnHeader2 = new System.Windows.Forms.ColumnHeader();
            this.FToolTip = new System.Windows.Forms.ToolTip(this.components);
            ((System.ComponentModel.ISupportInitialize)(this.FPictureBox1)).BeginInit();
            this.FGroupBox1.SuspendLayout();
            this.SuspendLayout();
            // 
            // FPictureBox1
            // 
            this.FPictureBox1.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
                        | System.Windows.Forms.AnchorStyles.Right)));
            this.FPictureBox1.Image = ((System.Drawing.Image)(resources.GetObject("FPictureBox1.Image")));
            this.FPictureBox1.Location = new System.Drawing.Point(8, 8);
            this.FPictureBox1.Name = "FPictureBox1";
            this.FPictureBox1.Size = new System.Drawing.Size(336, 120);
            this.FPictureBox1.SizeMode = System.Windows.Forms.PictureBoxSizeMode.CenterImage;
            this.FPictureBox1.TabIndex = 0;
            this.FPictureBox1.TabStop = false;
            // 
            // FLabel1
            // 
            this.FLabel1.Location = new System.Drawing.Point(8, 200);
            this.FLabel1.Name = "FLabel1";
            this.FLabel1.Size = new System.Drawing.Size(336, 26);
            this.FLabel1.TabIndex = 1;
            this.FLabel1.Text = "Dataphoria � 2001-2006 Alphora.  All Rights Reserved.  For more information:";
            // 
            // FLinkLabel1
            // 
            // AutoSize because the address here is 28 characters against the 15 of the vendor address it replaced, and the
            // 100 design dots below were measured for that one: at a fixed width the new text wraps to a line it has no
            // room for, which the caption pass of ControlConstruction in tests/UI.Tests reports as clipped.
            // NOTE: a third link, "For online discussions about Dataphor", sat below this one and opened a newsgroup at
            // the retired vendor's address.  It went with its caption because there is nothing to point it at - the
            // project has GitHub discussions turned off, checked 2026-12-08 - and this is where it goes back if they are.
            this.FLinkLabel1.AutoSize = true;
            this.FLinkLabel1.Location = new System.Drawing.Point(8, 226);
            this.FLinkLabel1.Name = "FLinkLabel1";
            this.FLinkLabel1.Size = new System.Drawing.Size(100, 23);
            this.FLinkLabel1.TabIndex = 3;
            this.FLinkLabel1.TabStop = true;
            this.FLinkLabel1.Text = "github.com/dataphor/Dataphor";
            this.FLinkLabel1.LinkClicked += new System.Windows.Forms.LinkLabelLinkClickedEventHandler(this.linkLabel1_LinkClicked);
            // 
            // FLabel3
            // 
            // The caption and the link below it used to name the SharpDevelop text editor and point at
            // www.icsharpcode.net.  That stopped being true when the editor became the ICSharpCode.TextEditorEx
            // package, and it was never the whole truth: the product installs components from several dozen other
            // authors, and most of their licences ask for their notice to accompany the binaries.  So the pair now
            // points at the file that carries all of them, which the installer puts at the root of the installation
            // folder.  AboutForm's constructor repoints the link and drops it where there is no such file.
            // NOTE: this text has to wrap into the two lines this caption's height leaves it - 81 characters against
            // the 95 that were here - or DataphoriaFormConstructionTest's empty narrower-than-their-text list fails.
            this.FLabel3.Location = new System.Drawing.Point(8, 246);
            this.FLabel3.Name = "FLabel3";
            this.FLabel3.Size = new System.Drawing.Size(304, 32);
            this.FLabel3.TabIndex = 4;
            this.FLabel3.Text = "Dataphor includes components from other authors. Their licences are in this file:";
            // 
            // FLabel4
            // 
            this.FLabel4.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
                        | System.Windows.Forms.AnchorStyles.Right)));
            this.FLabel4.Location = new System.Drawing.Point(8, 128);
            this.FLabel4.Name = "FLabel4";
            this.FLabel4.Size = new System.Drawing.Size(336, 16);
            this.FLabel4.TabIndex = 5;
            this.FLabel4.Text = "Dataphor Integrated Development Environment";
            this.FLabel4.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            // 
            // FLinkLabel2
            // 
            // AutoSize for the reason FLinkLabel1 above carries it: the file name here is 23 characters against the
            // 19 of the vendor address it replaced, and the 136 design dots were measured for that one.
            this.FLinkLabel2.AutoSize = true;
            this.FLinkLabel2.Location = new System.Drawing.Point(9, 272);
            this.FLinkLabel2.Name = "FLinkLabel2";
            this.FLinkLabel2.Size = new System.Drawing.Size(136, 23);
            this.FLinkLabel2.TabIndex = 6;
            this.FLinkLabel2.TabStop = true;
            this.FLinkLabel2.Text = "THIRD-PARTY-NOTICES.txt";
            this.FLinkLabel2.LinkClicked += new System.Windows.Forms.LinkLabelLinkClickedEventHandler(this.linkLabel2_LinkClicked);
            // 
            // FGroupBox1
            // 
            this.FGroupBox1.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
                        | System.Windows.Forms.AnchorStyles.Right)));
            this.FGroupBox1.Controls.Add(this.FTxtVersion);
            this.FGroupBox1.Location = new System.Drawing.Point(8, 152);
            this.FGroupBox1.Name = "FGroupBox1";
            this.FGroupBox1.Size = new System.Drawing.Size(336, 40);
            this.FGroupBox1.TabIndex = 7;
            this.FGroupBox1.TabStop = false;
            this.FGroupBox1.Text = "Version";
            // 
            // FTxtVersion
            // 
            this.FTxtVersion.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
                        | System.Windows.Forms.AnchorStyles.Left)
                        | System.Windows.Forms.AnchorStyles.Right)));
            this.FTxtVersion.Location = new System.Drawing.Point(5, 14);
            this.FTxtVersion.MaxLength = 32;
            this.FTxtVersion.Name = "FTxtVersion";
            this.FTxtVersion.ReadOnly = true;
            this.FTxtVersion.Size = new System.Drawing.Size(326, 20);
            this.FTxtVersion.TabIndex = 1;
            this.FTxtVersion.TextAlign = System.Windows.Forms.HorizontalAlignment.Center;
            // 
            // FLvModules
            // 
            this.FLvModules.AllowColumnReorder = true;
            this.FLvModules.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
                        | System.Windows.Forms.AnchorStyles.Left)
                        | System.Windows.Forms.AnchorStyles.Right)));
            this.FLvModules.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.FLvModules.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.FColumnHeader1,
            this.FColumnHeader2});
            this.FLvModules.FullRowSelect = true;
            this.FLvModules.GridLines = true;
            this.FLvModules.LabelWrap = false;
            this.FLvModules.Location = new System.Drawing.Point(8, 299);
            this.FLvModules.MultiSelect = false;
            this.FLvModules.Name = "FLvModules";
            this.FLvModules.Size = new System.Drawing.Size(336, 131);
            this.FLvModules.Sorting = System.Windows.Forms.SortOrder.Ascending;
            this.FLvModules.TabIndex = 8;
            this.FToolTip.SetToolTip(this.FLvModules, "Loaded Modules");
            this.FLvModules.UseCompatibleStateImageBehavior = false;
            this.FLvModules.View = System.Windows.Forms.View.Details;
            // 
            // FColumnHeader1
            // 
            // NOTE: these two widths are design dots that the form's scale pass does not reach - it scales the list but
            // not the columns inside it - so AboutForm's constructor converts both after this method runs.  Reopening
            // this file in a designer and rewriting these lines does not undo that; writing a larger number here would.
            this.FColumnHeader1.Text = "Name";
            this.FColumnHeader1.Width = 230;
            // 
            // FColumnHeader2
            // 
            this.FColumnHeader2.Text = "Version";
            this.FColumnHeader2.Width = 89;
            // 
            // AboutForm
            //
            // The scaling baseline the other twelve containers of this assembly have always carried, and the one window
            // that had none: this form's AutoScaleMode was Inherit, which for a top-level form means no scaling at all,
            // so its client area stayed 354 by 471 whatever the display or the font.  Measured 2026-11-30 before it was
            // given one: at 192 dots per inch the version box and its text box fell outside the client area and five
            // captions were too narrow for their text, and at 96 FLabel1 was already clipped by the font this program
            // has been drawn in for years rather than the 8-point MS Sans Serif its coordinates were chosen for.  A font
            // baseline rather than the Windows client's 96-by-96 AutoScaleMode.Dpi one, for the reasons
            // BaseForm.Designer.cs's NOTE gives; the designer's own order - dimensions, then mode - is correct here
            // precisely because the mode being replaced is Inherit, which is the one mode whose replacement keeps
            // dimensions already recorded.
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = System.Drawing.Color.White;
            this.ClientSize = new System.Drawing.Size(354, 439);
            this.Controls.Add(this.FLvModules);
            this.Controls.Add(this.FGroupBox1);
            this.Controls.Add(this.FLinkLabel2);
            this.Controls.Add(this.FLabel3);
            this.Controls.Add(this.FLinkLabel1);
            this.Controls.Add(this.FLabel1);
            this.Controls.Add(this.FPictureBox1);
            this.Controls.Add(this.FLabel4);
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "AboutForm";
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "About Dataphoria";
            ((System.ComponentModel.ISupportInitialize)(this.FPictureBox1)).EndInit();
            this.FGroupBox1.ResumeLayout(false);
            this.FGroupBox1.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();

		}
		#endregion

		
	}
}
