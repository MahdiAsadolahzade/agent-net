using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// AssemblyVersion and AppVersion come from the generated Version.g.cs (windows/build.ps1 writes it from the VERSION file).
[assembly: System.Reflection.AssemblyTitle("AgentNet")]
[assembly: System.Reflection.AssemblyProduct("AgentNet")]

namespace AgentNet
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--make-icons")
            {
                Painter.WriteIco(args[1]);
                return;
            }
            bool created;
            using (var mutex = new Mutex(true, "AgentNet.SingleInstance", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool openDashboard = Array.IndexOf(args, "--dashboard") >= 0;
                if (Array.IndexOf(args, "--guard") >= 0)
                {
                    string lastCountry = "";
                    try { lastCountry = File.ReadAllText(Path.Combine(Settings.DataDir, "exit-country.txt")).Trim(); } catch (Exception) { }
                    var gf = new GuardForm(Settings.Load(), lastCountry, ns => { });
                    gf.Show(); Application.Run(gf); return;
                }
                if (Array.IndexOf(args, "--settings") >= 0) { try { var sf = new SettingsForm(Settings.Load()); sf.Show(); sf.Activate(); Application.Run(sf); } catch (Exception) { } return; }
                Application.Run(new TrayApp(openDashboard));
            }
        }
    }

    // ---------- Theme tokens (from the design spec) ----------
    internal sealed class Theme
    {
        public bool Dark;
        public Color Bg, Surface, Surface2, Surface3, Border, Text, Muted, Accent, OnAccent,
                     Ok, Warn, Bad, Pause, OkBg, WarnBg, BadBg, PauseBg, Focus, CodeBg;

        public static Theme Get(bool dark)
        {
            var t = new Theme();
            t.Dark = dark;
            if (dark)
            {
                t.Bg = H("#12141A"); t.Surface = H("#1A1D25"); t.Surface2 = H("#222631"); t.Surface3 = H("#2A2F3C");
                t.Border = H("#2E3340"); t.Text = H("#E8EAF0"); t.Muted = H("#A2A9BA"); t.Accent = H("#8E8CFF");
                t.OnAccent = H("#10111C"); t.Ok = H("#4CC38A"); t.Warn = H("#F2B04A"); t.Bad = H("#FF7A7A");
                t.Pause = H("#A3A9B8"); t.OkBg = H("#15281F"); t.WarnBg = H("#2C2312"); t.BadBg = H("#2D1A1D");
                t.PauseBg = H("#23262E"); t.Focus = H("#C9C8FF"); t.CodeBg = H("#0E1015");
            }
            else
            {
                t.Bg = H("#F2F3F7"); t.Surface = H("#FFFFFF"); t.Surface2 = H("#F6F7FA"); t.Surface3 = H("#ECEEF4");
                t.Border = H("#D5D8E1"); t.Text = H("#1B1E27"); t.Muted = H("#586072"); t.Accent = H("#4F46C8");
                t.OnAccent = H("#FFFFFF"); t.Ok = H("#1A7650"); t.Warn = H("#8F5B00"); t.Bad = H("#B3261E");
                t.Pause = H("#5A6275"); t.OkBg = H("#E4F3EB"); t.WarnBg = H("#FBF0DA"); t.BadBg = H("#FBE7E5");
                t.PauseBg = H("#E8EAF0"); t.Focus = H("#4F46C8"); t.CodeBg = H("#F6F7FA");
            }
            return t;
        }

        public static Color H(string hex) { return ColorTranslator.FromHtml(hex); }
    }

    // ---------- Brand and icon drawing (shared by tray, dashboard, .ico generator) ----------
    internal static class Painter
    {
        private static PointF P(float x, float y, float s) { return new PointF(x * s, y * s); }

        private static GraphicsPath ShieldPath(float s)
        {
            var p = new GraphicsPath();
            p.StartFigure();
            p.AddLine(P(16, 2.4f, s), P(27.6f, 6.4f, s));
            p.AddLine(P(27.6f, 6.4f, s), P(27.6f, 15, s));
            p.AddBezier(P(27.6f, 15, s), P(27.6f, 22.2f, s), P(22.7f, 26.9f, s), P(16, 29.8f, s));
            p.AddBezier(P(16, 29.8f, s), P(9.3f, 26.9f, s), P(4.4f, 22.2f, s), P(4.4f, 15, s));
            p.AddLine(P(4.4f, 15, s), P(4.4f, 6.4f, s));
            p.AddLine(P(4.4f, 6.4f, s), P(16, 2.4f, s));
            p.CloseFigure();
            return p;
        }

        private static GraphicsPath PauseOutlinePath(float s)
        {
            var p = new GraphicsPath();
            p.StartFigure();
            p.AddLine(P(16, 3.6f, s), P(26.4f, 7.2f, s));
            p.AddLine(P(26.4f, 7.2f, s), P(26.4f, 15, s));
            p.AddBezier(P(26.4f, 15, s), P(26.4f, 21.5f, s), P(22, 25.8f, s), P(16, 28.5f, s));
            p.AddBezier(P(16, 28.5f, s), P(10, 25.8f, s), P(5.6f, 21.5f, s), P(5.6f, 15, s));
            p.AddLine(P(5.6f, 15, s), P(5.6f, 7.2f, s));
            p.AddLine(P(5.6f, 7.2f, s), P(16, 3.6f, s));
            p.CloseFigure();
            return p;
        }

        private static Pen RoundPen(Color c, float w)
        {
            var pen = new Pen(c, w);
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
            return pen;
        }

        private static Graphics Canvas(Bitmap bmp)
        {
            var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            return g;
        }

        // Tray state icon: ON (check), WARN (exclamation), PAUSED (outline + bars)
        public static Bitmap TrayIcon(int size, string state, bool darkTaskbar)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            float s = size / 32f;
            using (var g = Canvas(bmp))
            {
                if (state == "BLOCKED")
                {
                    Color bfill = darkTaskbar ? Theme.H("#FF6B6B") : Theme.H("#B3261E");
                    Color bglyph = darkTaskbar ? Theme.H("#10111C") : Theme.H("#FFFFFF");
                    using (var br = new SolidBrush(bfill)) g.FillPath(br, ShieldPath(s));
                    using (var pen = RoundPen(bglyph, 3.4f * s))
                    {
                        g.DrawLine(pen, 11 * s, 11 * s, 21 * s, 21 * s);
                        g.DrawLine(pen, 21 * s, 11 * s, 11 * s, 21 * s);
                    }
                    return bmp;
                }
                if (state == "PAUSED")
                {
                    Color c = darkTaskbar ? Theme.H("#A3A9B8") : Theme.H("#5A6275");
                    using (var pen = RoundPen(c, 2.4f * s)) g.DrawPath(pen, PauseOutlinePath(s));
                    using (var br = new SolidBrush(c))
                    {
                        g.FillRectangle(br, 10.6f * s, 10f * s, 3.8f * s, 12.4f * s);
                        g.FillRectangle(br, 17.6f * s, 10f * s, 3.8f * s, 12.4f * s);
                    }
                    return bmp;
                }
                bool warn = state == "WARN";
                Color fill = warn ? (darkTaskbar ? Theme.H("#F2B04A") : Theme.H("#B26B00"))
                                  : (darkTaskbar ? Theme.H("#4CC38A") : Theme.H("#1A7650"));
                Color glyph = darkTaskbar ? Theme.H("#10111C") : Theme.H("#FFFFFF");
                using (var br = new SolidBrush(fill)) g.FillPath(br, ShieldPath(s));
                if (warn)
                {
                    using (var pen = RoundPen(glyph, 3.4f * s)) g.DrawLine(pen, 16 * s, 9.4f * s, 16 * s, 17.2f * s);
                    using (var br = new SolidBrush(glyph)) g.FillEllipse(br, (16 - 2) * s, (22.2f - 2) * s, 4 * s, 4 * s);
                }
                else
                {
                    using (var pen = RoundPen(glyph, 3.4f * s))
                        g.DrawLines(pen, new[] { P(10.2f, 16.6f, s), P(14.2f, 20.6f, s), P(21.8f, 12, s) });
                }
            }
            return bmp;
        }

        // App mark: periwinkle shield with dark N and two nodes (full) or simplified N (small)
        public static void DrawMark(Graphics g, float size, bool small)
        {
            float s = size / 32f;
            using (var br = new SolidBrush(Theme.H("#8E8CFF"))) g.FillPath(br, ShieldPath(s));
            Color n = Theme.H("#10111C");
            if (small)
            {
                using (var pen = RoundPen(n, 3.3f * s))
                    g.DrawLines(pen, new[] { P(10.6f, 22.2f, s), P(10.6f, 10.4f, s), P(21.4f, 22.2f, s), P(21.4f, 10.4f, s) });
            }
            else
            {
                using (var pen = RoundPen(n, 2.6f * s))
                    g.DrawLines(pen, new[] { P(11, 22.2f, s), P(11, 10.8f, s), P(21, 22.2f, s), P(21, 10.8f, s) });
                using (var br = new SolidBrush(n))
                {
                    g.FillEllipse(br, (11 - 2.9f) * s, (22.4f - 2.9f) * s, 5.8f * s, 5.8f * s);
                    g.FillEllipse(br, (21 - 2.9f) * s, (10.2f - 2.9f) * s, 5.8f * s, 5.8f * s);
                }
            }
        }

        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 24, 32, 48, 256 };
            var images = new List<byte[]>();
            foreach (int size in sizes)
            {
                using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
                {
                    using (var g = Canvas(bmp)) DrawMark(g, size, size <= 24);
                    using (var ms = new MemoryStream())
                    {
                        bmp.Save(ms, ImageFormat.Png);
                        images.Add(ms.ToArray());
                    }
                }
            }
            using (var fs = File.Create(path))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    bw.Write((byte)0); bw.Write((byte)0);
                    bw.Write((ushort)1); bw.Write((ushort)32);
                    bw.Write((uint)images[i].Length);
                    bw.Write((uint)offset);
                    offset += images[i].Length;
                }
                foreach (var img in images) bw.Write(img);
            }
        }

        // Simple flags for the countries in the design (drawn, no image files)
        public static void DrawFlag(Graphics g, Rectangle r, string cc)
        {
            using (var border = new Pen(Theme.H("#7C849A"))) 
            {
                switch (cc)
                {
                    case "DE":
                        using (var b1 = new SolidBrush(Color.Black)) g.FillRectangle(b1, r.X, r.Y, r.Width, r.Height / 3);
                        using (var b2 = new SolidBrush(Color.FromArgb(221, 0, 0))) g.FillRectangle(b2, r.X, r.Y + r.Height / 3, r.Width, r.Height / 3);
                        using (var b3 = new SolidBrush(Color.FromArgb(255, 206, 0))) g.FillRectangle(b3, r.X, r.Y + 2 * r.Height / 3, r.Width, r.Height - 2 * r.Height / 3);
                        break;
                    case "NL":
                        using (var b1 = new SolidBrush(Color.FromArgb(174, 28, 40))) g.FillRectangle(b1, r.X, r.Y, r.Width, r.Height / 3);
                        using (var b2 = new SolidBrush(Color.White)) g.FillRectangle(b2, r.X, r.Y + r.Height / 3, r.Width, r.Height / 3);
                        using (var b3 = new SolidBrush(Color.FromArgb(33, 70, 139))) g.FillRectangle(b3, r.X, r.Y + 2 * r.Height / 3, r.Width, r.Height - 2 * r.Height / 3);
                        break;
                    case "FI":
                        using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, r);
                        using (var b2 = new SolidBrush(Color.FromArgb(0, 53, 128)))
                        {
                            g.FillRectangle(b2, r.X + r.Width * 0.28f, r.Y, r.Width * 0.16f, r.Height);
                            g.FillRectangle(b2, r.X, r.Y + r.Height * 0.4f, r.Width, r.Height * 0.2f);
                        }
                        break;
                    case "SE":
                        using (var b = new SolidBrush(Color.FromArgb(0, 106, 167))) g.FillRectangle(b, r);
                        using (var b2 = new SolidBrush(Color.FromArgb(254, 204, 0)))
                        {
                            g.FillRectangle(b2, r.X + r.Width * 0.28f, r.Y, r.Width * 0.14f, r.Height);
                            g.FillRectangle(b2, r.X, r.Y + r.Height * 0.4f, r.Width, r.Height * 0.2f);
                        }
                        break;
                    default:
                        using (var b = new SolidBrush(Theme.H("#2A2F3C"))) g.FillRectangle(b, r);
                        break;
                }
                g.DrawRectangle(border, r);
            }
        }

        // Status glyph inside a circle (check / alert / cross / pause / dot)
        public static void DrawGlyph(Graphics g, Rectangle r, string kind, Color color, Color bg)
        {
            using (var br = new SolidBrush(bg)) g.FillEllipse(br, r);
            float s = r.Width / 24f;
            float x = r.X, y = r.Y;
            using (var pen = RoundPen(color, 2.2f * s))
            {
                switch (kind)
                {
                    case "check":
                        g.DrawLines(pen, new[] { new PointF(x + 6 * s, y + 12.5f * s), new PointF(x + 10 * s, y + 16.5f * s), new PointF(x + 18 * s, y + 8 * s) });
                        break;
                    case "alert":
                        g.DrawLine(pen, x + 12 * s, y + 8.5f * s, x + 12 * s, y + 13.5f * s);
                        using (var dot = new SolidBrush(color)) g.FillEllipse(dot, x + 10.9f * s, y + 15.6f * s, 2.2f * s, 2.2f * s);
                        break;
                    case "cross":
                        g.DrawLine(pen, x + 7 * s, y + 7 * s, x + 17 * s, y + 17 * s);
                        g.DrawLine(pen, x + 17 * s, y + 7 * s, x + 7 * s, y + 17 * s);
                        break;
                    case "pause":
                        g.DrawLine(pen, x + 9.5f * s, y + 7 * s, x + 9.5f * s, y + 17 * s);
                        g.DrawLine(pen, x + 14.5f * s, y + 7 * s, x + 14.5f * s, y + 17 * s);
                        break;
                    default:
                        using (var dot = new SolidBrush(color)) g.FillEllipse(dot, x + 9 * s, y + 9 * s, 6 * s, 6 * s);
                        break;
                }
            }
        }
    }

    // A protected app: a display name and the process names that belong to it.
    internal sealed class AppGroup
    {
        public string Name;
        public string Procs;   // comma separated process names without .exe
        public bool Enabled;
        public bool UdpBlock;

        public AppGroup Clone() { return new AppGroup { Name = Name, Procs = Procs, Enabled = Enabled, UdpBlock = UdpBlock }; }
        public string[] ProcList() { return Procs.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries); }
        public override string ToString() { return Name + " (" + Procs + ")"; }
    }

    // ---------- Settings (shared with guard.ps1 through settings.ini) ----------
    internal sealed class Settings
    {
        public string Proxy = "127.0.0.1:10808";
        public string AntigravityExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Antigravity\Antigravity.exe");
        public string ToolsDir = DefaultToolsDir();
        public bool GuardIpv6 = true;
        public bool GuardShecan = true;
        public bool KillSwitch = true;
        public bool AutoFixDns = true;
        public List<string> Countries = new List<string> { "DE", "NL", "FI", "SE" };
        public List<string> DirectDomains = new List<string>();
        public string LogLevel = "Info";
        public string Theme = "dark";
        public List<AppGroup> Apps = DefaultApps();
        public static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AgentNetGuard");

        public string FilePath { get { return Path.Combine(DataDir, "settings.ini"); } }

        private static string DefaultToolsDir()
        {
            string b = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            foreach (string c in new[] { b, Path.GetFullPath(Path.Combine(b, "..", "..")) })
                if (File.Exists(Path.Combine(c, "doctor.ps1"))) return c;
            return b;
        }

        // Process names may be patterns. The old exact name 'language_server' never matches the real helper binary, so it is upgraded.
        public static string MigrateProcs(string procs)
        {
            var parts = new List<string>();
            foreach (string raw in procs.Split(','))
            {
                string t = raw.Trim();
                if (t.Length == 0) continue;
                parts.Add(t == "language_server" ? "language_server*" : t);
            }
            return string.Join(",", parts.ToArray());
        }

        public static List<AppGroup> DefaultApps()
        {
            return new List<AppGroup>
            {
                new AppGroup { Name = "Antigravity", Procs = "Antigravity,language_server*", Enabled = true, UdpBlock = true },
                new AppGroup { Name = "Chrome", Procs = "chrome", Enabled = true, UdpBlock = true },
                new AppGroup { Name = "Claude", Procs = "claude", Enabled = true, UdpBlock = true },
                new AppGroup { Name = "Codex", Procs = "codex", Enabled = true, UdpBlock = true }
            };
        }

        public Settings Clone()
        {
            var s = (Settings)MemberwiseClone();
            s.Apps = new List<AppGroup>();
            foreach (var a in Apps) s.Apps.Add(a.Clone());
            return s;
        }

        public static Settings Load()
        {
            var s = new Settings();
            if (!File.Exists(s.FilePath)) return s;
            var apps = new List<AppGroup>();
            var countries = new List<string>();
            var direct = new List<string>();
            foreach (var raw in File.ReadAllLines(s.FilePath))
            {
                int eq = raw.IndexOf('=');
                if (eq <= 0) continue;
                string k = raw.Substring(0, eq).Trim();
                string v = raw.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "proxy": s.Proxy = v; break;
                    case "antigravityExe": s.AntigravityExe = v; break;
                    case "toolsDir": s.ToolsDir = v; break;
                    case "guardIpv6": s.GuardIpv6 = (v == "1" || v == "true"); break;
                    case "guardShecan": s.GuardShecan = (v == "1" || v == "true"); break;
                    case "killSwitch": s.KillSwitch = (v == "1" || v == "true"); break;
                    case "logLevel": s.LogLevel = v; break;
                    case "theme": s.Theme = v; break;
                    case "autoFixDns": s.AutoFixDns = (v == "1" || v == "true"); break;
                    case "country": countries.Add(v.ToUpperInvariant()); break;
                    case "direct": direct.Add(v.ToLowerInvariant()); break;
                    case "app":
                        string[] p = v.Split('|');
                        if (p.Length >= 3) apps.Add(new AppGroup { Name = p[0], Procs = MigrateProcs(p[1]), Enabled = p[2] == "1", UdpBlock = p.Length >= 4 && p[3] == "1" });
                        break;
                }
            }
            if (apps.Count > 0) s.Apps = apps;
            if (countries.Count > 0) s.Countries = countries;
            s.DirectDomains = direct;
            return s;
        }

        public void Save()
        {
            Directory.CreateDirectory(DataDir);
            var lines = new List<string>
            {
                "proxy=" + Proxy,
                "antigravityExe=" + AntigravityExe,
                "toolsDir=" + ToolsDir,
                "guardIpv6=" + (GuardIpv6 ? "1" : "0"),
                "guardShecan=" + (GuardShecan ? "1" : "0"),
                "killSwitch=" + (KillSwitch ? "1" : "0"),
                "autoFixDns=" + (AutoFixDns ? "1" : "0"),
                "logLevel=" + LogLevel,
                "theme=" + Theme
            };
            foreach (var c in Countries) lines.Add("country=" + c);
            foreach (var d in DirectDomains) lines.Add("direct=" + d);
            foreach (var a in Apps) lines.Add("app=" + a.Name + "|" + a.Procs + "|" + (a.Enabled ? "1" : "0") + "|" + (a.UdpBlock ? "1" : "0"));
            File.WriteAllLines(FilePath, lines.ToArray());
        }
    }

    // Commands for the guard: the app drops a .cmd file, the elevated guard runs it.
    internal static class Commands
    {
        public static readonly string CmdDir = Path.Combine(Settings.DataDir, "cmd");

        public static void Send(string command)
        {
            Directory.CreateDirectory(CmdDir);
            string name = DateTime.Now.ToString("yyyyMMddHHmmssfff") + ".cmd";
            File.WriteAllText(Path.Combine(CmdDir, name), command);
        }

        public static string LastEvidence()
        {
            string f = Path.Combine(Settings.DataDir, "guard.log");
            if (!File.Exists(f)) return "";
            string last = "";
            foreach (string l in File.ReadLines(f)) if (l.Contains("KILL-SWITCH")) last = l;
            return last;
        }

        public static List<string> Killed()
        {
            var list = new List<string>();
            string f = Path.Combine(Settings.DataDir, "killed.txt");
            if (File.Exists(f))
                foreach (string l in File.ReadAllLines(f)) if (l.Trim().Length > 0) list.Add(l.Trim());
            return list;
        }
    }

    // ---------- Snapshot model and monitor (runs doctor -Json off the UI thread) ----------
    internal enum Level { Ok, Warn, Bad, Pause, Info }

    internal sealed class Row
    {
        public string Name, Sub, Val, Hint, Fix, FixLabel, Cc, Guide;
        public bool CcBad;
        public Level L;
    }

    internal sealed class Snapshot
    {
        public string State = "ON";   // ON, ATTENTION, PAUSED
        public string Summary = "";
        public string Network = "";   // one-line network summary for the status bar
        public string Meta = "";
        public List<Row> Rows = new List<Row>();
        public List<string[]> Doctor = new List<string[]>(); // {level, name, msg}
        public List<string> Killed = new List<string>();
        public string Evidence = "";
        public DateTime At = DateTime.Now;
        public string Error;
    }

    internal sealed class Monitor
    {
        private readonly SynchronizationContext _ctx;
        private readonly Func<Settings> _settings;
        private bool _busy;
        private bool _pending;
        private bool _pendingFull;
        private List<Dictionary<string, object>> _lastItems;
        public Snapshot Last;
        public event Action<Snapshot> Updated;

        public Monitor(Func<Settings> settings)
        {
            _ctx = SynchronizationContext.Current ?? new SynchronizationContext();
            _settings = settings;
        }

        public bool Busy { get { return _busy; } }

        public void RefreshNow() { RefreshNow(false); }

        // fast = reuse the last doctor run and only re-read guard state, pause and commands (returns in well under a second).
        // A request made while a refresh is running is queued, so the last request is never lost.
        public void RefreshNow(bool fast)
        {
            if (_busy) { _pending = true; if (!fast) _pendingFull = true; return; }
            _busy = true;
            Settings s = _settings();
            bool useCache = fast && _lastItems != null;
            List<Dictionary<string, object>> cache = useCache ? _lastItems : null;
            var t = new Thread(() =>
            {
                List<Dictionary<string, object>> items;
                Snapshot snap = Build(s, cache, out items);
                _ctx.Post(delegate
                {
                    _busy = false;
                    if (items != null) _lastItems = items;
                    Last = snap;
                    var h = Updated;
                    if (h != null) h(snap);
                    if (_pending)
                    {
                        bool full = _pendingFull;
                        _pending = false; _pendingFull = false;
                        RefreshNow(!full);
                    }
                }, null);
            });
            t.IsBackground = true;
            t.Start();
        }

        // Pause state from the pause file: "until=<UTC ISO>" or "forever". Plain text (older builds) means indefinite.
        internal static bool ReadPause(out DateTime until)
        {
            until = DateTime.MaxValue;
            string p = Path.Combine(Settings.DataDir, "paused");
            if (!File.Exists(p)) return false;
            string raw = (File.ReadAllText(p) ?? "").Trim();
            if (raw.StartsWith("until=", StringComparison.Ordinal))
            {
                DateTime u;
                if (DateTime.TryParse(raw.Substring(6), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out u))
                {
                    if (u.ToUniversalTime() <= DateTime.UtcNow) return false;   // expired; the guard removes the file within a second
                    until = u.ToLocalTime();
                }
            }
            return true;
        }

        private static Snapshot Build(Settings s, List<Dictionary<string, object>> cached, out List<Dictionary<string, object>> itemsOut)
        {
            var snap = new Snapshot();
            itemsOut = null;
            DateTime pauseUntil;
            bool paused = ReadPause(out pauseUntil);
            snap.Killed = Commands.Killed();
            snap.Evidence = Commands.LastEvidence();
            string script = Path.Combine(s.ToolsDir, "doctor.ps1");
            if (cached == null && !File.Exists(script))
            {
                snap.Error = "doctor.ps1 not found in " + s.ToolsDir;
                snap.State = "ATTENTION"; snap.Summary = snap.Error; snap.Meta = "setup needed";
                return snap;
            }

            List<Dictionary<string, object>> items = cached;
            if (items == null)
            {
                string json = RunDoctor(script);
                if (string.IsNullOrWhiteSpace(json))
                {
                    snap.Error = "doctor returned no data";
                    snap.State = "ATTENTION"; snap.Summary = snap.Error; snap.Meta = "";
                    return snap;
                }
                if (json.TrimStart().StartsWith("{")) json = "[" + json + "]";
                items = new List<Dictionary<string, object>>();
                foreach (object o in new JavaScriptSerializer().Deserialize<object[]>(json))
                    items.Add((Dictionary<string, object>)o);
                itemsOut = items;
            }

            foreach (var d in items)
                snap.Doctor.Add(new[] { Str(d, "level"), Str(d, "name"), Str(d, "msg") });

            snap.Rows = BuildRows(items, s, paused, snap.Killed);
            try
            {
                string cc = Actions.ExitCountry(snap);
                if (!string.IsNullOrEmpty(cc)) File.WriteAllText(Path.Combine(Settings.DataDir, "exit-country.txt"), cc);
            }
            catch (Exception) { }

            int ok = 0;
            Row firstBad = null;
            foreach (var r in snap.Rows)
            {
                if (r.L == Level.Ok) ok++;
                else if (firstBad == null && (r.L == Level.Bad || r.L == Level.Warn)) firstBad = r;
            }
            snap.Meta = ok + " of " + snap.Rows.Count + " OK";

            snap.Network = NetworkLine(snap.Rows, s, snap.Killed.Count);

            if (!Actions.GuardFresh())
            {
                snap.State = "STOPPED";
                snap.Summary = "Guard is stopped. Nothing is enforced: no kill-switch, no IPv6 or DNS changes. Start it to protect again.";
            }
            else if (paused)
            {
                snap.State = "PAUSED";
                string until = pauseUntil == DateTime.MaxValue ? "until you resume" : "until " + pauseUntil.ToString("HH:mm");
                snap.Summary = "Guard is paused " + until + ". IPv6, DNS, Shecan, kill-switch and UDP blocks are released. Fail-closed rules stay on, so protected apps still need the tunnel. Resume to protect again.";
            }
            else if (snap.Killed.Count > 0)
            {
                snap.State = "BLOCKED";
                snap.Summary = string.Join(", ", snap.Killed) + " traffic is closed until you unblock it. Other apps keep running.";
            }
            else if (firstBad != null)
            {
                snap.State = "ATTENTION";
                snap.Summary = firstBad.Name + ": " + firstBad.Sub + (firstBad.Hint != null ? " · " + firstBad.Hint : "");
            }
            else
            {
                snap.State = "ON";
                snap.Summary = "Agent traffic goes through the tunnel. No IPv6 or DNS leak found.";
            }
            return snap;
        }

        // One-line network summary built from the same check rows the dashboard shows.
        private static string NetworkLine(List<Row> rows, Settings s, int killedCount)
        {
            Func<string, string> val = name =>
            {
                foreach (var r in rows) if (r.Name == name) return r.Val ?? "?";
                return "?";
            };
            string ks = !s.KillSwitch ? "off" : (killedCount > 0 ? killedCount + " blocked" : "on");
            return "Tunnel " + val("Tunnel") + "  |  IPv6 " + val("IPv6") + "  |  DNS " + val("DNS on adapters")
                + "  |  Shecan " + val("Shecan service") + "  |  Kill-switch " + ks + "  |  Exceptions " + s.DirectDomains.Count;
        }

        private static List<Row> BuildRows(List<Dictionary<string, object>> items, Settings s, bool paused, List<string> killed)
        {
            var rows = new List<Row>();
            Func<string, Dictionary<string, object>> find = prefix =>
            {
                foreach (var d in items) if (Str(d, "name").StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return d;
                return null;
            };
            Func<Dictionary<string, object>, Level> lv = d => d == null ? Level.Bad : ToLevel(Str(d, "level"));
            Func<Level, Level, Level> worst = (a, b) => (Rank(a) >= Rank(b)) ? a : b;

            // Kill-switch rows first: they are the most urgent
            foreach (string name in killed)
            {
                rows.Add(new Row
                {
                    Name = "Blocked: " + name, L = Level.Bad, Val = "Blocked",
                    Sub = "Kill-switch cut outbound traffic (bypass seen)",
                    Hint = "Fix the tunnel, then unblock", Fix = "unblock:" + name, FixLabel = "Unblock"
                });
            }

            var sb = find("sing-box running"); var tun = find("TUN adapter");
            var tunL = worst(lv(sb), lv(tun));
            rows.Add(new Row
            {
                Name = "Tunnel", L = tunL, Val = tunL == Level.Ok ? "Up" : "Down",
                Sub = tunL == Level.Ok ? "sing-box running · TUN up" : "sing-box or TUN not ready",
                Hint = tunL == Level.Ok ? null : "Start v2rayN and enable TUN", Guide = tunL == Level.Ok ? null : "1. Open v2rayN.\n2. Start a server.\n3. Turn on TUN mode.\n4. Press Refresh here."
            });

            var px = find("proxy ");
            rows.Add(new Row
            {
                Name = "Local proxy", L = lv(px), Sub = s.Proxy,
                Val = lv(px) == Level.Ok ? "Listening" : "Not listening",
                Hint = lv(px) == Level.Ok ? null : "Start v2rayN or fix the port in Settings"
            });

            var r4a = find("IPv4 route 8.8.8.8"); var r4b = find("IPv4 route 142");
            var r4L = worst(lv(r4a), lv(r4b));
            rows.Add(new Row
            {
                Name = "IPv4 route", L = r4L, Val = r4L == Level.Ok ? "Via TUN" : "Not via TUN",
                Sub = "Default route goes through TUN",
                Hint = r4L == Level.Ok ? null : "Enable TUN in v2rayN"
            });

            var r6 = find("IPv6 route"); var a6 = find("IPv6 on adapters");
            var r6L = worst(lv(r6), lv(a6));
            bool v6Ok = r6L == Level.Ok;
            rows.Add(new Row
            {
                Name = "IPv6", L = r6L, Val = v6Ok ? "Blocked" : "Enabled",
                Sub = v6Ok ? "No route · off on physical adapters" : (a6 == null ? "" : Str(a6, "msg")),
                Hint = v6Ok ? null : "Turn IPv6 off on physical adapters",
                Fix = v6Ok ? null : "ipv6-off", FixLabel = "Disable IPv6"
            });

            var dns = find("DNS on adapters");
            bool dnsOk = lv(dns) == Level.Ok;
            rows.Add(new Row
            {
                Name = "DNS on adapters", L = lv(dns), Val = dnsOk ? "Clean" : "Direct",
                Sub = dns == null ? "" : Str(dns, "msg"),
                Hint = dnsOk ? null : "Use the tunnel resolver for these adapters",
                Fix = dnsOk ? null : "dns-tunnel", FixLabel = "Use tunnel DNS"
            });

            var sh = find("Shecan service");
            bool shRunning = (sh != null && Str(sh, "msg").IndexOf("Running", StringComparison.OrdinalIgnoreCase) >= 0) || lv(sh) == Level.Bad;
            rows.Add(new Row
            {
                Name = "Shecan service", L = shRunning ? Level.Bad : Level.Ok, Val = shRunning ? "Running" : "Stopped",
                Sub = shRunning ? "Running - DNS can bypass the tunnel" : "Stopped on purpose",
                Hint = shRunning ? "Stop it so DNS stays in the tunnel" : null,
                Fix = shRunning ? "shecan-stop" : null, FixLabel = "Stop Shecan"
            });

            var ex = find("exit IP");
            string exMsg = ex == null ? "" : Str(ex, "msg");
            string ip = exMsg, cc = "";
            int sp = exMsg.IndexOf(" / ", StringComparison.Ordinal);
            if (sp > 0) { ip = exMsg.Substring(0, sp); cc = exMsg.Substring(sp + 3).Split(' ')[0]; }
            rows.Add(new Row
            {
                Name = "Egress IP", L = (ex == null || lv(ex) == Level.Warn) ? Level.Warn : (lv(ex) == Level.Info ? Level.Info : Level.Ok),
                Val = string.IsNullOrEmpty(cc) ? "Unknown" : cc, Sub = ip
            });

            var ag = find("agent connections");
            string agMsg = ag == null ? "" : Str(ag, "msg");
            var agRow = new Row { Name = "Antigravity connections" };
            if (killed.Contains("Antigravity"))
            {
                agRow.L = Level.Bad; agRow.Val = "Blocked"; agRow.Sub = "Kill-switch is blocking Antigravity";
                agRow.Hint = "Unblock below when the tunnel is fixed";
            }
            else if (ag == null || agMsg.IndexOf("no agent app", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                agRow.L = Level.Info; agRow.Val = "Not running"; agRow.Sub = "Start Antigravity to check its connections";
            }
            else if (lv(ag) == Level.Ok)
            {
                agRow.L = Level.Ok; agRow.Val = agMsg.Split(' ')[0] + " · all via TUN"; agRow.Sub = "All routed through TUN";
            }
            else
            {
                agRow.L = Level.Bad; agRow.Val = "Bypass found"; agRow.Sub = agMsg;
                agRow.Hint = "Kill-switch blocks it automatically";
            }
            rows.Add(agRow);

            var eg = find("exit IP");
            string egMsg = eg == null ? "" : Str(eg, "msg");
            int q = egMsg.IndexOf(" / ", StringComparison.Ordinal);
            foreach (var r in rows)
            {
                if (r.Name != "Egress IP") continue;
                r.Name = "Exit IP and country";
                if (q > 0)
                {
                    r.Val = egMsg.Substring(0, q);
                    r.Cc = egMsg.Substring(q + 3).Split(' ')[0];
                }
                r.CcBad = !string.IsNullOrEmpty(r.Cc) && !s.Countries.Contains(r.Cc);
                r.Sub = r.CcBad ? "Exit country not in your allowed list" : "Exit country is in your allowed list";
                if (r.CcBad) { r.L = Level.Warn; r.Hint = "Connect through a server in an allowed country"; r.Fix = "open-countries"; r.FixLabel = "Edit list"; }
            }
            if (paused)
            {
                foreach (var r in rows)
                    if (r.Name == "IPv6" || r.Name == "DNS on adapters") { r.L = Level.Pause; r.Val = "Not enforced"; r.Sub = "Guard paused"; r.Fix = null; }
            }
            return rows;
        }

        private static string RunDoctor(string script)
        {
            try
            {
                var psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -Json")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(120000)) { try { p.Kill(); } catch (Exception) { } return ""; }
                    return output.Trim();
                }
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static string Str(Dictionary<string, object> d, string k)
        {
            object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : "";
        }

        private static Level ToLevel(string s)
        {
            switch (s) { case "OK": return Level.Ok; case "WARN": return Level.Warn; case "FAIL": return Level.Bad; default: return Level.Info; }
        }

        private static int Rank(Level l)
        {
            switch (l) { case Level.Bad: return 4; case Level.Warn: return 3; case Level.Pause: return 2; case Level.Info: return 1; default: return 0; }
        }
    }
}














