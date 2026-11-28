// Tuner bandwidth profiles and fixed lists, mirrored from fm-dx-console
// (which mirrors fm-dx-webserver/server/tuner_profiles.js).
using System.Collections.Generic;

namespace FmDxAccessible
{
    class Bandwidth
    {
        public int Value;
        public int? Value2;
        public string Label;
        public Bandwidth(int value, string label, int? value2 = null) { Value = value; Label = label; Value2 = value2; }
    }

    class AgcOption
    {
        public int Value;
        public string Label;
        public AgcOption(int v, string l) { Value = v; Label = l; }
    }

    static class Profiles
    {
        static readonly Dictionary<string, Bandwidth[]> TunerProfiles = new Dictionary<string, Bandwidth[]>
        {
            ["tef"] = new[] {
                new Bandwidth(0, "Auto"), new Bandwidth(56000, "56 kHz"), new Bandwidth(64000, "64 kHz"),
                new Bandwidth(72000, "72 kHz"), new Bandwidth(84000, "84 kHz"), new Bandwidth(97000, "97 kHz"),
                new Bandwidth(114000, "114 kHz"), new Bandwidth(133000, "133 kHz"), new Bandwidth(151000, "151 kHz"),
                new Bandwidth(184000, "184 kHz"), new Bandwidth(200000, "200 kHz"), new Bandwidth(217000, "217 kHz"),
                new Bandwidth(236000, "236 kHz"), new Bandwidth(254000, "254 kHz"), new Bandwidth(287000, "287 kHz"),
                new Bandwidth(311000, "311 kHz"),
            },
            ["xdr"] = new[] {
                new Bandwidth(0, "Auto", -1), new Bandwidth(55000, "55 kHz", 0), new Bandwidth(73000, "73 kHz", 1),
                new Bandwidth(90000, "90 kHz", 2), new Bandwidth(108000, "108 kHz", 3), new Bandwidth(125000, "125 kHz", 4),
                new Bandwidth(142000, "142 kHz", 5), new Bandwidth(159000, "159 kHz", 6), new Bandwidth(177000, "177 kHz", 7),
                new Bandwidth(194000, "194 kHz", 8), new Bandwidth(211000, "211 kHz", 9), new Bandwidth(229000, "229 kHz", 10),
                new Bandwidth(246000, "246 kHz", 11), new Bandwidth(263000, "263 kHz", 12), new Bandwidth(281000, "281 kHz", 13),
                new Bandwidth(298000, "298 kHz", 14), new Bandwidth(309000, "309 kHz", 15),
            },
            ["sdr"] = new[] {
                new Bandwidth(0, "Auto"), new Bandwidth(4000, "4 kHz"), new Bandwidth(8000, "8 kHz"),
                new Bandwidth(10000, "10 kHz"), new Bandwidth(20000, "20 kHz"), new Bandwidth(30000, "30 kHz"),
                new Bandwidth(50000, "50 kHz"), new Bandwidth(75000, "75 kHz"), new Bandwidth(100000, "100 kHz"),
                new Bandwidth(125000, "125 kHz"), new Bandwidth(150000, "150 kHz"), new Bandwidth(175000, "175 kHz"),
                new Bandwidth(200000, "200 kHz"), new Bandwidth(225000, "225 kHz"),
            },
            ["si47xx"] = new[] {
                new Bandwidth(0, "Auto"), new Bandwidth(40000, "40 kHz"), new Bandwidth(60000, "60 kHz"),
                new Bandwidth(84000, "84 kHz"), new Bandwidth(110000, "110 kHz"),
            },
        };

        public static Bandwidth[] BandwidthProfile(string type)
        {
            var key = (type ?? "").ToLowerInvariant();
            return TunerProfiles.TryGetValue(key, out var p) ? p : TunerProfiles["tef"];
        }

        public static readonly AgcOption[] Agc = {
            new AgcOption(0, "Auto AGC"), new AgcOption(1, "High"), new AgcOption(3, "Medium"), new AgcOption(2, "Low"),
        };

        public static readonly Dictionary<int, string> RtPlusLabels = new Dictionary<int, string> {
            {1,"Title"},{2,"Album"},{3,"Track"},{4,"Artist"},{5,"Composition"},{6,"Movement"},{7,"Conductor"},
            {8,"Composer"},{9,"Band"},{10,"Comment"},{11,"Genre"},{12,"News"},{13,"Local News"},{14,"Stocks"},
            {15,"Sport"},{16,"Lottery"},{17,"Horoscope"},{18,"Diversion"},{19,"Health"},{20,"Event"},{21,"Scene"},
            {22,"Cinema"},{23,"Stupidity"},{24,"Date/Time"},{25,"Weather"},{26,"Traffic"},{27,"Alarm"},{28,"Ad"},
            {29,"URL"},{30,"Other"},{31,"Short Name"},{32,"Long Name"},{33,"Now"},{34,"Next"},{35,"Part"},
            {36,"Host"},{37,"Staff"},{38,"Freq"},{39,"Homepage"},{40,"Sub-ch"},
        };

        public static readonly string[] PtyNames = {
            "No PTY", "News", "Current Affairs", "Info", "Sport", "Education",
            "Drama", "Culture", "Science", "Varied", "Pop M", "Rock M",
            "Easy Listening", "Light Classical", "Serious Classical", "Other Music",
            "Weather", "Finance", "Children's Programmes", "Social Affairs",
            "Religion", "Phone-in", "Travel", "Leisure", "Jazz Music",
            "Country Music", "National Music", "Oldies Music", "Folk Music",
            "Documentary", "Alarm Test",
        };
    }
}
