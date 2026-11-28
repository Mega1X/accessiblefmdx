// Self-tests, run with FMDXAccessible.exe --selftest <mode> <output file> ...
//   rds <capture dir>             decode recorded RDS and write the result as JSON
//   script <wait ms> <commands>   start the program, type commands separated by ";"
//                                 (a number alone like "@3000" waits), write the history
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace FmDxAccessible
{
    static class Tests
    {
        public static int Run(string[] args)
        {
            var mode = args.Length > 1 ? args[1] : "";
            var outFile = args.Length > 2 ? args[2] : "selftest.txt";
            try
            {
                switch (mode)
                {
                    case "rds": File.WriteAllText(outFile, Rds(args[3]), new UTF8Encoding(false)); return 0;
                    case "script": return Script(outFile, args.Skip(3).ToArray());
                    default: File.WriteAllText(outFile, "unknown mode " + mode); return 2;
                }
            }
            catch (Exception e)
            {
                File.WriteAllText(outFile, "FAILED: " + e);
                return 1;
            }
        }

        static string Rds(string dir)
        {
            var msgs = (object[])Json.Parse(File.ReadAllText(Path.Combine(dir, "rds.json")));
            var dec = new RdsDecoder();
            foreach (var m in msgs) dec.ParseMessage((string)m);
            var s = dec.Snapshot();
            var o = new Dictionary<string, object>
            {
                ["pi"] = s.Pi, ["pty"] = s.Pty, ["ps"] = s.Ps, ["longPs"] = s.LongPs, ["ptyn"] = s.Ptyn,
                ["rtA"] = s.RtA, ["rtB"] = s.RtB, ["ab"] = s.RtAbFlag, ["af"] = s.AfList, ["afType"] = s.AfType,
                ["ecc"] = s.Ecc, ["lic"] = s.Lic, ["pin"] = s.Pin, ["utc"] = s.UtcTime, ["local"] = s.LocalTime,
                ["tp"] = s.Tp, ["ta"] = s.Ta, ["ms"] = s.Ms,
                ["di"] = new[] { s.DiStereo, s.DiArtificialHead, s.DiCompressed, s.DiDynamicPty },
                ["rtPlus"] = s.RtPlus.Select(t => new object[] { t.ContentType, t.Text }).ToList(),
                ["groups"] = s.GroupStats.Select(g => $"{g.Group}:{g.Count}").ToList(),
                ["oda"] = s.OdaList.Select(x => x.Aid + " " + x.Group).ToList(),
                ["eon"] = s.Eon.Select(e => e.Pi + " " + e.Ps).ToList(),
            };
            return Json.Serialize(o);
        }

        static int Script(string outFile, string[] rest)
        {
            int wait = int.Parse(rest[0]);
            var steps = string.Join(" ", rest.Skip(1)).Split(';').Select(x => x.Trim()).Where(x => x != "").ToList();
            var log = new StringBuilder();
            Speech.Muted = Environment.GetEnvironmentVariable("FMDX_SPEAK") != "1";
            MainForm.TestLog = s => { lock (log) log.AppendLine(DateTime.Now.ToString("HH:mm:ss.f") + " " + s); };
            Application.EnableVisualStyles();
            Web.UserAgent = MainForm.UserAgent;
            var form = new MainForm(StartOptions.Parse(new string[0]), Settings.Load());
            var queue = new Queue<string>(steps);
            var t = new Timer { Interval = wait };
            t.Tick += (s, e) =>
            {
                t.Interval = 1500;
                if (queue.Count == 0) { t.Stop(); form.Close(); return; }
                var step = queue.Dequeue();
                if (step.StartsWith("@")) { t.Interval = int.Parse(step.Substring(1)); return; }
                MainForm.TestLog("> " + step);
                form.TestCommand(step);
            };
            form.Shown += (s, e) => t.Start();
            Application.Run(form);
            File.WriteAllText(outFile, log.ToString(), new UTF8Encoding(false));
            return 0;
        }
    }

    partial class MainForm
    {
        public static Action<string> TestLog;

        // Type a command (or "key:Ctrl+Up" style shortcut) as the user would.
        public void TestCommand(string step)
        {
            if (step.StartsWith("key:"))
            {
                var name = step.Substring(4);
                var act = actions.FirstOrDefault(a => a.Shortcut != Keys.None && KeyText(a.Shortcut).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (act == null) { TestLog("no shortcut " + name); return; }
                if (act.Ask != null) { TestLog("(asks for a value)"); return; }
                Invoke(act);
                return;
            }
            if (step.StartsWith("menu:"))
            {
                // menu:<label start>[=<choice label>]
                var spec = step.Substring(5).Split('=');
                var act = actions.FirstOrDefault(a => a.Label != null && Ui.Plain(a.Label).StartsWith(spec[0], StringComparison.OrdinalIgnoreCase));
                if (act == null) { TestLog("no menu item " + spec[0]); return; }
                if (act.Choices != null && spec.Length > 1)
                {
                    var c = act.Choices().FirstOrDefault(x => x.Label.StartsWith(spec[1], StringComparison.OrdinalIgnoreCase));
                    TestLog("choices: " + string.Join(", ", act.Choices().Select(x => x.Label + (x.Current ? "*" : ""))));
                    if (c != null) RunCommandSafely(() => act.Run(c.Args));
                    return;
                }
                Invoke(act);
                return;
            }
            if (step == "fields")
            {
                RefreshFields();
                foreach (var b in new[] { freqBox, stationBox, rtBox, songBox, txBox, sigBox, serverBox })
                    TestLog($"[{b.AccessibleName}] {b.Text}");
                TestLog($"[Volume] {volume.Value}  [Play] {playButton.Text}  [Antenna] {antennaBox.Text}  [Bandwidth] {bwBox.Text} ({bwBox.Items.Count})  [AGC] {agcBox.Text}  [iMS] {imsCheck.Checked}  [EQ] {eqCheck.Checked}  [Forced stereo] {stereoCheck.Checked}");
                TestLog("[Speech] " + Speech.Engine());
                return;
            }
            cmdBox.Text = step;
            CmdKeyDown(cmdBox, new KeyEventArgs(Keys.Enter));
        }
    }
}
