using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Windows.Forms;

// AssemblyVersion and AppVersion come from the generated Version.g.cs (written by windows/build.ps1 from the VERSION file).
[assembly: System.Reflection.AssemblyTitle("AgentNet Setup")]

namespace AgentNet.Setup
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool uninstall = args.Length > 0 && args[0].ToLowerInvariant().Contains("uninstall");
            if (uninstall) return RunUninstall();
            Application.Run(new SetupForm());
            return 0;
        }

        private static int RunUninstall()
        {
            if (MessageBox.Show("Remove AgentNet? Network changes are restored first, then settings and logs are deleted.", "AgentNet uninstall",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 0;
            string script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "uninstall.ps1");
            if (!File.Exists(script))
            {
                MessageBox.Show("Missing file:\n" + script, "AgentNet uninstall", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -RemoveData")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (Process p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                // The script lists anything it could not remove as "LEFT|<item>" lines.
                var left = new System.Collections.Generic.List<string>();
                foreach (string line in output.Split('\n'))
                {
                    if (line.StartsWith("LEFT|")) left.Add("- " + line.Substring(5).Trim());
                }
                if (p.ExitCode != 0)
                {
                    MessageBox.Show("Uninstall failed (exit " + p.ExitCode + ").", "AgentNet uninstall", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                else if (left.Count == 0)
                {
                    MessageBox.Show("AgentNet was removed. Network settings were restored and nothing is left behind.",
                        "AgentNet uninstall", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show("AgentNet was removed, but these items could not be removed:\n\n" + string.Join("\n", left),
                        "AgentNet uninstall", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return p.ExitCode;
            }
        }
    }

    // Setup wizard: Welcome -> Location -> Protected apps -> Install (progress) -> Finish. Dark theme (design).
    internal sealed class SetupForm : Form
    {
        private static readonly Color Bg = ColorTranslator.FromHtml("#12141A");
        private static readonly Color Surface = ColorTranslator.FromHtml("#1A1D25");
        private static readonly Color Surface2 = ColorTranslator.FromHtml("#222631");
        private static readonly Color Surface3 = ColorTranslator.FromHtml("#2A2F3C");
        private static readonly Color Border = ColorTranslator.FromHtml("#2E3340");
        private static readonly Color Txt = ColorTranslator.FromHtml("#E8EAF0");
        private static readonly Color Muted = ColorTranslator.FromHtml("#A2A9BA");
        private static readonly Color Accent = ColorTranslator.FromHtml("#8E8CFF");
        private static readonly Color OnAccent = ColorTranslator.FromHtml("#10111C");
        private static readonly Color Ok = ColorTranslator.FromHtml("#4CC38A");

        private const int PageWelcome = 0, PageLocation = 1, PageApps = 2, PageInstall = 3, PageFinish = 4;
        private static readonly string[] StepNames = { "Welcome", "Location", "Protected apps", "Install", "Finish" };
        private static readonly string[] InstallNames = { "Copy files", "Create shortcuts", "Register guard task", "Apply network rules" };

        private readonly Panel[] _pages = new Panel[5];
        private readonly Panel _side = new Panel();
        private readonly Button _back = new Button { Text = "Back" };
        private readonly Button _next = new Button { Text = "Next" };
        private readonly Button _cancel = new Button { Text = "Cancel" };
        private readonly TextBox _dir = new TextBox();
        private readonly CheckBox _menu = new CheckBox { Text = "Add a Start Menu shortcut", Checked = true, AutoSize = true };
        private readonly CheckBox _startup = new CheckBox { Text = "Start AgentNet with Windows", AutoSize = true };
        private readonly CheckBox _antigravity = new CheckBox { Text = "Antigravity (recommended)", Checked = true, AutoSize = true };
        private readonly CheckBox _chrome = new CheckBox { Text = "Chrome (chrome.exe)", Checked = true, AutoSize = true };
        private readonly CheckBox _claude = new CheckBox { Text = "Claude (claude.exe)", Checked = true, AutoSize = true };
        private readonly CheckBox _codex = new CheckBox { Text = "Codex (codex.exe)", Checked = true, AutoSize = true };
        private readonly CheckBox _launch = new CheckBox { Text = "Launch AgentNet now", Checked = true, AutoSize = true };
        private readonly ProgressBar _bar = new ProgressBar { Minimum = 0, Maximum = 100 };
        private readonly Label _current = new Label();
        private readonly Label[] _installSteps = new Label[4];
        private readonly Label _installed = new Label();
        private int _page;
        private bool _running;

        public SetupForm()
        {
            Text = "AgentNet Setup";
            ClientSize = new Size(640, 420);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Bg;
            ForeColor = Txt;

            _side.SetBounds(0, 0, 180, 368);
            _side.BackColor = Surface;
            _side.Paint += (s, e) => PaintSide(e.Graphics);
            Controls.Add(_side);

            _dir.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AgentNet");

            BuildWelcome();
            BuildLocation();
            BuildApps();
            BuildInstall();
            BuildFinish();
            foreach (var p in _pages) { p.SetBounds(196, 16, 428, 330); Controls.Add(p); }

            _back.SetBounds(360, 378, 90, 30);
            _next.SetBounds(456, 378, 90, 30);
            _cancel.SetBounds(552, 378, 72, 30);
            _back.Click += (s, e) => Show(_page - 1);
            _next.Click += (s, e) => OnNext();
            _cancel.Click += (s, e) => { if (!_running) Close(); };
            StyleButton(_back, false);
            StyleButton(_next, true);
            StyleButton(_cancel, false);
            Controls.AddRange(new Control[] { _back, _next, _cancel });
            AcceptButton = _next;
            CancelButton = _cancel;

            Show(PageWelcome);
        }

        private void BuildWelcome()
        {
            var p = Page();
            p.Controls.Add(Title("Welcome to AgentNet", 0));
            p.Controls.Add(Body("AgentNet keeps your desktop agent apps inside the local tunnel, blocks IPv6 and DNS leaks, and closes an app's traffic if it escapes. It lives in the system tray.", 44, 420));
            p.Controls.Add(new Label
            {
                Text = "Windows will ask for administrator permission once during setup. It is needed to register the guard task and apply network rules.",
                ForeColor = Txt, BackColor = Surface2, Padding = new Padding(12),
                Location = new Point(0, 150), Size = new Size(420, 72)
            });
            _pages[PageWelcome] = p;
        }

        private void BuildLocation()
        {
            var p = Page();
            p.Controls.Add(Title("Choose install location", 0));
            p.Controls.Add(Caption("Install folder", 50));
            _dir.SetBounds(0, 72, 330, 26);
            _dir.BackColor = Surface2; _dir.ForeColor = Txt; _dir.BorderStyle = BorderStyle.FixedSingle;
            _dir.Font = new Font("Consolas", 9.5f);
            var browse = new Button { Text = "Browse...", Location = new Point(338, 71), Size = new Size(90, 28) };
            StyleButton(browse, false);
            browse.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = _dir.Text })
                    if (d.ShowDialog(this) == DialogResult.OK) _dir.Text = Path.Combine(d.SelectedPath, "AgentNet");
            };
            p.Controls.Add(_dir);
            p.Controls.Add(browse);
            _menu.SetBounds(0, 128, 320, 22);
            _startup.SetBounds(0, 158, 320, 22);
            Themed(_menu);
            Themed(_startup);
            p.Controls.Add(_menu);
            p.Controls.Add(_startup);
            p.Controls.Add(Body("Needs about 40 MB of disk space. Administrator permission is requested once.", 200, 420));
            _pages[PageLocation] = p;
        }

        private void BuildApps()
        {
            var p = Page();
            p.Controls.Add(Title("Protected apps", 0));
            p.Controls.Add(Body("Pick the apps AgentNet keeps inside the tunnel. You can change this later in Settings. Other apps are not affected.", 44, 420));
            int y = 138;
            foreach (var c in new[] { _antigravity, _chrome, _claude, _codex })
            {
                c.SetBounds(0, y, 380, 24);
                Themed(c);
                p.Controls.Add(c);
                y += 32;
            }
            _pages[PageApps] = p;
        }

        private void BuildInstall()
        {
            var p = Page();
            p.Controls.Add(Title("Installing AgentNet", 0));
            _bar.SetBounds(0, 56, 420, 14);
            p.Controls.Add(_bar);
            _current.SetBounds(0, 80, 420, 20);
            _current.ForeColor = Muted;
            p.Controls.Add(_current);
            for (int i = 0; i < _installSteps.Length; i++)
            {
                _installSteps[i] = new Label { Location = new Point(0, 120 + i * 30), Size = new Size(420, 22), ForeColor = Muted };
                p.Controls.Add(_installSteps[i]);
            }
            _pages[PageInstall] = p;
        }

        private void BuildFinish()
        {
            var p = Page();
            _installed.Text = "AgentNet is installed";
            _installed.Font = new Font("Segoe UI Semibold", 16f);
            _installed.ForeColor = Ok;
            _installed.SetBounds(0, 0, 420, 34);
            p.Controls.Add(_installed);
            p.Controls.Add(Body("Open AgentNet from the Start Menu, or look for the shield in the tray. Click it for status and actions.", 44, 420));
            _launch.SetBounds(0, 120, 320, 22);
            Themed(_launch);
            p.Controls.Add(_launch);
            _pages[PageFinish] = p;
        }

        private void Show(int page)
        {
            _page = page;
            for (int i = 0; i < _pages.Length; i++) _pages[i].Visible = (i == page);
            _back.Visible = page == PageLocation || page == PageApps;
            _back.Enabled = _back.Visible;
            _next.Text = page == PageApps ? "Install" : page == PageFinish ? "Finish" : "Next";
            _next.Enabled = page != PageInstall;
            _cancel.Visible = page != PageFinish;
            if (page == PageInstall) SetSteps(-1);
            _side.Invalidate();
        }

        private void OnNext()
        {
            if (_page == PageWelcome) Show(PageLocation);
            else if (_page == PageLocation) Show(PageApps);
            else if (_page == PageApps) StartInstall();
            else if (_page == PageFinish) FinishSetup();
        }

        private void FinishSetup()
        {
            if (_launch.Checked)
            {
                // Start through explorer so AgentNet runs without the elevated token.
                string exe = Path.Combine(_dir.Text.Trim(), "AgentNet.exe");
                if (File.Exists(exe)) Process.Start("explorer.exe", exe);
            }
            Close();
        }

        private string SelectedApps()
        {
            var names = new System.Collections.Generic.List<string>();
            if (_antigravity.Checked) names.Add("Antigravity");
            if (_chrome.Checked) names.Add("Chrome");
            if (_claude.Checked) names.Add("Claude");
            if (_codex.Checked) names.Add("Codex");
            return string.Join(";", names.ToArray());
        }

        private void StartInstall()
        {
            string dir = _dir.Text.Trim();
            if (dir.Length == 0 || !Path.IsPathRooted(dir))
            {
                MessageBox.Show(this, "Choose a full install folder.", "AgentNet Setup");
                return;
            }
            string appDir = ResolveAppDir();
            if (appDir == null)
            {
                MessageBox.Show(this, "The setup files are missing: the embedded payload could not be read.", "AgentNet Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            string script = Path.Combine(appDir, "install.ps1");
            _running = true;
            _bar.Value = 0;
            Show(PageInstall);
            string args = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -InstallDir \"" + dir + "\" -StartMenu " + (_menu.Checked ? 1 : 0) + " -StartWithWindows " + (_startup.Checked ? 1 : 0) + " -Apps \"" + SelectedApps() + "\"";
            var psi = new ProcessStartInfo("powershell.exe", args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            var worker = new Thread(() =>
            {
                int code = -1;
                string err = "";
                try
                {
                    using (Process p = Process.Start(psi))
                    {
                        string line;
                        while ((line = p.StandardOutput.ReadLine()) != null)
                        {
                            string l = line;
                            BeginInvoke(new Action(() => OnLine(l)));
                        }
                        err = p.StandardError.ReadToEnd();
                        p.WaitForExit();
                        code = p.ExitCode;
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                BeginInvoke(new Action(() => Finished(code, err)));
            });
            worker.IsBackground = true;
            worker.Start();
        }

        // Dev layout: install.ps1 and build\AgentNet.exe next to Setup.exe. Release layout: the payload embedded in this exe.
        // The payload is extracted to a temp folder with the same layout install.ps1 expects (app\ and guard\ side by side).
        private string _tempRoot;

        private string ResolveAppDir()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (File.Exists(Path.Combine(baseDir, "install.ps1")) && File.Exists(Path.Combine(baseDir, "build", "AgentNet.exe")))
                return baseDir;
            using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("AgentNet.Payload.zip"))
            {
                if (s == null) return null;
                string root = Path.Combine(Path.GetTempPath(), "AgentNet-Setup-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);
                _tempRoot = root;
                using (var zip = new ZipArchive(s, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        string target = Path.Combine(root, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        entry.ExtractToFile(target, true);
                    }
                }
                // install.ps1 copies Setup.exe into the install folder; give it this exe.
                File.Copy(Application.ExecutablePath, Path.Combine(root, "app", "Setup.exe"), true);
                return Path.Combine(root, "app");
            }
        }

        private void RemoveTempRoot()
        {
            if (_tempRoot == null) return;
            try { Directory.Delete(_tempRoot, true); } catch (Exception) { }
            _tempRoot = null;
        }

        private void OnLine(string line)
        {
            if (line.StartsWith("STEP|"))
            {
                string[] parts = line.Split('|');
                int n;
                if (parts.Length >= 3 && int.TryParse(parts[1], out n))
                {
                    _current.Text = parts[2];
                    _bar.Value = Math.Min(95, (n - 1) * 25);
                    SetSteps(n - 1);
                }
            }
            else if (line == "DONE")
            {
                _bar.Value = 100;
            }
        }

        private void Finished(int code, string err)
        {
            _running = false;
            RemoveTempRoot();
            if (code == 0)
            {
                SetSteps(InstallNames.Length);
                _bar.Value = 100;
                Show(PageFinish);
                return;
            }
            string detail = string.IsNullOrWhiteSpace(err) ? "install.ps1 exit code " + code : err.Trim();
            if (detail.Length > 700) detail = detail.Substring(detail.Length - 700);
            MessageBox.Show(this, "Installation failed:\n\n" + detail, "AgentNet Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Show(PageApps);
        }

        private void SetSteps(int done)
        {
            for (int i = 0; i < _installSteps.Length; i++)
            {
                string state = i < done ? "done" : i == done ? "in progress" : "waiting";
                _installSteps[i].Text = InstallNames[i] + "  ·  " + state;
                _installSteps[i].ForeColor = i < done ? Ok : i == done ? Accent : Muted;
            }
        }

        private void PaintSide(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawMark(g, new RectangleF(24, 28, 52, 52));
            using (var f = new Font("Segoe UI Semibold", 13f))
            using (var br = new SolidBrush(Txt))
                g.DrawString("AgentNet", f, br, 22, 88);
            using (var f = new Font("Segoe UI", 9f))
            using (var br = new SolidBrush(Muted))
                g.DrawString("Setup " + AppVersion.Current, f, br, 24, 112);
            for (int i = 0; i < StepNames.Length; i++)
            {
                int y = 160 + i * 36;
                bool done = i < _page;
                bool cur = i == _page;
                var dot = new Rectangle(24, y + 3, 14, 14);
                using (var br = new SolidBrush(done ? Accent : Surface))
                using (var pen = new Pen(cur || done ? Accent : Border, 1.5f))
                {
                    g.FillEllipse(br, dot);
                    g.DrawEllipse(pen, dot);
                }
                using (var f = new Font("Segoe UI", 10f, cur ? FontStyle.Bold : FontStyle.Regular))
                using (var br = new SolidBrush(cur ? Txt : Muted))
                    g.DrawString(StepNames[i], f, br, 48, y);
            }
            using (var pen = new Pen(Border)) g.DrawLine(pen, 179, 0, 179, 368);
        }

        private static void DrawMark(Graphics g, RectangleF r)
        {
            float s = r.Width / 32f;
            var p = new GraphicsPath();
            p.AddLine(new PointF(r.X + 16 * s, r.Y + 2.4f * s), new PointF(r.X + 27.6f * s, r.Y + 6.4f * s));
            p.AddLine(new PointF(r.X + 27.6f * s, r.Y + 6.4f * s), new PointF(r.X + 27.6f * s, r.Y + 15 * s));
            p.AddBezier(new PointF(r.X + 27.6f * s, r.Y + 15 * s), new PointF(r.X + 27.6f * s, r.Y + 22.2f * s), new PointF(r.X + 22.7f * s, r.Y + 26.9f * s), new PointF(r.X + 16 * s, r.Y + 29.8f * s));
            p.AddBezier(new PointF(r.X + 16 * s, r.Y + 29.8f * s), new PointF(r.X + 9.3f * s, r.Y + 26.9f * s), new PointF(r.X + 4.4f * s, r.Y + 22.2f * s), new PointF(r.X + 4.4f * s, r.Y + 15 * s));
            p.AddLine(new PointF(r.X + 4.4f * s, r.Y + 15 * s), new PointF(r.X + 4.4f * s, r.Y + 6.4f * s));
            p.AddLine(new PointF(r.X + 4.4f * s, r.Y + 6.4f * s), new PointF(r.X + 16 * s, r.Y + 2.4f * s));
            p.CloseFigure();
            using (var br = new SolidBrush(Accent)) g.FillPath(br, p);
            using (var pen = new Pen(OnAccent, 2.6f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(r.X + 11 * s, r.Y + 22.2f * s), new PointF(r.X + 11 * s, r.Y + 10.8f * s), new PointF(r.X + 21 * s, r.Y + 22.2f * s), new PointF(r.X + 21 * s, r.Y + 10.8f * s) });
            using (var br = new SolidBrush(OnAccent))
            {
                g.FillEllipse(br, r.X + (11 - 2.9f) * s, r.Y + (22.4f - 2.9f) * s, 5.8f * s, 5.8f * s);
                g.FillEllipse(br, r.X + (21 - 2.9f) * s, r.Y + (10.2f - 2.9f) * s, 5.8f * s, 5.8f * s);
            }
        }

        private static Panel Page()
        {
            return new Panel { BackColor = Bg, Visible = false };
        }

        private static Label Title(string text, int top)
        {
            return new Label { Text = text, Font = new Font("Segoe UI Semibold", 16f), ForeColor = Txt, Location = new Point(0, top), AutoSize = true };
        }

        private static Label Caption(string text, int top)
        {
            return new Label { Text = text, ForeColor = Muted, Location = new Point(0, top), AutoSize = true };
        }

        private static Label Body(string text, int top, int width)
        {
            return new Label { Text = text, ForeColor = Muted, Location = new Point(0, top), Size = new Size(width, 70) };
        }

        private static void Themed(CheckBox c)
        {
            c.BackColor = Bg;
            c.ForeColor = Txt;
        }

        private static void StyleButton(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.Font = new Font("Segoe UI", 9.5f);
            if (primary) { b.BackColor = Accent; b.ForeColor = OnAccent; b.FlatAppearance.BorderColor = Accent; }
            else { b.BackColor = Surface3; b.ForeColor = Txt; b.FlatAppearance.BorderColor = Border; }
            b.Cursor = Cursors.Hand;
        }
    }
}

