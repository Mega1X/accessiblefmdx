// The action table. One entry per action: typed command names, menu item,
// shortcut keys and help text all come from here, so changing a command
// means editing one entry. Ported from the action table in accessible.js.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace FmDxAccessible
{
    class Choice
    {
        public string Label;
        public string[] Args;
        public bool Current;
    }

    class AppAction
    {
        public string Group;
        public string[] Keys = new string[0];            // typed command names
        public List<(string usage, string desc)> Help = new List<(string, string)>();
        public Action<string[]> Run;
        public string Label;                              // menu label; null = typed only
        public string Ask;                                // menu asks for a value with this prompt
        public Func<string> AskDefault;
        public Func<List<Choice>> Choices;               // menu shows a sub-menu of choices
        public Func<bool> Checked;                        // menu shows a tick
        public Keys Shortcut = System.Windows.Forms.Keys.None;
        public Keys Global = System.Windows.Forms.Keys.None;   // optional system-wide shortcut
        public Keys Also = System.Windows.Forms.Keys.None;     // an older shortcut that still works but isn't listed
        public Action MenuRun = null;                     // what the menu item does, if not Run([])
        public bool Separator;                            // menu separator before this item
    }

    partial class MainForm
    {
        static readonly string[] Groups = { "File", "Tuning", "Listening", "Information", "Tuner", "Announcements", "Help" };
        static readonly Dictionary<string, string> GroupMenuText = new Dictionary<string, string>
        {
            ["File"] = "&File", ["Tuning"] = "&Tuning", ["Listening"] = "&Listening", ["Information"] = "&Information",
            ["Tuner"] = "Tune&r", ["Announcements"] = "&Announcements", ["Help"] = "&Help",
        };

        static readonly Dictionary<string, string> AnnNames = new Dictionary<string, string>
        {
            ["freq"] = "Frequency after tuning", ["ps"] = "Station name", ["rt"] = "RadioText and songs",
            ["station"] = "Transmitter details", ["stereo"] = "Stereo and mono changes", ["conn"] = "Connection messages",
        };

        List<AppAction> actions;
        Dictionary<string, bool> announceBeforeOff;
        readonly Dictionary<string, AppAction> byKey = new Dictionary<string, AppAction>();
        readonly Dictionary<Keys, AppAction> byShortcut = new Dictionary<Keys, AppAction>();

        AppAction A(string group, string[] keys, Action<string[]> run) =>
            new AppAction { Group = group, Keys = keys ?? new string[0], Run = run };

        void BuildActions()
        {
            var K = System.Windows.Forms.Keys.Control;
            var S = System.Windows.Forms.Keys.Shift;
            var Alt = System.Windows.Forms.Keys.Alt;
            actions = new List<AppAction>
            {
                // ----- File: servers and the program -----
                new AppAction {
                    Group = "File", Keys = new[] { "servers", "m", "serverwin", "win" }, Label = "&Choose a server...", Shortcut = K | Keys.O,
                    Help = { ("servers", "open the server list. \"servers canada\" opens it already searched, \"servers all\" includes offline servers") },
                    Run = a => OpenServers(a),
                },
                new AppAction {
                    Group = "File", Keys = new[] { "connect", "go" }, Label = "Connect to an &address...", Shortcut = K | S | Keys.O,
                    Ask = "Server address, for example host:8080:",
                    Help = { ("connect 3", "connect to number 3 in the text list, or \"connect host:8080\"") },
                    Run = a => ConnectCommand(a),
                },
                new AppAction {
                    Group = "File", Keys = new[] { "list" },
                    Help = { ("list", "text list of servers in the history, 15 at a time. \"list canada\", \"list all london\"") },
                    Run = a => ListServers(a),
                },
                new AppAction {
                    Group = "File", Keys = new[] { "more", "n" },
                    Help = { ("more", "the next 15 servers from the text list") },
                    Run = a => ListMore(),
                },
                new AppAction {
                    Group = "File", Label = "Speak announcements when another program is in &front", Separator = true,
                    Checked = () => settings.SpeakInBackground,
                    Run = a => { settings.SpeakInBackground = !settings.SpeakInBackground; settings.Save(); Say($"Announcements in other programs {(settings.SpeakInBackground ? "on" : "off")}."); },
                },
                new AppAction {
                    Group = "File", Label = "&Global shortcuts, working in other programs", Checked = () => settings.GlobalHotkeys,
                    Run = a => ToggleGlobalHotkeys(),
                },
                new AppAction {
                    Group = "File", Keys = new[] { "q", "quit", "exit" }, Label = "E&xit", Shortcut = K | Keys.Q, Separator = true,
                    Help = { ("q", "exit") },
                    Run = a => Close(),
                },

                // ----- Tuning -----
                new AppAction {
                    Group = "Tuning", Keys = new[] { "t", "tune" }, Label = "&Frequency...", Shortcut = K | Keys.F,
                    Ask = "Frequency in MHz:", AskDefault = () => conn?.Data != null ? conn.Freq.ToString(CultureInfo.InvariantCulture) : "",
                    Help = { ("98.5", "type a number on its own to tune to it (985 also works)"), ("t 98.5", "the same, tune to a frequency") },
                    Run = a => TuneTo(a.FirstOrDefault()),
                },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "u", "up" }, Label = "Tune &up 0.1 MHz", Shortcut = Alt | Keys.PageUp, Also = K | Keys.Up, Global = K | Alt | Keys.PageUp, Separator = true,
                    Help = { ("up / u", "tune up 0.1 MHz. Add a step in MHz: \"up 0.01\", \"up 1\"") },
                    Run = a => TuneStep(+1, a.FirstOrDefault()),
                },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "d", "down", "dn" }, Label = "Tune &down 0.1 MHz", Shortcut = Alt | Keys.PageDown, Also = K | Keys.Down, Global = K | Alt | Keys.PageDown,
                    Help = { ("down / d", "tune down 0.1 MHz. \"down 0.01\", \"down 1\"") },
                    Run = a => TuneStep(-1, a.FirstOrDefault()),
                },
                new AppAction { Group = "Tuning", Label = "Tune up 0.01 MHz", Shortcut = Alt | S | Keys.PageUp, Also = K | S | Keys.Up, Run = a => TuneStep(+1, "0.01") },
                new AppAction { Group = "Tuning", Label = "Tune down 0.01 MHz", Shortcut = Alt | S | Keys.PageDown, Also = K | S | Keys.Down, Run = a => TuneStep(-1, "0.01") },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "x" }, Label = "Tune up 1 MHz", Shortcut = K | Keys.PageUp,
                    Help = { ("x / z", "tune up / down 1 MHz") },
                    Run = a => TuneStep(+1, "1"),
                },
                new AppAction { Group = "Tuning", Keys = new[] { "z" }, Label = "Tune down 1 MHz", Shortcut = K | Keys.PageDown, Run = a => TuneStep(-1, "1") },
                new AppAction {
                    Group = "Tuning", Keys = new[] { "r", "refresh" }, Label = "&Re-tune the current frequency", Shortcut = K | Keys.R, Separator = true,
                    Help = { ("r", "re-tune the current frequency") },
                    Run = a => { if (!NeedConn()) return; ResetSpoken(); conn.TuneToCurrent(); Say($"Re-tuning {FreqText(conn.Freq)}."); },
                },

                // ----- Listening -----
                new AppAction {
                    Group = "Listening", Keys = new[] { "p", "play", "stop" }, Label = "&Play audio", Shortcut = K | Keys.P, Global = K | Alt | Keys.P,
                    Checked = () => conn != null && conn.AudioPlaying,
                    Help = { ("p", "play or stop audio") },
                    Run = a => { if (conn == null) { NeedConn(); return; } conn.ToggleAudio(); Say(conn.AudioPlaying ? "Audio playing." : "Audio stopped."); fieldsDirty = true; },
                },
                new AppAction {
                    Group = "Listening", Keys = new[] { "vol", "v", "volume" }, Label = "&Volume...", Shortcut = K | S | Keys.V, Separator = true,
                    Ask = "Volume, 0 to 100:", AskDefault = () => (conn?.Volume ?? settings.Volume).ToString(),
                    Help = { ("vol", "say the volume. \"vol 50\" sets it (0 to 100), \"vol +\" and \"vol -\" change it by 5") },
                    Run = a => VolumeCommand(a.FirstOrDefault()),
                },
                new AppAction { Group = "Listening", Keys = new[] { "+", "=" }, Label = "Volume up 5", Shortcut = K | Keys.Oemplus, Global = K | Alt | Keys.Home, Run = a => VolumeCommand("+") },
                new AppAction { Group = "Listening", Keys = new[] { "-" }, Label = "Volume down 5", Shortcut = K | Keys.OemMinus, Global = K | Alt | Keys.End, Run = a => VolumeCommand("-") },
                new AppAction {
                    Group = "Listening", Keys = new[] { "mute", "0" }, Label = "&Mute", Shortcut = K | Keys.M,
                    Help = { ("mute", "set the volume to 0") },
                    Run = a => { if (conn == null) { NeedConn(); return; } SetVolume(0); Say("Muted, volume 0."); },
                },
                new AppAction {
                    Group = "Listening", Keys = new[] { "level" }, Label = "Audio &level", Shortcut = K | Keys.L, Separator = true,
                    Help = { ("level", "say the audio peak level") },
                    Run = a => LevelCommand(),
                },

                // ----- Information -----
                new AppAction {
                    Group = "Information", Keys = new[] { "s", "status" }, Label = "&Status", Shortcut = K | Keys.D1, Global = K | Alt | Keys.S,
                    Help = { ("s", "status: frequency, station, signal, stereo, users, ping") },
                    Run = a => Say(StatusText()),
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "ps" }, Label = "Station &name, PI and programme type", Shortcut = K | Keys.D2,
                    Help = { ("ps", "station name and PI code (the name is announced once after tuning; \"ps\" says it again)") },
                    Run = a =>
                    {
                        if (!NeedConn()) return;
                        var d = conn.Data;
                        var lps = Clean(conn.Rds?.LongPs);
                        Say($"PS: {Or(Clean(d.Str("ps")), "none")}. PI: {Or(d.Str("pi"), "none")}.{(lps != "" && lps != Clean(d.Str("ps")) ? $" Long PS: {lps}." : "")} Programme type: {PtyText(d.Get("pty"))}.");
                    },
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "rt", "text" }, Label = "&RadioText and song", Shortcut = K | Keys.D3, Global = K | Alt | Keys.T,
                    Help = { ("rt", "RadioText and RT+ (song title and artist)") },
                    Run = a =>
                    {
                        if (!NeedConn()) return;
                        string t1 = Clean(conn.Data.Str("rt0")), t2 = Clean(conn.Data.Str("rt1"));
                        if (t1 == "" && t2 == "") Say("No RadioText.");
                        if (t1 != "") Say("Text 1: " + t1);
                        if (t2 != "" && t2 != t1) Say("Text 2: " + t2);
                        var song = SongText();
                        if (song != null) Say($"RT+: {song}.");
                    },
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "station", "tx" }, Label = "&Transmitter details", Shortcut = K | Keys.D4,
                    Help = { ("station", "transmitter: name, location, distance, power") },
                    Run = a => { if (!NeedConn()) return; var s = StationText(conn.Data); Say(s != null ? $"Station: {s}." : "No transmitter information for this frequency."); },
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "sig", "signal" }, Label = "Si&gnal strength", Shortcut = K | Keys.D5,
                    Help = { ("sig", "signal strength") },
                    Run = a => { if (!NeedConn()) return; Say($"{SigText(conn.Data)}, {StereoText(conn.Data)}."); },
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "rds", "a" }, Label = "&All RDS details", Shortcut = K | Keys.D6,
                    Help = { ("rds", "every RDS detail, one per line") },
                    Run = a => { if (!NeedConn()) return; foreach (var l in RdsDetails()) Say(l); },
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "info", "server" }, Label = "Ser&ver and tuner information", Shortcut = K | Keys.D7,
                    Help = { ("info", "server: address, tuner, type, description, antennas") },
                    Run = a => InfoCommand(),
                },
                new AppAction {
                    Group = "Information", Keys = new[] { "watch" }, Label = "Signal &watch, every 2 seconds", Shortcut = K | Keys.W, Separator = true,
                    Checked = () => watchTimer != null,
                    Help = { ("watch", "say the signal every 2 seconds, for aiming an antenna. \"watch\" again stops") },
                    Run = a => WatchCommand(),
                },

                // ----- Tuner settings -----
                new AppAction {
                    Group = "Tuner", Keys = new[] { "ims", "[" }, Label = "i&MS", Shortcut = K | Keys.I, Checked = () => conn?.Data != null && conn.Ims,
                    Help = { ("ims / eq", "turn iMS / EQ on or off") },
                    Run = a => { if (!NeedConn()) return; conn.ToggleIms(); Say($"iMS {OnOff(conn.Ims)}."); },
                },
                new AppAction {
                    Group = "Tuner", Keys = new[] { "eq", "]" }, Label = "&EQ", Shortcut = K | Keys.E, Checked = () => conn?.Data != null && conn.Eq,
                    Run = a => { if (!NeedConn()) return; conn.ToggleEq(); Say($"EQ {OnOff(conn.Eq)}."); },
                },
                new AppAction {
                    Group = "Tuner", Keys = new[] { "f", "stereo", "forced" }, Label = "&Forced stereo", Shortcut = K | Keys.T, Checked = () => conn?.Data != null && conn.ForcedStereo,
                    Help = { ("f", "turn forced stereo on or off") },
                    Run = a => { if (!NeedConn()) return; conn.ToggleForcedStereo(); Say($"Forced stereo {OnOff(conn.ForcedStereo)}."); },
                },
                new AppAction {
                    Group = "Tuner", Keys = new[] { "ant", "antennas" },
                    Help = { ("ant", "list the antennas") },
                    Run = a => Say("Antennas: " + string.Join(", ", AntNames().Select((n, i) => $"{i + 1} {n}{(i == CurAntIndex() ? " (current)" : "")}")) + "."),
                },
                new AppAction {
                    Group = "Tuner", Keys = new[] { "y", "antenna" }, Label = "A&ntenna", Separator = true,
                    Choices = () => AntNames().Select((n, i) => new Choice { Label = n, Args = new[] { (i + 1).ToString() }, Current = i == CurAntIndex() }).ToList(),
                    Help = { ("y", "next antenna. \"y 2\" picks antenna 2") },
                    Run = a => AntennaCommand(a.FirstOrDefault()),
                },
                new AppAction { Group = "Tuner", Label = "Ne&xt antenna", Shortcut = K | Keys.Y, Run = a => AntennaCommand(null) },
                new AppAction {
                    Group = "Tuner", Keys = new[] { "bw", "b", "bandwidth" }, Label = "&Bandwidth",
                    Choices = () => Profiles.BandwidthProfile(conn?.TunerInfo.TunerType).Select((o, i) => new Choice { Label = o.Label, Args = new[] { (i + 1).ToString() }, Current = o.Value == (int)(conn?.Data.Num("bw") ?? 0) }).ToList(),
                    Help = { ("bw", "list bandwidths. \"bw 3\" picks number 3, \"bw auto\" picks Auto") },
                    Run = a => BandwidthCommand(a.FirstOrDefault()),
                },
                new AppAction {
                    Group = "Tuner", Keys = new[] { "agc", "g" }, Label = "A&GC",
                    Choices = () => Profiles.Agc.Select((o, i) => new Choice { Label = o.Label, Args = new[] { (i + 1).ToString() }, Current = o.Value == (int)(conn?.Data.Num("agc") ?? 0) }).ToList(),
                    Help = { ("agc", "list AGC modes. \"agc 2\" picks number 2") },
                    Run = a => AgcCommand(a.FirstOrDefault()),
                },
                new AppAction {
                    Group = "Tuner", Keys = new[] { "unit" }, Label = "Signal &unit", Separator = true,
                    Choices = () => new[] { "dBf", "dBuV", "dBm" }.Select(u => new Choice { Label = u, Args = new[] { u }, Current = u == settings.SignalUnit }).ToList(),
                    Help = { ("unit", "next signal unit (dBf, dBuV, dBm). \"unit dbm\" picks one") },
                    Run = a => UnitCommand(a.FirstOrDefault()),
                },
                new AppAction { Group = "Tuner", Label = "Next signal unit", Shortcut = K | Keys.U, Run = a => UnitCommand(null) },
                new AppAction {
                    Group = "Tuner", Keys = new[] { "cmd", "c" }, Label = "Send a raw tuner &command...", Shortcut = K | Keys.K, Separator = true,
                    Ask = "Raw command:",
                    Help = { ("cmd T98500", "send a raw command to the tuner") },
                    Run = a =>
                    {
                        if (conn == null) { NeedConn(); return; }
                        if (a.Length == 0) { Say("Type the command after cmd, for example: cmd T98500"); return; }
                        conn.SendRaw(string.Join(" ", a)); Say($"Sent {string.Join(" ", a)}.");
                    },
                },

                // ----- Announcements -----
                new AppAction {
                    Group = "Announcements", Keys = new[] { "announce", "ann" },
                    Help = { ("announce", "say which announcements are on"), ("announce off", "turn all off. \"announce on\" turns all on"), ("announce rt", "turn one on or off: freq, ps, rt, station, stereo, conn") },
                    Run = a => AnnounceCommand(a.FirstOrDefault()),
                },
            };

            foreach (var k in AnnNames.Keys)
            {
                var key = k;
                actions.Add(new AppAction
                {
                    Group = "Announcements", Label = AnnNames[key], Checked = () => settings.Announce[key],
                    Run = a => { settings.Announce[key] = !settings.Announce[key]; settings.Save(); Say($"{AnnNames[key]} {(settings.Announce[key] ? "on" : "off")}."); },
                });
            }
            actions.Add(new AppAction { Group = "Announcements", Label = "Turn all announcements o&n", Separator = true, Run = a => AnnounceCommand("on") });
            actions.Add(new AppAction { Group = "Announcements", Label = "Turn all announcements o&ff", Run = a => AnnounceCommand("off") });
            actions.Add(new AppAction
            {
                Group = "Announcements", Label = "Switch all announcements off or back on", Shortcut = K | S | Keys.A,
                Run = a =>
                {
                    if (settings.Announce.Values.Any(v => v))
                    {
                        announceBeforeOff = new Dictionary<string, bool>(settings.Announce);
                        AnnounceCommand("off");
                    }
                    else if (announceBeforeOff != null)
                    {
                        foreach (var kv in announceBeforeOff) settings.Announce[kv.Key] = kv.Value;
                        announceBeforeOff = null;
                        AnnounceCommand(null);
                    }
                    else AnnounceCommand("on");
                },
            });

            // ----- Help -----
            actions.Add(new AppAction
            {
                Group = "Help", Keys = new[] { "h", "help", "?" }, Label = "&Typed commands", Shortcut = Keys.F1,
                Help = { ("h / help", "this list of commands") },
                Run = a => ShowCommandHelp(),
            });
            actions.Add(new AppAction { Group = "Help", Label = "&Keyboard shortcuts", Run = a => ShowShortcutHelp() });
            actions.Add(new AppAction
            {
                Group = "Help", Keys = new[] { "menu" },
                Help = { ("menu", "go to the menu bar (Alt or F10 also does)") },
                Run = a => BeginInvoke(new Action(() => SendKeys.Send("{F10}"))),
            });
            actions.Add(new AppAction { Group = "Help", Label = "&About FM-DX Accessible", Separator = true, Run = a => ShowAbout() });

            foreach (var act in actions)
            {
                foreach (var k in act.Keys) byKey[k] = act;
                if (act.Shortcut != System.Windows.Forms.Keys.None) byShortcut[act.Shortcut] = act;
                if (act.Also != System.Windows.Forms.Keys.None) byShortcut[act.Also] = act;
            }
        }

        // Run an action as the menu does: ask for a value first if needed.
        void Invoke(AppAction act)
        {
            RunCommandSafely(() =>
            {
                if (act.MenuRun != null) { act.MenuRun(); return; }
                if (act.Ask != null)
                {
                    var v = AskDialog.Ask(this, Ui.Plain(act.Label).TrimEnd('.'), act.Ask, act.AskDefault?.Invoke() ?? "");
                    if (v != null) act.Run(new[] { v });
                    return;
                }
                act.Run(new string[0]);
            });
            fieldsDirty = true;
        }

        void Act(string key, params string[] args) => byKey[key].Run(args);

        // ---------- typed commands ----------

        static readonly Regex Joined = new Regex(@"^([a-z]+)([+\-]$|[+\-]?\d.*$)", RegexOptions.IgnoreCase);

        void RunLine(string line)
        {
            var parts = Regex.Split(line.Trim(), @"\s+").ToList();
            // A value can follow the command with no space when it starts with
            // a digit, + or -: "v70", "t98.5", "bw3", "vol+", "u0.01".
            var m = Joined.Match(parts[0]);
            if (m.Success) { parts.RemoveAt(0); parts.Insert(0, m.Groups[2].Value); parts.Insert(0, m.Groups[1].Value); }
            var cmd = parts[0].ToLowerInvariant();
            var args = parts.Skip(1).ToArray();

            // A bare number tunes, except 0, which mutes.
            if (cmd != "0" && Regex.IsMatch(cmd, @"^\d+([.,]\d+)?$")) { TuneTo(cmd); return; }

            if (!byKey.TryGetValue(cmd, out var act)) { Say($"Unknown command \"{cmd}\". Type h for help, or press Alt for the menus."); return; }
            act.Run(args);
            fieldsDirty = true;
        }

        string HelpText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Type a command in the Command box and press Enter. Enter on an empty box repeats the last command; Up and Down go through earlier commands.");
            sb.AppendLine("A number can follow a command with or without a space: \"v70\" and \"v 70\" both work.");
            sb.AppendLine("Every action is also in the menus (press Alt), most with a shortcut key. Help, Keyboard shortcuts lists them.");
            foreach (var g in Groups)
            {
                var lines = actions.Where(a => a.Group == g).SelectMany(a => a.Help).ToList();
                if (lines.Count == 0) continue;
                sb.AppendLine();
                sb.AppendLine(g == "File" ? "Servers and the program" : g == "Tuner" ? "Tuner settings" : g);
                foreach (var (usage, desc) in lines) sb.AppendLine("  " + usage.PadRight(14) + desc);
            }
            sb.AppendLine();
            sb.AppendLine("Starting options: FMDXAccessible.exe --url <address> --auto-play --no-resume --quiet --debug --help");
            sb.AppendLine("Settings are saved in " + Settings.FilePath);
            return sb.ToString();
        }

        void ShowCommandHelp() => TextDialog.Show(this, "Typed commands", HelpText());

        void ShowShortcutHelp()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Shortcut keys in the main window:");
            foreach (var g in Groups)
            {
                var list = actions.Where(a => a.Group == g && a.Shortcut != System.Windows.Forms.Keys.None).ToList();
                if (list.Count == 0) continue;
                sb.AppendLine();
                sb.AppendLine(g);
                foreach (var a in list) sb.AppendLine($"  {KeyText(a.Shortcut)}: {Ui.Plain(a.Label).TrimEnd('.')}");
            }
            sb.AppendLine();
            sb.AppendLine("Moving around the window: Tab and Shift+Tab. Alt with an underlined letter jumps to a control:");
            sb.AppendLine("  Alt+C command, Alt+V volume, Alt+P play or stop, Alt+N antenna, Alt+B bandwidth, Alt+G AGC,");
            sb.AppendLine("  Alt+M iMS, Alt+E EQ, Alt+S forced stereo, Alt+Y history.");
            sb.AppendLine();
            sb.AppendLine("Global shortcuts, when turned on in the File menu, work while you are in other programs:");
            foreach (var a in actions.Where(a => a.Global != System.Windows.Forms.Keys.None)) sb.AppendLine($"  {KeyText(a.Global)}: {Ui.Plain(a.Label).TrimEnd('.')}");
            sb.AppendLine("  Ctrl+Alt+F: bring this window to the front.");
            TextDialog.Show(this, "Keyboard shortcuts", sb.ToString());
        }

        void ShowAbout()
        {
            TextDialog.Show(this, "About FM-DX Accessible",
                "FM-DX Accessible " + Version + "\n\n" +
                "A screen-reader friendly client for fm-dx-webserver FM tuners.\n\n" +
                "Built on fm-dx-console by bkram (https://github.com/bkram/fm-dx-console). " +
                "Free software under the GNU General Public License, version 3.\n\n" +
                "Speech: " + Speech.Engine() + ". NVDA is reached through the NVDA Controller Client by NV Access (LGPL 2.1). " +
                "Audio decoding uses NAudio (MIT licence).");
        }

        public static string KeyText(Keys k)
        {
            var parts = new List<string>();
            if ((k & System.Windows.Forms.Keys.Control) != 0) parts.Add("Ctrl");
            if ((k & System.Windows.Forms.Keys.Alt) != 0) parts.Add("Alt");
            if ((k & System.Windows.Forms.Keys.Shift) != 0) parts.Add("Shift");
            var key = k & System.Windows.Forms.Keys.KeyCode;
            string name;
            switch (key)
            {
                case Keys.Oemplus: name = "Plus"; break;
                case Keys.OemMinus: name = "Minus"; break;
                case Keys.PageUp: name = "Page Up"; break;
                case Keys.PageDown: name = "Page Down"; break;
                default:
                    name = key >= Keys.D0 && key <= Keys.D9 ? ((int)(key - Keys.D0)).ToString() : key.ToString();
                    break;
            }
            parts.Add(name);
            return string.Join("+", parts);
        }

        // ---------- the menu bar ----------

        void BuildMenu()
        {
            var bar = new MainMenu();
            foreach (var g in Groups)
            {
                var top = new MenuItem(GroupMenuText[g]);
                bool first = true;
                foreach (var act in actions.Where(a => a.Group == g && a.Label != null))
                {
                    if (act.Separator && !first) top.MenuItems.Add("-");
                    first = false;
                    var item = new MenuItem(MenuText(act)) { Tag = act };
                    if (act.Choices != null)
                    {
                        item.MenuItems.Add(new MenuItem("(none)"));
                        item.Popup += (s, e) => FillChoices(item, act);
                    }
                    else item.Click += (s, e) => Invoke(act);
                    top.MenuItems.Add(item);
                }
                top.Popup += (s, e) =>
                {
                    foreach (MenuItem mi in top.MenuItems)
                        if (mi.Tag is AppAction a && a.Checked != null) mi.Checked = a.Checked();
                };
                bar.MenuItems.Add(top);
            }
            Menu = bar;
        }

        static string MenuText(AppAction a) =>
            a.Label + (a.Shortcut != System.Windows.Forms.Keys.None ? "\t" + KeyText(a.Shortcut) : "");

        void FillChoices(MenuItem parent, AppAction act)
        {
            parent.MenuItems.Clear();
            var choices = act.Choices();
            if (choices.Count == 0) { parent.MenuItems.Add(new MenuItem("Not connected") { Enabled = false }); return; }
            foreach (var c in choices)
            {
                var ch = c;
                var mi = new MenuItem(ch.Label.Replace("&", "&&")) { RadioCheck = true, Checked = ch.Current };
                mi.Click += (s, e) => { RunCommandSafely(() => act.Run(ch.Args)); fieldsDirty = true; };
                parent.MenuItems.Add(mi);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // On a combo box, Alt+Up and Alt+Down open and close its list, as everywhere in Windows.
            var key = keyData & System.Windows.Forms.Keys.KeyCode;
            if ((keyData & System.Windows.Forms.Keys.Modifiers) == System.Windows.Forms.Keys.Alt && (key == System.Windows.Forms.Keys.Up || key == System.Windows.Forms.Keys.Down) && ActiveControl is ComboBox)
                return base.ProcessCmdKey(ref msg, keyData);
            if (byShortcut.TryGetValue(keyData, out var act)) { Invoke(act); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
