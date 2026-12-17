using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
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

            // GCPRecover.exe ["<project file>" ["<GCP install folder>"]], which is how
            // RestartElevated hands the current selection to the new instance.
            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && !string.IsNullOrWhiteSpace(args[1])) PathBox.Text = args[1];
            if (args.Length > 2 && !string.IsNullOrWhiteSpace(args[2])) GcpDirBox.Text = args[2];
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select a GCP project file",
                Filter = "GCP projects (*.gcp;*.gcpro;*.gcplus)|*.gcp;*.gcpro;*.gcplus|All files (*.*)|*.*",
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
                MessageBox.Show(this, "Pick a project file first.", "GCPRecover", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SetBusy(true);
            ClearResults();
            LogText.Clear();
            ShowLog();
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
                    ? "Done. " + P(pw, "password") + " found. Devices and settings are in the Raw tab."
                    : "Done. No saved passwords. Devices and settings are in the Raw tab.";
            }
            catch (GcpElevatedException gee)
            {
                Log("ERROR: " + gee.Message);
                StatusText.Text = "GCP is running as administrator. Restart GCPRecover as administrator to continue.";
                var answer = MessageBox.Show(this,
                    gee.Message + "\n\nWould you like to restart as administrator?",
                    "Recovery failed", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer == MessageBoxResult.Yes && RestartElevated(path, gcpDir)) Close();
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

        /// <summary>
        /// Starts a new, elevated GCPRecover with the same file (and GCP folder, if it isn't
        /// the default) filled in. False if it didn't start, e.g. the prompt was declined.
        /// </summary>
        private bool RestartElevated(string path, string gcpDir)
        {
            string args = Quote(path);
            if (!string.IsNullOrEmpty(gcpDir) && !string.Equals(gcpDir, DefaultGcpDir, StringComparison.OrdinalIgnoreCase))
                args += " " + Quote(gcpDir);
            try
            {
                Process.Start(new ProcessStartInfo(Assembly.GetEntryAssembly().Location, args)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                });
                return true;
            }
            catch (Exception ex)
            {
                Log("Couldn't restart as administrator: " + ex.Message);
                return false;
            }
        }

        // A trailing backslash would escape the closing quote, so drop it; paths don't need it.
        private static string Quote(string s) => "\"" + s.TrimEnd('\\') + "\"";

        // The driver and reader throw with readable messages; show those. For anything
        // else (a UI Automation internal error, say) show a plain line and leave the
        // full detail in the Log tab.
        private static string FriendlyError(Exception ex, string path)
        {
            if (ex is InvalidOperationException || ex is TimeoutException ||
                ex is FileNotFoundException || ex is DirectoryNotFoundException)
                return ex.Message;
            if (RecoveryService.IsEncrypted(path))
                return "GCPRecover couldn't finish driving GCP to open this file. Open it in GCP yourself to check it builds, then try again. The Log tab has the details.";
            return "Couldn't read this project. The Log tab has the details.";
        }

        private void Populate(RecoveryResult r, OutputWriter writer)
        {
            // Passwords
            _creds.Clear();
            foreach (var c in r.Credentials)
                _creds.Add(new CredRow
                {
                    Device = c.Device, Address = c.Address, Port = c.Port, Username = c.Username,
                    Plain = c.Password, Reveal = ShowPw.IsChecked == true,
                });
            int withPw = r.Credentials.Count(c => !string.IsNullOrEmpty(c.Password));
            CredCount.Text = r.Credentials.Count == 0
                ? "No saved logins in this project."
                : P(r.Credentials.Count, "login") + " found" + (withPw < r.Credentials.Count ? ", " + withPw + " with a password" : "");
            CredWarning.Visibility = withPw > 0 ? Visibility.Visible : Visibility.Collapsed;

            DumpText.Text = r.DumpText + (r.CapHit ? "\n\n[Hit the size cap, so this view may be partial. The text files have everything.]" : "");

            // The run is over: bring the passwords to the front.
            Tabs.SelectedItem = PasswordsTab;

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
            _creds.Clear();
            DumpText.Clear();
            CredCount.Text = "";
            OpenFolderButton.IsEnabled = false;
        }

        // Swap the start-here panel for the results with the Log tab in front, so the run
        // shows as it happens; Populate brings Passwords forward when it's done.
        private void ShowLog()
        {
            EmptyState.Visibility = Visibility.Collapsed;
            ResultsGrid.Visibility = Visibility.Visible;
            Tabs.SelectedItem = LogTab;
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

    /// <summary>Credential grid row with a reveal toggle.</summary>
    public sealed class CredRow : INotifyPropertyChanged
    {
        private bool _reveal;
        public string Device { get; set; }
        public string Address { get; set; }
        public string Port { get; set; }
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
