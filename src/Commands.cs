// What the actions do, the descriptions they speak, the automatic
// announcements and the connection handling. Ported from accessible.js.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FmDxAccessible
{
    partial class MainForm
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---------- formatting helpers ----------

        static string Clean(string s) =>
            Regex.Replace(Regex.Replace(Regex.Replace(s ?? "", @"\[0x[0-9A-Fa-f]{2}\]", ""), @"[\x00-\x1f]", ""), @"\s+", " ").Trim();

        static string Or(string s, string fallback) => string.IsNullOrEmpty(s) ? fallback : s;

        static double? ConvertToFrequency(string input)
        {
            if (input == null) return null;
            var s = input.Trim().Replace(',', '.');
            if (s == "") return null;
            var m = Regex.Match(s, @"^[+\-]?(\d+\.?\d*|\.\d+)");
            if (!m.Success || !double.TryParse(m.Value, NumberStyles.Float, Inv, out var n) || n <= 0) return null;
            while (n >= 200) n /= 10;     // 985 -> 98.5, 10070 -> 100.7
            if (n < 64) n *= 10;          // 9.85 -> 98.5
            return Math.Round(n * 1000) / 1000;
        }

        static string FreqText(double? f)
        {
            if (!f.HasValue || f.Value == 0 || double.IsNaN(f.Value)) return "unknown frequency";
            var s = f.Value.ToString("0.000", Inv);
            s = Regex.Replace(s, "0{1,2}$", "");
            return s + " MHz";
        }

        static string UnitLabel(string u) => u == "dBuV" ? "dBuV" : u == "dBm" ? "dBm" : "dBf";
        static double ConvertSig(double dBf, string u) => u == "dBuV" ? dBf - 11.25 : u == "dBm" ? dBf - 120 : dBf;

        static string BwText(object bw)
        {
            if (bw == null || Json.ToStr(bw) == "") return "unknown";
            var n = Json.ToNum(bw);
            if (!n.HasValue) return Json.ToStr(bw);
            return n.Value == 0 ? "Auto" : $"{Math.Round(n.Value / 1000)} kHz";
        }

        static string PtyText(object p)
        {
            var n = Json.ToNum(p);
            if (!n.HasValue) return "none";
            int i = (int)n.Value;
            return $"{i}, {(i >= 0 && i < Profiles.PtyNames.Length ? Profiles.PtyNames[i] : "unknown")}";
        }

        static string OnOff(bool v) => v ? "on" : "off";

        string SigText(Dictionary<string, object> d)
        {
            var dBf = d.Num("sig");
            if (!dBf.HasValue) return "signal unknown";
            return $"signal {ConvertSig(dBf.Value, settings.SignalUnit).ToString("0.0", Inv)} {UnitLabel(settings.SignalUnit)}";
        }

        static string StereoText(Dictionary<string, object> d)
        {
            if (d == null) return "unknown";
            return d.Truthy("st") ? (d.Truthy("stForced") ? "stereo, forced" : "stereo") : "mono";
        }

        static string StationText(Dictionary<string, object> d)
        {
            var tx = d.Obj("txInfo") ?? new Dictionary<string, object>();
            if (tx.Str("tx") == "") return null;
            var parts = new List<string> { tx.Str("tx") };
            var loc = string.Join(", ", new[] { tx.Str("city"), tx.Str("itu") }.Where(x => x != ""));
            if (loc != "") parts.Add(loc);
            if (Json.IsTruthy(tx.Get("dist"))) parts.Add($"{tx.Str("dist")} km");
            var az = tx.Get("azi") ?? tx.Get("azimuth");
            if (Json.IsTruthy(az)) parts.Add($"bearing {Json.ToStr(az)} degrees");
            if (Json.IsTruthy(tx.Get("erp"))) parts.Add($"{tx.Str("erp")} kW");
            if (tx.Str("pol") != "") parts.Add($"polarisation {tx.Str("pol")}");
            return string.Join(", ", parts);
        }

        string SongText()
        {
            var tags = conn?.Rds?.RtPlus;
            if (tags == null) return null;
            var by = new List<KeyValuePair<int, string>>();
            foreach (var t in tags)
            {
                var s = Clean(t.Text);
                if (s == "") continue;
                by.RemoveAll(kv => kv.Key == t.ContentType);
                by.Add(new KeyValuePair<int, string>(t.ContentType, s));
            }
            if (by.Count == 0) return null;
            string Get(int ct) => by.Where(kv => kv.Key == ct).Select(kv => kv.Value).FirstOrDefault();
            var parts = new List<string>();
            if (Get(1) != null || Get(4) != null) parts.Add($"{Get(1) ?? "unknown title"} by {Get(4) ?? "unknown artist"}");
            foreach (var kv in by)
            {
                if (kv.Key == 1 || kv.Key == 4) continue;
                parts.Add($"{(Profiles.RtPlusLabels.TryGetValue(kv.Key, out var l) ? l : "tag " + kv.Key)}: {kv.Value}");
            }
            return string.Join(". ", parts);
        }

        string StatusText()
        {
            var d = conn?.Data;
            if (d == null) return url != null ? "Connected, waiting for tuner data." : "Not connected. Press Ctrl+O to choose a server.";
            var bits = new List<string> { FreqText(d.Num("freq")) };
            var ps = Clean(d.Str("ps"));
            if (ps != "") bits.Add(ps);
            bits.Add(SigText(d));
            bits.Add(StereoText(d));
            if (d.Get("users") != null) bits.Add($"{d.Str("users")} {(d.Str("users") == "1" ? "user" : "users")}");
            if (conn.PingTime.HasValue) bits.Add($"ping {conn.PingTime} ms");
            bits.Add(conn.AudioPlaying ? $"audio playing, volume {conn.Volume}" : "audio stopped");
            return string.Join(". ", bits) + ".";
        }

        List<string> RdsDetails()
        {
            var r = conn.Rds;
            var d = conn.Data ?? new Dictionary<string, object>();
            var lines = new List<string>();
            void Add(string label, string v) { if (!string.IsNullOrWhiteSpace(v)) lines.Add($"{label}: {v}"); }
            if (r != null)
            {
                Add("PI", r.Pi);
                Add("PS", Clean(r.Ps));
                Add("Long PS", Clean(r.LongPs));
                Add("PTY", PtyText(r.Pty));
                Add("PTYN", Clean(r.Ptyn));
                Add("RadioText A", Clean(r.RtA));
                Add("RadioText B", Clean(r.RtB));
                lines.Add($"Flags: {(r.Tp ? "TP on" : "TP off")}, {(r.Ta ? "TA on" : "TA off")}, {(r.Ms ? "music" : "speech")}");
                var di = new List<string>();
                if (r.DiStereo) di.Add("stereo");
                if (r.DiArtificialHead) di.Add("artificial head");
                if (r.DiCompressed) di.Add("compressed");
                if (r.DiDynamicPty) di.Add("dynamic PTY");
                Add("Decoder info", di.Count > 0 ? string.Join(", ", di) : "none");
                var unstable = r.StableFlags.Where(kv => !kv.Value).Select(kv => kv.Key).ToList();
                Add("Not yet stable", unstable.Count > 0 ? string.Join(", ", unstable) : "nothing, all stable");
                Add("Local time", Clean(r.LocalTime));
                Add("UTC time", Clean(r.UtcTime));
                Add("ECC", r.Ecc); Add("LIC", r.Lic); Add("PIN", r.Pin);
                if (r.AfList.Count > 0) Add($"Alternative frequencies ({r.AfList.Count})", string.Join(", ", r.AfList) + $", method {r.AfType}");
                var song = SongText();
                if (song != null) Add("RT+", song);
                if (r.Eon.Count > 0) Add("EON", string.Join("; ", r.Eon.Select(e => Clean(e.Ps) != "" ? $"{e.Pi} {Clean(e.Ps)}" : e.Pi)));
                if (r.OdaList.Count > 0) Add("ODA", string.Join(", ", r.OdaList.Select(o => o.Name ?? o.Aid)));
                var has = new List<string>();
                if (r.HasRtPlus) has.Add("RT+");
                if (r.HasEon) has.Add("EON");
                if (r.HasTmc) has.Add("TMC");
                if (r.HasOda) has.Add("ODA");
                if (has.Count > 0) Add("Carries", string.Join(", ", has));
                Add("Block error rate", r.Ber < 0 ? "not known yet" : r.Ber.ToString("0.#", Inv) + " percent");
                if (r.GroupStats.Count > 0) Add("Groups", string.Join(", ", r.GroupStats.Select(g => $"{g.Group} {g.Percent}%")));
            }
            else
            {
                Add("PI", d.Str("pi"));
                Add("PS", Clean(d.Str("ps")));
                Add("PTY", PtyText(d.Get("pty")));
                Add("RadioText A", Clean(d.Str("rt0")));
                Add("RadioText B", Clean(d.Str("rt1")));
                lines.Add($"Flags: {(d.Truthy("tp") ? "TP on" : "TP off")}, {(d.Truthy("ta") ? "TA on" : "TA off")}, {(d.Truthy("ms") ? "music" : "speech")}");
                if (d.Arr("af") is IList af && af.Count > 0) Add($"Alternative frequencies ({af.Count})", string.Join(", ", af.Cast<object>().Select(Json.ToStr)));
            }
            return lines;
        }

        // ---------- automatic announcements ----------

        class Pending { public string Value; public System.Windows.Forms.Timer Timer; }

        readonly Dictionary<string, string> spoken = new Dictionary<string, string>();
        double? spokenFreq;
        readonly Dictionary<string, Pending> settle = new Dictionary<string, Pending>();

        string Spoken(string k) => spoken.TryGetValue(k, out var v) ? v : null;

        // Run fn once value has stayed the same for ms milliseconds, so half-received names aren't read.
        void AfterStable(string key, string value, int ms, Action fn)
        {
            if (settle.TryGetValue(key, out var p) && p.Value == value) return;
            p?.Timer.Dispose();
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); fn(); };
            settle[key] = new Pending { Value = value, Timer = t };
            t.Start();
        }

        void ResetSpoken()
        {
            spoken.Clear();
            spokenFreq = null;
            foreach (var p in settle.Values) p.Timer.Dispose();
            settle.Clear();
        }

        bool Ann(string k) => settings.Announce.TryGetValue(k, out var v) && v;

        void OnData(Dictionary<string, object> d)
        {
            fieldsDirty = true;
            if (d == null) return;
            var f = d.Num("freq");
            if (f.HasValue && f != spokenFreq)
            {
                bool first = spokenFreq == null;
                spokenFreq = f;
                foreach (var k in new[] { "ps", "rt0", "rt1", "tx", "song" }) spoken.Remove(k);
                if (Ann("freq") && !first) SayAuto($"Tuned {FreqText(f)}.");
            }

            // The station name is announced once per frequency: many stations
            // scroll words through it, which would otherwise never stop.
            var ps = Clean(d.Str("ps"));
            if (ps != "" && Spoken("ps") == null)
            {
                AfterStable("ps", ps, 1500, () =>
                {
                    if (Clean(conn?.Data.Str("ps")) != ps || Spoken("ps") != null) return;
                    spoken["ps"] = ps;
                    if (Ann("ps")) SayAuto($"PS: {ps}.");
                });
            }

            foreach (var key in new[] { "rt0", "rt1" })
            {
                var rt = Clean(d.Str(key));
                var other = key == "rt0" ? "rt1" : "rt0";
                if (rt != "" && rt != Spoken(key) && rt != Spoken(other))
                {
                    AfterStable(key, rt, 3000, () =>
                    {
                        if (Clean(conn?.Data.Str(key)) != rt || Spoken(key) == rt) return;
                        spoken[key] = rt;
                        if (Ann("rt")) SayAuto("Text: " + rt);
                    });
                }
            }

            var tx = StationText(d);
            if (tx != null && tx != Spoken("tx"))
            {
                AfterStable("tx", tx, 1500, () =>
                {
                    if (Spoken("tx") == tx) return;
                    spoken["tx"] = tx;
                    if (Ann("station")) SayAuto($"Station: {tx}.");
                });
            }

            var st = d.Truthy("st") ? "stereo" : "mono";
            if (st != Spoken("st"))
            {
                bool first = Spoken("st") == null;
                AfterStable("st", st, 2000, () =>
                {
                    spoken["st"] = st;
                    if (Ann("stereo") && !first) SayAuto(st == "stereo" ? "Stereo." : "Mono.");
                });
            }
        }

        void OnRds(RdsSnapshot r)
        {
            fieldsDirty = true;
            if (r == null) return;
            // RT+ is only announced when the decoded title really is in the
            // current RadioText; half-decoded tags otherwise produce garbage.
            var song = SongText();
            var title = Clean(r.RtPlus.FirstOrDefault(t => t.ContentType == 1)?.Text);
            var rtNow = Clean(conn?.Data.Str("rt0")) + " " + Clean(conn?.Data.Str("rt1"));
            if (song != null && song != Spoken("song") && title != "" && rtNow.Contains(title) && r.RtStable)
            {
                AfterStable("song", song, 3000, () =>
                {
                    if (Spoken("song") == song) return;
                    spoken["song"] = song;
                    if (Ann("rt")) SayAuto($"Now playing: {song}.");
                });
            }
        }

        // ---------- connection ----------

        void ConnectTo(string newUrl)
        {
            if (conn != null) conn.Disconnect();
            StopWatch();
            url = newUrl;
            settings.LastUrl = url;
            settings.Save();
            ResetSpoken();
            Say($"Connecting to {url}");
            var c = new TunerConnection(SynchronizationContext.Current, UserAgent, options.Debug, settings.Volume);
            conn = c;
            bool announcedOpen = false;
            c.Opened += () =>
            {
                fieldsDirty = true;
                if (!announcedOpen)
                {
                    announcedOpen = true;
                    if (Ann("conn")) SayAuto($"Connected{(c.TunerInfo.TunerName != "" ? " to " + c.TunerInfo.TunerName : "")}.");
                    if (options.AutoPlay && !c.AudioPlaying) c.StartAudio();
                }
                else if (Ann("conn")) SayAuto("Reconnected.");
            };
            c.DataReceived += OnData;
            c.RdsReceived += OnRds;
            c.TunerInfoReceived += t => fieldsDirty = true;
            c.PingReceived += p => fieldsDirty = true;
            c.AudioChanged += a => fieldsDirty = true;
            c.AudioProblem += m => SayAuto(m);
            c.Reconnecting += (attempt, delay) =>
            {
                if (Ann("conn")) SayAuto($"Connection lost. Reconnect attempt {attempt} in {Math.Round(delay / 1000.0)} seconds.");
            };
            if (options.Debug) c.Log += m => AddHistory("debug: " + m);
            c.Connect(url);
            fieldsDirty = true;
        }

        bool NeedConn()
        {
            if (conn == null) { Say("Not connected. Press Ctrl+O to choose a server."); return false; }
            if (conn.Data == null) { Say("Still waiting for tuner data."); return false; }
            return true;
        }

        // ---------- servers ----------

        bool serversOpen;

        void OpenServers(string[] args)
        {
            if (serversOpen) return;
            bool includeOffline = false;
            if (args.Length > 0 && args[0].ToLowerInvariant() == "all") { includeOffline = true; args = args.Skip(1).ToArray(); }
            serversOpen = true;
            try
            {
                using (var d = new ServerDialog(string.Join(" ", args), includeOffline, url))
                {
                    if (d.ShowDialog(this) == DialogResult.OK && d.ChosenUrl != null) ConnectTo(Web.NormalizeUrl(d.ChosenUrl));
                    else Say(url != null ? "Cancelled." : "Cancelled. Press Ctrl+O to choose a server.");
                }
            }
            finally { serversOpen = false; cmdBox.Focus(); }
        }

        List<ServerEntry> serverView = new List<ServerEntry>();
        int serverPos;

        async void ListServers(string[] args)
        {
            bool onlineOnly = true;
            if (args.Length > 0 && args[0].ToLowerInvariant() == "all") { onlineOnly = false; args = args.Skip(1).ToArray(); }
            var query = string.Join(" ", args);
            List<ServerEntry> all;
            Say("Fetching the public server list...");
            try { all = await ServerDialog.AllServers(); }
            catch (Exception e) { Say("Could not fetch the server list: " + (e.InnerException ?? e).Message); return; }
            serverView = Web.FilterServers(all, query, onlineOnly);
            serverPos = 0;
            Say($"{serverView.Count} {(onlineOnly ? "online " : "")}servers{(query != "" ? $" matching \"{query}\"" : "")}.");
            if (serverView.Count > 0) ListMore();
        }

        void ListMore()
        {
            if (serverView.Count == 0) { Say("No servers in the list. Type \"list\" first."); return; }
            if (serverPos >= serverView.Count) { Say("End of list."); return; }
            int end = Math.Min(serverPos + 15, serverView.Count);
            for (int i = serverPos; i < end; i++)
            {
                var e = serverView[i];
                var extra = string.Join(", ", new[] { e.Where, e.Online ? null : "offline" }.Where(x => !string.IsNullOrEmpty(x)));
                Say($"{i + 1}. {Or(e.Name, "unnamed")}{(extra != "" ? ", " + extra : "")}");
            }
            serverPos = end;
            Say(end < serverView.Count
                ? $"Showing {end} of {serverView.Count}. Type \"more\" for the next 15, or \"connect\" and a number."
                : $"End of list, {serverView.Count} servers. Type \"connect\" and a number.");
        }

        void ConnectCommand(string[] a)
        {
            var v = a.FirstOrDefault();
            if (string.IsNullOrEmpty(v)) { Say("Type a list number or an address after connect."); return; }
            if (Regex.IsMatch(v, @"^\d+$"))
            {
                int n = int.Parse(v, Inv) - 1;
                if (n < 0 || n >= serverView.Count) { Say($"No server number {v} in the last list."); return; }
                ConnectTo(Web.NormalizeUrl(serverView[n].Url));
                return;
            }
            var u = Web.ToServerUrl(v);
            if (u == null) { Say("That is not a valid address."); return; }
            ConnectTo(u);
        }

        // ---------- tuning and listening ----------

        void TuneStep(int sign, string arg)
        {
            if (!NeedConn()) return;
            double mhz = 0.1;
            if (arg != null && !double.TryParse(arg.Replace(',', '.'), NumberStyles.Float, Inv, out mhz)) mhz = double.NaN;
            if (double.IsNaN(mhz) || mhz <= 0) { Say("Step must be a number in MHz, for example 0.1"); return; }
            double khz = Math.Round(conn.Freq * 1000) + sign * Math.Round(mhz * 1000);
            conn.Tune(khz / 1000);
        }

        void TuneTo(string arg)
        {
            if (string.IsNullOrEmpty(arg)) { Say("Type the frequency after t, for example: t 98.5"); return; }
            if (!NeedConn()) return;
            var f = ConvertToFrequency(arg);
            if (f.HasValue) conn.Tune(f.Value); else Say("That is not a valid frequency.");
        }

        void SetVolume(int v)
        {
            conn.SetVolume(v);
            settings.Volume = conn.Volume;
            fieldsDirty = true;
        }

        void VolumeCommand(string v)
        {
            if (conn == null) { NeedConn(); return; }
            if (v == null) { Say($"Volume {conn.Volume}."); return; }
            if (v == "+" || v == "up") SetVolume(conn.Volume + 5);
            else if (v == "-" || v == "down") SetVolume(conn.Volume - 5);
            else if (int.TryParse(Regex.Match(v, @"^[+\-]?\d+").Value, NumberStyles.Integer, Inv, out var n)) SetVolume(n);
            else { Say("Use a number from 0 to 100, or + or -."); return; }
            Say($"Volume {conn.Volume}.");
        }

        void LevelCommand()
        {
            var p = conn?.Peak();
            if (conn == null || !conn.AudioPlaying || p == null) { Say("Audio is not playing."); return; }
            string Db(double v) => v <= -60 ? "silent" : $"{Math.Round(v)} dB";
            Say($"Audio peak: left {Db(p.Value.L)}, right {Db(p.Value.R)}.");
        }

        async void InfoCommand()
        {
            if (conn == null) { NeedConn(); return; }
            var c = conn;
            await c.RefreshTunerInfo();
            if (c != conn) return;
            var ti = c.TunerInfo;
            Say($"Server: {url}");
            Say($"Tuner: {Or(ti.TunerName, "unknown")}. Type: {Or(ti.TunerType, "unknown")}.");
            if (ti.TunerDesc != "") Say("About: " + Clean(ti.TunerDesc));
            Say($"Antennas: {string.Join(", ", ti.AntNames)}.");
            if (c.Data != null) Say($"Bandwidth {BwText(c.Data.Get("bw"))}. iMS {OnOff(c.Ims)}. EQ {OnOff(c.Eq)}. AGC {CurAgc()}.");
        }

        string CurAgc()
        {
            if (conn?.Data == null) return "unknown";
            var v = (int)(conn.Data.Num("agc") ?? 0);
            return Profiles.Agc.FirstOrDefault(o => o.Value == v)?.Label ?? conn.Data.Str("agc");
        }

        System.Windows.Forms.Timer watchTimer;

        bool StopWatch()
        {
            if (watchTimer == null) return false;
            watchTimer.Dispose();
            watchTimer = null;
            return true;
        }

        void WatchCommand()
        {
            if (StopWatch()) { Say("Signal watch off."); return; }
            if (!NeedConn()) return;
            Say("Signal watch on. Type \"watch\" again, or press Ctrl+W, to stop.");
            watchTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            watchTimer.Tick += (s, e) =>
            {
                if (conn?.Data != null) Say(ConvertSig(conn.Data.Num("sig") ?? 0, settings.SignalUnit).ToString("0.0", Inv));
            };
            watchTimer.Start();
        }

        // ---------- tuner settings ----------

        List<string> AntNames() => conn?.TunerInfo.AntNames ?? new List<string>();
        int CurAntIndex() => conn?.Data != null ? conn.CurrentAntenna : 0;

        void AntennaCommand(string arg)
        {
            if (!NeedConn()) return;
            var names = AntNames();
            if (!string.IsNullOrEmpty(arg))
            {
                if (!int.TryParse(arg, out int n) || n < 1 || n > names.Count) { Say($"Choose antenna 1 to {names.Count}."); return; }
                conn.SetAntenna(n - 1);
            }
            else conn.CycleAntenna();
            int i = conn.CurrentAntenna;
            Say($"Antenna {i + 1}, {(i < names.Count ? names[i] : "Default")}.");
        }

        T PickFromList<T>(IList<T> items, string arg, string label, Func<T, string> labelOf)
        {
            var a = (arg ?? "").ToLowerInvariant();
            if (a == "auto") return items.FirstOrDefault(o => labelOf(o).ToLowerInvariant().Contains("auto"));
            if (int.TryParse(a, out int n) && n >= 1 && n <= items.Count) return items[n - 1];
            Say($"No {label} number {arg}. Choose 1 to {items.Count}.");
            return default;
        }

        void BandwidthCommand(string arg)
        {
            if (!NeedConn()) return;
            var items = Profiles.BandwidthProfile(conn.TunerInfo.TunerType);
            int cur = (int)(conn.Data.Num("bw") ?? 0);
            if (string.IsNullOrEmpty(arg))
            {
                Say($"Bandwidth, now {BwText(conn.Data.Get("bw"))}: {string.Join(", ", items.Select((o, i) => $"{i + 1} {o.Label}{(o.Value == cur ? " (current)" : "")}"))}.");
                Say("Type \"bw\" and a number to choose.");
                return;
            }
            var it = PickFromList(items, arg, "bandwidth", o => o.Label);
            if (it != null) { conn.SetBandwidth(it); Say($"Bandwidth {it.Label}."); }
        }

        void AgcCommand(string arg)
        {
            if (!NeedConn()) return;
            int cur = (int)(conn.Data.Num("agc") ?? 0);
            if (string.IsNullOrEmpty(arg))
            {
                Say($"AGC: {string.Join(", ", Profiles.Agc.Select((o, i) => $"{i + 1} {o.Label}{(o.Value == cur ? " (current)" : "")}"))}.");
                Say("Type \"agc\" and a number to choose.");
                return;
            }
            var it = PickFromList(Profiles.Agc, arg, "AGC", o => o.Label);
            if (it != null) { conn.SetAgc(it.Value); Say($"AGC {it.Label}."); }
        }

        void UnitCommand(string arg)
        {
            var u = (arg ?? "").ToLowerInvariant();
            var s = settings.SignalUnit;
            if (u == "dbf") s = "dBf";
            else if (u == "dbuv" || u == "dbµv") s = "dBuV";
            else if (u == "dbm") s = "dBm";
            else if (u == "") s = s == "dBf" ? "dBuV" : s == "dBuV" ? "dBm" : "dBf";
            else { Say("Units are dBf, dBuV or dBm."); return; }
            settings.SignalUnit = s;
            settings.Save();
            fieldsDirty = true;
            Say($"Signal unit {UnitLabel(s)}.");
        }

        void AnnounceCommand(string arg)
        {
            var v = (arg ?? "").ToLowerInvariant();
            if (v == "on" || v == "off") foreach (var k in settings.Announce.Keys.ToList()) settings.Announce[k] = v == "on";
            else if (settings.Announce.ContainsKey(v)) settings.Announce[v] = !settings.Announce[v];
            else if (v != "") { Say($"Unknown announcement. Choose from: {string.Join(", ", settings.Announce.Keys)}."); return; }
            settings.Save();
            Say("Announcements: " + string.Join(", ", settings.Announce.Select(kv => $"{kv.Key} {(kv.Value ? "on" : "off")}")) + ".");
        }

        // ---------- global shortcuts ----------

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        const int WM_HOTKEY = 0x0312;
        const int BringToFrontId = 999;
        readonly Dictionary<int, AppAction> hotkeys = new Dictionary<int, AppAction>();

        static (uint mods, uint vk) Split(Keys k)
        {
            uint mods = 0x4000;  // MOD_NOREPEAT
            if ((k & Keys.Control) != 0) mods |= 2;
            if ((k & Keys.Alt) != 0) mods |= 1;
            if ((k & Keys.Shift) != 0) mods |= 4;
            return (mods, (uint)(k & Keys.KeyCode));
        }

        List<string> RegisterHotkeys()
        {
            UnregisterHotkeys();
            var failed = new List<string>();
            int id = 1;
            foreach (var a in actions.Where(x => x.Global != Keys.None))
            {
                var (m, vk) = Split(a.Global);
                if (RegisterHotKey(Handle, id, m, vk)) hotkeys[id] = a; else failed.Add(KeyText(a.Global));
                id++;
            }
            var (bm, bvk) = Split(Keys.Control | Keys.Alt | Keys.F);
            if (RegisterHotKey(Handle, BringToFrontId, bm, bvk)) hotkeys[BringToFrontId] = null; else failed.Add("Ctrl+Alt+F");
            return failed;
        }

        void UnregisterHotkeys()
        {
            if (!IsHandleCreated) return;
            foreach (var id in hotkeys.Keys) UnregisterHotKey(Handle, id);
            hotkeys.Clear();
        }

        void ToggleGlobalHotkeys()
        {
            settings.GlobalHotkeys = !settings.GlobalHotkeys;
            settings.Save();
            if (settings.GlobalHotkeys)
            {
                var failed = RegisterHotkeys();
                Say("Global shortcuts on." + (failed.Count > 0 ? $" These are used by another program and won't work: {string.Join(", ", failed)}." : " Help, Keyboard shortcuts lists them."));
            }
            else { UnregisterHotkeys(); Say("Global shortcuts off."); }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && hotkeys.TryGetValue(m.WParam.ToInt32(), out var act))
            {
                if (act == null)
                {
                    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                    SetForegroundWindow(Handle);
                    Activate();
                    cmdBox.Focus();
                }
                else
                {
                    forceSpeech++;
                    try { RunCommandSafely(() => act.Run(new string[0])); }
                    finally { forceSpeech--; }
                    fieldsDirty = true;
                }
                return;
            }
            base.WndProc(ref m);
        }
    }
}
