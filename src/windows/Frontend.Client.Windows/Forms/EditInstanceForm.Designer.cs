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

using Alphora.Dataphor.DAE.Client;
using Alphora.Dataphor.Frontend.Client;
using Alphora.Dataphor.Frontend.Client.Windows;
using Alphora.Dataphor.DAE.Server;
using System.Text;
using System.IO;
using Alphora.Dataphor.DAE.Schema;

namespace Alphora.Dataphor.Frontend.Client.Windows
{
    /// <summary> Form for adding and editing ServerAlias instances. </summary>
    partial class EditInstanceForm
    {
        private System.ComponentModel.Container components = null;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.TextBox FInstanceNameTextBox;
        private System.Windows.Forms.OpenFileDialog FOpenFileDialog1;
        private Button FSelectInstanceDirectoryButton;
        private System.Windows.Forms.TextBox FInstanceDirectoryTextBox;
        private System.Windows.Forms.TextBox FPortNumberTextBox;
        private Label label11;
        private GroupBox groupBox2;
        private Label label6;
        private Label label5;
        private Label label4;
        private Button FRemoveDeviceSettingButton;
        private Button FUpdateDeviceSettingButton;
        private Button FAddDeviceSettingButton;
        private System.Windows.Forms.TextBox FSettingValueTextBox;
        private System.Windows.Forms.TextBox FSettingNameTextBox;
        private System.Windows.Forms.TextBox FDeviceNameTextBox;
        private ListBox FDeviceSettingsListBox;
        private GroupBox groupBox1;
        private Label label3;
        private System.Windows.Forms.TextBox FCatalogStoreConnectionStringTextBox;
        private Label label2;
        private System.Windows.Forms.TextBox FCatalogStoreClassNameTextBox;
        private GroupBox groupBox4;
        private GroupBox groupBox3;
        private Button FMoveLibraryDirectoryDownButton;
        private Button FMoveLibraryDirectoryUpButton;
        private Button FRemoveLibraryDirectoryButton;
        private Button FUpdateLibraryDirectoryButton;
        private Button FAddLibraryDirectoryButton;
        private ListBox FLibraryDirectoriesListBox;
        private Button FSelectLibraryDirectoryButton;
        private System.Windows.Forms.TextBox FLibraryDirectoriesTextBox;
        private System.Windows.Forms.CheckBox FRequireSecureConnectionComboBox;
		// The instance's transport security: whether its connections are encrypted, and which certificate they are
		// encrypted with. FRequireSecureConnectionComboBox is drawn in this group box rather than beside the instance
		// name and port where it used to be, because it is the other half of the same setting - it says "do not serve an
		// unencrypted connection" where Secure Transport says "serve encrypted" - and because the listener group box
		// carries a check box with the identical caption. Two boxes both reading "Require Secure Connection" tell an
		// operator nothing apart; one of them under "Transport Security" and the other under "Advanced Network
		// Configuration" do. NOTE: moving it out left groupBox4 an empty band beside the port number, where it used to
		// sit - the same gap FGroupBox5 carries below, and for WS6 to close with that one rather than on its own.
		private GroupBox FTransportSecurityGroupBox;
		private System.Windows.Forms.CheckBox FSecureTransportCheckBox;
		private Label FCertificateStoreLocationLabel;
		private ComboBox FCertificateStoreLocationComboBox;
		private Label FCertificateStoreNameLabel;
		private System.Windows.Forms.TextBox FCertificateStoreNameTextBox;
		private Label FCertificateThumbprintLabel;
		private System.Windows.Forms.TextBox FCertificateThumbprintTextBox;
		private Label FCertificateSubjectNameLabel;
		private System.Windows.Forms.TextBox FCertificateSubjectNameTextBox;
		private Label FCertificatePrecedenceLabel;
		private Label FCertificateMessageLabel;
		// NOTE: FGroupBox5 still has the size it had when it also held "Use Service Configuration?" and "Allow
		// Silverlight Clients?", so there is an empty band where those two checkboxes were; both settings were
		// removed by protocol-corewcf-host-prepare. WS6 owns this form's layout and should close the gap.
		private GroupBox FGroupBox5;
        private System.Windows.Forms.CheckBox FShouldListenComboBox;
		private Label FLabel10;
        private System.Windows.Forms.CheckBox FRequireSecureListenerConnectionComboBox;
        private Label FLabel9;
        private System.Windows.Forms.TextBox FOverrideListenerPortNumberTextBox;
        private Label label13;

        // The notice shown while this dialog is creating an instance rather than editing one, in the band the
        // content panel below carries for it. Placed and width-pinned rather than docked: BaseForm.OnLayout runs no
        // layout at all until the form is visible, so a docked child of one of these forms keeps the size it was
        // constructed with - which for an AutoSize label is its text on one unwrapped line, wider than the window.
        private Label FNewInstanceNoticeLabel;



        #region Windows Form Designer generated code
        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
			this.FInstanceNameTextBox = new System.Windows.Forms.TextBox();
			this.label1 = new System.Windows.Forms.Label();
			this.FOpenFileDialog1 = new System.Windows.Forms.OpenFileDialog();
			this.label13 = new System.Windows.Forms.Label();
			this.FNewInstanceNoticeLabel = new System.Windows.Forms.Label();
			this.label11 = new System.Windows.Forms.Label();
			this.FPortNumberTextBox = new System.Windows.Forms.TextBox();
			this.FInstanceDirectoryTextBox = new System.Windows.Forms.TextBox();
			this.FSelectInstanceDirectoryButton = new System.Windows.Forms.Button();
			this.groupBox1 = new System.Windows.Forms.GroupBox();
			this.label3 = new System.Windows.Forms.Label();
			this.FCatalogStoreConnectionStringTextBox = new System.Windows.Forms.TextBox();
			this.label2 = new System.Windows.Forms.Label();
			this.FCatalogStoreClassNameTextBox = new System.Windows.Forms.TextBox();
			this.groupBox2 = new System.Windows.Forms.GroupBox();
			this.label6 = new System.Windows.Forms.Label();
			this.label5 = new System.Windows.Forms.Label();
			this.label4 = new System.Windows.Forms.Label();
			this.FRemoveDeviceSettingButton = new System.Windows.Forms.Button();
			this.FUpdateDeviceSettingButton = new System.Windows.Forms.Button();
			this.FAddDeviceSettingButton = new System.Windows.Forms.Button();
			this.FSettingValueTextBox = new System.Windows.Forms.TextBox();
			this.FSettingNameTextBox = new System.Windows.Forms.TextBox();
			this.FDeviceNameTextBox = new System.Windows.Forms.TextBox();
			this.FDeviceSettingsListBox = new System.Windows.Forms.ListBox();
			this.groupBox3 = new System.Windows.Forms.GroupBox();
			this.FMoveLibraryDirectoryDownButton = new System.Windows.Forms.Button();
			this.FMoveLibraryDirectoryUpButton = new System.Windows.Forms.Button();
			this.FRemoveLibraryDirectoryButton = new System.Windows.Forms.Button();
			this.FUpdateLibraryDirectoryButton = new System.Windows.Forms.Button();
			this.FAddLibraryDirectoryButton = new System.Windows.Forms.Button();
			this.FLibraryDirectoriesListBox = new System.Windows.Forms.ListBox();
			this.FSelectLibraryDirectoryButton = new System.Windows.Forms.Button();
			this.FLibraryDirectoriesTextBox = new System.Windows.Forms.TextBox();
			this.groupBox4 = new System.Windows.Forms.GroupBox();
			this.FRequireSecureConnectionComboBox = new System.Windows.Forms.CheckBox();
			this.FGroupBox5 = new System.Windows.Forms.GroupBox();
			this.FShouldListenComboBox = new System.Windows.Forms.CheckBox();
			this.FLabel10 = new System.Windows.Forms.Label();
			this.FRequireSecureListenerConnectionComboBox = new System.Windows.Forms.CheckBox();
			this.FLabel9 = new System.Windows.Forms.Label();
			this.FOverrideListenerPortNumberTextBox = new System.Windows.Forms.TextBox();
			this.FTransportSecurityGroupBox = new System.Windows.Forms.GroupBox();
			this.FSecureTransportCheckBox = new System.Windows.Forms.CheckBox();
			this.FCertificateStoreLocationLabel = new System.Windows.Forms.Label();
			this.FCertificateStoreLocationComboBox = new System.Windows.Forms.ComboBox();
			this.FCertificateStoreNameLabel = new System.Windows.Forms.Label();
			this.FCertificateStoreNameTextBox = new System.Windows.Forms.TextBox();
			this.FCertificateThumbprintLabel = new System.Windows.Forms.Label();
			this.FCertificateThumbprintTextBox = new System.Windows.Forms.TextBox();
			this.FCertificateSubjectNameLabel = new System.Windows.Forms.Label();
			this.FCertificateSubjectNameTextBox = new System.Windows.Forms.TextBox();
			this.FCertificatePrecedenceLabel = new System.Windows.Forms.Label();
			this.FCertificateMessageLabel = new System.Windows.Forms.Label();
			this.FContentPanel.SuspendLayout();
			this.groupBox1.SuspendLayout();
			this.groupBox2.SuspendLayout();
			this.groupBox3.SuspendLayout();
			this.groupBox4.SuspendLayout();
			this.FGroupBox5.SuspendLayout();
			this.FTransportSecurityGroupBox.SuspendLayout();
			this.SuspendLayout();
			// 
			// FContentPanel
			// 
			this.FContentPanel.AutoScroll = true;
			this.FContentPanel.Controls.Add(this.FNewInstanceNoticeLabel);
			this.FContentPanel.Controls.Add(this.FTransportSecurityGroupBox);
			this.FContentPanel.Controls.Add(this.FGroupBox5);
			this.FContentPanel.Controls.Add(this.groupBox4);
			this.FContentPanel.Controls.Add(this.groupBox3);
			this.FContentPanel.Controls.Add(this.groupBox2);
			this.FContentPanel.Controls.Add(this.groupBox1);
			this.FContentPanel.Size = new System.Drawing.Size(687, 674);
			// 
			// FInstanceNameTextBox
			// 
			this.FInstanceNameTextBox.Location = new System.Drawing.Point(9, 30);
			this.FInstanceNameTextBox.Name = "FInstanceNameTextBox";
			this.FInstanceNameTextBox.Size = new System.Drawing.Size(197, 20);
			this.FInstanceNameTextBox.TabIndex = 0;
			// 
			// label1
			// 
			this.label1.AutoSize = true;
			this.label1.BackColor = System.Drawing.Color.Transparent;
			this.label1.Location = new System.Drawing.Point(6, 13);
			this.label1.Name = "label1";
			this.label1.Size = new System.Drawing.Size(79, 13);
			this.label1.TabIndex = 8;
			this.label1.Text = "Instance Name";
			// 
			// label13
			// 
			this.label13.AutoSize = true;
			this.label13.Location = new System.Drawing.Point(6, 93);
			this.label13.Name = "label13";
			this.label13.Size = new System.Drawing.Size(93, 13);
			this.label13.TabIndex = 58;
			this.label13.Text = "Instance Directory";
			// 
			// label11
			// 
			this.label11.AutoSize = true;
			this.label11.Location = new System.Drawing.Point(6, 53);
			this.label11.Name = "label11";
			this.label11.Size = new System.Drawing.Size(66, 13);
			this.label11.TabIndex = 59;
			this.label11.Text = "Port Number";
			// 
			// FPortNumberTextBox
			// 
			this.FPortNumberTextBox.Location = new System.Drawing.Point(9, 70);
			this.FPortNumberTextBox.Name = "FPortNumberTextBox";
			this.FPortNumberTextBox.Size = new System.Drawing.Size(64, 20);
			this.FPortNumberTextBox.TabIndex = 1;
			this.FPortNumberTextBox.TextChanged += new System.EventHandler(this.tbPortNumber_TextChanged);
			// 
			// FInstanceDirectoryTextBox
			// 
			this.FInstanceDirectoryTextBox.Location = new System.Drawing.Point(9, 110);
			this.FInstanceDirectoryTextBox.Name = "FInstanceDirectoryTextBox";
			this.FInstanceDirectoryTextBox.Size = new System.Drawing.Size(261, 20);
			this.FInstanceDirectoryTextBox.TabIndex = 2;
			// 
			// FSelectInstanceDirectoryButton
			// 
			this.FSelectInstanceDirectoryButton.Location = new System.Drawing.Point(276, 108);
			this.FSelectInstanceDirectoryButton.Name = "FSelectInstanceDirectoryButton";
			this.FSelectInstanceDirectoryButton.Size = new System.Drawing.Size(24, 22);
			this.FSelectInstanceDirectoryButton.TabIndex = 56;
			this.FSelectInstanceDirectoryButton.Text = "...";
			this.FSelectInstanceDirectoryButton.Click += new System.EventHandler(this.SelectInstanceDirectoryButton_Click);
			// 
			// groupBox1
			// 
			this.groupBox1.Controls.Add(this.label3);
			this.groupBox1.Controls.Add(this.FCatalogStoreConnectionStringTextBox);
			this.groupBox1.Controls.Add(this.label2);
			this.groupBox1.Controls.Add(this.FCatalogStoreClassNameTextBox);
			this.groupBox1.Location = new System.Drawing.Point(326, 148);
			this.groupBox1.Name = "groupBox1";
			this.groupBox1.Size = new System.Drawing.Size(354, 98);
			this.groupBox1.TabIndex = 2;
			this.groupBox1.TabStop = false;
			this.groupBox1.Text = "Catalog Store Settings";
			// 
			// label3
			// 
			this.label3.AutoSize = true;
			this.label3.BackColor = System.Drawing.Color.Transparent;
			this.label3.Location = new System.Drawing.Point(11, 55);
			this.label3.Name = "label3";
			this.label3.Size = new System.Drawing.Size(91, 13);
			this.label3.TabIndex = 68;
			this.label3.Text = "Connection String";
			// 
			// FCatalogStoreConnectionStringTextBox
			// 
			this.FCatalogStoreConnectionStringTextBox.Location = new System.Drawing.Point(14, 72);
			this.FCatalogStoreConnectionStringTextBox.Name = "FCatalogStoreConnectionStringTextBox";
			this.FCatalogStoreConnectionStringTextBox.Size = new System.Drawing.Size(331, 20);
			this.FCatalogStoreConnectionStringTextBox.TabIndex = 1;
			// 
			// label2
			// 
			this.label2.AutoSize = true;
			this.label2.BackColor = System.Drawing.Color.Transparent;
			this.label2.Location = new System.Drawing.Point(11, 15);
			this.label2.Name = "label2";
			this.label2.Size = new System.Drawing.Size(63, 13);
			this.label2.TabIndex = 66;
			this.label2.Text = "Class Name";
			// 
			// FCatalogStoreClassNameTextBox
			// 
			this.FCatalogStoreClassNameTextBox.AutoCompleteMode = System.Windows.Forms.AutoCompleteMode.SuggestAppend;
			this.FCatalogStoreClassNameTextBox.AutoCompleteSource = System.Windows.Forms.AutoCompleteSource.CustomSource;
			this.FCatalogStoreClassNameTextBox.Location = new System.Drawing.Point(14, 32);
			this.FCatalogStoreClassNameTextBox.Name = "FCatalogStoreClassNameTextBox";
			this.FCatalogStoreClassNameTextBox.Size = new System.Drawing.Size(331, 20);
			this.FCatalogStoreClassNameTextBox.TabIndex = 0;
			this.FCatalogStoreClassNameTextBox.Tag = "n";
			// 
			// groupBox2
			// 
			this.groupBox2.Controls.Add(this.label6);
			this.groupBox2.Controls.Add(this.label5);
			this.groupBox2.Controls.Add(this.label4);
			this.groupBox2.Controls.Add(this.FRemoveDeviceSettingButton);
			this.groupBox2.Controls.Add(this.FUpdateDeviceSettingButton);
			this.groupBox2.Controls.Add(this.FAddDeviceSettingButton);
			this.groupBox2.Controls.Add(this.FSettingValueTextBox);
			this.groupBox2.Controls.Add(this.FSettingNameTextBox);
			this.groupBox2.Controls.Add(this.FDeviceNameTextBox);
			this.groupBox2.Controls.Add(this.FDeviceSettingsListBox);
			this.groupBox2.Location = new System.Drawing.Point(324, 252);
			this.groupBox2.Name = "groupBox2";
			this.groupBox2.Size = new System.Drawing.Size(354, 184);
			this.groupBox2.TabIndex = 3;
			this.groupBox2.TabStop = false;
			this.groupBox2.Text = "Device Settings";
			// 
			// label6
			// 
			this.label6.AutoSize = true;
			this.label6.Location = new System.Drawing.Point(235, 22);
			this.label6.Name = "label6";
			this.label6.Size = new System.Drawing.Size(34, 13);
			this.label6.TabIndex = 89;
			this.label6.Text = "Value";
			// 
			// label5
			// 
			this.label5.AutoSize = true;
			this.label5.Location = new System.Drawing.Point(121, 22);
			this.label5.Name = "label5";
			this.label5.Size = new System.Drawing.Size(40, 13);
			this.label5.TabIndex = 88;
			this.label5.Text = "Setting";
			// 
			// label4
			// 
			this.label4.AutoSize = true;
			this.label4.Location = new System.Drawing.Point(9, 22);
			this.label4.Name = "label4";
			this.label4.Size = new System.Drawing.Size(72, 13);
			this.label4.TabIndex = 87;
			this.label4.Text = "Device Name";
			// 
			// FRemoveDeviceSettingButton
			// 
			this.FRemoveDeviceSettingButton.Location = new System.Drawing.Point(172, 64);
			this.FRemoveDeviceSettingButton.Name = "FRemoveDeviceSettingButton";
			this.FRemoveDeviceSettingButton.Size = new System.Drawing.Size(75, 23);
			this.FRemoveDeviceSettingButton.TabIndex = 86;
			this.FRemoveDeviceSettingButton.Text = "Remove";
			this.FRemoveDeviceSettingButton.UseVisualStyleBackColor = true;
			this.FRemoveDeviceSettingButton.Click += new System.EventHandler(this.RemoveDeviceSettingButton_Click);
			// 
			// FUpdateDeviceSettingButton
			// 
			this.FUpdateDeviceSettingButton.Location = new System.Drawing.Point(91, 64);
			this.FUpdateDeviceSettingButton.Name = "FUpdateDeviceSettingButton";
			this.FUpdateDeviceSettingButton.Size = new System.Drawing.Size(75, 23);
			this.FUpdateDeviceSettingButton.TabIndex = 85;
			this.FUpdateDeviceSettingButton.Text = "Update";
			this.FUpdateDeviceSettingButton.UseVisualStyleBackColor = true;
			this.FUpdateDeviceSettingButton.Click += new System.EventHandler(this.UpdateDeviceSettingButton_Click);
			// 
			// FAddDeviceSettingButton
			// 
			this.FAddDeviceSettingButton.Location = new System.Drawing.Point(10, 64);
			this.FAddDeviceSettingButton.Name = "FAddDeviceSettingButton";
			this.FAddDeviceSettingButton.Size = new System.Drawing.Size(75, 23);
			this.FAddDeviceSettingButton.TabIndex = 84;
			this.FAddDeviceSettingButton.Text = "Add";
			this.FAddDeviceSettingButton.UseVisualStyleBackColor = true;
			this.FAddDeviceSettingButton.Click += new System.EventHandler(this.AddDeviceSettingButton_Click);
			// 
			// FSettingValueTextBox
			// 
			this.FSettingValueTextBox.Location = new System.Drawing.Point(238, 39);
			this.FSettingValueTextBox.Name = "FSettingValueTextBox";
			this.FSettingValueTextBox.Size = new System.Drawing.Size(108, 20);
			this.FSettingValueTextBox.TabIndex = 2;
			// 
			// FSettingNameTextBox
			// 
			this.FSettingNameTextBox.Location = new System.Drawing.Point(124, 39);
			this.FSettingNameTextBox.Name = "FSettingNameTextBox";
			this.FSettingNameTextBox.Size = new System.Drawing.Size(108, 20);
			this.FSettingNameTextBox.TabIndex = 1;
			// 
			// FDeviceNameTextBox
			// 
			this.FDeviceNameTextBox.Location = new System.Drawing.Point(10, 39);
			this.FDeviceNameTextBox.Name = "FDeviceNameTextBox";
			this.FDeviceNameTextBox.Size = new System.Drawing.Size(108, 20);
			this.FDeviceNameTextBox.TabIndex = 0;
			// 
			// FDeviceSettingsListBox
			// 
			this.FDeviceSettingsListBox.FormattingEnabled = true;
			this.FDeviceSettingsListBox.Location = new System.Drawing.Point(9, 93);
			this.FDeviceSettingsListBox.Name = "FDeviceSettingsListBox";
			this.FDeviceSettingsListBox.Size = new System.Drawing.Size(336, 82);
			this.FDeviceSettingsListBox.TabIndex = 3;
			this.FDeviceSettingsListBox.SelectedIndexChanged += new System.EventHandler(this.DeviceSettingsListBox_SelectedIndexChanged);
			// 
			// groupBox3
			// 
			this.groupBox3.Controls.Add(this.FMoveLibraryDirectoryDownButton);
			this.groupBox3.Controls.Add(this.FMoveLibraryDirectoryUpButton);
			this.groupBox3.Controls.Add(this.FRemoveLibraryDirectoryButton);
			this.groupBox3.Controls.Add(this.FUpdateLibraryDirectoryButton);
			this.groupBox3.Controls.Add(this.FAddLibraryDirectoryButton);
			this.groupBox3.Controls.Add(this.FLibraryDirectoriesListBox);
			this.groupBox3.Controls.Add(this.FSelectLibraryDirectoryButton);
			this.groupBox3.Controls.Add(this.FLibraryDirectoriesTextBox);
			this.groupBox3.Location = new System.Drawing.Point(12, 148);
			this.groupBox3.Name = "groupBox3";
			this.groupBox3.Size = new System.Drawing.Size(306, 288);
			this.groupBox3.TabIndex = 1;
			this.groupBox3.TabStop = false;
			this.groupBox3.Text = "Library Directories";
			// 
			// FMoveLibraryDirectoryDownButton
			// 
			this.FMoveLibraryDirectoryDownButton.Location = new System.Drawing.Point(239, 49);
			this.FMoveLibraryDirectoryDownButton.Name = "FMoveLibraryDirectoryDownButton";
			this.FMoveLibraryDirectoryDownButton.Size = new System.Drawing.Size(58, 23);
			this.FMoveLibraryDirectoryDownButton.TabIndex = 78;
			this.FMoveLibraryDirectoryDownButton.Text = "Down";
			this.FMoveLibraryDirectoryDownButton.UseVisualStyleBackColor = true;
			this.FMoveLibraryDirectoryDownButton.Click += new System.EventHandler(this.MoveLibraryDirectoryDownButton_Click);
			// 
			// FMoveLibraryDirectoryUpButton
			// 
			this.FMoveLibraryDirectoryUpButton.Location = new System.Drawing.Point(181, 49);
			this.FMoveLibraryDirectoryUpButton.Name = "FMoveLibraryDirectoryUpButton";
			this.FMoveLibraryDirectoryUpButton.Size = new System.Drawing.Size(58, 23);
			this.FMoveLibraryDirectoryUpButton.TabIndex = 77;
			this.FMoveLibraryDirectoryUpButton.Text = "Up";
			this.FMoveLibraryDirectoryUpButton.UseVisualStyleBackColor = true;
			this.FMoveLibraryDirectoryUpButton.Click += new System.EventHandler(this.MoveLibraryDirectoryUpButton_Click);
			// 
			// FRemoveLibraryDirectoryButton
			// 
			this.FRemoveLibraryDirectoryButton.Location = new System.Drawing.Point(123, 49);
			this.FRemoveLibraryDirectoryButton.Name = "FRemoveLibraryDirectoryButton";
			this.FRemoveLibraryDirectoryButton.Size = new System.Drawing.Size(58, 23);
			this.FRemoveLibraryDirectoryButton.TabIndex = 76;
			this.FRemoveLibraryDirectoryButton.Text = "Remove";
			this.FRemoveLibraryDirectoryButton.UseVisualStyleBackColor = true;
			this.FRemoveLibraryDirectoryButton.Click += new System.EventHandler(this.RemoveLibraryDirectoryButton_Click);
			// 
			// FUpdateLibraryDirectoryButton
			// 
			this.FUpdateLibraryDirectoryButton.Location = new System.Drawing.Point(65, 49);
			this.FUpdateLibraryDirectoryButton.Name = "FUpdateLibraryDirectoryButton";
			this.FUpdateLibraryDirectoryButton.Size = new System.Drawing.Size(58, 23);
			this.FUpdateLibraryDirectoryButton.TabIndex = 75;
			this.FUpdateLibraryDirectoryButton.Text = "Update";
			this.FUpdateLibraryDirectoryButton.UseVisualStyleBackColor = true;
			this.FUpdateLibraryDirectoryButton.Click += new System.EventHandler(this.UpdateLibraryDirectoryButton_Click);
			// 
			// FAddLibraryDirectoryButton
			// 
			this.FAddLibraryDirectoryButton.Location = new System.Drawing.Point(7, 49);
			this.FAddLibraryDirectoryButton.Name = "FAddLibraryDirectoryButton";
			this.FAddLibraryDirectoryButton.Size = new System.Drawing.Size(58, 23);
			this.FAddLibraryDirectoryButton.TabIndex = 74;
			this.FAddLibraryDirectoryButton.Text = "Add";
			this.FAddLibraryDirectoryButton.UseVisualStyleBackColor = true;
			this.FAddLibraryDirectoryButton.Click += new System.EventHandler(this.AddLibraryDirectoryButton_Click);
			// 
			// FLibraryDirectoriesListBox
			// 
			this.FLibraryDirectoriesListBox.FormattingEnabled = true;
			this.FLibraryDirectoriesListBox.Location = new System.Drawing.Point(6, 78);
			this.FLibraryDirectoriesListBox.Name = "FLibraryDirectoriesListBox";
			this.FLibraryDirectoriesListBox.Size = new System.Drawing.Size(291, 199);
			this.FLibraryDirectoriesListBox.TabIndex = 1;
			this.FLibraryDirectoriesListBox.SelectedIndexChanged += new System.EventHandler(this.LibraryDirectoriesListBox_SelectedIndexChanged);
			// 
			// FSelectLibraryDirectoryButton
			// 
			this.FSelectLibraryDirectoryButton.Location = new System.Drawing.Point(273, 22);
			this.FSelectLibraryDirectoryButton.Name = "FSelectLibraryDirectoryButton";
			this.FSelectLibraryDirectoryButton.Size = new System.Drawing.Size(24, 22);
			this.FSelectLibraryDirectoryButton.TabIndex = 72;
			this.FSelectLibraryDirectoryButton.Text = "...";
			this.FSelectLibraryDirectoryButton.Click += new System.EventHandler(this.SelectLibraryDirectoryButton_Click);
			// 
			// FLibraryDirectoriesTextBox
			// 
			this.FLibraryDirectoriesTextBox.Location = new System.Drawing.Point(6, 24);
			this.FLibraryDirectoriesTextBox.Name = "FLibraryDirectoriesTextBox";
			this.FLibraryDirectoriesTextBox.Size = new System.Drawing.Size(261, 20);
			this.FLibraryDirectoriesTextBox.TabIndex = 0;
			// 
			// groupBox4
			// 
			this.groupBox4.Controls.Add(this.FInstanceNameTextBox);
			this.groupBox4.Controls.Add(this.label1);
			this.groupBox4.Controls.Add(this.label13);
			this.groupBox4.Controls.Add(this.label11);
			this.groupBox4.Controls.Add(this.FSelectInstanceDirectoryButton);
			this.groupBox4.Controls.Add(this.FPortNumberTextBox);
			this.groupBox4.Controls.Add(this.FInstanceDirectoryTextBox);
			this.groupBox4.Location = new System.Drawing.Point(12, 4);
			this.groupBox4.Name = "groupBox4";
			this.groupBox4.Size = new System.Drawing.Size(306, 138);
			this.groupBox4.TabIndex = 0;
			this.groupBox4.TabStop = false;
			// 
			// FRequireSecureConnectionComboBox
			// 
			this.FRequireSecureConnectionComboBox.AutoSize = true;
			this.FRequireSecureConnectionComboBox.Location = new System.Drawing.Point(160, 22);
			this.FRequireSecureConnectionComboBox.Name = "FRequireSecureConnectionComboBox";
			this.FRequireSecureConnectionComboBox.Size = new System.Drawing.Size(157, 17);
			this.FRequireSecureConnectionComboBox.TabIndex = 1;
			this.FRequireSecureConnectionComboBox.Text = "Require Secure Connection";
			this.FRequireSecureConnectionComboBox.UseVisualStyleBackColor = true;
			// 
			// FGroupBox5
			// 
			this.FGroupBox5.Controls.Add(this.FShouldListenComboBox);
			this.FGroupBox5.Controls.Add(this.FLabel10);
			this.FGroupBox5.Controls.Add(this.FRequireSecureListenerConnectionComboBox);
			this.FGroupBox5.Controls.Add(this.FLabel9);
			this.FGroupBox5.Controls.Add(this.FOverrideListenerPortNumberTextBox);
			this.FGroupBox5.Location = new System.Drawing.Point(326, 4);
			this.FGroupBox5.Name = "FGroupBox5";
			this.FGroupBox5.Size = new System.Drawing.Size(354, 138);
			this.FGroupBox5.TabIndex = 4;
			this.FGroupBox5.TabStop = false;
			this.FGroupBox5.Text = "Advanced Network Configuration";
			// 
			// FShouldListenComboBox
			// 
			this.FShouldListenComboBox.AutoSize = true;
			this.FShouldListenComboBox.Location = new System.Drawing.Point(14, 19);
			this.FShouldListenComboBox.Name = "FShouldListenComboBox";
			this.FShouldListenComboBox.Size = new System.Drawing.Size(150, 17);
			this.FShouldListenComboBox.TabIndex = 69;
			this.FShouldListenComboBox.Text = "Should Establish Listener?";
			this.FShouldListenComboBox.UseVisualStyleBackColor = true;
			// 
			// FLabel10
			// 
			this.FLabel10.AutoSize = true;
			this.FLabel10.Location = new System.Drawing.Point(11, 38);
			this.FLabel10.Name = "FLabel10";
			this.FLabel10.Size = new System.Drawing.Size(117, 13);
			this.FLabel10.TabIndex = 68;
			this.FLabel10.Text = "Listener Port Overrides:";
			// 
			// FRequireSecureListenerConnectionComboBox
			// 
			this.FRequireSecureListenerConnectionComboBox.AutoSize = true;
			this.FRequireSecureListenerConnectionComboBox.Location = new System.Drawing.Point(122, 73);
			this.FRequireSecureListenerConnectionComboBox.Name = "FRequireSecureListenerConnectionComboBox";
			this.FRequireSecureListenerConnectionComboBox.Size = new System.Drawing.Size(157, 17);
			this.FRequireSecureListenerConnectionComboBox.TabIndex = 65;
			this.FRequireSecureListenerConnectionComboBox.Text = "Require Secure Connection";
			this.FRequireSecureListenerConnectionComboBox.UseVisualStyleBackColor = true;
			// 
			// FLabel9
			// 
			this.FLabel9.AutoSize = true;
			this.FLabel9.Location = new System.Drawing.Point(11, 55);
			this.FLabel9.Name = "FLabel9";
			this.FLabel9.Size = new System.Drawing.Size(66, 13);
			this.FLabel9.TabIndex = 64;
			this.FLabel9.Text = "Port Number";
			// 
			// FOverrideListenerPortNumberTextBox
			// 
			this.FOverrideListenerPortNumberTextBox.Location = new System.Drawing.Point(14, 72);
			this.FOverrideListenerPortNumberTextBox.Name = "FOverrideListenerPortNumberTextBox";
			this.FOverrideListenerPortNumberTextBox.Size = new System.Drawing.Size(64, 20);
			this.FOverrideListenerPortNumberTextBox.TabIndex = 63;
			// 
			// FTransportSecurityGroupBox
			// 
			// Across the bottom of the dialog rather than inside the column that holds the instance's name and port: a
			// certificate thumbprint is forty hexadecimal digits and a subject name a host name, and neither fits in the
			// 306 dots that column has. Its height and the window's are design dots like every other coordinate in this
			// file, which the form's 96-by-96 scaling baseline multiplies by the display's resolution; what must not be
			// done is arithmetic on them at run time, which is why HideNewInstanceNotice reads the band it gives back from
			// the live controls rather than from a constant chosen here.
			this.FTransportSecurityGroupBox.Controls.Add(this.FSecureTransportCheckBox);
			this.FTransportSecurityGroupBox.Controls.Add(this.FRequireSecureConnectionComboBox);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificateStoreLocationLabel);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificateStoreLocationComboBox);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificateStoreNameLabel);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificateStoreNameTextBox);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificateThumbprintLabel);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificateThumbprintTextBox);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificateSubjectNameLabel);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificateSubjectNameTextBox);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificatePrecedenceLabel);
			this.FTransportSecurityGroupBox.Controls.Add(this.FCertificateMessageLabel);
			this.FTransportSecurityGroupBox.Location = new System.Drawing.Point(12, 442);
			this.FTransportSecurityGroupBox.Name = "FTransportSecurityGroupBox";
			this.FTransportSecurityGroupBox.Size = new System.Drawing.Size(668, 154);
			this.FTransportSecurityGroupBox.TabIndex = 5;
			this.FTransportSecurityGroupBox.TabStop = false;
			this.FTransportSecurityGroupBox.Text = "Transport Security";
			// 
			// FSecureTransportCheckBox
			// 
			this.FSecureTransportCheckBox.AutoSize = true;
			this.FSecureTransportCheckBox.Location = new System.Drawing.Point(14, 22);
			this.FSecureTransportCheckBox.Name = "FSecureTransportCheckBox";
			this.FSecureTransportCheckBox.TabIndex = 0;
			this.FSecureTransportCheckBox.Text = "Secure Transport";
			this.FSecureTransportCheckBox.UseVisualStyleBackColor = true;
			this.FSecureTransportCheckBox.CheckedChanged += new System.EventHandler(this.CertificateSettingChanged);
			// 
			// FCertificateStoreLocationLabel
			// 
			this.FCertificateStoreLocationLabel.AutoSize = true;
			this.FCertificateStoreLocationLabel.Location = new System.Drawing.Point(14, 48);
			this.FCertificateStoreLocationLabel.Name = "FCertificateStoreLocationLabel";
			this.FCertificateStoreLocationLabel.TabIndex = 6;
			this.FCertificateStoreLocationLabel.Text = "Store Location";
			// 
			// FCertificateStoreLocationComboBox
			// 
			// The two values of the StoreLocation enumeration and nothing else, which is what makes this a list rather than
			// a text box: a value the enumeration cannot mean is refused when the instance list is read, long after whoever
			// typed it has gone. LocalMachine is selected here so that the control always has a selection for
			// ApplyToConfiguration to read - SetFromConfiguration replaces it with the instance's own - and it is also the
			// setting's own default.
			this.FCertificateStoreLocationComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
			this.FCertificateStoreLocationComboBox.FormattingEnabled = true;
			this.FCertificateStoreLocationComboBox.Items.AddRange(new object[] {
			System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine,
			System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser});
			this.FCertificateStoreLocationComboBox.Location = new System.Drawing.Point(17, 64);
			this.FCertificateStoreLocationComboBox.Name = "FCertificateStoreLocationComboBox";
			this.FCertificateStoreLocationComboBox.SelectedIndex = 0;
			this.FCertificateStoreLocationComboBox.Size = new System.Drawing.Size(110, 21);
			this.FCertificateStoreLocationComboBox.TabIndex = 2;
			// 
			// FCertificateStoreNameLabel
			// 
			this.FCertificateStoreNameLabel.AutoSize = true;
			this.FCertificateStoreNameLabel.Location = new System.Drawing.Point(144, 48);
			this.FCertificateStoreNameLabel.Name = "FCertificateStoreNameLabel";
			this.FCertificateStoreNameLabel.TabIndex = 7;
			this.FCertificateStoreNameLabel.Text = "Store Name";
			// 
			// FCertificateStoreNameTextBox
			// 
			this.FCertificateStoreNameTextBox.Location = new System.Drawing.Point(147, 64);
			this.FCertificateStoreNameTextBox.Name = "FCertificateStoreNameTextBox";
			this.FCertificateStoreNameTextBox.Size = new System.Drawing.Size(120, 20);
			this.FCertificateStoreNameTextBox.TabIndex = 3;
			// 
			// FCertificateThumbprintLabel
			// 
			this.FCertificateThumbprintLabel.AutoSize = true;
			this.FCertificateThumbprintLabel.Location = new System.Drawing.Point(284, 48);
			this.FCertificateThumbprintLabel.Name = "FCertificateThumbprintLabel";
			this.FCertificateThumbprintLabel.TabIndex = 8;
			this.FCertificateThumbprintLabel.Text = "Certificate Thumbprint";
			// 
			// FCertificateThumbprintTextBox
			// 
			// Wide enough for the whole of a pasted thumbprint - forty hexadecimal digits with the spaces the Windows
			// certificate dialog puts between the byte pairs - at either resolution. Measured 2026-12-18: such a value
			// measures 302 dots at 96 dots per inch and 643 at 192, while a box of 300 design dots comes out 300 and 596 -
			// the text grows a little faster than the coordinate does, so the obvious width clipped the last byte pair on
			// a high-resolution display. 360 leaves slack at both.
			this.FCertificateThumbprintTextBox.Location = new System.Drawing.Point(287, 64);
			this.FCertificateThumbprintTextBox.Name = "FCertificateThumbprintTextBox";
			this.FCertificateThumbprintTextBox.Size = new System.Drawing.Size(360, 20);
			this.FCertificateThumbprintTextBox.TabIndex = 4;
			this.FCertificateThumbprintTextBox.TextChanged += new System.EventHandler(this.CertificateSettingChanged);
			// 
			// FCertificateSubjectNameLabel
			// 
			this.FCertificateSubjectNameLabel.AutoSize = true;
			this.FCertificateSubjectNameLabel.Location = new System.Drawing.Point(14, 91);
			this.FCertificateSubjectNameLabel.Name = "FCertificateSubjectNameLabel";
			this.FCertificateSubjectNameLabel.TabIndex = 9;
			this.FCertificateSubjectNameLabel.Text = "Certificate Subject Name";
			// 
			// FCertificateSubjectNameTextBox
			// 
			this.FCertificateSubjectNameTextBox.Location = new System.Drawing.Point(17, 107);
			this.FCertificateSubjectNameTextBox.Name = "FCertificateSubjectNameTextBox";
			this.FCertificateSubjectNameTextBox.Size = new System.Drawing.Size(300, 20);
			this.FCertificateSubjectNameTextBox.TabIndex = 5;
			this.FCertificateSubjectNameTextBox.TextChanged += new System.EventHandler(this.CertificateSettingChanged);
			// 
			// FCertificatePrecedenceLabel
			// 
			// Beside the subject name field, which is the one it is about: the thumbprint names a certificate exactly and
			// the subject name is what is used when none is named, so an instance carrying both is not an error and nothing
			// refuses it - the server says in its log which it took. Width left to AutoSize for the reason recorded at
			// SetAdministratorPasswordForm's mismatch caption: one short fixed sentence cannot be clipped by a width it
			// chose itself, and it has 324 of the group box's dots to grow into.
			this.FCertificatePrecedenceLabel.AutoSize = true;
			this.FCertificatePrecedenceLabel.Location = new System.Drawing.Point(330, 110);
			this.FCertificatePrecedenceLabel.Name = "FCertificatePrecedenceLabel";
			this.FCertificatePrecedenceLabel.TabIndex = 10;
			this.FCertificatePrecedenceLabel.Text = "The thumbprint wins where both are given.";
			// 
			// FCertificateMessageLabel
			// 
			// What a refused accept says, on a line of its own under the fields so that showing it moves nothing. AutoSize
			// and unpinned, like the caption above it, with the whole width of the group box to grow into. Its text is
			// deliberately not written here: it is one of the two sentences OnClosing sets, and the constructor puts the
			// longer of those two constants in it so that the UI.Tests pass that holds every child inside its parent
			// measures the wider of the two without a third copy of the sentence to keep in step with them.
			this.FCertificateMessageLabel.AutoSize = true;
			this.FCertificateMessageLabel.Location = new System.Drawing.Point(14, 133);
			this.FCertificateMessageLabel.Name = "FCertificateMessageLabel";
			this.FCertificateMessageLabel.TabIndex = 11;
			this.FCertificateMessageLabel.Visible = false;
			// 
			// FNewInstanceNoticeLabel
			// 
			// Width pinned with both MinimumSize and MaximumSize and the height left to AutoSize, which is the shape
			// EditAliasForm's paragraphs use and the reason is recorded there: a fixed height cannot be right at both
			// resolutions, and both of these properties are scaled by the resolution pass while a Size is only as right
			// as the font it was measured in. Measured 2026-12-17 at 96 dots per inch, this wraps to two lines 37 dots
			// tall whose longest fills 641 of its 663, in a band with room for three - so a font metric that differs by a
			// few per cent costs a line of white space rather than a clipped notice, and one that differs by more than the
			// band is reported by the UI.Tests geometry pass as a child outside its parent. Its top is where the content
			// panel's bottom edge was before the band was added, and has to stay there: HideNewInstanceNotice gives the
			// window back everything from this top to the panel's bottom, so an edit comes out at exactly the size this
			// dialog has always been rather than at that size plus whatever gap was left above the notice.
			this.FNewInstanceNoticeLabel.AutoSize = true;
			this.FNewInstanceNoticeLabel.BackColor = System.Drawing.Color.Transparent;
			this.FNewInstanceNoticeLabel.Location = new System.Drawing.Point(12, 607);
			this.FNewInstanceNoticeLabel.MaximumSize = new System.Drawing.Size(663, 0);
			this.FNewInstanceNoticeLabel.MinimumSize = new System.Drawing.Size(663, 0);
			this.FNewInstanceNoticeLabel.Name = "FNewInstanceNoticeLabel";
			this.FNewInstanceNoticeLabel.TabIndex = 70;
			this.FNewInstanceNoticeLabel.Text = "The built-in Admin account of a new instance is created with no password when the" +
				" instance's server first starts, and the instance says so in its log at every star" +
				"t; dataphor server set-admin-password sets one.";
			// 
			// EditInstanceForm
			// 
			// Mode before dimensions - the mode setter discards dimensions already recorded. Why 96: docs/architecture/high-resolution.md.
			this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
			this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
			// NOTE: 160 dots taller than it was before the transport-security box, which makes this the tallest dialog
			// the client has - 784 dots of window at 96 dots per inch and 1561 at 192, measured 2026-12-18, against the
			// 624 and 1241 it was. Nothing shrinks it to the screen: BaseForm's size-to-natural path is what applies the
			// working-area limit, and it cannot be running for this form or the window would collapse to its border,
			// OnGetNaturalSize answering Size.Empty where no Frontend form interface is attached. So on a display
			// shorter than the window the bottom of the content panel is off it; the accept and reject buttons are in
			// the toolbar at the top, so the dialog is still answerable. What goes off the bottom is slack rather than
			// settings, as far down as a surprisingly small screen: BaseForm centres the window in the working area, so
			// the clipped band is split between the two ends and the slack below the content is what it eats first.
			// Re-measured on the live form 2026-12-18: the lowest thing drawn - the new-instance notice - stays on
			// screen until the working area is under about 656 dots at 96 dots per inch and 1287 at 192, and the
			// transport-security box itself until about 568 and 1111, all below any display this product is run on.
			// If another setting ever has to go on this form, take the room out of the empty band in FGroupBox5 that its
			// own NOTE records rather than growing it again.
			this.ClientSize = new System.Drawing.Size(687, 745);
			this.ControlBox = false;
			this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
			this.Location = new System.Drawing.Point(0, 0);
			this.Name = "EditInstanceForm";
			this.ShowInTaskbar = false;
			this.Text = "Instance Configuration";
			this.FContentPanel.ResumeLayout(false);
			this.groupBox1.ResumeLayout(false);
			this.groupBox1.PerformLayout();
			this.groupBox2.ResumeLayout(false);
			this.groupBox2.PerformLayout();
			this.groupBox3.ResumeLayout(false);
			this.groupBox3.PerformLayout();
			this.groupBox4.ResumeLayout(false);
			this.groupBox4.PerformLayout();
			this.FGroupBox5.ResumeLayout(false);
			this.FGroupBox5.PerformLayout();
			this.FTransportSecurityGroupBox.ResumeLayout(false);
			this.FTransportSecurityGroupBox.PerformLayout();
			this.ResumeLayout(false);
			this.PerformLayout();

        }
        #endregion

    }
}
