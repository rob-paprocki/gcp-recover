using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using GcpRecover.Recovery;

namespace GcpRecover
{
    public partial class MainWindow : Window
    {
        private const string DefaultGcpDir = @"C:\Program Files (x86)\Extron\GCP";
        private ObservableCollection<CredRow> _creds = new ObservableCollection<CredRow>();
        private string _outDir;

        public MainWindow()
        {
            InitializeComponent();
            GcpDirBox.Text = DefaultGcpDir;
            CredGrid.ItemsSource = _creds;
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select a GC Pro project file",
                Filter = "GC Pro projects (*.gcp;*.gcpro;*.gcplus)|*.gcp;*.gcpro;*.gcplus|All files (*.*)|*.*",
            };
            if (dlg.ShowDialog(this) == true) PathBox.Text = dlg.FileName;
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0) PathBox.Text = files[0];
            }
        }

        private async void Recover_Click(object sender, RoutedEventArgs e)
        {
            string path = PathBox.Text?.Trim().Trim('"');
            string gcpDir = GcpDirBox.Text?.Trim();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                MessageBox.Show(this, "Pick a project file first.", "GcpRecover", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SetBusy(true);
            ClearResults();
            Log("Recovering " + path);
            try
            {
                OutputWriter writer = null;
                RecoveryResult result = await Task.Run(() =>
                {
                    var svc = new RecoveryService(gcpDir);
                    return svc.Recover(path, LogAsync, out writer);
                });
                Populate(result, writer);
                int pw = result.Credentials.Count(c => !string.IsNullOrEmpty(c.Password));
                StatusText.Text = pw > 0
                    ? "Done. " + P(pw, "password") + " found. Devices and settings are in the tabs."
                    : "Done. No saved passwords. Devices and settings are in the tabs.";
            }
            catch (NotImplementedException nie)
            {
                Log("Encrypted recovery not available yet: " + nie.Message);
                MessageBox.Show(this, nie.Message, "Encrypted project", MessageBoxButton.OK, MessageBoxImage.Information);
                StatusText.Text = "This file is encrypted. It has to go through GCP for now.";
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ProjectReader.Flatten(ex));
                MessageBox.Show(this, FriendlyError(ex, path), "Recovery failed", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusText.Text = "Recovery failed. See the Log tab.";
            }
            finally { SetBusy(false); }
        }

        // The driver and reader throw with readable messages; show those. For anything
        // else (a UI Automation internal error, say) show a plain line and leave the
        // full detail in the Log tab.
        private static string FriendlyError(Exception ex, string path)
        {
            if (ex is InvalidOperationException || ex is TimeoutException ||
                ex is FileNotFoundException || ex is DirectoryNotFoundException)
                return ex.Message;
            if (RecoveryService.IsEncrypted(path))
                return "GcpRecover couldn't finish driving GCP to open this file. Open it in GCP yourself to check it builds, then try again. The Log tab has the details.";
            return "Couldn't read this project. The Log tab has the details.";
        }

        private void Populate(RecoveryResult r, OutputWriter writer)
        {
            // Tree
            Tree.Items.Clear();
            if (r.Root != null) Tree.Items.Add(NodeVM.From(r.Root));

            // Passwords
            _creds.Clear();
            foreach (var c in r.Credentials)
                _creds.Add(new CredRow { Path = c.Path, Username = c.Username, Plain = c.Password, Reveal = ShowPw.IsChecked == true });
            int withPw = r.Credentials.Count(c => !string.IsNullOrEmpty(c.Password));
            CredCount.Text = r.Credentials.Count == 0
                ? "No saved logins in this project."
                : P(r.Credentials.Count, "login") + " found" + (withPw < r.Credentials.Count ? ", " + withPw + " with a password" : "");
            CredWarning.Visibility = withPw > 0 ? Visibility.Visible : Visibility.Collapsed;

            DevicesText.Text = OutputWriter.DevicesText(r);
            DumpText.Text = r.DumpText + (r.CapHit ? "\n\n[Hit the size cap, so this view may be partial. The text files have everything.]" : "");

            // Swap the start-here panel for the results.
            EmptyState.Visibility = Visibility.Collapsed;
            ResultsGrid.Visibility = Visibility.Visible;

            _outDir = writer?.OutDir;
            OpenFolderButton.IsEnabled = !string.IsNullOrEmpty(_outDir) && Directory.Exists(_outDir);
            if (writer != null)
            {
                Log("Wrote:");
                Log("  " + writer.DumpPath);
                Log("  " + writer.DevicesPath);
                Log("  " + writer.CredentialsPath + "   (plain-text passwords)");
            }
        }

        private void ShowPw_Toggle(object sender, RoutedEventArgs e)
        {
            bool reveal = ShowPw.IsChecked == true;
            foreach (var row in _creds) row.Reveal = reveal;
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_outDir) && Directory.Exists(_outDir))
                try { Process.Start("explorer.exe", "\"" + _outDir + "\""); } catch { }
        }

        private void SetBusy(bool busy)
        {
            RecoverButton.IsEnabled = !busy;
            BrowseButton.IsEnabled = !busy;
            Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
            if (busy) StatusText.Text = "Reading the project…";
        }

        private void ClearResults()
        {
            Tree.Items.Clear();
            _creds.Clear();
            DevicesText.Clear();
            DumpText.Clear();
            CredCount.Text = "";
            OpenFolderButton.IsEnabled = false;
        }

        private static string P(int n, string noun) => n + " " + noun + (n == 1 ? "" : "s");

        private void Log(string line)
        {
            LogText.AppendText(line + "\r\n");
            LogText.ScrollToEnd();
        }

        // Called from the background thread.
        private void LogAsync(string line)
        {
            Dispatcher.BeginInvoke(new Action(() => Log(line)));
        }
    }

    /// <summary>Tree-view item.</summary>
    public sealed class NodeVM
    {
        public string Label { get; set; }
        public bool IsDevice { get; set; }
        public string ScalarTip { get; set; }
        public ObservableCollection<NodeVM> Children { get; } = new ObservableCollection<NodeVM>();

        public static NodeVM From(RecoveredNode n)
        {
            var vm = new NodeVM
            {
                Label = n.Label,
                IsDevice = n.IsDevice,
                ScalarTip = n.Scalars.Count == 0 ? null : string.Join("\n", n.Scalars.Select(s => s.Key + " = " + s.Value)),
            };
            foreach (var c in n.Children) vm.Children.Add(From(c));
            return vm;
        }
    }

    /// <summary>Credential grid row with a reveal toggle.</summary>
    public sealed class CredRow : INotifyPropertyChanged
    {
        private bool _reveal;
        public string Path { get; set; }
        public string Username { get; set; }
        public string Plain { get; set; }

        public bool Reveal
        {
            get => _reveal;
            set { _reveal = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Shown))); }
        }

        public string Shown => _reveal ? (string.IsNullOrEmpty(Plain) ? "<empty>" : Plain) : OutputWriter.Mask(Plain);

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
