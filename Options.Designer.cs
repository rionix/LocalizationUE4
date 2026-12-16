namespace TranslationEditor
{
    partial class Options
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.buttonOk = new System.Windows.Forms.Button();
            this.buttonCancel = new System.Windows.Forms.Button();
            this.serverGroup = new System.Windows.Forms.GroupBox();
            this.serverCopyButton = new System.Windows.Forms.Button();
            this.serverURL = new System.Windows.Forms.TextBox();
            this.label2 = new System.Windows.Forms.Label();
            this.label1 = new System.Windows.Forms.Label();
            this.serverPort = new System.Windows.Forms.NumericUpDown();
            this.serverEnabled = new System.Windows.Forms.CheckBox();
            this.serverGroup.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.serverPort)).BeginInit();
            this.SuspendLayout();
            // 
            // buttonOk
            // 
            this.buttonOk.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.buttonOk.Location = new System.Drawing.Point(203, 123);
            this.buttonOk.Name = "buttonOk";
            this.buttonOk.Size = new System.Drawing.Size(75, 23);
            this.buttonOk.TabIndex = 0;
            this.buttonOk.Text = "Ok";
            this.buttonOk.UseVisualStyleBackColor = true;
            this.buttonOk.Click += new System.EventHandler(this.buttonOk_Click);
            // 
            // buttonCancel
            // 
            this.buttonCancel.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.buttonCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.buttonCancel.Location = new System.Drawing.Point(284, 123);
            this.buttonCancel.Name = "buttonCancel";
            this.buttonCancel.Size = new System.Drawing.Size(75, 23);
            this.buttonCancel.TabIndex = 1;
            this.buttonCancel.Text = "Cancel";
            this.buttonCancel.UseVisualStyleBackColor = true;
            this.buttonCancel.Click += new System.EventHandler(this.buttonCancel_Click);
            // 
            // serverGroup
            // 
            this.serverGroup.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.serverGroup.Controls.Add(this.serverCopyButton);
            this.serverGroup.Controls.Add(this.serverURL);
            this.serverGroup.Controls.Add(this.label2);
            this.serverGroup.Controls.Add(this.label1);
            this.serverGroup.Controls.Add(this.serverPort);
            this.serverGroup.Controls.Add(this.serverEnabled);
            this.serverGroup.Location = new System.Drawing.Point(12, 12);
            this.serverGroup.Name = "serverGroup";
            this.serverGroup.Size = new System.Drawing.Size(347, 101);
            this.serverGroup.TabIndex = 2;
            this.serverGroup.TabStop = false;
            this.serverGroup.Text = "MCP Server Settings";
            // 
            // serverCopyButton
            // 
            this.serverCopyButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.serverCopyButton.Image = global::TranslationEditor.Properties.Resources.icons8_copy;
            this.serverCopyButton.Location = new System.Drawing.Point(317, 66);
            this.serverCopyButton.Name = "serverCopyButton";
            this.serverCopyButton.Size = new System.Drawing.Size(24, 24);
            this.serverCopyButton.TabIndex = 5;
            this.serverCopyButton.UseVisualStyleBackColor = true;
            this.serverCopyButton.Click += new System.EventHandler(this.serverCopyButton_Click);
            // 
            // serverURL
            // 
            this.serverURL.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.serverURL.Location = new System.Drawing.Point(78, 68);
            this.serverURL.Name = "serverURL";
            this.serverURL.ReadOnly = true;
            this.serverURL.Size = new System.Drawing.Size(233, 20);
            this.serverURL.TabIndex = 4;
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Location = new System.Drawing.Point(6, 71);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(66, 13);
            this.label2.TabIndex = 3;
            this.label2.Text = "Server URL:";
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Location = new System.Drawing.Point(6, 44);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(63, 13);
            this.label1.TabIndex = 2;
            this.label1.Text = "Server Port:";
            // 
            // serverPort
            // 
            this.serverPort.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.serverPort.Location = new System.Drawing.Point(78, 42);
            this.serverPort.Maximum = new decimal(new int[] {
            65535,
            0,
            0,
            0});
            this.serverPort.Minimum = new decimal(new int[] {
            1024,
            0,
            0,
            0});
            this.serverPort.Name = "serverPort";
            this.serverPort.Size = new System.Drawing.Size(263, 20);
            this.serverPort.TabIndex = 1;
            this.serverPort.Value = new decimal(new int[] {
            8765,
            0,
            0,
            0});
            this.serverPort.ValueChanged += new System.EventHandler(this.serverPort_Changed);
            // 
            // serverEnabled
            // 
            this.serverEnabled.AutoSize = true;
            this.serverEnabled.Location = new System.Drawing.Point(6, 19);
            this.serverEnabled.Name = "serverEnabled";
            this.serverEnabled.Size = new System.Drawing.Size(119, 17);
            this.serverEnabled.TabIndex = 0;
            this.serverEnabled.Text = "Enable MCP Server";
            this.serverEnabled.UseVisualStyleBackColor = true;
            // 
            // Options
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.buttonCancel;
            this.ClientSize = new System.Drawing.Size(371, 158);
            this.Controls.Add(this.serverGroup);
            this.Controls.Add(this.buttonCancel);
            this.Controls.Add(this.buttonOk);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "Options";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Options";
            this.serverGroup.ResumeLayout(false);
            this.serverGroup.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.serverPort)).EndInit();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Button buttonOk;
        private System.Windows.Forms.Button buttonCancel;
        private System.Windows.Forms.GroupBox serverGroup;
        private System.Windows.Forms.Button serverCopyButton;
        private System.Windows.Forms.TextBox serverURL;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.NumericUpDown serverPort;
        private System.Windows.Forms.CheckBox serverEnabled;
    }
}