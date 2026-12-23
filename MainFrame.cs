using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TranslationEditor
{
    public partial class MainFrame : Form
    {
        //
        // DATA
        //

        private readonly UnrealDocument document = new UnrealDocument();

        private string manifestDir = "";
        private string exportDir = "";

        private FindDialog findDlg = null;
        private McpServer mcpServer = null;
        private readonly object mcpLogLock = new object();
        private bool updatingUi = false;
        private bool busy = false;
        private Properties.Settings settings => Properties.Settings.Default;

        private readonly Bitmap mcpDotOn = CreateDotBitmap(Color.FromArgb(0x2E, 0x7D, 0x32));
        private readonly Bitmap mcpDotOff = CreateDotBitmap(Color.FromArgb(0xC6, 0x28, 0x28));

        //
        // Constructors and destructor
        //

        public MainFrame()
        {
            InitializeComponent();
            Icon = Properties.Resources.icon_main;

            findDlg = new FindDialog();
            document.Changed += OnDocumentChanged;

            Application.Idle += new EventHandler(OnIdle);

            // Speedup DataGreedView

            if (!SystemInformation.TerminalServerSession)
            {
                Type dgvType = dataGrid.GetType();
                PropertyInfo pi = dgvType.GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);
                pi.SetValue(dataGrid, true, null);
            }
        }

        private void OnShown(object sender, EventArgs e)
        {
            SyncMcpServer();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (document.HasDocument && document.IsDirty && !ConfirmDiscardChanges())
            {
                e.Cancel = true;
                return;
            }

            document.Changed -= OnDocumentChanged;

            if (mcpServer != null)
            {
                mcpServer.Dispose();
                mcpServer = null;
            }
        }

        //
        // File actions (Open, Save, Import and Export)
        //

        private sealed class FileSelection
        {
            public string Path;
            public bool Force;
        }

        private FileSelection PickFile(FileDialog dialog, ref string directory, bool confirmReplace)
        {
            if (!string.IsNullOrEmpty(directory))
                dialog.InitialDirectory = directory;

            if (dialog.ShowDialog(this) != DialogResult.OK)
                return null;

            bool force = false;
            if (confirmReplace && document.HasDocument && document.IsDirty)
            {
                if (!ConfirmDiscardChanges())
                    return null;
                force = true;
            }

            directory = Path.GetDirectoryName(dialog.FileName);
            return new FileSelection { Path = dialog.FileName, Force = force };
        }

        private bool ConfirmDiscardChanges()
        {
            DialogResult result = MessageBox.Show(this,
                "The current document has unsaved changes. Discard them?",
                "Unsaved changes", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            return result == DialogResult.Yes;
        }

        private async Task RunOperationAsync(string startStatus, string successStatus, string failureStatus,
            Func<Task> operation)
        {
            busy = true;
            OnIdle(this, EventArgs.Empty);
            status.Text = startStatus;

            try
            {
                await operation();
                status.Text = successStatus;
            }
            catch (Exception ex)
            {
                ShowError(ex);
                status.Text = failureStatus;
            }
            finally
            {
                busy = false;
                OnIdle(this, EventArgs.Empty);
            }
        }

        private async void OnOpen(object sender, EventArgs e)
        {
            if (busy)
                return;

            FileSelection file = PickFile(openDlg, ref manifestDir, confirmReplace: true);
            if (file == null)
                return;

            await RunOperationAsync(
                "Loading... Please wait.",
                "All files loaded.",
                "Loading failed.",
                () => Task.Run(() => document.Load(file.Path, file.Force)));
        }

        private async void OnSave(object sender, EventArgs e)
        {
            if (busy || !document.HasDocument)
                return;

            if (string.IsNullOrEmpty(document.ManifestPath))
            {
                OnSaveAs(sender, e);
                return;
            }

            await RunOperationAsync(
                "Saving... Please wait.",
                "All files saved.",
                "Saving failed.",
                () => Task.Run(() => document.Save()));
        }

        private async void OnSaveAs(object sender, EventArgs e)
        {
            if (busy || !document.HasDocument)
                return;

            FileSelection file = PickFile(saveDlg, ref manifestDir, confirmReplace: false);
            if (file == null)
                return;

            await RunOperationAsync(
                "Saving... Please wait.",
                "All files saved.",
                "Saving failed.",
                () => Task.Run(() => document.SaveAs(file.Path)));
        }

        private async void OnImport(object sender, EventArgs e)
        {
            if (busy)
                return;

            FileSelection file = PickFile(importDlg, ref exportDir, confirmReplace: true);
            if (file == null)
                return;

            await RunOperationAsync(
                "Importing... Please wait.",
                "Import finished.",
                "Import failed.",
                () => Task.Run(() => document.Import(file.Path, file.Force)));
        }

        private async void OnExport(object sender, EventArgs e)
        {
            if (busy || !document.HasDocument)
                return;

            FileSelection file = PickFile(exportDlg, ref exportDir, confirmReplace: false);
            if (file == null)
                return;

            await RunOperationAsync(
                "Exporting... Please wait.",
                "Export finished.",
                "Export failed.",
                () => Task.Run(() => document.Export(file.Path)));
        }

        private void ShowError(Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Error!", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        //
        // Edit actions
        //

        private void OnCopy(object sender, EventArgs e)
        {
            if (translationEdit.Focused)
                translationEdit.Copy();
            else
            {
                if (dataGrid.SelectedRows.Count > 0)
                {
                    DataGridViewRow row = dataGrid.SelectedRows[0];
                    string text = Convert.ToString(row.Cells[4].Value);
                    if (escapingCharactersMenuBtn.Checked)
                        text = text.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\"", "\\\"");
                    if (text.Length > 0)
                        Clipboard.SetText(text);
                    else
                        Clipboard.Clear();
                }
                else
                    SystemSounds.Beep.Play();
            }
        }

        private void OnPaste(object sender, EventArgs e)
        {
            if (translationEdit.Focused)
                translationEdit.Paste();
            else
            {
                if (dataGrid.SelectedRows.Count > 0 && Clipboard.ContainsText())
                {
                    DataGridViewRow row = dataGrid.SelectedRows[0];
                    string text = Clipboard.GetText();
                    if (escapingCharactersMenuBtn.Checked)
                        text = text.Replace("\\r", "\r").Replace("\\n", "\n").Replace("\\\"", "\"");
                    if (SetRowTranslation(row, text))
                        translationEdit.Text = text;
                }
                else
                    SystemSounds.Beep.Play();
            }
        }

        private void OnDuplicate(object sender, EventArgs e)
        {
            if (dataGrid.SelectedRows.Count > 0)
            {
                DataGridViewRow row = dataGrid.SelectedRows[0];
                string text = Convert.ToString(row.Cells[3].Value);
                if (SetRowTranslation(row, text))
                    translationEdit.Text = text;
            }
        }

        private void OnReplaceNewLine(object sender, EventArgs e)
        {
            escapingCharactersMenuBtn.Checked = !escapingCharactersMenuBtn.Checked;
        }

        //
        // Other menu actions
        //

        private void OnShowFind(object sender, EventArgs e)
        {
            if (findDlg.Visible)
                findDlg.Hide();
            else
                findDlg.Show(this);
        }

        private void OnAbout(object sender, EventArgs e)
        {
            AboutDialog dlg = new AboutDialog();
            dlg.ShowDialog(this);
        }

        private void OnOptions(object sender, EventArgs e)
        {
            Options dlg = new Options();
            if (dlg.ShowDialog(this) == DialogResult.OK)
                SyncMcpServer();
        }

        private void OnExit(object sender, EventArgs e)
        {
            Close();
        }

        //
        // Document change notifications
        //

        private void OnDocumentChanged(object sender, DocumentChangedEventArgs e)
        {
            if (IsDisposed)
                return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<DocumentChangedEventArgs>(ApplyDocumentChange), e); }
                catch (InvalidOperationException) { }
                return;
            }

            ApplyDocumentChange(e);
        }

        private void ApplyDocumentChange(DocumentChangedEventArgs e)
        {
            if (IsDisposed)
                return;

            if (e.Kind == DocumentChangeKind.DocumentReplaced)
            {
                UpdateAll();
                return;
            }

            if (e.Kind == DocumentChangeKind.RecordsChanged)
            {
                ApplyRecordChanges(e.Records);
                return;
            }

            OnIdle(this, EventArgs.Empty);
        }

        private void ApplyRecordChanges(System.Collections.Generic.IList<RecordReference> records)
        {
            if (!document.HasDocument || records == null || records.Count == 0)
                return;

            string culture = CurrentCulture;
            foreach (RecordReference reference in records)
            {
                DataGridViewRow row = FindRow(reference);
                if (row == null)
                    continue;

                try
                {
                    DocumentRecord record = document.GetRecord(reference, culture);
                    row.Cells[4].Value = record.Translation;
                }
                catch (DocumentException)
                {
                    // A concurrent document replacement will raise DocumentReplaced and rebuild the grid.
                }
            }

            UpdateVisibility();
            OnSelectedIndexChanged(this, EventArgs.Empty);
        }

        private DataGridViewRow FindRow(RecordReference reference)
        {
            if (reference == null)
                return null;

            foreach (DataGridViewRow row in dataGrid.Rows)
            {
                if (reference.Equals(row.Tag as RecordReference))
                    return row;
            }
            return null;
        }

        //
        // Form events
        //

        private void OnCultureChanged(object sender, EventArgs e)
        {
            if (updatingUi)
                return;

            ReloadRows();
            UpdateVisibility();
            OnSelectedIndexChanged(sender, e);
        }

        private void OnSelectedIndexChanged(object sender, EventArgs e)
        {
            if (dataGrid.SelectedRows.Count > 0)
            {
                DataGridViewRow row = dataGrid.SelectedRows[0];
                RecordReference reference = row.Tag as RecordReference;
                if (reference != null && document.HasDocument)
                {
                    try
                    {
                        DocumentRecord record = document.GetRecord(reference, CurrentCulture);
                        namespaceEdit.Text = record.Namespace;
                        keyEdit.Text = record.Key;
                        pathEdit.Text = record.Path;
                        translationEdit.Text = record.Translation;
                        return;
                    }
                    catch (DocumentException)
                    {
                    }
                }
            }

            namespaceEdit.Text = "";
            keyEdit.Text = "";
            pathEdit.Text = "";
            translationEdit.Text = "";
        }

        private void OnTranslationKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Return && e.Control == true)
            {
                if (dataGrid.SelectedRows.Count > 0)
                    SetRowTranslation(dataGrid.SelectedRows[0], translationEdit.Text);
                e.SuppressKeyPress = true;
            }
        }

        private void OnTranslationFocused(object sender, EventArgs e)
        {
            status.Text = "Press 'Ctrl' + 'Enter' to store changes.";
        }

        public void OnIdle(object sender, EventArgs e)
        {
            bool hasDocument = document.HasDocument;
            bool hasPath = hasDocument && !string.IsNullOrEmpty(document.ManifestPath);

            openMenuBtn.Enabled = !busy;
            openToolBtn.Enabled = !busy;
            importMenuBtn.Enabled = !busy;
            importToolBtn.Enabled = !busy;
            saveMenuBtn.Enabled = !busy && hasPath;
            saveToolBtn.Enabled = !busy && hasPath;
            saveAsMenuBtn.Enabled = !busy && hasDocument;
            exportMenuBtn.Enabled = !busy && hasDocument;
            exportToolBtn.Enabled = !busy && hasDocument;
            findMenuBtn.Checked = findDlg.Visible;
            findToolBtn.Checked = findDlg.Visible;
        }

        //
        // Update methods
        //

        private string CurrentCulture
        {
            get
            {
                object selected = cultureCombo.SelectedItem;
                return selected != null ? selected.ToString() : "";
            }
        }

        private void UpdateAll()
        {
            updatingUi = true;
            try
            {
                dataGrid.Rows.Clear();
                UpdateCultureCombo();
            }
            finally
            {
                updatingUi = false;
            }

            ReloadRows();
            UpdateVisibility();
            OnSelectedIndexChanged(this, null);
            OnIdle(this, EventArgs.Empty);
        }

        private void UpdateCultureCombo()
        {
            cultureCombo.Items.Clear();
            if (!document.HasDocument)
            {
                nativeCulture.Text = "Native Culture";
                return;
            }

            DocumentInfo info = document.GetInfo();
            cultureCombo.BeginUpdate();
            try
            {
                foreach (CultureStatistics culture in info.Cultures)
                    cultureCombo.Items.Add(culture.Culture);

                if (cultureCombo.Items.Count > 0)
                    cultureCombo.SelectedIndex = 0;
            }
            finally
            {
                cultureCombo.EndUpdate();
            }
            nativeCulture.Text = "Native Culture: [" + info.NativeCulture + "]";
        }

        private void ReloadRows()
        {
            string culture = CurrentCulture;
            RecordReference selected = null;
            if (dataGrid.SelectedRows.Count > 0)
                selected = dataGrid.SelectedRows[0].Tag as RecordReference;

            dataGrid.SuspendLayout();
            try
            {
                dataGrid.Rows.Clear();
                if (document.HasDocument)
                {
                    RecordQueryResult result = document.QueryRecords(new RecordQuery { Culture = culture });
                    foreach (DocumentRecord record in result.Records)
                    {
                        int index = dataGrid.Rows.Add(new string[]
                        {
                            record.Index.ToString(),
                            record.Namespace,
                            record.Key,
                            record.Source,
                            record.Translation
                        });
                        dataGrid.Rows[index].Tag = record.Reference;

                        if (record.SourceMismatch)
                            dataGrid.Rows[index].DefaultCellStyle.BackColor = Color.FromArgb(255, 163, 141);
                    }
                    rowCount.Text = "Rows: " + dataGrid.RowCount.ToString();

                    if (selected != null)
                    {
                        foreach (DataGridViewRow row in dataGrid.Rows)
                        {
                            if (selected.Equals(row.Tag as RecordReference))
                            {
                                row.Selected = true;
                                dataGrid.CurrentCell = row.Cells[0];
                                break;
                            }
                        }
                    }
                }
                else
                {
                    rowCount.Text = "Rows";
                }
            }
            finally
            {
                dataGrid.ResumeLayout();
            }
        }

        private void UpdateVisibility()
        {
            dataGrid.SuspendLayout();
            try
            {
                foreach (DataGridViewRow item in dataGrid.Rows)
                {
                    if (hideTranslatedMenuBtn.Checked)
                        item.Visible = Convert.ToString(item.Cells[4].Value) == "";
                    else
                        item.Visible = true;
                }
            }
            finally
            {
                dataGrid.ResumeLayout();
            }
        }

        private void OnSortCompare(object sender, DataGridViewSortCompareEventArgs e)
        {
            if (e.Column.Index == 0)
            {
                int cell1AsInt = 0, cell2AsInt = 0;
                int.TryParse(e.CellValue1.ToString(), out cell1AsInt);
                int.TryParse(e.CellValue2.ToString(), out cell2AsInt);
                e.SortResult = cell1AsInt - cell2AsInt;
                e.Handled = true;
            }
            else if (e.Column.Index == 2)
            {
                var grid = sender as DataGridView;
                string namespace1 = Convert.ToString(grid.Rows[e.RowIndex1].Cells[1].Value);
                string namespace2 = Convert.ToString(grid.Rows[e.RowIndex2].Cells[1].Value);
                e.SortResult = string.Compare(namespace1, namespace2);
                if (e.SortResult == 0)
                    e.SortResult = string.Compare(Convert.ToString(e.CellValue1), Convert.ToString(e.CellValue2));
                e.Handled = true;
            }
        }

        //
        // Find methods
        //

        public int LoopIndex(int index, int count, bool down)
        {
            if (count < 1)
                return 0;
            index += down ? 1 : -1;
            if (index < 0)
                return count - 1;
            if (index < count)
                return index;
            return 0;
        }

        private bool IsMatch(int index, string pattern, bool matchCase)
        {
            RegexOptions options = matchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
            if (index >= 0 && index < dataGrid.Rows.Count)
            {
                var row = dataGrid.Rows[index];
                if (!row.Visible)
                    return false;
                string source = Convert.ToString(row.Cells[3].Value);
                string translation = Convert.ToString(row.Cells[4].Value);
                bool source_match = Regex.IsMatch(source, pattern, options);
                bool translation_match = Regex.IsMatch(translation, pattern, options);
                return source_match || translation_match;
            }
            return false;
        }

        public void FindNext(string text, bool directionDown, bool wholeWords, bool matchCase)
        {
            int count = dataGrid.Rows.Count;

            if (count < 1 || text.Trim() == "")
                return;

            int findIndex = 0;
            int stopIndex = dataGrid.RowCount - 1;
            if (dataGrid.SelectedRows.Count > 0)
            {
                stopIndex = findIndex = dataGrid.SelectedRows[0].Index;
                findIndex = LoopIndex(findIndex, count, directionDown);
            }

            string pattern = Regex.Escape(text);
            if (wholeWords)
                pattern = @"\b" + pattern + @"\b";

            int resultIndex = -1;
            while (findIndex != stopIndex)
            {
                if (IsMatch(findIndex, pattern, matchCase))
                {
                    resultIndex = findIndex;
                    break;
                }
                else
                    findIndex = LoopIndex(findIndex, count, directionDown);
            }

            if (resultIndex >= 0 && resultIndex < count)
            {
                var row = dataGrid.Rows[resultIndex];
                row.Selected = true;
                dataGrid.CurrentCell = row.Cells[0];
            }
            else
                SystemSounds.Beep.Play();
        }

        //
        // MCP Server
        //

        private static Bitmap CreateDotBitmap(Color color)
        {
            Bitmap bmp = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (SolidBrush brush = new SolidBrush(color))
                    g.FillEllipse(brush, 4, 4, 8, 8);
            }
            return bmp;
        }

        private void UpdateMcpStatus()
        {
            bool running = mcpServer != null && mcpServer.IsRunning;

            mcpStatus.Image = running ? mcpDotOn : mcpDotOff;
            mcpStatus.ToolTipText = running
                ? "MCP server listening on " + McpServer.BuildUrl(mcpServer.Port)
                : "MCP server stopped";
        }

        private void LogMcp(string message)
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "TranslationEditor-mcp.log");
                lock (mcpLogLock)
                    File.AppendAllText(path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        private void SyncMcpServer()
        {
            if (mcpServer == null)
                mcpServer = new McpServer(document, LogMcp);

            if (!settings.McpEnabled)
            {
                if (mcpServer.IsRunning)
                    status.Text = "MCP server stopped.";
                mcpServer.Stop();
                UpdateMcpStatus();
                return;
            }

            if (mcpServer.IsRunning && mcpServer.Port == settings.McpPort)
            {
                UpdateMcpStatus();
                return;
            }

            try
            {
                mcpServer.Start(settings.McpPort);
                status.Text = "MCP server listening on " + McpServer.BuildUrl(settings.McpPort);
            }
            catch (Exception ex)
            {
                status.Text = string.Format("MCP server failed to start on port {0}: {1}", settings.McpPort, ex.Message);
            }
            UpdateMcpStatus();
        }

        //
        // Utilites
        //

        public bool SetRowTranslation(DataGridViewRow row, string text)
        {
            if (busy)
                return false;

            RecordReference reference = row.Tag as RecordReference;
            string culture = CurrentCulture;
            if (reference == null || culture == "")
                return false;

            try
            {
                document.SetTranslation(reference, culture, text);
                return true;
            }
            catch (Exception ex)
            {
                ShowError(ex);
                return false;
            }
        }

        private void OnHideTranslated(object sender, EventArgs e)
        {
            hideTranslatedMenuBtn.Checked = !hideTranslatedMenuBtn.Checked;
            hideTranslatedToolBtn.Checked = hideTranslatedMenuBtn.Checked;
            UpdateVisibility();
        }
    }
}
