using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AgentNet
{
    // Panel with double buffering for smooth custom painting.
    internal sealed class Card : Panel
    {
        public Card() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); }
    }

    internal static class Actions
    {
        public static readonly string StartupLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "AgentNet.lnk");

        public static bool StartWithWindows { get { return File.Exists(StartupLnk); } }

        public static void SetStartWithWindows(bool on)
        {
            if (!on) { if (File.Exists(StartupLnk)) File.Delete(StartupLnk); return; }
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { StartupLnk });
            Type sct = sc.GetType();
            sct.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { Application.ExecutablePath });
            sct.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(Application.ExecutablePath) });
            sct.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }

        public static bool ProxyUp(string proxy, out int ms)
        {
            ms = 0;
            try
            {
                string[] parts = proxy.Split(':');
                var sw = Stopwatch.StartNew();
                using (var c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(parts[0], int.Parse(parts[1]), null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(2000);
                    if (ok) c.EndConnect(ar);
                    ms = (int)sw.ElapsedMilliseconds;
                    return ok && c.Connected;
                }
            }
            catch (Exception) { return false; }
        }

        // Applications that can be started through the proxy from AgentNet. Exe paths are resolved here, process names come from Settings.
        public static string AppExe(Settings s, string app)
        {
            switch (app)
            {
                case "Antigravity": return s.AntigravityExe;
                case "Claude":
                {
                    // The real binary lives in app-<version>\ (the top-level claude.exe is an updater stub). Use the newest one.
                    string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnthropicClaude");
                    if (Directory.Exists(root))
                    {
                        string newest = null;
                        foreach (string d in Directory.GetDirectories(root, "app-*"))
                        {
                            string candidate = Path.Combine(d, "claude.exe");
                            if (!File.Exists(candidate)) continue;
                            if (newest == null || Directory.GetLastWriteTime(d) > Directory.GetLastWriteTime(Path.GetDirectoryName(newest))) newest = candidate;
                        }
                        if (newest != null) return newest;
                    }
                    return Path.Combine(root, "claude.exe");
                }
                case "Chrome":
                    foreach (string c in new[] { Environment.GetEnvironmentVariable("ProgramFiles") + @"\Google\Chrome\Application\chrome.exe", Environment.GetEnvironmentVariable("ProgramFiles(x86)") + @"\Google\Chrome\Application\chrome.exe" })
                        if (File.Exists(c)) return c;
                    return null;
            }
            return null;
        }

        // Windows time zone that matches the exit country. Countries not listed here skip the time zone check.
        public static readonly Dictionary<string, string> ZoneForCountry = new Dictionary<string, string>
        {
            { "DE", "W. Europe Standard Time" }, { "NL", "W. Europe Standard Time" }, { "SE", "W. Europe Standard Time" },
            { "AT", "W. Europe Standard Time" }, { "CH", "W. Europe Standard Time" }, { "NO", "W. Europe Standard Time" },
            { "DK", "Romance Standard Time" }, { "FI", "FLE Standard Time" }, { "GB", "GMT Standard Time" }
        };

        // TUN adapter name from proxy.json (tunAdapter), default singbox_tun. Same key the guard and doctor read.
        public static string TunName()
        {
            try
            {
                string p = Path.Combine(Settings.Load().ToolsDir, "proxy.json");
                if (File.Exists(p))
                {
                    var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(p));
                    object v;
                    if (d.TryGetValue("tunAdapter", out v) && v != null && v.ToString().Trim().Length > 0) return v.ToString().Trim();
                }
            }
            catch (Exception) { }
            return "singbox_tun";
        }

        public static bool TunnelUp()
        {
            string tun = TunName();
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                if (ni.Name == tun && ni.OperationalStatus == OperationalStatus.Up)
                    return Process.GetProcessesByName("sing-box").Length > 0;
            return false;
        }

        public static string ExitCountry(Snapshot snap)
        {
            if (snap == null) return "";
            foreach (var r in snap.Rows) if (r.Name == "Exit IP and country") return r.Cc ?? "";
            return "";
        }

        // Checks before an app starts: tunnel up, proxy listening, exit country allowed, Windows time zone matching the country.
        // Returns false when the app must not start.
        public static bool LaunchGate(Settings s, Snapshot snap, string app, IWin32Window owner, Theme t)
        {
            if (!TunnelUp())
            {
                Dialogs.ShowError(owner, "Tunnel is down", app + " was not started. The TUN adapter or sing-box is not running, so the app would have no safe route. Start v2rayN with TUN, then try again.", "adapter singbox_tun / process sing-box", t);
                return false;
            }
            int ms;
            if (!ProxyUp(s.Proxy, out ms))
            {
                Dialogs.ShowError(owner, "Proxy is not listening", app + " was not started. Proxy " + s.Proxy + " is not listening. Start v2rayN first.", "proxy " + s.Proxy, t);
                return false;
            }
            string cc = ExitCountry(snap);
            if (string.IsNullOrEmpty(cc))
            {
                Dialogs.ShowError(owner, "Exit country unknown", app + " was not started. AgentNet has not confirmed the exit country yet. Press Refresh on the dashboard, then try again.", "exit country: unknown", t);
                return false;
            }
            if (!s.Countries.Contains(cc))
            {
                Dialogs.ShowError(owner, "Exit country not allowed", app + " was not started. The exit country is " + cc + ", which is not in your allowed list. Connect through a server in an allowed country.", "exit country: " + cc, t);
                return false;
            }
            string want;
            if (ZoneForCountry.TryGetValue(cc, out want) && TimeZoneInfo.Local.Id != want)
            {
                int choice = Dialogs.Choose(owner, "Time zone does not match",
                    "Your Windows time zone is " + TimeZoneInfo.Local.DisplayName + ", but the exit country is " + cc + ". A mismatch can reveal the tunnel. Set the time zone to " + want + " and start " + app + ", or start it without changing the time zone.",
                    "Set time zone", "Start without change", "Cancel", t);
                if (choice == 2) return false;
                if (choice == 1) return true;
                string err = SetTimeZone(want);
                TimeZoneInfo.ClearCachedData();
                if (err != null || TimeZoneInfo.Local.Id != want)
                {
                    Dialogs.ShowError(owner, "Time zone not changed", app + " was not started. Windows did not switch the time zone. Set it yourself in Settings > Time & language > Date & time, then try again.", (err ?? "current: " + TimeZoneInfo.Local.Id) + "\nwanted: " + want, t);
                    return false;
                }
            }
            return true;
        }

        // Returns null on success, otherwise the error text.
        private static string SetTimeZone(string id)
        {
            try
            {
                var psi = new ProcessStartInfo("tzutil.exe", "/s \"" + id + "\"") { UseShellExecute = false, CreateNoWindow = true };
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(15000);
                    return p.ExitCode == 0 ? null : "tzutil exit code " + p.ExitCode;
                }
            }
            catch (Exception ex) { return ex.Message; }
        }

        public static void Launch(Settings s, string app, Snapshot snap, IWin32Window owner, Theme t)
        {
            string exe = AppExe(s, app);
            if (exe == null || !File.Exists(exe))
            {
                Dialogs.ShowError(owner, "Executable not found", app + " was not found. " + (exe == null ? "" : "Expected: " + exe), exe ?? app, t);
                return;
            }
            if (!LaunchGate(s, snap, app, owner, t)) return;
            var procs = new List<string>();
            foreach (var g in s.Apps) if (g.Name == app) procs.AddRange(g.ProcList());
            foreach (string p in procs)
            {
                if (ProcessRunning(p))
                {
                    Dialogs.ShowError(owner, app + " is already running", "Close " + app + " fully first, otherwise the new instance ignores the proxy.", p, t);
                    return;
                }
            }
            string url = "http://" + s.Proxy;
            var psi = new ProcessStartInfo(exe, "--proxy-server=" + url) { UseShellExecute = false };
            foreach (string k in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy" })
                psi.EnvironmentVariables[k] = url;
            psi.EnvironmentVariables["NO_PROXY"] = "localhost,127.0.0.1,::1";
            psi.EnvironmentVariables["no_proxy"] = "localhost,127.0.0.1,::1";
            Process.Start(psi);
        }

        // True when a process whose name matches pattern (plain name or with * wildcards, e.g. language_server*) is running.
        public static bool ProcessRunning(string pattern)
        {
            if (pattern.IndexOf('*') < 0) return Process.GetProcessesByName(pattern).Length > 0;
            var rx = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                try { if (rx.IsMatch(p.ProcessName)) return true; } catch (Exception) { }
            }
            return false;
        }

        // Pause for a number of minutes, or until resumed when minutes is 0. The guard reads this file every second.
        public static void SetPause(int minutes, IWin32Window owner)
        {
            try
            {
                Directory.CreateDirectory(Settings.DataDir);
                string value = minutes > 0 ? "until=" + DateTime.UtcNow.AddMinutes(minutes).ToString("o") : "forever";
                File.WriteAllText(Path.Combine(Settings.DataDir, "paused"), value);
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "Could not pause the guard: " + ex.Message, "AgentNet");
            }
        }

        public static void Resume(IWin32Window owner)
        {
            try
            {
                string p = Path.Combine(Settings.DataDir, "paused");
                if (File.Exists(p)) File.Delete(p);
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "Could not resume the guard: " + ex.Message, "AgentNet");
            }
        }

        // Runs slow work (schtasks, waiting for the guard) off the UI thread. work returns null on success or an error text.
        // done runs on the UI thread with that result.
        public static void RunAsync(Func<string> work, Action<string> done)
        {
            SynchronizationContext ctx = SynchronizationContext.Current;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                try { err = work(); }
                catch (Exception ex) { err = ex.Message; }
                if (ctx != null) ctx.Post(delegate { done(err); }, null);
                else done(err);
            });
        }

        // Ask for the uninstall flow the same way Settings does: Setup.exe runs the uninstall and removes everything.
        public static void Uninstall(IWin32Window owner, Theme t)
        {
            string setup = Path.Combine(InstallDir(), "Setup.exe");
            if (!File.Exists(setup))
            {
                Dialogs.ShowError(owner, "Setup not found", "Setup.exe was not found next to AgentNet.", InstallDir(), t);
                return;
            }
            if (!Dialogs.ConfirmUninstall(owner, t)) return;
            Process.Start(new ProcessStartInfo(setup, "/uninstall") { UseShellExecute = true });
        }

        public static string GuardTaskWork(string verb)
        {
            var psi = new ProcessStartInfo("schtasks.exe", verb + " /TN AgentNetGuard") { UseShellExecute = false, CreateNoWindow = true };
            using (Process p = Process.Start(psi))
            {
                p.WaitForExit(15000);
                if (p.ExitCode != 0)
                    return "Windows refused the request (schtasks exit " + p.ExitCode + "). Run AgentNet as administrator, or use Reinstall in Settings.";
                return null;
            }
        }

        public static bool GuardTask(string verb, IWin32Window owner)
        {
            string err = GuardTaskWork(verb);
            if (err == null) return true;
            Dialogs.ShowError(owner, "Could not change the guard task", err,
                "schtasks " + verb + " /TN AgentNetGuard\nTask AgentNetGuard\nTime " + DateTime.Now.ToString("HH:mm:ss"), Theme.Get(true));
            return false;
        }

        public static bool GuardFresh()
        {
            string p = Path.Combine(Settings.DataDir, "status.json");
            return File.Exists(p) && DateTime.Now - File.GetLastWriteTime(p) < TimeSpan.FromSeconds(90);
        }

        // Stop = ask the running guard to undo its changes (IPv6, DNS, Shecan, firewall rules), wait until it has,
        // then end the task. Ending the task first would leave those changes in place.
        // Background-safe: returns null on success, otherwise the error text. Waits up to 20 s for the guard to restore.
        public static string StopGuardWork()
        {
            if (GuardFresh())
            {
                Commands.Send("restore");
                string dir = Commands.CmdDir;
                DateTime until = DateTime.Now.AddSeconds(20);
                while (DateTime.Now < until && Directory.Exists(dir) && Directory.GetFiles(dir, "*.cmd").Length > 0)
                    System.Threading.Thread.Sleep(300);
                if (Directory.Exists(dir) && Directory.GetFiles(dir, "*.cmd").Length > 0)
                    return "The guard has not processed the restore request, so the network changes may still be active. Check that the guard task is running, then try again.";
            }
            return GuardTaskWork("/End");
        }

        // Background-safe: starting the guard means protection is on, so any pause is dropped first.
        public static string StartGuardWork()
        {
            string p = Path.Combine(Settings.DataDir, "paused");
            try { if (File.Exists(p)) File.Delete(p); } catch { }
            return GuardTaskWork("/Run");
        }

        public static bool StopGuard(IWin32Window owner)
        {
            string err = StopGuardWork();
            if (err == null) return true;
            Dialogs.ShowError(owner, "Guard did not stop cleanly", err, "Time " + DateTime.Now.ToString("HH:mm:ss"), Theme.Get(true));
            return false;
        }

        public static void StartGuard(IWin32Window owner)
        {
            string err = StartGuardWork();
            if (err != null)
                Dialogs.ShowError(owner, "Could not start the guard", err, "Time " + DateTime.Now.ToString("HH:mm:ss"), Theme.Get(true));
        }

        public static bool TaskbarIsDark()
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 1);
            return !(v is int && (int)v == 1);
        }

        public static string InstallDir()
        {
            return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        }

        public static void ApplyDarkTitleBar(Form f, bool dark)
        {
            try
            {
                int val = dark ? 1 : 0;
                DwmSetWindowAttribute(f.Handle, 20, ref val, sizeof(int));
            }
            catch (Exception) { }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    }

    internal sealed class TrayApp : ApplicationContext
    {
        public const string Version = AppVersion.Current;

        private readonly NotifyIcon _ni = new NotifyIcon();
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem _miHeader = new ToolStripMenuItem("AgentNet") { Enabled = false };
        private readonly ToolStripMenuItem _miPause = new ToolStripMenuItem("Pause guard");
        private readonly ToolStripMenuItem _miResume = new ToolStripMenuItem("Resume guard") { Visible = false };
        private readonly ToolStripMenuItem _miGuard = new ToolStripMenuItem("Stop guard task");
        private readonly ToolStripMenuItem _miLaunch = new ToolStripMenuItem("Launch via proxy");
        private readonly ToolStripMenuItem _miDoctor = new ToolStripMenuItem("Run doctor");
        private readonly ToolStripMenuItem _miUninstall = new ToolStripMenuItem("Uninstall AgentNet...");
        private readonly System.Windows.Forms.Timer _soon = new System.Windows.Forms.Timer { Interval = 1500 };
        private string _busyText;                   // shown in the menu header while a pause/start/stop is applied
        private DateTime _busyUntil = DateTime.MinValue;
        private readonly ToolStripMenuItem _miSettings = new ToolStripMenuItem("Settings...");
        private readonly ToolStripMenuItem _miGuardWin = new ToolStripMenuItem("Guard status...");
        private GuardForm _guardWin;
        private readonly ToolStripMenuItem _miLogs = new ToolStripMenuItem("Open logs");
        private readonly ToolStripMenuItem _miAbout = new ToolStripMenuItem("About AgentNet " + Version);
        private readonly ToolStripMenuItem _miExit = new ToolStripMenuItem("Exit");
        private readonly List<ToolStripItem> _unblockItems = new List<ToolStripItem>();
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 60000 };
        private readonly Dictionary<string, Icon> _icons = new Dictionary<string, Icon>();
        private readonly Monitor _monitor;
        private Settings _s;
        private DashboardForm _dash;
        private string _lastIconKey = "";
        private Snapshot _last;

        public TrayApp(bool openDashboard)
        {
            _s = Settings.Load();
            _monitor = new Monitor(() => _s);
            _monitor.Updated += OnSnapshot;

            int px = 16;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) { if (g.DpiX > 96) px = 32; }
            foreach (string state in new[] { "ON", "WARN", "PAUSED", "BLOCKED" })
                foreach (bool dark in new[] { true, false })
                    _icons[state + (dark ? "d" : "l")] = Icon.FromHandle(Painter.TrayIcon(px, state, dark).GetHicon());

            _menu.Items.Add(_miHeader);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_miPause);
            _menu.Items.Add(_miResume);
            _menu.Items.Add(_miGuard);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_miLaunch);
            _menu.Items.Add(_miDoctor);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_miGuardWin);
            _menu.Items.Add(_miSettings);
            _menu.Items.Add(_miLogs);
            _menu.Items.Add(_miAbout);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_miUninstall);
            _menu.Items.Add(_miExit);

            foreach (var choice in new[] { new KeyValuePair<string, int>("For 5 minutes", 5), new KeyValuePair<string, int>("For 15 minutes", 15), new KeyValuePair<string, int>("For 1 hour", 60), new KeyValuePair<string, int>("Until I resume", 0) })
            {
                int minutes = choice.Value;
                var item = new ToolStripMenuItem(choice.Key);
                item.Click += (s, e) => PauseGuard(minutes);
                _miPause.DropDownItems.Add(item);
            }
            _miResume.Click += (s, e) => ResumeGuard();
            _miGuard.Click += (s, e) => ToggleGuardTask();
            _miLaunch.DropDownOpening += (s, e) => RebuildLaunchItems();
            _miDoctor.Click += (s, e) => { ShowDashboard(); _monitor.RefreshNow(); };
            _miUninstall.Click += (s, e) => Actions.Uninstall(null, Theme.Get(!(_s.Theme == "light")));
            _soon.Tick += (s, e) => { _soon.Stop(); _monitor.RefreshNow(true); };
            _miSettings.Click += (s, e) => ShowSettings();
            _miGuardWin.Click += (s, e) => OpenGuard();
            _miLogs.Click += (s, e) => { Directory.CreateDirectory(Settings.DataDir); Process.Start("explorer.exe", Settings.DataDir); };
            _miAbout.Click += (s, e) => MessageBox.Show("AgentNet " + Version + "\nGuard and launcher for protected apps over the v2rayN TUN tunnel.", "AgentNet");
            _miExit.Click += (s, e) => ExitThread();

            _ni.Icon = _icons["ONd"];
            _ni.Text = "AgentNet";
            _ni.ContextMenuStrip = _menu;
            _ni.Visible = true;
            _ni.DoubleClick += (s, e) => ShowDashboard();

            _timer.Tick += (s, e) => _monitor.RefreshNow();
            _timer.Start();
            _monitor.RefreshNow();

            if (openDashboard) ShowDashboard();
        }

        public void ShowDashboard()
        {
            if (_dash == null || _dash.IsDisposed)
            {
                _dash = new DashboardForm(this, _monitor, _s);
                _dash.FormClosed += (s, e) => _dash = null;
                _dash.Show();
            }
            else
            {
                if (_dash.WindowState == FormWindowState.Minimized) _dash.WindowState = FormWindowState.Normal;
                _dash.Activate();
            }
        }

        public void OpenSettings() { ShowSettings(); }

        private void OpenGuard()
        {
            if (_guardWin == null || _guardWin.IsDisposed)
            {
                string exit = "";
                if (_last != null) foreach (var r in _last.Rows) if (r.Cc != null && r.Name.StartsWith("Exit IP")) exit = r.Cc;
                _guardWin = new GuardForm(_s, exit, ns => { _s = ns; _monitor.RefreshNow(); });
                _guardWin.Show();
            }
            else _guardWin.Activate();
        }

        private void ShowSettings()
        {
            using (var f = new SettingsForm(_s))
            {
                if (f.ShowDialog() == DialogResult.OK)
                {
                    _s = f.Result;
                    try
                    {
                        _s.Save();
                        Actions.SetStartWithWindows(f.StartWithWindowsChoice);
                    }
                    catch (Exception ex)
                    {
                        Dialogs.ShowError(null, "Could not save settings", "Settings were not saved.", ex.ToString(), Theme.Get(true));
                    }
                    if (_dash != null && !_dash.IsDisposed) _dash.ApplySettings(_s);
                    _monitor.RefreshNow();
                }
            }
        }

        private void OnSnapshot(Snapshot snap)
        {
            _last = snap;
            string state = snap.State == "ATTENTION" ? "WARN" : snap.State;
            string key = state + (Actions.TaskbarIsDark() ? "d" : "l");
            if (key != _lastIconKey && _icons.ContainsKey(key))
            {
                _ni.Icon = _icons[key];
                _lastIconKey = key;
            }

            string tip = "AgentNet " + snap.State + " | " + snap.Meta;
            _ni.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;

            if (_busyText != null && DateTime.Now > _busyUntil) _busyText = null;
            UpdateHeader(snap);
            bool paused = snap.State == "PAUSED";
            _miPause.Visible = !paused;
            _miResume.Visible = paused;
            _miGuard.Text = Actions.GuardFresh() ? "Stop guard task" : "Start guard task";

            foreach (var it in _unblockItems) _menu.Items.Remove(it);
            _unblockItems.Clear();
            int at = _menu.Items.IndexOf(_miPause);
            foreach (string name in snap.Killed)
            {
                string app = name;
                var item = new ToolStripMenuItem("Unblock " + app + "...") { ForeColor = Color.Firebrick };
                item.Click += (s, e) =>
                {
                    if (Dialogs.ConfirmUnblock(null, app, snap.Evidence, Theme.Get(!(_s.Theme == "light"))))
                    {
                        Commands.Send("unblock:" + app);
                        _monitor.RefreshNow();
                    }
                };
                _menu.Items.Insert(at++, item);
                _unblockItems.Add(item);
            }
            if (snap.Killed.Count > 0)
            {
                var sep = new ToolStripSeparator();
                _menu.Items.Insert(at, sep);
                _unblockItems.Add(sep);
            }
        }

        public Snapshot Last { get { return _last; } }

        private void UpdateHeader(Snapshot snap)
        {
            if (_busyText != null) { _miHeader.Text = "AgentNet · " + _busyText; return; }
            _miHeader.Text = snap == null ? "AgentNet" : "AgentNet · " + snap.State + " — " + snap.Meta;
        }

        // Shows the change at once and asks the guard for a quick status read (it applies commands within a second).
        private void ShowBusy(string text)
        {
            _busyText = text;
            _busyUntil = DateTime.Now.AddSeconds(5);
            UpdateHeader(_last);
            _soon.Stop(); _soon.Start();
            _monitor.RefreshNow(true);
        }

        private void PauseGuard(int minutes)
        {
            Actions.SetPause(minutes, null);
            ShowBusy(minutes > 0 ? "Pausing..." : "Pausing until resumed...");
        }

        private void ResumeGuard()
        {
            Actions.Resume(null);
            ShowBusy("Resuming...");
        }

        private void ToggleGuardTask()
        {
            bool fresh = Actions.GuardFresh();
            _miGuard.Enabled = false;
            ShowBusy(fresh ? "Stopping guard..." : "Starting guard...");
            Theme t = Theme.Get(!(_s.Theme == "light"));
            Actions.RunAsync(() => fresh ? Actions.StopGuardWork() : Actions.StartGuardWork(), err =>
            {
                _miGuard.Enabled = true;
                _busyText = null;
                if (err != null) Dialogs.ShowError(null, fresh ? "Guard did not stop cleanly" : "Could not start the guard", err, "Time " + DateTime.Now.ToString("HH:mm:ss"), t);
                _monitor.RefreshNow();
            });
        }

        private void RebuildLaunchItems()
        {
            _miLaunch.DropDownItems.Clear();
            bool any = false;
            foreach (string app in new[] { "Antigravity", "Claude", "Chrome" })
            {
                string exe = Actions.AppExe(_s, app);
                if (exe == null || !File.Exists(exe)) continue;
                string name = app;
                var item = new ToolStripMenuItem(name);
                item.Click += (s, e) => Actions.Launch(_s, name, _last, null, Theme.Get(!(_s.Theme == "light")));
                _miLaunch.DropDownItems.Add(item);
                any = true;
            }
            if (!any) _miLaunch.DropDownItems.Add(new ToolStripMenuItem("No launchable app found") { Enabled = false });
        }

        protected override void ExitThreadCore()
        {
            _soon.Stop();
            _timer.Stop();
            _ni.Visible = false;
            _ni.Dispose();
            base.ExitThreadCore();
        }
    }

    internal sealed class DashboardForm : Form
    {
        private readonly Monitor _monitor;
        private readonly TrayApp _app;
        private Settings _s;
        private Theme _t;
        private Snapshot _snap;
        private readonly List<KeyValuePair<Rectangle, Row>> _actions = new List<KeyValuePair<Rectangle, Row>>();
        private Rectangle _unblockRect, _evidenceRect;

        private readonly Card _banner = new Card();
        private readonly Card _hero = new Card();
        private readonly Card _checks = new Card();
        private readonly Card _doctor = new Card();
        private readonly Card _status = new Card();
        private readonly Button _refresh = new Button { Text = "Refresh", Height = 32 };
        private readonly Button _run = new Button { Text = "Run doctor", Height = 32 };
        private readonly Button _launch = new Button { Text = "Launch Antigravity", Height = 32 };
        private readonly Button _pause = new Button { Text = "Pause guard", Height = 32 };
        private readonly Button _uninstall = new Button { Text = "Uninstall...", Height = 28 };
        private readonly ContextMenuStrip _pauseMenu = new ContextMenuStrip();
        private string _busyText;                  // label on the pause button while a change is applied
        private DateTime _busyUntil = DateTime.MinValue;
        private readonly Button _copy = new Button { Text = "Copy", Height = 26 };
        private readonly RichTextBox _out = new RichTextBox { ReadOnly = true, BorderStyle = BorderStyle.None, WordWrap = true, ScrollBars = RichTextBoxScrollBars.Vertical };
        private readonly System.Windows.Forms.Timer _tick = new System.Windows.Forms.Timer { Interval = 60000 };
        private readonly System.Windows.Forms.Timer _after = new System.Windows.Forms.Timer { Interval = 2000 };

        public DashboardForm(TrayApp app, Monitor monitor, Settings s)
        {
            _app = app;
            _monitor = monitor;
            _s = s;
            Text = "AgentNet";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(640, 560);
            ClientSize = new Size(1100, 720);
            Font = new Font("Segoe UI", 9.5f);
            Controls.AddRange(new Control[] { _banner, _hero, _checks, _doctor, _status, _refresh, _run, _launch, _pause });
            _doctor.Controls.Add(_copy);
            _doctor.Controls.Add(_out);
            _status.Controls.Add(_uninstall);
            foreach (var choice in new[] { new KeyValuePair<string, int>("For 5 minutes", 5), new KeyValuePair<string, int>("For 15 minutes", 15), new KeyValuePair<string, int>("For 1 hour", 60), new KeyValuePair<string, int>("Until I resume", 0) })
            {
                int minutes = choice.Value;
                var item = new ToolStripMenuItem(choice.Key);
                item.Click += (sender, e) => { Actions.SetPause(minutes, this); ShowBusy(minutes > 0 ? "Pausing..." : "Pausing until resumed..."); };
                _pauseMenu.Items.Add(item);
            }
            _uninstall.Click += (sender, e) => Actions.Uninstall(this, _t);

            _banner.Paint += (sender, e) => PaintBanner(e.Graphics);
            _banner.MouseClick += (sender, e) => OnBannerClick(e.Location);
            _hero.Paint += (sender, e) => PaintHero(e.Graphics);
            _checks.Paint += (sender, e) => PaintChecks(e.Graphics);
            _checks.MouseClick += (sender, e) => OnChecksClick(e.Location);
            _doctor.Paint += (sender, e) => PaintDoctorHeader(e.Graphics);
            _status.Paint += (sender, e) => PaintStatus(e.Graphics);

            _refresh.Click += (sender, e) => _monitor.RefreshNow();
            _run.Click += (sender, e) => _monitor.RefreshNow();
            _launch.Click += (sender, e) => Actions.Launch(_s, "Antigravity", _snap, this, _t);
            _pause.Click += (sender, e) => OnPauseClick();
            _copy.Click += (sender, e) => { if (_out.TextLength > 0) Clipboard.SetText(_out.Text); };
            _tick.Tick += (sender, e) => _monitor.RefreshNow();
            _after.Tick += (sender, e) => { _after.Stop(); _monitor.RefreshNow(); };

            _monitor.Updated += OnSnapshot;
            FormClosed += (sender, e) => { _monitor.Updated -= OnSnapshot; _tick.Stop(); _after.Stop(); };
            Resize += (sender, e) => Relayout();
            HandleCreated += (sender, e) => Actions.ApplyDarkTitleBar(this, _t.Dark);
            Shown += (sender, e) => { _tick.Start(); if (_monitor.Last == null) _monitor.RefreshNow(); };

            ApplySettings(s);
            Relayout();
            if (_monitor.Last != null) OnSnapshot(_monitor.Last);
        }

        public void ApplySettings(Settings s)
        {
            _s = s;
            _t = Theme.Get(s.Theme != "light");
            BackColor = _t.Bg;
            ForeColor = _t.Text;
            Actions.ApplyDarkTitleBar(this, _t.Dark);
            StyleButton(_refresh, false); StyleButton(_run, false); StyleButton(_launch, false); StyleButton(_pause, false);
            StyleButton(_copy, false);
            StyleButton(_uninstall, false); _uninstall.ForeColor = _t.Bad; _uninstall.FlatAppearance.BorderColor = _t.Bad;
            _out.BackColor = _t.CodeBg; _out.ForeColor = _t.Text; _out.Font = new Font("Consolas", 9f);
            Invalidate(true);
            if (_snap != null) OnSnapshot(_snap);
        }

        private void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            b.UseVisualStyleBackColor = false;
            if (primary) { b.BackColor = _t.Accent; b.ForeColor = _t.OnAccent; b.FlatAppearance.BorderColor = _t.Accent; }
            else { b.BackColor = _t.Surface3; b.ForeColor = _t.Text; b.FlatAppearance.BorderColor = _t.Border; }
            b.Cursor = Cursors.Hand;
        }

        private bool HasBanner { get { return _snap != null && _snap.Killed.Count > 0 && _snap.State != "PAUSED"; } }

        private void Relayout()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            const int pad = 24, statusH = 46;
            int y = 20;
            _banner.Visible = HasBanner;
            if (HasBanner) { _banner.SetBounds(pad, y, w - 2 * pad, 64); y += 76; }
            _hero.SetBounds(pad, y, w - 2 * pad, 92);
            int by = y + 108;
            _refresh.SetBounds(pad, by, 100, 32);
            _run.SetBounds(pad + 108, by, 130, 32);
            _launch.SetBounds(pad + 246, by, 180, 32);
            _pause.SetBounds(w - pad - 150, by, 150, 32);
            int top = by + 48;
            int bodyH = h - statusH - 20 - top;
            if (w >= 900)
            {
                int cw = (int)((w - 2 * pad - 16) * 1.15 / 2.15);
                _checks.SetBounds(pad, top, cw, bodyH);
                _doctor.SetBounds(pad + cw + 16, top, w - 2 * pad - cw - 16, bodyH);
            }
            else
            {
                int half = (bodyH - 16) / 2;
                _checks.SetBounds(pad, top, w - 2 * pad, half);
                _doctor.SetBounds(pad, top + half + 16, w - 2 * pad, half);
            }
            _copy.SetBounds(_doctor.Width - 16 - 70, 9, 70, 26);
            _out.SetBounds(12, 44, Math.Max(0, _doctor.Width - 24), Math.Max(0, _doctor.Height - 56));
            _status.SetBounds(0, h - statusH, w, statusH);
            _uninstall.SetBounds(w - 16 - 124, 9, 124, 28);
            Invalidate(true);
        }

        private void OnSnapshot(Snapshot snap)
        {
            _snap = snap;
            bool attention = snap.State == "ATTENTION";
            bool paused = snap.State == "PAUSED";
            bool blocked = snap.State == "BLOCKED";
            StyleButton(_run, attention || blocked);
            StyleButton(_launch, !attention && !paused && !blocked);
            StyleButton(_pause, paused);
            bool stopped = snap.State == "STOPPED";
            if (_busyText != null && DateTime.Now > _busyUntil) _busyText = null;
            _pause.Text = _busyText ?? (stopped ? "Start guard" : (paused ? "Resume guard" : "Pause guard"));
            _pause.Enabled = _busyText == null;
            Relayout();

            _out.Clear();
            Append("$ agentnet doctor\n", _t.Muted);
            int pass = 0, warn = 0, fail = 0;
            foreach (var d in snap.Doctor)
            {
                string lvl = d[0];
                Color c = lvl == "OK" ? _t.Ok : lvl == "WARN" ? _t.Warn : lvl == "FAIL" ? _t.Bad : _t.Muted;
                if (lvl == "OK") pass++; else if (lvl == "WARN") warn++; else if (lvl == "FAIL") fail++;
                Append("[" + lvl.PadRight(4) + "] ", c);
                Append(d[1].PadRight(26) + " " + d[2] + "\n", _t.Text);
            }
            if (snap.Error != null) Append(snap.Error + "\n", _t.Bad);
            if (snap.Doctor.Count > 0)
                Append("\nResult: " + pass + " passed · " + warn + " warnings · " + fail + " failed\n", fail > 0 ? _t.Bad : warn > 0 ? _t.Warn : _t.Ok);
            if (snap.Killed.Count > 0 && !string.IsNullOrEmpty(snap.Evidence))
                Append("\nEvidence: " + snap.Evidence + "\n", _t.Bad);
            _out.SelectionStart = 0;
            _out.ScrollToCaret();
            Invalidate(true);
        }

        // Pause opens the duration menu; Resume and Start act at once. Slow work runs off the UI thread.
        private void OnPauseClick()
        {
            if (_snap != null && _snap.State == "STOPPED")
            {
                ShowBusy("Starting guard...");
                Actions.RunAsync(Actions.StartGuardWork, err =>
                {
                    _busyText = null;
                    if (err != null) Dialogs.ShowError(this, "Could not start the guard", err, "Time " + DateTime.Now.ToString("HH:mm:ss"), _t);
                    _monitor.RefreshNow();
                });
                return;
            }
            if (_snap != null && _snap.State == "PAUSED")
            {
                Actions.Resume(this);
                ShowBusy("Resuming...");
                return;
            }
            _pauseMenu.Show(_pause, new Point(0, _pause.Height));
        }

        // Immediate feedback: the label changes now, a fast status read follows, and a full check runs shortly after.
        private void ShowBusy(string text)
        {
            _busyText = text;
            _busyUntil = DateTime.Now.AddSeconds(5);
            _pause.Text = text;
            _pause.Enabled = false;
            Invalidate(true);
            _after.Stop(); _after.Start();
            _monitor.RefreshNow(true);
        }

        private void OnBannerClick(Point p)
        {
            if (_snap == null || _snap.Killed.Count == 0) return;
            string app = _snap.Killed[0];
            if (_unblockRect.Contains(p))
            {
                if (Dialogs.ConfirmUnblock(this, app, _snap.Evidence, _t)) { Commands.Send("unblock:" + app); _after.Stop(); _after.Start(); }
            }
            else if (_evidenceRect.Contains(p))
            {
                Dialogs.ShowError(this, "Evidence", "Why " + app + " was blocked", string.IsNullOrEmpty(_snap.Evidence) ? "No evidence recorded." : _snap.Evidence, _t);
            }
        }

        private void OnChecksClick(Point p)
        {
            foreach (var kv in _actions)
            {
                if (!kv.Key.Contains(p)) continue;
                Row row = kv.Value;
                if (row.Fix == "open-countries") { _app.OpenSettings(); return; }
                if (row.Fix != null)
                {
                    if (row.Fix.StartsWith("unblock:"))
                    {
                        string app = row.Fix.Substring(8);
                        if (!Dialogs.ConfirmUnblock(this, app, _snap == null ? "" : _snap.Evidence, _t)) return;
                    }
                    Commands.Send(row.Fix);
                    _after.Stop(); _after.Start();
                    Append("[SENT ] " + row.FixLabel + " (" + row.Fix + ") - the guard applies it within a few seconds\n", _t.Accent);
                    return;
                }
                if (row.Guide != null)
                {
                    Dialogs.ShowError(this, row.Name, "Follow these steps", row.Guide, _t);
                    return;
                }
            }
        }

        private void Append(string text, Color c)
        {
            _out.SelectionStart = _out.TextLength;
            _out.SelectionLength = 0;
            _out.SelectionColor = c;
            _out.AppendText(text);
        }

        private Color StateColor(string state)
        {
            if (state == "PAUSED" || state == "STOPPED") return _t.Pause;
            if (state == "BLOCKED") return _t.Bad;
            if (state == "ATTENTION") return _t.Warn;
            return _t.Ok;
        }

        private Color StateBg(string state)
        {
            if (state == "PAUSED" || state == "STOPPED") return _t.PauseBg;
            if (state == "BLOCKED") return _t.BadBg;
            if (state == "ATTENTION") return _t.WarnBg;
            return _t.OkBg;
        }

        private void PaintBanner(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, _banner.Width - 1, _banner.Height - 1);
            using (var br = new SolidBrush(_t.BadBg)) g.FillRectangle(br, r);
            using (var pen = new Pen(_t.Bad)) g.DrawRectangle(pen, r);
            string app = _snap != null && _snap.Killed.Count > 0 ? _snap.Killed[0] : "App";
            Painter.DrawGlyph(g, new Rectangle(16, 16, 32, 32), "cross", _t.OnAccent, _t.Bad);
            using (var f = new Font("Segoe UI Semibold", 10.5f))
            using (var br = new SolidBrush(_t.Text))
                g.DrawString(app + " was blocked", f, br, 60, 10);
            using (var f = new Font("Segoe UI", 9f))
            using (var br = new SolidBrush(_t.Muted))
                g.DrawString("It opened a connection outside the tunnel. Other apps keep running.", f, br, new RectangleF(60, 32, _banner.Width - 260, 22), TrimFmt());
            // buttons on the right
            using (var f = new Font("Segoe UI Semibold", 9f))
            {
                string unb = "Unblock " + app;
                SizeF us = g.MeasureString(unb, f);
                int uw = (int)us.Width + 24;
                int ux = _banner.Width - 16 - uw;
                _unblockRect = new Rectangle(ux, 17, uw, 30);
                using (var br = new SolidBrush(_t.Bad)) g.FillRectangle(br, _unblockRect);
                using (var br = new SolidBrush(_t.OnAccent)) g.DrawString(unb, f, br, ux + 12, 23);
                string ev = "Show evidence";
                SizeF es = g.MeasureString(ev, f);
                int ew = (int)es.Width + 16;
                _evidenceRect = new Rectangle(ux - 12 - ew, 17, ew, 30);
                using (var br = new SolidBrush(_t.Accent)) g.DrawString(ev, f, br, _evidenceRect.X + 8, 23);
            }
        }

        private static StringFormat TrimFmt() { return new StringFormat { Trimming = StringTrimming.EllipsisWord }; }

        private void PaintHero(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            string state = _snap == null ? "ON" : _snap.State;
            var r = new Rectangle(0, 0, _hero.Width - 1, _hero.Height - 1);
            using (var br = new SolidBrush(StateBg(state))) g.FillRectangle(br, r);
            using (var pen = new Pen(StateColor(state))) g.DrawRectangle(pen, r);

            string glyph = state == "PAUSED" ? "pause" : state == "BLOCKED" ? "cross" : state == "ATTENTION" ? "alert" : "check";
            Painter.DrawGlyph(g, new Rectangle(24, (_hero.Height - 52) / 2, 52, 52), glyph, _t.OnAccent, StateColor(state));

            using (var f = new Font("Segoe UI Semibold", 20f))
            using (var br = new SolidBrush(StateColor(state)))
                g.DrawString(state, f, br, 96, 18);
            using (var f = new Font("Segoe UI", 10f))
            using (var br = new SolidBrush(_t.Text))
                g.DrawString(_snap == null ? "Checking..." : _snap.Summary, f, br, new RectangleF(96, 52, _hero.Width - 360, 36), TrimFmt());
            if (_snap != null)
            {
                using (var f = new Font("Segoe UI Semibold", 10f))
                using (var br = new SolidBrush(_t.Text))
                {
                    SizeF sz = g.MeasureString(_snap.Meta, f);
                    g.DrawString(_snap.Meta, f, br, _hero.Width - 24 - sz.Width, 22);
                }
                using (var f = new Font("Segoe UI", 9f))
                using (var br = new SolidBrush(_t.Muted))
                {
                    string chk = _busyText ?? ("Checked " + _snap.At.ToString("HH:mm:ss"));
                    SizeF sz = g.MeasureString(chk, f);
                    g.DrawString(chk, f, br, _hero.Width - 24 - sz.Width, 44);
                }
            }
        }

        private void PaintChecks(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            _actions.Clear();
            var r = new Rectangle(0, 0, _checks.Width - 1, _checks.Height - 1);
            using (var br = new SolidBrush(_t.Surface)) g.FillRectangle(br, r);
            using (var pen = new Pen(_t.Border)) g.DrawRectangle(pen, r);
            using (var f = new Font("Segoe UI Semibold", 11f))
            using (var br = new SolidBrush(_t.Text))
                g.DrawString("Checks", f, br, 16, 12);
            if (_snap == null) return;
            using (var f = new Font("Segoe UI", 9f))
            using (var br = new SolidBrush(_t.Muted))
            {
                SizeF sz = g.MeasureString(_snap.Meta, f);
                g.DrawString(_snap.Meta, f, br, _checks.Width - 16 - sz.Width, 14);
            }
            int y = 44;
            var subFmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            foreach (var row in _snap.Rows)
            {
                Color c, bg; string glyph;
                switch (row.L)
                {
                    case Level.Ok: c = _t.Ok; bg = _t.OkBg; glyph = "check"; break;
                    case Level.Warn: c = _t.Warn; bg = _t.WarnBg; glyph = "alert"; break;
                    case Level.Bad: c = _t.Bad; bg = _t.BadBg; glyph = "cross"; break;
                    case Level.Pause: c = _t.Pause; bg = _t.PauseBg; glyph = "pause"; break;
                    default: c = _t.Muted; bg = _t.Surface3; glyph = "dot"; break;
                }
                Painter.DrawGlyph(g, new Rectangle(16, y + 12, 24, 24), glyph, c, bg);
                int textRight = _checks.Width - 210;
                using (var f = new Font("Segoe UI Semibold", 10f))
                using (var br = new SolidBrush(_t.Text))
                    g.DrawString(row.Name, f, br, new RectangleF(52, y + 5, textRight - 52, 20), subFmt);
                string sub = row.Sub ?? "";
                if (row.Hint != null && row.L != Level.Ok && row.L != Level.Info) sub = sub + "  ·  " + row.Hint;
                using (var f = new Font("Segoe UI", 8.5f))
                using (var br = new SolidBrush(row.Hint != null && row.L != Level.Ok ? c : _t.Muted))
                    g.DrawString(sub, f, br, new RectangleF(52, y + 24, textRight - 52, 18), subFmt);

                int rightX = _checks.Width - 16;
                using (var f = new Font("Segoe UI Semibold", 10f))
                using (var br = new SolidBrush(c))
                {
                    SizeF sz = g.MeasureString(row.Val ?? "", f);
                    g.DrawString(row.Val ?? "", f, br, rightX - sz.Width, y + 6);
                    if (!string.IsNullOrEmpty(row.Cc)) PaintCc(g, row, rightX - sz.Width - 8, y + 6);
                }
                string actionLabel = row.Fix != null ? row.FixLabel : row.Guide != null ? "Open guide" : null;
                if (actionLabel != null)
                {
                    using (var pf = new Font("Segoe UI Semibold", 8.5f))
                    {
                        SizeF ls = g.MeasureString(actionLabel, pf);
                        int pw = (int)ls.Width + 16;
                        var pill = new Rectangle(rightX - pw, y + 24, pw, 20);
                        if (row.Fix != null)
                        {
                            using (var pb = new SolidBrush(_t.Accent)) g.FillRectangle(pb, pill);
                            using (var tb = new SolidBrush(_t.OnAccent)) g.DrawString(actionLabel, pf, tb, pill.X + 8, pill.Y + 2);
                        }
                        else
                        {
                            using (var tb = new SolidBrush(_t.Accent)) g.DrawString(actionLabel, pf, tb, pill.X + 8, pill.Y + 2);
                        }
                        _actions.Add(new KeyValuePair<Rectangle, Row>(pill, row));
                    }
                }
                y += 48;
                using (var pen = new Pen(_t.Border)) g.DrawLine(pen, 16, y - 1, _checks.Width - 16, y - 1);
            }
            subFmt.Dispose();
        }

        private void PaintCc(Graphics g, Row row, float rightEdge, int y)
        {
            using (var f = new Font("Segoe UI Semibold", 8.5f))
            {
                SizeF s = g.MeasureString(row.Cc, f);
                int w = (int)s.Width + 34;
                var rc = new Rectangle((int)rightEdge - w, y - 2, w, 20);
                Color fill = row.CcBad ? _t.WarnBg : _t.Surface3;
                Color txt = row.CcBad ? _t.Warn : _t.Muted;
                using (var br = new SolidBrush(fill)) g.FillRectangle(br, rc);
                using (var pen = new Pen(row.CcBad ? _t.Warn : _t.Border)) g.DrawRectangle(pen, rc);
                Painter.DrawFlag(g, new Rectangle(rc.X + 6, rc.Y + 4, 16, 11), row.Cc);
                using (var br = new SolidBrush(txt)) g.DrawString(row.Cc, f, br, rc.X + 26, rc.Y + 2);
            }
        }

        private void PaintDoctorHeader(Graphics g)
        {
            var r = new Rectangle(0, 0, _doctor.Width - 1, _doctor.Height - 1);
            using (var br = new SolidBrush(_t.Surface)) g.FillRectangle(br, r);
            using (var pen = new Pen(_t.Border)) g.DrawRectangle(pen, r);
            using (var f = new Font("Segoe UI Semibold", 11f))
            using (var br = new SolidBrush(_t.Text))
                g.DrawString("Doctor output", f, br, 16, 12);
        }

        private void PaintStatus(Graphics g)
        {
            using (var br = new SolidBrush(_t.Surface2)) g.FillRectangle(br, 0, 0, _status.Width, _status.Height);
            using (var pen = new Pen(_t.Border)) g.DrawLine(pen, 0, 0, _status.Width, 0);
            using (var f = new Font("Segoe UI", 9f))
            using (var br = new SolidBrush(_t.Muted))
            {
                g.DrawString("AgentNet " + TrayApp.Version, f, br, 16, 6);
                string names = "";
                foreach (var a in _s.Apps) if (a.Enabled) names += (names.Length > 0 ? ", " : "") + a.Name;
                string state = _snap == null ? "" : _snap.State;
                string mode;
                if (state == "STOPPED") mode = "GUARD STOPPED: nothing is enforced";
                else if (state == "PAUSED") mode = "GUARD PAUSED: protection released";
                else mode = "Protecting: " + (names.Length > 0 ? names : "nothing");
                g.DrawString(mode, f, br, 150, 6);
                if (_snap != null && _snap.Network.Length > 0)
                    using (var nf = new Font("Consolas", 8.5f))
                        g.DrawString(_snap.Network, nf, br, 16, 24);
                if (_snap != null) g.DrawString("Last refresh " + _snap.At.ToString("HH:mm:ss"), f, br, 430, 6);
                using (var mf = new Font("Consolas", 9f))
                {
                    string px = "Proxy " + _s.Proxy;
                    SizeF sz = g.MeasureString(px, mf);
                    g.DrawString(px, mf, br, _status.Width - 16 - 124 - 12 - sz.Width, 6);
                }
            }
        }
    }

    // Removable chip for countries and exceptions.
    internal sealed class Chip : Control
    {
        public Theme T;
        public Action Remove;
        public bool Flag;
        private const int XW = 18;

        public Chip(string text)
        {
            Text = text;
            Height = 26;
            Font = new Font("Consolas", 9.5f, FontStyle.Bold);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        }

        protected override Size DefaultSize { get { return new Size(80, 26); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            Theme t = T ?? Theme.Get(true);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var br = new SolidBrush(t.Surface2)) g.FillPath(br, ToggleSwitch.RoundedRectPath(r, 13));
            using (var pen = new Pen(t.Border)) g.DrawPath(pen, ToggleSwitch.RoundedRectPath(r, 13));
            if (Flag) Painter.DrawFlag(g, new Rectangle(8, 7, 18, 12), Text);
            using (var br = new SolidBrush(t.Text)) g.DrawString(Text, Font, br, Flag ? 32 : 10, 5);
            using (var pen = new Pen(t.Muted, 1.6f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
            {
                int cx = Width - XW / 2 - 6, cy = Height / 2;
                g.DrawLine(pen, cx - 4, cy - 4, cx + 4, cy + 4);
                g.DrawLine(pen, cx + 4, cy - 4, cx - 4, cy + 4);
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.X >= Width - XW - 4 && Remove != null) Remove();
            base.OnMouseClick(e);
        }

        public static int WidthFor(string text)
        {
            using (var b = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(b))
            using (var f = new Font("Consolas", 9.5f, FontStyle.Bold))
                return (int)g.MeasureString(text, f).Width + 10 + 22 + 10;
        }
    }

    internal sealed class SettingsForm : Form
    {
        public Settings Result;
        public bool StartWithWindowsChoice;
        private readonly Theme _t;
        private readonly Panel _body = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
        private readonly Panel _footer = new Panel { Dock = DockStyle.Bottom, Height = 56 };
        private readonly TextBox _proxy = new TextBox();
        private readonly Label _testResult = new Label { AutoSize = true };
        private readonly TextBox _tools = new TextBox();
        private readonly StyledCheck _dummy = new StyledCheck();
        private readonly ToggleSwitch _ipv6 = new ToggleSwitch();
        private readonly ToggleSwitch _shecan = new ToggleSwitch();
        private readonly ToggleSwitch _killSwitch = new ToggleSwitch();
        private readonly ToggleSwitch _autoDns = new ToggleSwitch();
        private readonly ToggleSwitch _startup = new ToggleSwitch();
        private readonly ComboBox _log = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly List<AppGroup> _groups = new List<AppGroup>();
        private readonly List<ToggleSwitch> _groupToggles = new List<ToggleSwitch>();
        private readonly List<string> _countries = new List<string>();
        private readonly List<string> _direct = new List<string>();
        private readonly FlowLayoutPanel _countryFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        private readonly FlowLayoutPanel _directFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        private readonly TextBox _newCountry = new TextBox();
        private readonly TextBox _newDirect = new TextBox();
        private readonly Panel _appsPanel = new Panel { AutoSize = true };
        private readonly TextBox _newName = new TextBox();
        private readonly TextBox _newProcs = new TextBox();
        private int _y;
        private const int W = 600;

        public SettingsForm(Settings s)
        {
            Result = s.Clone();
            _t = Theme.Get(s.Theme != "light");
            Text = "AgentNet settings";
            ClientSize = new Size(640, 640);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = _t.Surface; ForeColor = _t.Text;

            _body.BackColor = _t.Surface;
            Controls.Add(_body);
            Controls.Add(_footer);
            _footer.BackColor = _t.Surface;
            _footer.Paint += (sender, e) => { using (var pen = new Pen(_t.Border)) e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0); };

            _proxy.Text = s.Proxy; _tools.Text = s.ToolsDir;
            _ipv6.Checked = s.GuardIpv6; _shecan.Checked = s.GuardShecan; _killSwitch.Checked = s.KillSwitch;
            _autoDns.Checked = s.AutoFixDns; _startup.Checked = Actions.StartWithWindows;
            foreach (var a in Result.Apps) _groups.Add(a);
            _countries.AddRange(Result.Countries);
            _direct.AddRange(Result.DirectDomains);
            _log.Items.AddRange(new object[] { "Info", "Debug", "Warning", "Error" });
            _log.SelectedItem = s.LogLevel; if (_log.SelectedIndex < 0) _log.SelectedIndex = 0;
            _theme.Items.AddRange(new object[] { "dark", "light" });
            _theme.SelectedItem = s.Theme; if (_theme.SelectedIndex < 0) _theme.SelectedIndex = 0;

            foreach (var t in new[] { _ipv6, _shecan, _killSwitch, _autoDns, _startup }) { t.T = _t; t.BackColor = _t.Surface; }
            _dummy.Dispose();

            Build();

            Button save = FooterBtn("Save", 448, true);
            Button cancel = FooterBtn("Cancel", 544, false);
            save.Click += (sender, e) => Save();
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = save; CancelButton = cancel;

            _footer.Controls.Add(save); _footer.Controls.Add(cancel);
        }

        private Button FooterBtn(string text, int left, bool primary)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat };
            b.SetBounds(left, 12, 88, 32);
            b.FlatAppearance.BorderSize = 1;
            if (primary) { b.BackColor = _t.Accent; b.ForeColor = _t.OnAccent; b.FlatAppearance.BorderColor = _t.Accent; }
            else { b.BackColor = _t.Surface3; b.ForeColor = _t.Text; b.FlatAppearance.BorderColor = _t.Border; }
            return b;
        }

        private void Build()
        {
            _y = 16;
            // Connection
            Section("Connection");
            _proxy.SetBounds(16, _y, 430, 28); _proxy.Font = new Font("Consolas", 10f); StyleBox(_proxy);
            _body.Controls.Add(_proxy);
            Button test = Btn("Test", 456, _y, 80, false);
            test.Click += (sender, e) => TestProxy();
            _body.Controls.Add(test);
            _testResult.Location = new Point(546, _y + 6);
            _body.Controls.Add(_testResult);
            _y += 44;

            // Protected apps
            Section("Protected apps");
            _appsPanel.Location = new Point(16, _y);
            _appsPanel.Width = W;
            _body.Controls.Add(_appsPanel);
            RebuildApps();
            _y += _appsPanel.Height + 10;
            _newName.SetBounds(16, _y, 140, 28); StyleBox(_newName);
            _newProcs.SetBounds(164, _y, 300, 28); _newProcs.Font = new Font("Consolas", 9.5f); StyleBox(_newProcs);
            _newName.Text = "Name"; _newProcs.Text = "app.exe, helper.exe";
            Button add = Btn("Add app", 474, _y, 96, false);
            add.Click += (sender, e) => AddApp();
            _body.Controls.Add(_newName); _body.Controls.Add(_newProcs); _body.Controls.Add(add);
            _y += 46;

            // Guard
            Section("Guard");
            Toggle(_ipv6, "Turn off IPv6 on physical adapters", "Stops IPv6 from going around the tunnel.");
            Toggle(_shecan, "Stop the Shecan DNS service", "Keeps DNS from leaking past the tunnel.");
            Toggle(_killSwitch, "Kill-switch", "Close a protected app's traffic if it connects outside the tunnel.");
            Toggle(_autoDns, "Auto-fix DNS to the tunnel resolver", "On by default. Adapter DNS points to the tunnel resolver, so when the tunnel is down DNS fails for the whole PC, not only for protected apps. Turn it off to keep your DNS as it is.", true);
            _y += 6;

            // Countries
            Section("Allowed exit countries");
            _countryFlow.Location = new Point(16, _y); _countryFlow.MaximumSize = new Size(W, 0);
            _body.Controls.Add(_countryFlow);
            RebuildCountries();
            _y += _countryFlow.Height + 8;
            _newCountry.SetBounds(16, _y, 90, 28); _newCountry.Font = new Font("Consolas", 10f); StyleBox(_newCountry);
            Button addC = Btn("Add", 112, _y, 80, false);
            addC.Click += (sender, e) => AddCountry();
            _body.Controls.Add(_newCountry); _body.Controls.Add(addC);
            _y += 34;
            Note("Display and warning only. AgentNet never blocks traffic by country.");
            _y += 8;

            // Exceptions
            Section("Exceptions: sites that use the direct connection");
            _directFlow.Location = new Point(16, _y); _directFlow.MaximumSize = new Size(W, 0);
            _body.Controls.Add(_directFlow);
            RebuildDirect();
            _y += _directFlow.Height + 8;
            _newDirect.SetBounds(16, _y, 300, 28); _newDirect.Font = new Font("Consolas", 10f); StyleBox(_newDirect);
            _newDirect.Text = "example.ir";
            Button addD = Btn("Add", 322, _y, 80, false);
            addD.Click += (sender, e) => AddDirect();
            Button copyRule = Btn("Copy v2rayN rule", 412, _y, 160, false);
            copyRule.Click += (sender, e) => Clipboard.SetText(DirectRule());
            _body.Controls.Add(_newDirect); _body.Controls.Add(addD); _body.Controls.Add(copyRule);
            _y += 34;
            var preset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(16, _y), Size = new Size(300, 26), BackColor = _t.Surface2, ForeColor = _t.Text };
            preset.Items.AddRange(new object[] { "Add a preset...", "ir  (all .ir domains)", "digikala.com", "snapp.ir", "aparat.com", "divar.ir" });
            preset.SelectedIndex = 0;
            preset.SelectedIndexChanged += (sender, e) =>
            {
                if (preset.SelectedIndex <= 0) return;
                string v = preset.SelectedItem.ToString().Split(' ')[0];
                if (!_direct.Contains(v)) _direct.Add(v);
                RelayoutBelowApps();
            };
            _body.Controls.Add(preset);
            _y += 34;
            Note("These domains bypass the tunnel for sites that need an Iranian IP. Leak checks still apply to every other destination of protected apps.");
            _y += 8;

            // Repair
            Section("Repair");
            RepairRow("Restart guard", "Stop and start the guard task.", "Restart guard", false, (s, e) => { if (Actions.StopGuard(this)) Actions.StartGuard(this); });
            RepairRow("Reinstall", "Run Setup again. Your settings stay.", "Reinstall", false, (s, e) => RunSetup(false));
            RepairRow("Uninstall", "Remove AgentNet. You confirm twice.", "Uninstall…", true, (s, e) => RunSetup(true));
            _y += 8;

            // Advanced
            Section("Advanced");
            _tools.SetBounds(16, _y, 480, 28); _tools.Font = new Font("Consolas", 9.5f); StyleBox(_tools);
            Button browse = Btn("Browse…", 504, _y, 96, false);
            browse.Click += (sender, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = _tools.Text })
                    if (d.ShowDialog(this) == DialogResult.OK) _tools.Text = d.SelectedPath;
            };
            _body.Controls.Add(_tools); _body.Controls.Add(browse);
            _y += 40;
            Label l1 = Lbl("Log level", 16, _y); Label l2 = Lbl("Theme", 260, _y);
            _log.SetBounds(16, _y + 22, 220, 26); _theme.SetBounds(260, _y + 22, 220, 26);
            _log.BackColor = _t.Surface2; _log.ForeColor = _t.Text; _theme.BackColor = _t.Surface2; _theme.ForeColor = _t.Text;
            _body.Controls.Add(l1); _body.Controls.Add(l2); _body.Controls.Add(_log); _body.Controls.Add(_theme);
            _y += 60;
            Toggle(_startup, "Start with Windows", null);
            _y += 12;
            _body.AutoScrollMinSize = new Size(0, _y);
        }

        private void Section(string text)
        {
            var l = new Label { Text = text, Location = new Point(16, _y), AutoSize = true, ForeColor = _t.Text, Font = new Font("Segoe UI Semibold", 10.5f) };
            _body.Controls.Add(l);
            _y += 30;
        }

        private void Note(string text)
        {
            var l = new Label { Text = text, Location = new Point(16, _y), MaximumSize = new Size(W, 0), AutoSize = true, ForeColor = _t.Muted, Font = new Font("Segoe UI", 8.5f) };
            _body.Controls.Add(l);
            _y += l.PreferredHeight;
        }

        private Label Lbl(string text, int x, int y)
        {
            return new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = _t.Muted };
        }

        private void Toggle(ToggleSwitch sw, string title, string desc, bool risk = false)
        {
            if (sw.Parent == null) _body.Controls.Add(sw);
            sw.Location = new Point(W - 30, _y + 2);
            var t = new Label { Text = title, Location = new Point(16, _y), AutoSize = true, ForeColor = _t.Text };
            _body.Controls.Add(t);
            if (desc != null)
            {
                var d = new Label { Text = desc, Location = new Point(16, _y + 22), MaximumSize = new Size(W - 60, 0), AutoSize = true, ForeColor = risk ? _t.Warn : _t.Muted, Font = new Font("Segoe UI", 8.5f) };
                _body.Controls.Add(d);
                _y += Math.Max(44, 22 + d.PreferredHeight + 10);
            }
            else _y += 34;
        }

        private void RepairRow(string title, string desc, string button, bool danger, EventHandler click)
        {
            var t = new Label { Text = title, Location = new Point(16, _y), AutoSize = true, ForeColor = danger ? _t.Bad : _t.Text };
            var d = new Label { Text = desc, Location = new Point(16, _y + 22), AutoSize = true, ForeColor = _t.Muted, Font = new Font("Segoe UI", 8.5f) };
            Button b = Btn(button, 456, _y + 8, 128, danger);
            b.Click += click;
            _body.Controls.Add(t); _body.Controls.Add(d); _body.Controls.Add(b);
            _y += 52;
        }

        private void RebuildApps()
        {
            _appsPanel.Controls.Clear();
            _groupToggles.Clear();
            int y = 0;
            foreach (var g in _groups)
            {
                var name = new Label { Text = g.Name + (g.Name == "Antigravity" ? "   Default" : ""), Location = new Point(0, y + 4), AutoSize = true, ForeColor = _t.Text, Font = new Font("Segoe UI Semibold", 10f) };
                var procs = new Label { Text = g.Procs + ".exe", Location = new Point(0, y + 26), AutoSize = true, ForeColor = _t.Muted, Font = new Font("Consolas", 8.5f) };
                var tog = new ToggleSwitch { T = _t, Checked = g.Enabled, BackColor = _t.Surface, Location = new Point(W - 110, y + 10) };
                var del = Btn("Remove", W - 60, y + 8, 60, false);
                del.Height = 26; del.Font = new Font("Segoe UI", 8.5f);
                var gg = g;
                tog.CheckedChanged += (sender, e) => gg.Enabled = tog.Checked;
                del.Click += (sender, e) => { _groups.Remove(gg); RebuildApps(); RelayoutBelowApps(); };
                _appsPanel.Controls.Add(name); _appsPanel.Controls.Add(procs); _appsPanel.Controls.Add(tog); _appsPanel.Controls.Add(del);
                _groupToggles.Add(tog);
                y += 54;
                var sep = new Panel { Location = new Point(0, y - 4), Size = new Size(W, 1), BackColor = _t.Border };
                _appsPanel.Controls.Add(sep);
            }
            _appsPanel.Size = new Size(W, Math.Max(y, 1));
        }

        private void RelayoutBelowApps()
        {
            // Simplest correct behaviour: reopen the window content with the new list.
            _body.Controls.Clear();
            Build();
        }

        private void AddApp()
        {
            string name = _newName.Text.Trim();
            string procs = _newProcs.Text.Trim().Replace(".exe", "").Replace(" ", "");
            if (name.Length == 0 || procs.Length == 0 || name.Contains("|") || procs.Contains("|"))
            {
                MessageBox.Show(this, "Enter a name and one or more process names (without .exe), separated by commas.", "AgentNet");
                return;
            }
            _groups.Add(new AppGroup { Name = name, Procs = procs, Enabled = true });
            RelayoutBelowApps();
        }

        private void RebuildCountries()
        {
            _countryFlow.Controls.Clear();
            foreach (string c in _countries)
            {
                string cc = c;
                var chip = new Chip(cc) { T = _t, Flag = true, Width = Chip.WidthFor(cc) + 24, Margin = new Padding(0, 0, 8, 8) };
                chip.Remove = () => { _countries.Remove(cc); RebuildCountries(); };
                _countryFlow.Controls.Add(chip);
            }
            if (_countries.Count == 0) _countryFlow.Controls.Add(new Label { Text = "No countries listed", ForeColor = _t.Muted, AutoSize = true });
        }

        private void AddCountry()
        {
            string c = _newCountry.Text.Trim().ToUpperInvariant();
            if (c.Length != 2 || !char.IsLetter(c[0]) || !char.IsLetter(c[1])) { MessageBox.Show(this, "Use a two-letter country code, for example DE.", "AgentNet"); return; }
            if (!_countries.Contains(c)) _countries.Add(c);
            _newCountry.Text = "";
            RebuildCountries();
            RelayoutBelowApps();
        }

        private void RebuildDirect()
        {
            _directFlow.Controls.Clear();
            foreach (string d in _direct)
            {
                string dd = d;
                var chip = new Chip(dd) { T = _t, Width = Chip.WidthFor(dd), Margin = new Padding(0, 0, 8, 8) };
                chip.Remove = () => { _direct.Remove(dd); RebuildDirect(); };
                _directFlow.Controls.Add(chip);
            }
            if (_direct.Count == 0) _directFlow.Controls.Add(new Label { Text = "No exceptions", ForeColor = _t.Muted, AutoSize = true });
        }

        private void AddDirect()
        {
            string d = _newDirect.Text.Trim().ToLowerInvariant().TrimStart('.');
            if (d.Length < 3 || !d.Contains(".") || d.Contains(" ") || d.Contains("/")) { MessageBox.Show(this, "Enter a domain such as example.ir.", "AgentNet"); return; }
            if (!_direct.Contains(d)) _direct.Add(d);
            _newDirect.Text = "";
            RelayoutBelowApps();
        }

        private string DirectRule()
        {
            var names = new List<string>();
            var cidrs = new List<string>();
            foreach (var d in _direct)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(d, @"^\d{1,3}(\.\d{1,3}){3}$")) cidrs.Add("\"" + d + "/32\"");
                else names.Add("\"" + d + "\"");
            }
            var rule = "{ \"domain_suffix\": [" + string.Join(", ", names.ToArray()) + "]";
            if (cidrs.Count > 0) rule += ", \"ip_cidr\": [" + string.Join(", ", cidrs.ToArray()) + "]";
            return rule + ", \"outbound\": \"direct\" }";
        }

        private void RunSetup(bool uninstall)
        {
            string setup = Path.Combine(Actions.InstallDir(), "Setup.exe");
            if (!File.Exists(setup)) setup = Path.Combine(_t.Dark ? Actions.InstallDir() : Actions.InstallDir(), "..\\app\\Setup.exe");
            if (!File.Exists(setup))
            {
                Dialogs.ShowError(this, "Setup not found", "Setup.exe was not found next to AgentNet.", Actions.InstallDir(), _t);
                return;
            }
            if (uninstall && !Dialogs.ConfirmUninstall(this, _t)) return;
            Process.Start(new ProcessStartInfo(setup, uninstall ? "/uninstall" : "") { UseShellExecute = true });
        }

        private void StyleBox(TextBox b)
        {
            b.BorderStyle = BorderStyle.FixedSingle;
            b.BackColor = _t.Surface2;
            b.ForeColor = _t.Text;
        }

        private Button Btn(string text, int left, int top, int width, bool danger)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat };
            b.SetBounds(left, top, width, 30);
            b.FlatAppearance.BorderSize = 1;
            if (danger) { b.BackColor = _t.BadBg; b.ForeColor = _t.Bad; b.FlatAppearance.BorderColor = _t.Bad; }
            else { b.BackColor = _t.Surface3; b.ForeColor = _t.Text; b.FlatAppearance.BorderColor = _t.Border; }
            return b;
        }

        private void TestProxy()
        {
            int ms;
            bool ok = Actions.ProxyUp(_proxy.Text.Trim(), out ms);
            _testResult.ForeColor = ok ? _t.Ok : _t.Bad;
            _testResult.Text = ok ? "Listening · " + ms + " ms" : "Refused or not listening";
        }

        private void Save()
        {
            string proxy = _proxy.Text.Trim();
            string[] parts = proxy.Split(':');
            int port;
            if (parts.Length != 2 || !int.TryParse(parts[1], out port) || port < 1 || port > 65535)
            {
                MessageBox.Show(this, "Proxy must be host:port with a port from 1 to 65535.", "AgentNet");
                return;
            }
            Result.Proxy = proxy;
            Result.ToolsDir = _tools.Text.Trim();
            Result.GuardIpv6 = _ipv6.Checked;
            Result.GuardShecan = _shecan.Checked;
            Result.KillSwitch = _killSwitch.Checked;
            Result.AutoFixDns = _autoDns.Checked;
            Result.LogLevel = _log.SelectedItem.ToString();
            Result.Theme = _theme.SelectedItem.ToString();
            Result.Apps = new List<AppGroup>(_groups);
            Result.Countries = new List<string>(_countries);
            Result.DirectDomains = new List<string>(_direct);
            StartWithWindowsChoice = _startup.Checked;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}














