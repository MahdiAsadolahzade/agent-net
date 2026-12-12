using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace AgentNet
{
    // Guard window: per-app status and controls, strict leak mode, browser checklist,
    // time-zone consistency note. Reads status.json written by the guard every 5 seconds.
    internal sealed class GuardForm : Form
    {
        private readonly Theme _t;
        private Settings _s;
        private readonly Action<Settings> _onSave;
        private readonly Panel _body = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
        private readonly System.Windows.Forms.Timer _poll = new System.Windows.Forms.Timer { Interval = 3000 };
        private readonly List<Dictionary<string, object>> _apps = new List<Dictionary<string, object>>();
        private readonly Dictionary<string, Rectangle> _unblockAt = new Dictionary<string, Rectangle>();
        private readonly ToggleSwitch _strict = new ToggleSwitch();
        private readonly List<Panel> _rowPanels = new List<Panel>();
        private readonly Label _tzNote = new Label();
        private readonly Label _stamp = new Label();
        private int _y;
        private const int W = 600;

        public GuardForm(Settings s, string exitCountry, Action<Settings> onSave)
        {
            _s = s.Clone();
            _onSave = onSave;
            _t = Theme.Get(s.Theme != "light");
            Text = "AgentNet guard";
            ClientSize = new Size(640, 620);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            BackColor = _t.Bg; ForeColor = _t.Text;
            Font = new Font("Segoe UI", 9.5f);
            Controls.Add(_body);
            _body.BackColor = _t.Bg;
            _strict.T = _t;
            _strict.BackColor = _t.Surface;
            _poll.Tick += (sender, e) => RefreshStatus();
            Shown += (sender, e) => { _poll.Start(); RefreshStatus(); };
            FormClosed += (sender, e) => _poll.Stop();
            Build(exitCountry);
        }

        private void Build(string exitCountry)
        {
            _body.Controls.Clear();
            _rowPanels.Clear();
            _y = 16;
            Title("Guard", "Protected apps, kill-switch and leak checks. Changes apply within a few seconds.");

            // Strict leak mode
            Card("Strict leak mode");
            var sm = Txt("Turn on every leak protection for all protected apps.", _y, 16, W - 80);
            _body.Controls.Add(sm);
            _strict.Location = new Point(W - 30, _y - 2);
            _strict.Checked = IsStrict();
            _strict.CheckedChanged += (sender, e) => { SetStrict(_strict.Checked); };
            _body.Controls.Add(_strict);
            _y += 26;
            var det = Txt("Fail-closed rules: protected apps can only leave through the tunnel, so they lose the network the moment it drops. Kill-switch, UDP block for every protected app, IPv6 off, Shecan stopped, DNS on the tunnel resolver. It never changes the language or any browser setting. The time zone is changed only when you confirm it before an app starts.", _y, 16, W - 40, _t.Muted, 8.5f);
            _y += det.PreferredHeight + 14;

            // App table
            Card("Protected apps");
            var head = Txt("App", _y, 16, 200, _t.Muted, 8.5f);
            Txt("State", _y, 230, 90, _t.Muted, 8.5f);
            Txt("PIDs · TCP · UDP", _y, 330, 140, _t.Muted, 8.5f);
            _y += 20;
            foreach (var a in _s.Apps) AppRow(a);
            _y += 6;

            // Browser checklist
            Card("Browser leak checklist (manual)");
            Bullet("WebRTC can reveal the real IP through UDP. Set the browser policy WebRtcIPHandlingPolicy to disable_non_proxied_udp (Chrome/Edge enterprise policy). AgentNet cannot change this for you.");
            Bullet("Chrome: Settings → Privacy and security → Security → Use secure DNS. Turn it off or keep it on a resolver that goes through the tunnel.");
            Bullet("Keep the browser on the system proxy or on the protected list, so its traffic is covered by the kill-switch.");
            _y += 6;

            // Time-zone consistency (warning only)
            Card("Time zone and exit country");
            string tz = TimeZoneInfo.Local.DisplayName;
            _tzNote.Text = string.IsNullOrEmpty(exitCountry)
                ? "Exit country is unknown. Run Refresh on the dashboard."
                : "Time zone: " + tz + ". Exit country: " + exitCountry + ". If they do not match, AgentNet asks before it changes the time zone.";
            _tzNote.Location = new Point(16, _y);
            _tzNote.Size = new Size(W - 32, 36);
            _tzNote.ForeColor = _t.Muted;
            _body.Controls.Add(_tzNote);
            _y += 44;
            _stamp.Location = new Point(16, _y);
            _stamp.AutoSize = true;
            _stamp.ForeColor = _t.Muted;
            _stamp.Font = new Font("Segoe UI", 8.5f);
            _body.Controls.Add(_stamp);
            _y += 28;
            _body.AutoScrollMinSize = new Size(0, _y);
        }

        private void AppRow(AppGroup a)
        {
            var row = new Panel { Location = new Point(12, _y), Size = new Size(W, 52), BackColor = _t.Surface, Tag = a.Name };
            var name = new Label { Text = a.Name, Location = new Point(4, 6), AutoSize = true, ForeColor = _t.Text, Font = new Font("Segoe UI Semibold", 10f) };
            var procs = new Label { Text = a.Procs, Location = new Point(4, 28), AutoSize = true, ForeColor = _t.Muted, Font = new Font("Consolas", 8.5f) };
            var state = new Label { Name = "state", Location = new Point(218, 16), AutoSize = true, ForeColor = _t.Muted, Font = new Font("Segoe UI Semibold", 9f) };
            var counts = new Label { Name = "counts", Location = new Point(318, 16), AutoSize = true, ForeColor = _t.Muted, Font = new Font("Consolas", 9f) };
            var on = new ToggleSwitch { T = _t, BackColor = _t.Surface, Checked = a.Enabled, Location = new Point(440, 14) };
            var udp = new ToggleSwitch { T = _t, BackColor = _t.Surface, Checked = a.UdpBlock, Location = new Point(490, 14) };
            var unblock = new Button { Text = "Unblock", Name = "unblock", Location = new Point(536, 11), Size = new Size(58, 26), FlatStyle = FlatStyle.Flat, Visible = false, Font = new Font("Segoe UI", 8.5f) };
            unblock.FlatAppearance.BorderSize = 1; unblock.BackColor = _t.BadBg; unblock.ForeColor = _t.Bad; unblock.FlatAppearance.BorderColor = _t.Bad;
            string key = a.Name;
            on.CheckedChanged += (sender, e) => { SetApp(key, x => x.Enabled = on.Checked); };
            udp.CheckedChanged += (sender, e) => { SetApp(key, x => x.UdpBlock = udp.Checked); };
            unblock.Click += (sender, e) => { Commands.Send("unblock:" + key); RefreshStatus(); };
            row.Controls.Add(name); row.Controls.Add(procs); row.Controls.Add(state); row.Controls.Add(counts);
            row.Controls.Add(on); row.Controls.Add(udp); row.Controls.Add(unblock);
            row.Tag = new object[] { a.Name, state, counts, unblock };
            _body.Controls.Add(row);
            _rowPanels.Add(row);
            _y += 56;
        }

        private void RefreshStatus()
        {
            string path = Path.Combine(Settings.DataDir, "status.json");
            if (!File.Exists(path)) { _stamp.Text = "guard status not available yet"; return; }
            Dictionary<string, object> st;
            try { st = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path)); }
            catch (Exception) { _stamp.Text = "guard status unreadable"; return; }
            _stamp.Text = "Guard updated " + DateTime.Now.ToString("HH:mm:ss") + " · " + (st.ContainsKey("paused") && (bool)st["paused"] ? "PAUSED" : "running");
            var byName = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            object raw;
            if (st.TryGetValue("apps", out raw) && raw is object[])
                foreach (object o in (object[])raw)
                {
                    var d = (Dictionary<string, object>)o;
                    byName[d["name"].ToString()] = d;
                }
            foreach (var row in _rowPanels)
            {
                var parts = (object[])row.Tag;
                string name = (string)parts[0];
                var state = (Label)parts[1];
                var counts = (Label)parts[2];
                var unblock = (Button)parts[3];
                Dictionary<string, object> d;
                if (!byName.TryGetValue(name, out d)) { state.Text = "Off"; state.ForeColor = _t.Muted; counts.Text = "-"; unblock.Visible = false; continue; }
                bool running = (bool)d["running"];
                bool killed = (bool)d["killed"];
                bool enabled = IsEnabled(name);
                if (!enabled) { state.Text = "Off"; state.ForeColor = _t.Muted; }
                else if (killed) { state.Text = "BLOCKED"; state.ForeColor = _t.Bad; }
                else if (!running) { state.Text = "Not running"; state.ForeColor = _t.Muted; }
                else { state.Text = "Protected"; state.ForeColor = _t.Ok; }
                counts.Text = d["pids"] + " · " + d["tcp"] + " · " + d["udp"];
                unblock.Visible = killed;
            }
        }

        private bool IsEnabled(string name)
        {
            foreach (var a in _s.Apps) if (a.Name == name) return a.Enabled;
            return false;
        }

        private bool IsStrict()
        {
            foreach (var a in _s.Apps) if (a.Enabled && !a.UdpBlock) return false;
            return _s.KillSwitch && _s.GuardIpv6 && _s.GuardShecan && _s.AutoFixDns;
        }

        private void SetStrict(bool on)
        {
            _s.KillSwitch = on; _s.GuardIpv6 = on; _s.GuardShecan = on; _s.AutoFixDns = on;
            foreach (var a in _s.Apps) a.UdpBlock = on;
            Save();
            Build(null);
        }

        private void SetApp(string name, Action<AppGroup> change)
        {
            foreach (var a in _s.Apps) if (a.Name == name) change(a);
            Save();
        }

        private void Save()
        {
            try { _s.Save(); _onSave(_s); }
            catch (Exception ex) { Dialogs.ShowError(this, "Could not save", "The guard settings were not saved.", ex.ToString(), _t); }
        }

        private void Title(string title, string sub)
        {
            _body.Controls.Add(new Label { Text = title, Location = new Point(16, _y), AutoSize = true, ForeColor = _t.Text, Font = new Font("Segoe UI Semibold", 15f) });
            _y += 30;
            _body.Controls.Add(new Label { Text = sub, Location = new Point(16, _y), AutoSize = true, ForeColor = _t.Muted, Font = new Font("Segoe UI", 9f) });
            _y += 34;
        }

        private void Card(string title)
        {
            _body.Controls.Add(new Label { Text = title, Location = new Point(16, _y), AutoSize = true, ForeColor = _t.Text, Font = new Font("Segoe UI Semibold", 11f) });
            _y += 30;
        }

        private Label Txt(string text, int y, int x, int width, Color? color = null, float size = 9.5f)
        {
            var l = new Label { Text = text, Location = new Point(x, y), MaximumSize = new Size(width, 0), AutoSize = true, ForeColor = color ?? _t.Text, Font = new Font("Segoe UI", size) };
            _body.Controls.Add(l);
            return l;
        }

        private void Bullet(string text)
        {
            var l = new Label { Text = "•  " + text, Location = new Point(16, _y), MaximumSize = new Size(W - 40, 0), AutoSize = true, ForeColor = _t.Muted, Font = new Font("Segoe UI", 8.5f) };
            _body.Controls.Add(l);
            _y += l.PreferredHeight + 6;
        }
    }
}


