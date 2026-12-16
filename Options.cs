using System;
using System.Windows.Forms;

namespace TranslationEditor
{
    public partial class Options : Form
    {
        private Properties.Settings settings => Properties.Settings.Default;

        private void UpdateServerURL()
        {
            serverURL.Text = McpServer.BuildUrl((int)serverPort.Value);
        }

        public Options()
        {
            InitializeComponent();
            serverEnabled.Checked = settings.McpEnabled;
            serverPort.Value = Math.Max(serverPort.Minimum, Math.Min(serverPort.Maximum, settings.McpPort));
            UpdateServerURL();
        }

        private void serverCopyButton_Click(object sender, EventArgs e)
        {
            Clipboard.SetText(serverURL.Text);
        }

        private void buttonOk_Click(object sender, EventArgs e)
        {
            settings.McpEnabled = serverEnabled.Checked;
            settings.McpPort = (int)serverPort.Value;
            settings.Save();
            DialogResult = DialogResult.OK;
        }

        private void buttonCancel_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
        }

        private void serverPort_Changed(object sender, EventArgs e)
        {
            UpdateServerURL();
        }
    }
}
