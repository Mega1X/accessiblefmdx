// Settings saved in %APPDATA%\FM-DX Accessible\settings.json. On first run
// the last server and signal unit are taken from fm-dx-console's
// ~/.fm-dx-console.json, so the console versions and this one agree.
using System;
using System.Collections.Generic;
using System.IO;

namespace FmDxAccessible
{
    class Settings
    {
        public string LastUrl = "";
        public string SignalUnit = "dBf";
        public int Volume = 100;
        public Dictionary<string, bool> Announce = DefaultAnnounce();
        public bool SpeakInBackground = false;
        public bool GlobalHotkeys = false;

        public static Dictionary<string, bool> DefaultAnnounce() => new Dictionary<string, bool>
        {
            ["freq"] = true, ["ps"] = true, ["rt"] = true, ["station"] = true, ["stereo"] = false, ["conn"] = true,
        };

        public static string Folder => Environment.GetEnvironmentVariable("FMDX_SETTINGS_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FM-DX Accessible");
        public static string FilePath => Path.Combine(Folder, "settings.json");
        static string ConsoleConfig => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".fm-dx-console.json");

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(FilePath))
                {
                    var j = Json.ParseObject(File.ReadAllText(FilePath));
                    if (j != null)
                    {
                        s.LastUrl = j.Str("lastUrl");
                        if (j.Str("signalUnit") != "") s.SignalUnit = j.Str("signalUnit");
                        if (j.Num("volume").HasValue) s.Volume = Math.Max(0, Math.Min(100, (int)j.Num("volume").Value));
                        if (j.Obj("announce") is Dictionary<string, object> a)
                            foreach (var k in new List<string>(s.Announce.Keys))
                                if (a.ContainsKey(k)) s.Announce[k] = Json.IsTruthy(a[k]);
                        s.SpeakInBackground = j.Truthy("speakInBackground");
                        s.GlobalHotkeys = j.Truthy("globalHotkeys");
                    }
                }
                else if (File.Exists(ConsoleConfig))
                {
                    var j = Json.ParseObject(File.ReadAllText(ConsoleConfig));
                    if (j != null)
                    {
                        s.LastUrl = j.Str("lastUrl");
                        if (j.Str("signalUnit") != "") s.SignalUnit = j.Str("signalUnit");
                    }
                }
            }
            catch { /* unreadable settings: start with defaults */ }
            if (s.SignalUnit != "dBf" && s.SignalUnit != "dBuV" && s.SignalUnit != "dBm") s.SignalUnit = "dBf";
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var o = new Dictionary<string, object>
                {
                    ["lastUrl"] = LastUrl, ["signalUnit"] = SignalUnit, ["volume"] = Volume,
                    ["announce"] = Announce, ["speakInBackground"] = SpeakInBackground, ["globalHotkeys"] = GlobalHotkeys,
                };
                File.WriteAllText(FilePath + ".tmp", Json.Serialize(o));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(FilePath + ".tmp", FilePath);
            }
            catch { /* saving settings is best effort */ }
        }
    }
}
