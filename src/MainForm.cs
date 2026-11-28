// The main window: menu bar, command box, read-only information fields,
// tuner controls and the history of everything that was said.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace FmDxAccessible
{
    partial class MainForm : Form
    {
        public const string Version = "0.1.0";
        public static string UserAgent => "fm-dx-accessible/" + Version;

        readonly StartOptions options;
        readonly Settings settings;
        TunerConnection conn;
        string url;

        TextBox cmdBox, freqBox, stationBox, rtBox, songBox, txBox, sigBox, serverBox, history;
        TrackBar volume;
        Button playButton;
        ComboBox antennaBox, bwBox, agcBox;
        CheckBox imsCheck, eqCheck, stereoCheck;
        Label speechTarget;
        bool updating;   // true while the program, not the user, changes a control

        readonly List<string> typed = new List<string>();
        int typedPos;
        string lastCommand = "";

        public MainForm(StartOptions options, Settings settings)
        {
            this.options = options;
            this.settings = settings;
            if (options.Quiet) foreach (var k in settings.Announce.Keys.ToList()) settings.Announce[k] = false;
            Text = "FM-DX Accessible";
            Font = Ui.Font;
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(860, 720);
            MinimumSize = new Size(600, 500);
            KeyPreview = false;

            BuildActions();
            BuildLayout();
            BuildMenu();

            Shown += (s, e) => Start();
            FormClosing += (s, e) => { conn?.Disconnect(); UnregisterHotkeys(); settings.Save(); };
        }

        // ---------- layout ----------

        TextBox ReadOnlyField(string label, TableLayoutPanel t, ref int tab)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, TabIndex = tab++, Margin = new Padding(3, 8, 3, 3) };
            var b = new TextBox { ReadOnly = true, TabIndex = tab++, Dock = DockStyle.Fill, AccessibleName = Ui.Plain(label).TrimEnd(':'), BackColor = SystemColors.Window };
            t.Controls.Add(l);
            t.Controls.Add(b);
            return b;
        }

        T Field<T>(string label, T control, TableLayoutPanel t, ref int tab) where T : Control
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, TabIndex = tab++, Margin = new Padding(3, 8, 3, 3) };
            control.TabIndex = tab++;
            control.AccessibleName = Ui.Plain(label).TrimEnd(':');
            if (control.Dock == DockStyle.None) control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            t.Controls.Add(l);
            t.Controls.Add(control);
            return control;
        }

        void BuildLayout()
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(8), AutoScroll = true };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            int tab = 0;

            cmdBox = Field("&Command:", new TextBox { Dock = DockStyle.Fill }, t, ref tab);
            freqBox = ReadOnlyField("Frequency:", t, ref tab);
            stationBox = ReadOnlyField("Station:", t, ref tab);
            rtBox = ReadOnlyField("RadioText:", t, ref tab);
            songBox = ReadOnlyField("Now playing:", t, ref tab);
            txBox = ReadOnlyField("Transmitter:", t, ref tab);
            sigBox = ReadOnlyField("Signal:", t, ref tab);
            serverBox = ReadOnlyField("Server:", t, ref tab);

            volume = Field("&Volume:", new TrackBar { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, TickFrequency = 10, Value = settings.Volume, Dock = DockStyle.Fill }, t, ref tab);

            t.Controls.Add(new Label { Text = "", AutoSize = true });
            playButton = new Button { Text = "&Play", AutoSize = true, TabIndex = tab++, Anchor = AnchorStyles.Left };
            t.Controls.Add(playButton);

            antennaBox = Field("A&ntenna:", new AccessibleComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 }, t, ref tab);
            bwBox = Field("&Bandwidth:", new AccessibleComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 }, t, ref tab);
            agcBox = Field("A&GC:", new AccessibleComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 }, t, ref tab);
            foreach (var a in Profiles.Agc) agcBox.Items.Add(a.Label);

            var checks = new FlowLayoutPanel { AutoSize = true, TabIndex = tab++, WrapContents = false, Anchor = AnchorStyles.Left };
            imsCheck = new CheckBox { Text = "i&MS", AutoSize = true, TabIndex = 0 };
            eqCheck = new CheckBox { Text = "&EQ", AutoSize = true, TabIndex = 1 };
            stereoCheck = new CheckBox { Text = "Forced &stereo", AutoSize = true, TabIndex = 2 };
            checks.Controls.AddRange(new Control[] { imsCheck, eqCheck, stereoCheck });
            t.Controls.Add(new Label { Text = "", AutoSize = true });
            t.Controls.Add(checks);

            history = Field("Histor&y:", new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Height = 200, BackColor = SystemColors.Window }, t, ref tab);

            t.RowCount = (t.Controls.Count + 1) / 2;
            t.RowStyles.Clear();
            for (int i = 0; i < t.RowCount - 1; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // the history fills the rest

            speechTarget = new Label { Text = "", AutoSize = false, Size = new Size(1, 1), Location = new Point(0, 0), TabStop = false, AccessibleName = "Announcements" };
            Controls.Add(t);
            Controls.Add(speechTarget);
            Speech.NotificationTarget = speechTarget;

            cmdBox.KeyDown += CmdKeyDown;
            volume.ValueChanged += (s, e) =>
            {
                if (updating) return;
                settings.Volume = volume.Value;
                conn?.SetVolume(volume.Value);
            };
            playButton.Click += (s, e) => RunCommandSafely(() => Act("p"));
            antennaBox.SelectionChangeCommitted += (s, e) =>
            {
                if (updating || conn?.Data == null || antennaBox.SelectedIndex < 0) return;
                UserChanged();
                conn.SetAntenna(antennaBox.SelectedIndex);
            };
            bwBox.SelectionChangeCommitted += (s, e) =>
            {
                if (updating || conn?.Data == null || bwBox.SelectedIndex < 0) return;
                UserChanged();
                var items = Profiles.BandwidthProfile(conn.TunerInfo.TunerType);
                if (bwBox.SelectedIndex < items.Length) conn.SetBandwidth(items[bwBox.SelectedIndex]);
            };
            agcBox.SelectionChangeCommitted += (s, e) =>
            {
                if (updating || conn?.Data == null || agcBox.SelectedIndex < 0) return;
                UserChanged();
                conn.SetAgc(Profiles.Agc[agcBox.SelectedIndex].Value);
            };
            imsCheck.CheckedChanged += (s, e) => { if (!updating && conn?.Data != null && imsCheck.Checked != conn.Ims) { UserChanged(); conn.ToggleIms(); } };
            eqCheck.CheckedChanged += (s, e) => { if (!updating && conn?.Data != null && eqCheck.Checked != conn.Eq) { UserChanged(); conn.ToggleEq(); } };
            stereoCheck.CheckedChanged += (s, e) => { if (!updating && conn?.Data != null && stereoCheck.Checked != conn.ForcedStereo) { UserChanged(); conn.ToggleForcedStereo(); } };

            var refresh = new System.Windows.Forms.Timer { Interval = 700 };
            refresh.Tick += (s, e) => { if (fieldsDirty) RefreshFields(); };
            refresh.Start();
        }

        void CmdKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None)
            {
                e.Handled = e.SuppressKeyPress = true;
                var line = cmdBox.Text.Trim();
                cmdBox.Clear();
                if (line == "") line = lastCommand;
                else
                {
                    lastCommand = line;
                    if (typed.Count == 0 || typed[typed.Count - 1] != line) typed.Add(line);
                }
                typedPos = typed.Count;
                if (line != "") RunCommandSafely(() => RunLine(line));
            }
            else if (e.KeyCode == Keys.Up && e.Modifiers == Keys.None && typed.Count > 0)
            {
                e.Handled = e.SuppressKeyPress = true;
                typedPos = Math.Max(0, typedPos - 1);
                cmdBox.Text = typed[typedPos];
                cmdBox.SelectionStart = cmdBox.Text.Length;
            }
            else if (e.KeyCode == Keys.Down && e.Modifiers == Keys.None && typed.Count > 0)
            {
                e.Handled = e.SuppressKeyPress = true;
                typedPos = Math.Min(typed.Count, typedPos + 1);
                cmdBox.Text = typedPos < typed.Count ? typed[typedPos] : "";
                cmdBox.SelectionStart = cmdBox.Text.Length;
            }
        }

        void RunCommandSafely(Action a)
        {
            try { a(); }
            catch (Exception ex) { Say("Error: " + ex.Message); }
            // A command may change the control you are on (Ctrl+Y while on Antenna). The tuner
            // confirms a moment later, so for 2 seconds the focused control follows it too.
            syncFocusedUntil = DateTime.UtcNow.AddSeconds(2);
            fieldsDirty = true;
        }

        DateTime syncFocusedUntil = DateTime.MinValue;

        // The user changed a control themselves: stop moving the focused one.
        void UserChanged() => syncFocusedUntil = DateTime.MinValue;

        // ---------- output ----------

        int forceSpeech;   // > 0 while a global shortcut runs: always speak its result

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        bool InForeground()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        // A reply to something the user did: always spoken.
        void Say(string text)
        {
            AddHistory(text);
            if (InForeground() || forceSpeech > 0 || settings.SpeakInBackground) Speech.Speak(text);
        }

        // An automatic announcement.
        void SayAuto(string text)
        {
            AddHistory(text);
            if (InForeground() || settings.SpeakInBackground) Speech.Speak(text);
        }

        void AddHistory(string text)
        {
            TestLog?.Invoke(text);
            var line = text.Replace("\r", "").Replace("\n", " ") + "\r\n";
            if (history.Focused)
            {
                // Don't move the reading position of someone reviewing the history.
                int ss = history.SelectionStart, sl = history.SelectionLength;
                history.Text += line;
                history.Select(ss, sl);
            }
            else
            {
                if (history.TextLength > 200000) history.Text = history.Text.Substring(history.TextLength - 150000);
                history.AppendText(line);
            }
        }

        // ---------- fields ----------

        bool fieldsDirty = true;

        static void SetText(TextBox b, string s)
        {
            if (b.Text != s) b.Text = s;
        }

        void RefreshFields()
        {
            fieldsDirty = false;
            updating = true;
            try
            {
                var d = conn?.Data;
                if (d == null)
                {
                    SetText(freqBox, conn == null ? "Not connected" : "Waiting for tuner data");
                    foreach (var b in new[] { stationBox, rtBox, songBox, txBox, sigBox }) SetText(b, "");
                }
                else
                {
                    SetText(freqBox, FreqText(d.Num("freq")));
                    var ps = Clean(d.Str("ps"));
                    var pi = d.Str("pi");
                    SetText(stationBox, ps == "" && pi == "" ? "No RDS" : $"{(ps == "" ? "no name" : ps)}, PI {(pi == "" ? "none" : pi)}, {PtyText(d.Get("pty"))}");
                    var a = Clean(d.Str("rt0")); var b2 = Clean(d.Str("rt1"));
                    SetText(rtBox, a != "" && b2 != "" && a != b2 ? a + " / " + b2 : (a != "" ? a : b2));
                    SetText(songBox, SongText() ?? "");
                    SetText(txBox, StationText(d) ?? "");
                    SetText(sigBox, $"{SigText(d)}, {StereoText(d)}");
                }
                bool sync = DateTime.UtcNow < syncFocusedUntil;
                bool Free(Control c) => sync || !c.Focused;
                var ti = conn?.TunerInfo;
                if (conn == null) SetText(serverBox, "");
                else
                {
                    var bits = new List<string> { string.IsNullOrEmpty(ti?.TunerName) ? url : ti.TunerName };
                    if (d?.Get("users") != null) { var u = d.Str("users"); bits.Add($"{u} {(u == "1" ? "user" : "users")}"); }
                    if (conn.PingTime.HasValue) bits.Add($"ping {conn.PingTime} ms");
                    SetText(serverBox, string.Join(", ", bits));
                }

                playButton.Text = conn != null && conn.AudioPlaying ? "Sto&p" : "&Play";
                if (conn != null && volume.Value != conn.Volume) volume.Value = conn.Volume;

                // Combo boxes and check boxes follow the tuner, unless the user is on them.
                if (conn != null && ti != null)
                {
                    var names = ti.AntNames;
                    if (antennaBox.Items.Count != names.Count || !names.SequenceEqual(antennaBox.Items.Cast<string>()))
                    {
                        antennaBox.Items.Clear();
                        foreach (var n in names) antennaBox.Items.Add(n);
                    }
                    var bws = Profiles.BandwidthProfile(ti.TunerType);
                    if (bwBox.Items.Count != bws.Length || !bws.Select(x => x.Label).SequenceEqual(bwBox.Items.Cast<string>()))
                    {
                        bwBox.Items.Clear();
                        foreach (var x in bws) bwBox.Items.Add(x.Label);
                    }
                    if (d != null)
                    {
                        int ant = conn.CurrentAntenna;
                        if (Free(antennaBox) && ant >= 0 && ant < antennaBox.Items.Count) antennaBox.SelectedIndex = ant;
                        int bwi = Array.FindIndex(bws, x => x.Value == (int)(d.Num("bw") ?? 0));
                        if (Free(bwBox) && bwi >= 0) bwBox.SelectedIndex = bwi;
                        int agci = Array.FindIndex(Profiles.Agc, x => x.Value == (int)(d.Num("agc") ?? 0));
                        if (Free(agcBox) && agci >= 0) agcBox.SelectedIndex = agci;
                        if (Free(imsCheck)) imsCheck.Checked = conn.Ims;
                        if (Free(eqCheck)) eqCheck.Checked = conn.Eq;
                        if (Free(stereoCheck)) stereoCheck.Checked = conn.ForcedStereo;
                    }
                }
                Text = conn == null ? "FM-DX Accessible" : $"FM-DX Accessible - {(string.IsNullOrEmpty(ti?.TunerName) ? url : ti.TunerName)}";
            }
            finally { updating = false; }
        }

        // ---------- start ----------

        void Start()
        {
            cmdBox.Focus();
            if (settings.GlobalHotkeys) RegisterHotkeys();
            AddHistory("FM-DX Accessible " + Version + ". Type h and press Enter for the commands, or use the menus. Speech: " + Speech.Engine() + ".");
            if (options.Help) { ShowCommandHelp(); }
            string start = null;
            if (!string.IsNullOrEmpty(options.Url))
            {
                start = Web.ToServerUrl(options.Url);
                if (start == null) Say("The address given with --url is not valid.");
            }
            else if (!options.NoResume && Web.IsValidUrl(settings.LastUrl)) start = settings.LastUrl;
            if (start != null) ConnectTo(start);
            else BeginInvoke(new Action(() => OpenServers(new string[0])));
        }
    }

    class StartOptions
    {
        public string Url;
        public bool AutoPlay, NoResume, Quiet, Debug, Help;

        public static StartOptions Parse(string[] args)
        {
            var o = new StartOptions();
            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i];
                var eq = a.IndexOf('=');
                var name = (eq > 0 ? a.Substring(0, eq) : a).TrimStart('-', '/').ToLowerInvariant();
                switch (name)
                {
                    case "url": o.Url = eq > 0 ? a.Substring(eq + 1) : (i + 1 < args.Length ? args[++i] : null); break;
                    case "auto-play": case "autoplay": o.AutoPlay = true; break;
                    case "no-resume": o.NoResume = true; break;
                    case "quiet": o.Quiet = true; break;
                    case "debug": o.Debug = true; break;
                    case "help": case "h": case "?": o.Help = true; break;
                }
            }
            return o;
        }
    }
}
