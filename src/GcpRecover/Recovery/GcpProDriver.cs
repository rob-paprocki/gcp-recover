using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace GcpRecover.Recovery
{
    /// <summary>
    /// Produces an unencrypted .gcp from an encrypted .gcpro/.gcplus by driving the
    /// installed GCP. The AES key for the encrypted formats lives in Extron native
    /// code and is only released inside a running GCP process, so decryption has to
    /// happen there. GcpRecover ships none of GCP/EFF; it just:
    ///   1. launches GCP.exe on the encrypted file (GCP opens + decrypts it),
    ///   2. drives Build > Build All > "Build Files Only (DEBUG)" > Build,
    ///   3. reads the unencrypted .gcp GCP dumps to Public Documents.
    /// The "Build Files Only" option only exists when the machine already has the
    /// GCP build-only feature flag enabled (EFF). We don't enable it ourselves.
    /// </summary>
    public sealed class GcpProDriver
    {
        private readonly string _gcpDir;
        private readonly Action<string> _log;
        private bool _acceptedUpgrade;

        public GcpProDriver(string gcpDir, Action<string> log)
        {
            _gcpDir = gcpDir;
            _log = log ?? (_ => { });
        }

        /// <summary>Returns the path to a produced unencrypted .gcp, or throws with a readable reason.</summary>
        public string ProduceGcpFromEncrypted(string encryptedPath)
        {
            string gcpExe = Path.Combine(_gcpDir ?? "", "GCP.exe");
            if (!File.Exists(gcpExe))
                throw new FileNotFoundException(
                    "Can't find GCP.exe at \"" + gcpExe + "\". Point the GCP install folder (under Advanced) at your GCP install.");

            string commonDocs = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
            string project = Path.GetFileNameWithoutExtension(encryptedPath);
            string dumpBase = Path.Combine(commonDocs, "Extron", "GCP", project);
            string windowTag = Path.GetFileName(encryptedPath); // e.g. "vca-deploy-test.gcpro"
            DateTime startUtc = DateTime.UtcNow;
            _acceptedUpgrade = false;

            // Which GCP instances were already running, so we can tell our own from the user's.
            var preexisting = GcpPids();

            _log("Launching GCP on the encrypted project...");
            var psi = new ProcessStartInfo(gcpExe, "\"" + encryptedPath + "\"")
            {
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Minimized,
            };
            Process proc = Process.Start(psi);

            IntPtr hwnd = IntPtr.Zero;
            int winPid = 0;
            WINDOWPLACEMENT savedPlacement = default(WINDOWPLACEMENT);
            bool placementSaved = false;
            try
            {
                AutomationElement main = WaitForProjectWindow(windowTag, proc, TimeSpan.FromSeconds(120));
                if (main == null)
                    throw new TimeoutException("GCP didn't open the project within two minutes.");
                _log("GCP opened the project. Running Build (files only) in the background...");

                // If GCP upgraded an older project, it then pops a modal "Project Updated"
                // notice whose only control is an OK rendered as a bare Pane with no UI
                // Automation pattern, so a real click is the only way to close it. Until it's
                // gone the Build menu stays disabled. Clear it now, while GCP is still
                // on-screen and before we move the window away.
                if (_acceptedUpgrade)
                    DismissProjectUpdated(main, TimeSpan.FromSeconds(20));

                // Shove GCP off-screen so the drive runs out of sight. The window still has a
                // live UI tree out there, which is all UI Automation needs. Remember where it
                // was so we can put it back if GCP was already open before we started.
                hwnd = GetWindowHandle(main, windowTag);
                uint pid; GetWindowThreadProcessId(hwnd, out pid); winPid = (int)pid;
                placementSaved = TryHideOffScreen(hwnd, out savedPlacement);
                if (placementSaved) _log("Moved GCP off-screen (handle " + hwnd.ToInt64() + ").");
                else { _log("Couldn't move GCP off-screen; running it on-screen."); EnsureNotMinimized(main); }

                DoBuildOnly(main);

                // Driving the menus can pull GCP back to the front, so push it off-screen
                // again before the build wait, which is the long part.
                if (placementSaved) HideOffScreen(hwnd);

                string gcp = WaitForDump(dumpBase, startUtc, TimeSpan.FromMinutes(5));
                if (gcp == null)
                    throw new TimeoutException(
                        "The build finished but no .gcp showed up under \"" + dumpBase + "\".");
                _log("GCP produced: " + gcp);
                return gcp;
            }
            finally
            {
                bool userHadItOpen = winPid != 0 && preexisting.Contains(winPid);
                if (userHadItOpen)
                {
                    // GCP was already open before us: put its window back where it was and
                    // leave it running. Don't close the user's own GCP.
                    if (placementSaved) { try { SetWindowPlacement(hwnd, ref savedPlacement); } catch { } }
                }
                else
                {
                    // GCP we launched (or couldn't attribute): close it.
                    try { if (winPid != 0) Process.GetProcessById(winPid).Kill(); } catch { }
                    try { if (proc != null && !proc.HasExited) proc.Kill(); } catch { }
                }
            }
        }

        private static HashSet<int> GcpPids()
        {
            try { return new HashSet<int>(Process.GetProcessesByName("GCP").Select(p => p.Id)); }
            catch { return new HashSet<int>(); }
        }

        // ---- the build-only click path ----------------------------------------------------

        private void DoBuildOnly(AutomationElement main)
        {
            AutomationElement buildMenu = FindFirst(main, ControlType.MenuItem, "Build");
            if (buildMenu == null)
                throw new InvalidOperationException("Couldn't find GCP's Build menu.");
            InvokeWhenEnabled(buildMenu, TimeSpan.FromSeconds(60), "Build menu", expand: true);

            AutomationElement buildAll = WaitForElement(main, ControlType.MenuItem, "Build All", TimeSpan.FromSeconds(15));
            if (buildAll == null)
                throw new InvalidOperationException("Couldn't find Build > Build All.");
            InvokeWhenEnabled(buildAll, TimeSpan.FromSeconds(60), "Build All");

            AutomationElement buildOnly = WaitForElement(main, ControlType.CheckBox, "Build Files Only (DEBUG)", TimeSpan.FromSeconds(25));
            if (buildOnly == null)
                throw new InvalidOperationException(
                    "Couldn't find the \"Build Files Only (DEBUG)\" option in GCP. That option needs the GCP " +
                    "build-only feature flag turned on for this machine; GCPRecover can't turn it on for you.");
            WaitUntilEnabled(buildOnly, TimeSpan.FromSeconds(30));
            SetToggle(buildOnly, true);

            AutomationElement buildBtn = WaitForElement(main, ControlType.Button, "Build", TimeSpan.FromSeconds(10));
            if (buildBtn == null)
                throw new InvalidOperationException("Couldn't find GCP's Build button.");
            // GCP disables Build while it verifies a freshly opened project and while a
            // build is already running. Wait for it to come free; if it never does, a
            // build is most likely already going, so fall through and watch for the .gcp.
            if (InvokeWhenEnabled(buildBtn, TimeSpan.FromSeconds(120), "Build button", okIfNeverEnabled: true))
                _log("Build (files only) started; waiting for the .gcp...");
            else
                _log("GCP's Build button is busy; a build may already be running. Watching for the .gcp...");
        }

        /// <summary>
        /// Waits for an element to be enabled, then invokes it (or expands it, for a menu).
        /// Returns true if it acted; false only when the element never enabled and
        /// <paramref name="okIfNeverEnabled"/> is set (otherwise it throws).
        /// </summary>
        private static bool InvokeWhenEnabled(AutomationElement e, TimeSpan timeout, string label, bool expand = false, bool okIfNeverEnabled = false)
        {
            if (!WaitUntilEnabled(e, timeout))
            {
                if (okIfNeverEnabled) return false;
                throw new InvalidOperationException("GCP's " + label + " stayed disabled too long.");
            }
            if (expand) Expand(e); else Invoke(e);
            return true;
        }

        private static bool WaitUntilEnabled(AutomationElement e, TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < timeout)
            {
                if (IsEnabled(e)) return true;
                Thread.Sleep(300);
            }
            return IsEnabled(e);
        }

        private static bool IsEnabled(AutomationElement e)
        {
            try { return (bool)e.GetCurrentPropertyValue(AutomationElement.IsEnabledProperty); }
            catch { return false; }
        }

        // ---- window + element helpers ------------------------------------------------------

        private AutomationElement WaitForProjectWindow(string windowTag, Process launched, TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            bool upgradeAccepted = false;
            int? ownIntegrity = ProcessIntegrity.OfCurrentProcess();
            while (sw.Elapsed < timeout)
            {
                // A privilege manager can start GCP as administrator even though GcpRecover
                // isn't. Windows then hides GCP's controls from us, so stop early with a
                // reason instead of waiting out the timeout. Check the GCP we launched (once it
                // has had a moment to start) and every GCP window we find.
                if (sw.Elapsed > TimeSpan.FromSeconds(1)) EnsureCanDrive(SafePid(launched), ownIntegrity);
                try
                {
                    AutomationElementCollection windows = AutomationElement.RootElement.FindAll(
                        TreeScope.Children,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
                    foreach (AutomationElement w in windows)
                    {
                        string name = SafeName(w);
                        if (name.IndexOf("Global Configurator", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        EnsureCanDrive(SafeProcessId(w), ownIntegrity);

                        // A project saved from an older GCP opens behind a modal "File Upgrade"
                        // dialog. That dialog is nested under the GCP window (not a desktop-level
                        // window, so a Children scan of the desktop never sees it), and it keeps
                        // the title at "Untitled" until it's answered. Find the "Upgrade File"
                        // button under the GCP window and click it so the open can finish; Cancel
                        // would abort with nothing to recover, and GcpRecover only reads the project.
                        if (!upgradeAccepted)
                        {
                            AutomationElement upgrade = FindFirst(w, ControlType.Button, "Upgrade File");
                            if (upgrade != null && IsEnabled(upgrade))
                            {
                                try
                                {
                                    Invoke(upgrade);
                                    upgradeAccepted = true;
                                    _acceptedUpgrade = true;
                                    _log("Accepted GCP's File Upgrade prompt (project saved from an older GCP version).");
                                }
                                catch { }
                            }
                        }

                        if (name.IndexOf(windowTag, StringComparison.OrdinalIgnoreCase) >= 0)
                            return w;
                    }
                }
                catch (GcpElevatedException) { throw; }
                catch { }
                Thread.Sleep(500);
            }
            return null;
        }

        /// <summary>Throws <see cref="GcpElevatedException"/> if the process runs at a higher integrity level than us.</summary>
        private static void EnsureCanDrive(int pid, int? ownIntegrity)
        {
            if (pid <= 0 || ownIntegrity == null) return;
            int? theirs = ProcessIntegrity.Of(pid);
            if (theirs != null && theirs > ownIntegrity) throw new GcpElevatedException();
        }

        private static int SafePid(Process p)
        {
            try { return p == null || p.HasExited ? 0 : p.Id; } catch { return 0; }
        }

        private static int SafeProcessId(AutomationElement e)
        {
            try { return e.Current.ProcessId; } catch { return 0; }
        }

        /// <summary>
        /// Dismisses GCP's post-upgrade "Project Updated" notice. Its OK is a bare Pane with
        /// no invokable UI Automation pattern, but the notice is a real window, so closing it
        /// through WindowPattern answers it and frees the Build menu, with no mouse involved.
        /// A real click on OK stays as the fallback for when the close doesn't take. No-op if
        /// the notice never appears.
        /// </summary>
        private void DismissProjectUpdated(AutomationElement main, TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            bool triedClose = false;
            while (sw.Elapsed < timeout)
            {
                try
                {
                    AutomationElement dialog = FindProjectUpdated(main);
                    if (dialog == null && triedClose) return; // went away after the close, just late
                    if (dialog != null && !triedClose)
                    {
                        triedClose = true;
                        AutomationElement window = EnclosingWindow(dialog);
                        if (window != null && !Automation.Compare(window, main) && TryCloseWindow(window)
                            && WaitUntilGone(main, TimeSpan.FromSeconds(5)))
                        {
                            _log("Closed GCP's \"Project Updated\" notice from the upgrade.");
                            return;
                        }
                        _log("Closing GCP's \"Project Updated\" notice didn't take; clicking its OK instead.");
                        dialog = FindProjectUpdated(main);
                    }
                    if (dialog != null)
                    {
                        AutomationElement ok = FindFirst(dialog, ControlType.Pane, "OK");
                        if (ok != null)
                        {
                            IntPtr dh = new IntPtr(dialog.Current.NativeWindowHandle);
                            if (dh != IntPtr.Zero) SetForegroundWindow(dh);
                            System.Windows.Point p = ok.GetClickablePoint();
                            ClickScreen((int)p.X, (int)p.Y);
                            _log("Dismissed GCP's \"Project Updated\" notice from the upgrade.");
                            return;
                        }
                    }
                }
                catch { }
                Thread.Sleep(500);
            }
            // Never appeared, or we couldn't place the click; the Build-menu wait still guards us.
        }

        private static AutomationElement FindProjectUpdated(AutomationElement main)
        {
            try
            {
                return main.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, "Project Updated"));
            }
            catch { return null; }
        }

        private static bool WaitUntilGone(AutomationElement main, TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < timeout)
            {
                if (FindProjectUpdated(main) == null) return true;
                Thread.Sleep(250);
            }
            return FindProjectUpdated(main) == null;
        }

        /// <summary>The element itself if it's a window, else its nearest window ancestor.</summary>
        private static AutomationElement EnclosingWindow(AutomationElement e)
        {
            try
            {
                for (AutomationElement cur = e; cur != null; cur = TreeWalker.RawViewWalker.GetParent(cur))
                    if (cur.Current.ControlType == ControlType.Window) return cur;
            }
            catch { }
            return null;
        }

        private static bool TryCloseWindow(AutomationElement window)
        {
            try
            {
                if (window.TryGetCurrentPattern(WindowPattern.Pattern, out object p))
                {
                    ((WindowPattern)p).Close();
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static void ClickScreen(int x, int y)
        {
            SetCursorPos(x, y);
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(40);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        }

        private static AutomationElement WaitForElement(AutomationElement root, ControlType ct, string name, TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < timeout)
            {
                AutomationElement e = FindFirst(root, ct, name);
                if (e != null) return e;
                Thread.Sleep(300);
            }
            return null;
        }

        private static AutomationElement FindFirst(AutomationElement root, ControlType ct, string name)
        {
            try
            {
                return root.FindFirst(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ct),
                    new PropertyCondition(AutomationElement.NameProperty, name)));
            }
            catch { return null; }
        }

        private static void EnsureNotMinimized(AutomationElement window)
        {
            try
            {
                if (window.TryGetCurrentPattern(WindowPattern.Pattern, out object p))
                {
                    var wp = (WindowPattern)p;
                    if (wp.Current.WindowVisualState == WindowVisualState.Minimized)
                        wp.SetWindowVisualState(WindowVisualState.Normal);
                }
            }
            catch { }
        }

        private static void Expand(AutomationElement e)
        {
            if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object p))
            {
                try { ((ExpandCollapsePattern)p).Expand(); return; } catch { }
            }
            Invoke(e);
        }

        private static void Invoke(AutomationElement e)
        {
            if (e.TryGetCurrentPattern(InvokePattern.Pattern, out object p))
            {
                ((InvokePattern)p).Invoke();
                return;
            }
            // Fall back to selecting (some menu items expose SelectionItem instead of Invoke).
            if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object s))
            {
                ((SelectionItemPattern)s).Select();
                return;
            }
            throw new InvalidOperationException("Can't activate UI element \"" + SafeName(e) + "\".");
        }

        private static void SetToggle(AutomationElement e, bool on)
        {
            if (!e.TryGetCurrentPattern(TogglePattern.Pattern, out object p))
                throw new InvalidOperationException("Can't toggle \"" + SafeName(e) + "\".");
            var tp = (TogglePattern)p;
            // Toggle cycles On/Off/Indeterminate; click at most twice to reach the state we want.
            for (int i = 0; i < 2 && (tp.Current.ToggleState == ToggleState.On) != on; i++)
                tp.Toggle();
        }

        private static string SafeName(AutomationElement e)
        {
            try { return e.Current.Name ?? ""; } catch { return ""; }
        }

        // ---- dump watcher ------------------------------------------------------------------

        private string WaitForDump(string dumpBase, DateTime startUtc, TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            string last = null;
            while (sw.Elapsed < timeout)
            {
                string candidate = NewestDump(dumpBase, startUtc);
                if (candidate != null && candidate == last && IsStable(candidate))
                    return candidate;
                last = candidate;
                Thread.Sleep(1000);
            }
            // One final chance if a dump exists even without a stable confirmation.
            return NewestDump(dumpBase, startUtc);
        }

        private static string NewestDump(string dumpBase, DateTime startUtc)
        {
            if (!Directory.Exists(dumpBase)) return null;
            try
            {
                return Directory.EnumerateFiles(dumpBase, "gcproject.gcp", SearchOption.AllDirectories)
                    .Where(f => File.GetLastWriteTimeUtc(f) >= startUtc.AddSeconds(-5))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch { return null; }
        }

        private static bool IsStable(string path)
        {
            try
            {
                long a = new FileInfo(path).Length;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { }
                Thread.Sleep(400);
                long b = new FileInfo(path).Length;
                return a == b && a > 0;
            }
            catch { return false; } // still being written / locked
        }

        // ---- hide GCP off-screen while we drive it -----------------------------------------

        /// <summary>
        /// Gets the top-level window handle. UI Automation's NativeWindowHandle is 0 for some
        /// windows, so fall back to enumerating top-level windows by title.
        /// </summary>
        private static IntPtr GetWindowHandle(AutomationElement window, string titleTag)
        {
            try
            {
                int nwh = window.Current.NativeWindowHandle;
                if (nwh != 0) return new IntPtr(nwh);
            }
            catch { }
            return FindWindowByTitle(titleTag, "Global Configurator");
        }

        private static IntPtr FindWindowByTitle(string a, string b)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, p) =>
            {
                int len = GetWindowTextLength(h);
                if (len <= 0) return true;
                var sb = new StringBuilder(len + 1);
                GetWindowText(h, sb, sb.Capacity);
                string t = sb.ToString();
                if (t.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    t.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found = h;
                    return false; // stop
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>Re-applies the off-screen move (used after menu drives re-show the window).</summary>
        private static void HideOffScreen(IntPtr hwnd) => MoveOffScreen(hwnd);

        /// <summary>
        /// Moves a window off-screen (still realized, so UI Automation keeps working) and
        /// reports its previous placement so the caller can restore it. Returns false when the
        /// handle is unusable, so the caller can fall back to an on-screen drive.
        /// </summary>
        private static bool TryHideOffScreen(IntPtr hwnd, out WINDOWPLACEMENT previous)
        {
            previous = default(WINDOWPLACEMENT);
            if (hwnd == IntPtr.Zero) return false;
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)) };
            if (!GetWindowPlacement(hwnd, ref wp)) return false;
            previous = wp; // keeps the on-screen position and maximized state, for restore
            MoveOffScreen(hwnd);
            return true;
        }

        // SetWindowPlacement clamps the normal rect back onto a monitor, so it can't park a
        // window off-screen. SetWindowPos doesn't clamp. A maximized window won't move, so
        // restore it (without stealing focus) first.
        private static void MoveOffScreen(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            ShowWindow(hwnd, SW_SHOWNOACTIVATE);
            SetWindowPos(hwnd, IntPtr.Zero, OffX, OffY, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }

        private const int SW_SHOWNOACTIVATE = 4;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const int OffX = -32000;
        private const int OffY = -32000;

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);
        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")]
        private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int X, int Y);
        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPLACEMENT
        {
            public int length;
            public int flags;
            public int showCmd;
            public POINT ptMinPosition;
            public POINT ptMaxPosition;
            public RECT rcNormalPosition;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    }
}
