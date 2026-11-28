// Small standard dialogs: ask for a value, show read-only text, pick a server.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FmDxAccessible
{
    static class Ui
    {
        public static Font Font => new Font("Segoe UI", 10.5f);

        public static string Plain(string label) => label.Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");
    }

    class AskDialog : Form
    {
        readonly TextBox box;

        public string Value => box.Text.Trim();

        public AskDialog(string title, string prompt, string value)
        {
            Text = title;
            Font = Ui.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(440, 130);

            var label = new Label { Text = prompt, AutoSize = false, Bounds = new Rectangle(12, 10, 416, 24), TabIndex = 0 };
            box = new TextBox { Bounds = new Rectangle(12, 38, 416, 28), Text = value ?? "", TabIndex = 1, AccessibleName = Ui.Plain(prompt) };
            var ok = new Button { Text = "OK", Bounds = new Rectangle(252, 86, 84, 32), DialogResult = DialogResult.OK, TabIndex = 2 };
            var cancel = new Button { Text = "Cancel", Bounds = new Rectangle(344, 86, 84, 32), DialogResult = DialogResult.Cancel, TabIndex = 3 };
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { label, box, ok, cancel });
            Shown += (s, e) => { box.Focus(); box.SelectAll(); };
        }

        public static string Ask(IWin32Window owner, string title, string prompt, string value = "")
        {
            using (var d = new AskDialog(title, prompt, value))
                return d.ShowDialog(owner) == DialogResult.OK && d.Value != "" ? d.Value : null;
        }
    }

    class TextDialog : Form
    {
        public TextDialog(string title, string text)
        {
            Text = title;
            Font = Ui.Font;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ClientSize = new Size(760, 560);
            var box = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n"), Dock = DockStyle.Fill,
                AccessibleName = title, TabIndex = 0, BackColor = SystemColors.Window,
            };
            var close = new Button { Text = "Close", Dock = DockStyle.Bottom, Height = 36, DialogResult = DialogResult.Cancel, TabIndex = 1 };
            CancelButton = close;
            Controls.Add(box);
            Controls.Add(close);
            Shown += (s, e) => { box.Focus(); box.Select(0, 0); };
        }

        public static void Show(IWin32Window owner, string title, string text)
        {
            using (var d = new TextDialog(title, text)) d.ShowDialog(owner);
        }
    }

    class ServerDialog : Form
    {
        static List<ServerEntry> cache;

        readonly TextBox search;
        readonly CheckBox offline;
        readonly ListBox list;
        readonly Label status;
        readonly string current;
        List<ServerEntry> shown = new List<ServerEntry>();

        public string ChosenUrl { get; private set; }

        public ServerDialog(string query, bool includeOffline, string currentUrl)
        {
            current = (currentUrl ?? "").TrimEnd('/').ToLowerInvariant();
            Text = "Choose a server";
            Font = Ui.Font;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ClientSize = new Size(760, 560);
            AutoScaleMode = AutoScaleMode.Font;

            var lSearch = new Label { Text = "&Search:", AutoSize = true, Location = new Point(12, 14), TabIndex = 0 };
            search = new TextBox { Bounds = new Rectangle(90, 10, 380, 28), Text = query ?? "", TabIndex = 1, AccessibleName = "Search" };
            offline = new CheckBox { Text = "Include &offline servers", AutoSize = true, Location = new Point(486, 12), Checked = includeOffline, TabIndex = 2 };
            var lList = new Label { Text = "Ser&vers:", AutoSize = true, Location = new Point(12, 48), TabIndex = 3 };
            list = new ListBox
            {
                Bounds = new Rectangle(12, 72, 736, 400), TabIndex = 4, AccessibleName = "Servers",
                IntegralHeight = false, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            };
            status = new Label { AutoSize = false, Bounds = new Rectangle(12, 478, 736, 24), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            var connect = new Button { Text = "&Connect", Bounds = new Rectangle(476, 512, 84, 34), TabIndex = 5, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            var refresh = new Button { Text = "&Refresh list", Bounds = new Rectangle(566, 512, 100, 34), TabIndex = 6, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            var cancel = new Button { Text = "Cancel", Bounds = new Rectangle(672, 512, 76, 34), DialogResult = DialogResult.Cancel, TabIndex = 7, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            AcceptButton = connect;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { lSearch, search, offline, lList, list, status, connect, refresh, cancel });

            connect.Click += (s, e) => Choose();
            list.DoubleClick += (s, e) => Choose();
            refresh.Click += async (s, e) => { cache = null; await LoadServers(); };
            search.TextChanged += (s, e) => Fill(false);
            offline.CheckedChanged += (s, e) => Fill(false);
            search.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down && list.Items.Count > 0) { e.Handled = true; list.Focus(); if (list.SelectedIndex < 0) list.SelectedIndex = 0; }
            };
            Shown += async (s, e) => { list.Focus(); await LoadServers(); };
        }

        async Task LoadServers()
        {
            if (cache == null)
            {
                list.Items.Clear();
                list.Items.Add("Loading the server list...");
                status.Text = "Loading the server list...";
                try { cache = await Web.FetchServers(); }
                catch (Exception ex)
                {
                    list.Items.Clear();
                    list.Items.Add("Could not load the server list.");
                    status.Text = "Could not load the server list: " + ex.Message;
                    Speech.Speak(status.Text);
                    return;
                }
                if (IsDisposed) return;
            }
            Fill(true);
        }

        static string Describe(ServerEntry e)
        {
            var parts = new List<string> { string.IsNullOrWhiteSpace(e.Name) ? "unnamed" : e.Name };
            if (e.Where != "") parts.Add(e.Where);
            if (!e.Online) parts.Add("offline");
            if (!string.IsNullOrEmpty(e.Tuner)) parts.Add(e.Tuner.ToUpperInvariant());
            return string.Join(", ", parts);
        }

        void Fill(bool selectCurrent)
        {
            if (cache == null) return;
            string keepUrl = !selectCurrent && list.SelectedIndex >= 0 && list.SelectedIndex < shown.Count ? shown[list.SelectedIndex].Url : null;
            shown = Web.FilterServers(cache, search.Text, !offline.Checked);
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var e in shown) list.Items.Add(Describe(e));
            if (shown.Count == 0) list.Items.Add("No servers match.");
            list.EndUpdate();
            string want = selectCurrent ? current : keepUrl?.TrimEnd('/').ToLowerInvariant();
            int idx = want == null ? -1 : shown.FindIndex(e => e.Url.TrimEnd('/').ToLowerInvariant() == want);
            list.SelectedIndex = idx >= 0 ? idx : (list.Items.Count > 0 ? 0 : -1);
            status.Text = $"{shown.Count} {(offline.Checked ? "" : "online ")}servers{(search.Text.Trim() != "" ? " matching \"" + search.Text.Trim() + "\"" : "")}.";
        }

        void Choose()
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= shown.Count) return;
            ChosenUrl = shown[i].Url;
            DialogResult = DialogResult.OK;
            Close();
        }

        public static Task<List<ServerEntry>> AllServers()
        {
            if (cache != null) return Task.FromResult(cache);
            return Web.FetchServers().ContinueWith(t => { cache = t.Result; return cache; }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
