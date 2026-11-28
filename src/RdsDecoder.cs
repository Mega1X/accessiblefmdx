// RDS group decoder. A line-by-line port of rds-decoder.cjs from
// fm-dx-console (GPL-3.0), so that both programs decode the same way.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FmDxAccessible
{
    class RtPlusTag
    {
        public int ContentType;
        public int Start;
        public int Length;
        public string Text;
        public bool IsCached;
        public double Timestamp;
    }

    class OdaEntry { public string Name, Aid, Group; }

    class EonNetwork
    {
        public string Pi;
        public string Ps = "        ";
        public List<char> PsBuffer = Enumerable.Repeat(' ', 8).ToList();
        public bool Tp, Ta;
        public int Pty;
        public string Pin = "", LinkageInfo = "";
        public List<string> Af = new List<string>();
        public List<string> MappedFreqs = new List<string>();
        public double LastUpdate;
    }

    class GroupStat { public string Group; public int Count; public string Percent; }

    // Everything the UI needs from the decoder, taken at one moment.
    class RdsSnapshot
    {
        public string Pi, PtyName, Ps, LongPs, Ptyn, Rt, RtA, RtB;
        public int Pty;
        public bool PsStable, RtAbFlag, RtStable;
        public List<string> AfList;
        public string AfType, Ecc, Lic, Pin, LocalTime, UtcTime;
        public bool Tp, Ta, Ms, DiStereo, DiArtificialHead, DiCompressed, DiDynamicPty;
        public bool HasRtPlus, HasEon, HasTmc, HasOda;
        public List<EonNetwork> Eon;
        public List<OdaEntry> OdaList;
        public List<RtPlusTag> RtPlus;
        public List<GroupStat> GroupStats;
        public double Ber;
        public Dictionary<string, bool> StableFlags;
    }

    class RdsDecoder
    {
        public static readonly string[] PtyNames = {
            "None", "News", "Current Affairs", "Info", "Sport", "Education", "Drama", "Culture",
            "Science", "Varied", "Pop M", "Rock M", "Easy Listening", "Light Classical",
            "Serious Classical", "Other Music", "Weather", "Finance", "Children's", "Social Affairs",
            "Religion", "Phone-in", "Travel", "Leisure", "Jazz Music", "Country Music",
            "National Music", "Oldies Music", "Folk Music", "Documentary", "Alarm Test", "Alarm"
        };

        // RDS G2 character set, 0x80 to 0xFF.
        const string G2 =
            "áàéèíìóòúùÑÇŞß¡Ĳ" +
            "âäêëîïôöûüñçşğıĳ" +
            "ªα©‰ĞěŇőπ€£$←↑→↓" +
            "⁰¹²³±İńűμ¿÷°¼½¾§" +
            "ÁÀÉÈÍÌÓÒÚÙŘČŠŽĐĿ" +
            "ÂÄÊËÎÏÔÖÛÜřčšžđŀ" +
            "ÃÅÆŒŷÝÕØÞŊŔĆŚŹŦð" +
            "ãåæœŵýõøþŋŕćśźŧÿ";

        static readonly Dictionary<string, string> OdaMap = new Dictionary<string, string> {
            { "CD46", "TMC" }, { "4BD7", "Radiotext+" }, { "0093", "DAB Cross-Referencing" },
            { "CD9E", "EWS" }, { "C737", "UMC" }, { "E1C1", "Action Code" },
            { "CD47", "TMC" }, { "48D8", "Radiotext+" }, { "4BD8", "Radiotext+" },
        };

        static double Now() => (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;

        static string DecodeRdsByte(int b)
        {
            if (b >= 0x80 && b <= 0xFF) return G2[b - 0x80].ToString();
            return ((char)b).ToString();
        }

        public static string Render(List<char> chars)
        {
            if (chars == null) return "";
            var sb = new StringBuilder();
            foreach (var c in chars)
            {
                int b = c;
                if (b == 0) sb.Append(' ');
                else if (b == 0x0D) sb.Append("[0x0D]");
                else sb.Append(DecodeRdsByte(b));
            }
            return sb.ToString();
        }

        static string Pad(int n) => n.ToString("00", CultureInfo.InvariantCulture);
        static string Hex(int v, int width) => v.ToString("X" + width, CultureInfo.InvariantCulture);

        static (int day, int month, int year)? ConvertMjd(int mjd)
        {
            if (mjd == 0) return null;
            double yp = Math.Floor((mjd - 15078.2) / 365.25);
            double mp = Math.Floor((mjd - 14956.1 - Math.Floor(yp * 365.25)) / 30.6001);
            double term1 = Math.Floor(yp * 365.25);
            double term2 = Math.Floor(mp * 30.6001);
            double day = mjd - 14956 - term1 - term2;
            int k = (mp == 14 || mp == 15) ? 1 : 0;
            double year = 1900 + yp + k;
            double month = mp - 1 - k * 12;
            return ((int)day, (int)month, (int)year);
        }

        static string DecodeAf(int code)
        {
            if (code >= 1 && code <= 204) return (87.5 + code * 0.1).ToString("0.0", CultureInfo.InvariantCulture);
            return null;
        }

        static List<char> Spaces(int n) => Enumerable.Repeat(' ', n).ToList();

        // JS arrays grow when written past the end; the gaps read as spaces.
        static void SetAt(List<char> buf, int idx, char c)
        {
            while (buf.Count <= idx) buf.Add(' ');
            buf[idx] = c;
        }

        static void Fill<T>(List<T> buf, T v) { for (int i = 0; i < buf.Count; i++) buf[i] = v; }

        class AfBEntry { public int Expected; public HashSet<string> Afs = new HashSet<string>(); public int MatchCount, PairCount; }

        // ----- state -----
        List<char> psBuffer = Spaces(8), lpsBuffer = Spaces(32), ptynBuffer = Spaces(8);
        List<bool> psMask = Enumerable.Repeat(false, 8).ToList();
        List<char> rtBuffer0 = Spaces(64), rtBuffer1 = Spaces(64);
        List<bool> rtMask0 = Enumerable.Repeat(false, 64).ToList(), rtMask1 = Enumerable.Repeat(false, 64).ToList();
        string rtCandidateString = "";
        double rtStableSince;

        List<string> afSet = new List<string>();
        string afListHead;
        int? lastGroup0A3;
        List<KeyValuePair<string, AfBEntry>> afBMap = new List<KeyValuePair<string, AfBEntry>>();
        string currentMethodBGroup;
        string afType = "Unknown";

        string currentPi = "----", piCandidate = "----";
        int piCounter;
        double piEstablishmentTime;

        string ecc = "", lic = "", pin = "", localTime = "", utcTime = "";
        int pty;
        bool ptynAbFlag, tp, ta, ms;
        bool diStereo, diArtificialHead, diCompressed, diDynamicPty;
        bool abFlag;

        int? rtPlusOdaGroup;
        List<KeyValuePair<int, RtPlusTag>> rtPlusTags = new List<KeyValuePair<int, RtPlusTag>>();
        bool rtPlusItemRunning, rtPlusItemToggle;

        bool hasOda, hasRtPlus, hasEon, hasTmc, hasEws;
        OdaEntry odaApp;
        List<OdaEntry> odaList = new List<OdaEntry>();
        string ewsId = "";

        List<KeyValuePair<string, EonNetwork>> eonData = new List<KeyValuePair<string, EonNetwork>>();

        List<KeyValuePair<string, int>> groupCounts = new List<KeyValuePair<string, int>>();
        int groupTotal;

        string psCandidateString = "        ";
        double psStableSince;
        string ptynCandidateString = "        ";
        double ptynStableSince;

        List<int> berHistory = new List<int>();
        const int BerWindowSize = 40;
        string dabTargetGroup;

        AfBEntry AfB(string key) { foreach (var kv in afBMap) if (kv.Key == key) return kv.Value; return null; }
        RtPlusTag Tag(int id) { foreach (var kv in rtPlusTags) if (kv.Key == id) return kv.Value; return null; }

        void SetTag(int id, RtPlusTag t)
        {
            for (int i = 0; i < rtPlusTags.Count; i++)
                if (rtPlusTags[i].Key == id) { rtPlusTags[i] = new KeyValuePair<int, RtPlusTag>(id, t); return; }
            rtPlusTags.Add(new KeyValuePair<int, RtPlusTag>(id, t));
        }

        public void ResetState()
        {
            Fill(psBuffer, ' '); Fill(psMask, false); Fill(lpsBuffer, ' '); Fill(ptynBuffer, ' ');
            Fill(rtBuffer0, ' '); Fill(rtBuffer1, ' '); Fill(rtMask0, false); Fill(rtMask1, false);
            rtCandidateString = ""; rtStableSince = 0;
            afSet = new List<string>(); afListHead = null; afBMap.Clear(); currentMethodBGroup = null; afType = "Unknown";
            eonData.Clear();
            rtPlusTags.Clear(); rtPlusItemRunning = false; rtPlusItemToggle = false;
            hasOda = false; odaApp = null; odaList = new List<OdaEntry>();
            hasRtPlus = false; hasEon = false; hasTmc = false; hasEws = false; ewsId = "";
            ecc = ""; lic = ""; pin = ""; localTime = ""; utcTime = "";
            pty = 0; ptynAbFlag = false; tp = false; ta = false; ms = false;
            diStereo = false; diArtificialHead = false; diCompressed = false; diDynamicPty = false;
            abFlag = false;
            rtPlusOdaGroup = null; lastGroup0A3 = null;
            groupCounts.Clear(); groupTotal = 0;
            piEstablishmentTime = Now();
            psCandidateString = "        "; psStableSince = 0;
            ptynCandidateString = "        "; ptynStableSince = 0;
            berHistory.Clear();
            dabTargetGroup = null;
        }

        // A full reset, including the PI code, used after tuning.
        public void ResetAll()
        {
            ResetState();
        }

        void CountGroup(string g)
        {
            for (int i = 0; i < groupCounts.Count; i++)
                if (groupCounts[i].Key == g) { groupCounts[i] = new KeyValuePair<string, int>(g, groupCounts[i].Value + 1); return; }
            groupCounts.Add(new KeyValuePair<string, int>(g, 1));
        }

        void DecodeGroup(int g1, int g2, int g3, int g4)
        {
            string piHex = Hex(g1, 4);
            if (piHex == piCandidate) piCounter++;
            else { piCandidate = piHex; piCounter = 1; }

            if (piCounter >= 4 || (currentPi == "----" && piCounter >= 1))
            {
                if (piCandidate != currentPi)
                {
                    currentPi = piCandidate;
                    ResetState();
                }
            }

            int groupTypeVal = (g2 >> 11) & 0x1F;
            int typeNum = groupTypeVal >> 1;
            int versionBit = groupTypeVal & 1;
            CountGroup($"{typeNum}{(versionBit == 0 ? "A" : "B")}");
            groupTotal++;

            tp = ((g2 >> 10) & 1) != 0;
            pty = (g2 >> 5) & 0x1F;
            ta = ((g2 >> 4) & 1) != 0;
            ms = ((g2 >> 3) & 1) != 0;

            if (groupTypeVal == 0 || groupTypeVal == 1)
            {
                bool isGroupA = groupTypeVal == 0;
                int diBit = (g2 >> 2) & 1;
                int address = g2 & 0x03;
                if (address == 0) diDynamicPty = diBit != 0;
                if (address == 1) diCompressed = diBit != 0;
                if (address == 2) diArtificialHead = diBit != 0;
                if (address == 3) diStereo = diBit != 0;

                psBuffer[address * 2] = (char)((g4 >> 8) & 0xFF);
                psBuffer[address * 2 + 1] = (char)(g4 & 0xFF);
                psMask[address * 2] = true;
                psMask[address * 2 + 1] = true;

                if (isGroupA && lastGroup0A3 != g3)
                {
                    lastGroup0A3 = g3;
                    int af1 = (g3 >> 8) & 0xFF, af2 = g3 & 0xFF;
                    bool IsAfHeader(int v) => v >= 225 && v <= 249;
                    bool IsAfFreq(int v) => v >= 1 && v <= 204;
                    void ProcessMethodAFreq(string f) { if (f != null && !afSet.Contains(f)) afSet.Add(f); }

                    if (IsAfHeader(af1))
                    {
                        string headFreq = DecodeAf(af2);
                        if (headFreq != null)
                        {
                            ProcessMethodAFreq(headFreq);
                            afListHead = headFreq;
                            int headIdx = afSet.IndexOf(headFreq);
                            if (headIdx > 0) { afSet.RemoveAt(headIdx); afSet.Insert(0, headFreq); }
                            int count = af1 - 224;
                            currentMethodBGroup = headFreq;
                            var e = AfB(headFreq);
                            if (e == null) afBMap.Add(new KeyValuePair<string, AfBEntry>(headFreq, new AfBEntry { Expected = count }));
                            else e.Expected = count;
                        }
                    }
                    else
                    {
                        string f1 = DecodeAf(af1), f2 = DecodeAf(af2);
                        if (f1 != null) ProcessMethodAFreq(f1);
                        if (f2 != null) ProcessMethodAFreq(f2);
                    }

                    if (IsAfFreq(af1) && IsAfFreq(af2))
                    {
                        string f1 = DecodeAf(af1), f2 = DecodeAf(af2);
                        if (f1 != null && f2 != null && currentMethodBGroup != null && AfB(currentMethodBGroup) != null)
                        {
                            var entry = AfB(currentMethodBGroup);
                            entry.Afs.Add(f1); entry.Afs.Add(f2);
                            entry.PairCount++;
                            if (f1 == currentMethodBGroup || f2 == currentMethodBGroup) entry.MatchCount++;
                        }
                    }

                    var valid = afBMap.Select(kv => kv.Value).Where(en => en.Expected > 0 &&
                        (en.Afs.Count >= en.Expected * 0.75 ||
                         (en.Expected <= 2 && en.Afs.Count == en.Expected) ||
                         (en.Expected > 5 && en.Afs.Count > 4))).ToList();
                    afType = (valid.Count > 1 ||
                              (valid.Count == 1 && valid[0].PairCount > 0 &&
                               ((double)valid[0].MatchCount / valid[0].PairCount > 0.35))) ? "B" : "A";
                }
            }
            else if (groupTypeVal == 2 || groupTypeVal == 3)
            {
                if (groupTypeVal == 2)
                {
                    int variant = (g3 >> 12) & 0x0F;
                    if (variant == 0) ecc = Hex(g3 & 0xFF, 2);
                    else if (variant == 3) lic = Hex(g3 & 0xFF, 2);
                    else if (variant == 7) { hasEws = true; ewsId = Hex(g3 & 0xFF, 2); }
                }
                if (((g4 >> 11) & 0x1F) != 0)
                {
                    int day = (g4 >> 11) & 0x1F, hour = (g4 >> 6) & 0x1F, min = g4 & 0x3F;
                    pin = $"{day}. {Pad(hour)}:{Pad(min)}";
                }
            }
            else if (groupTypeVal == 4 || groupTypeVal == 5)
            {
                bool textAbFlag = ((g2 >> 4) & 1) != 0;
                if (abFlag != textAbFlag)
                {
                    abFlag = textAbFlag;
                    foreach (var kv in rtPlusTags) kv.Value.IsCached = true;
                    if (textAbFlag) { Fill(rtMask1, false); Fill(rtBuffer1, ' '); }
                    else { Fill(rtMask0, false); Fill(rtBuffer0, ' '); }
                }
                bool isGroup2A = groupTypeVal == 4;
                int address = g2 & 0x0F;
                var target = textAbFlag ? rtBuffer1 : rtBuffer0;
                var mask = textAbFlag ? rtMask1 : rtMask0;
                if (isGroup2A)
                {
                    int idx = address * 4;
                    if (idx < 64)
                    {
                        target[idx] = (char)((g3 >> 8) & 0xFF); mask[idx] = true;
                        target[idx + 1] = (char)(g3 & 0xFF); mask[idx + 1] = true;
                        target[idx + 2] = (char)((g4 >> 8) & 0xFF); mask[idx + 2] = true;
                        target[idx + 3] = (char)(g4 & 0xFF); mask[idx + 3] = true;
                    }
                }
                else
                {
                    int idx = address * 2;
                    if (idx < 64)
                    {
                        target[idx] = (char)((g4 >> 8) & 0xFF); mask[idx] = true;
                        target[idx + 1] = (char)(g4 & 0xFF); mask[idx + 1] = true;
                    }
                }
            }
            else if (groupTypeVal == 6)
            {
                hasOda = true;
                string aid = Hex(g4, 4);
                string targetGroup = $"{(g2 & 0x1F) >> 1}{((g2 & 0x01) != 0 ? "B" : "A")}";
                string odaName = OdaMap.TryGetValue(aid, out var n) ? n : "Unknown ODA";
                var newOda = new OdaEntry { Name = odaName, Aid = aid, Group = targetGroup };
                odaApp = newOda;
                int eIdx = odaList.FindIndex(o => o.Aid == aid);
                if (eIdx != -1) odaList[eIdx] = newOda;
                else
                {
                    odaList.Insert(0, newOda);
                    if (odaList.Count > 5) odaList.RemoveAt(odaList.Count - 1);
                }
                if (g4 == 0x4BD7 || g4 == 0x4BD8) rtPlusOdaGroup = g2 & 0x1F;
                if (aid == "0093") dabTargetGroup = targetGroup;
            }
            else if (rtPlusOdaGroup != null && groupTypeVal == rtPlusOdaGroup)
            {
                hasRtPlus = true;
                int g2Spare = g2 & 0x07;
                rtPlusItemToggle = ((g2 >> 4) & 1) != 0;
                rtPlusItemRunning = ((g2 >> 3) & 1) != 0;

                void ProcessTag(int id, int start, int len)
                {
                    if (id == 0) return;
                    string rtStr = Render(abFlag ? rtBuffer1 : rtBuffer0);
                    int length = len + 1;
                    if (start < rtStr.Length)
                    {
                        int end = Math.Min(rtStr.Length, start + length);
                        string text = Regex.Replace(rtStr.Substring(start, end - start), "[\x00-\x1F]", "").Trim();
                        if (text.Length > 0)
                            SetTag(id, new RtPlusTag { ContentType = id, Start = start, Length = len, Text = text, IsCached = false, Timestamp = Now() });
                    }
                }

                int t1Id = (g2Spare << 3) | ((g3 >> 13) & 0x07);
                if (t1Id != 0 && ((g3 >> 7) & 0x3F) + ((g3 >> 1) & 0x3F) < 70)
                    ProcessTag(t1Id, (g3 >> 7) & 0x3F, (g3 >> 1) & 0x3F);

                int t2Id = ((g3 & 0x01) << 5) | ((g4 >> 11) & 0x1F);
                if (t2Id != 0 && ((g4 >> 5) & 0x3F) + (g4 & 0x1F) < 70)
                    ProcessTag(t2Id, (g4 >> 5) & 0x3F, g4 & 0x1F);

                if (rtPlusTags.Count > 6)
                {
                    var sorted = rtPlusTags.Select(kv => kv.Value).OrderBy(t => t.Timestamp).ToList();
                    while (rtPlusTags.Count > 6 && sorted.Count > 0)
                    {
                        int oldest = sorted[0].ContentType;
                        sorted.RemoveAt(0);
                        rtPlusTags.RemoveAll(kv => kv.Key == oldest);
                    }
                }
            }
            else if (groupTypeVal == 8)
            {
                int mjd = ((g2 & 0x03) << 15) | (g3 >> 1);
                var date = ConvertMjd(mjd);
                if (date != null)
                {
                    var d = date.Value;
                    int g4TR = ((g3 & 0x01) << 15) | (g4 >> 1);
                    int h = (g4TR >> 11) & 0x1F;
                    int m = (g4TR >> 5) & 0x3F;
                    utcTime = $"{Pad(d.day)}/{Pad(d.month)}/{d.year} {Pad(h)}:{Pad(m)}";
                    try
                    {
                        // Like JS Date.UTC, let out-of-range fields roll over.
                        var baseDate = new DateTime(d.year, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                            .AddMonths(d.month - 1).AddDays(d.day - 1).AddHours(h).AddMinutes(m);
                        double offsetMin = (g4 & 0x1F) * 30 * (((g4 >> 5) & 1) == 1 ? -1 : 1);
                        var l = baseDate.AddMinutes(offsetMin);
                        localTime = $"{Pad(l.Day)}/{Pad(l.Month)}/{l.Year} {Pad(l.Hour)}:{Pad(l.Minute)}";
                    }
                    catch (ArgumentOutOfRangeException) { }
                }
            }
            else if (groupTypeVal == 10)
            {
                bool newFlag = ((g2 >> 4) & 1) != 0;
                if (ptynAbFlag != newFlag) { ptynAbFlag = newFlag; Fill(ptynBuffer, ' '); }
                int address = g2 & 0x0F;
                SetAt(ptynBuffer, address * 2, (char)((g3 >> 8) & 0xFF));
                SetAt(ptynBuffer, address * 2 + 1, (char)(g3 & 0xFF));
                SetAt(ptynBuffer, address * 2 + 2, (char)((g4 >> 8) & 0xFF));
                SetAt(ptynBuffer, address * 2 + 3, (char)(g4 & 0xFF));
            }
            else if (groupTypeVal == 14 || groupTypeVal == 15)
            {
                hasEon = true;
                string eonPi = Hex(g4, 4);
                EonNetwork network = null;
                foreach (var kv in eonData) if (kv.Key == eonPi) network = kv.Value;
                if (network == null)
                {
                    network = new EonNetwork { Pi = eonPi, LastUpdate = Now() };
                    eonData.Add(new KeyValuePair<string, EonNetwork>(eonPi, network));
                }
                network.LastUpdate = Now();
                network.Tp = ((g2 >> 4) & 1) != 0;
                int variant = g2 & 0x0F;
                if (variant >= 0 && variant <= 3)
                {
                    network.PsBuffer[variant * 2] = (char)((g3 >> 8) & 0xFF);
                    network.PsBuffer[variant * 2 + 1] = (char)(g3 & 0xFF);
                    network.Ps = Render(network.PsBuffer);
                }
                else if (variant == 4)
                {
                    string f1 = DecodeAf((g3 >> 8) & 0xFF), f2 = DecodeAf(g3 & 0xFF);
                    if (f1 != null && !network.Af.Contains(f1)) network.Af.Add(f1);
                    if (f2 != null && !network.Af.Contains(f2)) network.Af.Add(f2);
                    network.Af = network.Af.OrderBy(a => double.Parse(a, CultureInfo.InvariantCulture)).ToList();
                }
                else if (variant >= 5 && variant <= 9)
                {
                    string fMain = DecodeAf(g3 >> 8), fMapped = DecodeAf(g3 & 0xFF);
                    if (fMain != null && fMapped != null)
                    {
                        string mapStr = $"{fMain} -> {fMapped}";
                        if (!network.MappedFreqs.Contains(mapStr))
                        {
                            network.MappedFreqs.Add(mapStr);
                            if (network.MappedFreqs.Count > 10) network.MappedFreqs.RemoveAt(0);
                        }
                    }
                }
                else if (variant == 12) network.LinkageInfo = Hex(g3, 4);
                else if (variant == 13) { network.Pty = (g3 >> 11) & 0x1F; network.Ta = (g3 & 1) != 0; }
                else if (variant == 14)
                {
                    if (((g3 >> 11) & 0x1F) != 0)
                        network.Pin = $"{(g3 >> 11) & 0x1F}. {Pad((g3 >> 6) & 0x1F)}:{Pad(g3 & 0x3F)}";
                }
            }
            else if (groupTypeVal == 16)
            {
                hasTmc = true;
            }
            else if (groupTypeVal == 20)
            {
                bool newFlag = ((g2 >> 4) & 1) != 0;
                if (ptynAbFlag != newFlag) { ptynAbFlag = newFlag; Fill(ptynBuffer, ' '); }
                int address = g2 & 0x01;
                SetAt(ptynBuffer, address * 4, (char)((g3 >> 8) & 0xFF));
                SetAt(ptynBuffer, address * 4 + 1, (char)(g3 & 0xFF));
                SetAt(ptynBuffer, address * 4 + 2, (char)((g4 >> 8) & 0xFF));
                SetAt(ptynBuffer, address * 4 + 3, (char)(g4 & 0xFF));
            }
            else if (groupTypeVal == 30)
            {
                int address = g2 & 0x0F;
                int idx = address * 4;
                if (idx < 32)
                {
                    lpsBuffer[idx] = (char)((g3 >> 8) & 0xFF);
                    lpsBuffer[idx + 1] = (char)(g3 & 0xFF);
                    lpsBuffer[idx + 2] = (char)((g4 >> 8) & 0xFF);
                    lpsBuffer[idx + 3] = (char)(g4 & 0xFF);
                }
            }
        }

        static readonly Regex GPrefix = new Regex(@"G:\s*");
        static readonly Regex Ws = new Regex(@"\s");

        public void ParseMessage(string data)
        {
            if (string.IsNullOrEmpty(data)) return;
            string cleanData = GPrefix.Replace(data, "").Trim();
            foreach (var line in Regex.Split(cleanData, "\r?\n"))
            {
                string trimmed = line.Trim();
                if (trimmed.Length < 8) continue;
                string cleanLine = Regex.Replace(trimmed, @"^G:\s*", "");
                if (cleanLine.Length < 8) continue;
                string hexOnly = Ws.Replace(cleanLine, "");
                if (hexOnly.Length < 16) continue;
                bool hasError = hexOnly.Contains("-");
                bool ok = TryHex(hexOnly.Substring(0, 4), out int g1) & TryHex(hexOnly.Substring(4, 4), out int g2)
                        & TryHex(hexOnly.Substring(8, 4), out int g3) & TryHex(hexOnly.Substring(12, 4), out int g4);
                if (ok && !hasError) { DecodeGroup(g1, g2, g3, g4); UpdateBer(false); }
                else UpdateBer(true);
            }
        }

        // Like JS parseInt(s, 16): reads leading hex digits, fails if there are none.
        static bool TryHex(string s, out int v)
        {
            v = 0;
            int i = 0;
            if (i < s.Length && (s[i] == '+' || s[i] == '-')) { if (s[i] == '-') { } i++; }
            int start = i;
            while (i < s.Length && Uri.IsHexDigit(s[i])) { v = v * 16 + Convert.ToInt32(s[i].ToString(), 16); i++; }
            if (i == start) return false;
            if (start == 1 && s[0] == '-') v = -v;
            return true;
        }

        void UpdateBer(bool isError)
        {
            berHistory.Add(isError ? 1 : 0);
            if (berHistory.Count > BerWindowSize) berHistory.RemoveAt(0);
        }

        void UpdateStability()
        {
            double now = Now();
            string currentPs = Render(psBuffer);
            if (currentPs != psCandidateString) { psCandidateString = currentPs; psStableSince = now; }
            string currentPtyn = Render(ptynBuffer);
            if (currentPtyn != ptynCandidateString) { ptynCandidateString = currentPtyn; ptynStableSince = now; }
            var cRtBuf = abFlag ? rtBuffer1 : rtBuffer0;
            bool complete = abFlag ? rtMask1.All(b => b) : rtMask0.All(b => b);
            string rawRt = Render(cRtBuf);
            if (complete && rawRt != rtCandidateString) { rtCandidateString = rawRt; rtStableSince = now; }
        }

        public string Pi => currentPi;
        public int Pty => pty;
        public string GetPs() => Render(psBuffer);
        public string GetLongPs() => Render(lpsBuffer);
        public string GetRt() => Render(abFlag ? rtBuffer1 : rtBuffer0);
        public string GetRtA() => Render(rtBuffer0);
        public string GetRtB() => Render(rtBuffer1);
        public string GetPtyn() => Render(ptynBuffer);
        public string GetPtyName() => pty >= 0 && pty < PtyNames.Length ? PtyNames[pty] : "Unknown";
        public bool GetRtAbFlag() => abFlag;
        public string AfType => afType;

        public bool GetPsStable() { UpdateStability(); return psStableSince > 0 && Now() - psStableSince >= 2000; }
        public bool GetRtStable() { UpdateStability(); return rtStableSince > 0 && Now() - rtStableSince >= 2000; }

        public List<string> GetAfList()
        {
            if (afType == "B" && afListHead != null)
            {
                var r = new List<string> { afListHead };
                r.AddRange(afSet.Where(f => f != afListHead));
                return r;
            }
            return new List<string>(afSet);
        }

        public List<GroupStat> GetGroupStats()
        {
            int validTotal = Math.Max(1, groupTotal);
            return groupCounts
                .OrderBy(kv => LeadingInt(kv.Key))
                .ThenBy(kv => kv.Key, StringComparer.InvariantCulture)
                .Select(kv => new GroupStat { Group = kv.Key, Count = kv.Value, Percent = ((double)kv.Value / validTotal * 100).ToString("0.0", CultureInfo.InvariantCulture) })
                .ToList();
        }

        static int LeadingInt(string s)
        {
            int v = 0, i = 0;
            while (i < s.Length && char.IsDigit(s[i])) { v = v * 10 + (s[i] - '0'); i++; }
            return v;
        }

        public List<RtPlusTag> GetRtPlusData()
        {
            if (!hasRtPlus) return new List<RtPlusTag>();
            return rtPlusTags.Select(kv => kv.Value).OrderBy(t => t.ContentType).ToList();
        }

        public double GetBer()
        {
            double now = Now();
            bool grace = piEstablishmentTime > 0 && now - piEstablishmentTime < 3000;
            if (currentPi == "----" || grace || berHistory.Count == 0) return -1;
            return (double)berHistory.Sum() / berHistory.Count * 100;
        }

        public Dictionary<string, bool> GetStableFlags()
        {
            double now = Now();
            bool grace = piEstablishmentTime > 0 && now - piEstablishmentTime < 3000;
            return new Dictionary<string, bool> {
                { "tp", !grace }, { "ta", !grace }, { "ms", !grace },
                { "diStereo", !grace }, { "diAh", !grace }, { "diComp", !grace }, { "diDpty", !grace },
                { "ps", psStableSince > 0 && now - psStableSince >= 2000 },
                { "ptyn", ptynStableSince > 0 && now - ptynStableSince >= 2000 },
                { "rt", rtStableSince > 0 && now - rtStableSince >= 2000 },
            };
        }

        // The original keeps EON networks in a JS object, which lists keys that
        // look like whole numbers ("1151") first, in numeric order, then the rest
        // in the order they arrived. Keep that order so both versions agree.
        static readonly Regex IntegerKey = new Regex(@"^(0|[1-9][0-9]*)$");

        List<EonNetwork> EonInJsOrder()
        {
            var ints = eonData.Where(kv => IntegerKey.IsMatch(kv.Key)).OrderBy(kv => long.Parse(kv.Key, CultureInfo.InvariantCulture));
            var rest = eonData.Where(kv => !IntegerKey.IsMatch(kv.Key));
            return ints.Concat(rest).Select(kv => kv.Value).ToList();
        }

        // The same fields rds-worker.cjs posts on "getData".
        public RdsSnapshot Snapshot()
        {
            var s = new RdsSnapshot
            {
                Pi = currentPi, Pty = pty, PtyName = GetPtyName(), Ps = GetPs(), PsStable = GetPsStable(),
                LongPs = GetLongPs(), Ptyn = GetPtyn(), Rt = GetRt(), RtA = GetRtA(), RtB = GetRtB(),
                RtAbFlag = abFlag, RtStable = GetRtStable(), AfList = GetAfList(), AfType = afType,
                Ecc = ecc, Lic = lic, Pin = pin, LocalTime = localTime, UtcTime = utcTime,
                Tp = tp, Ta = ta, Ms = ms, DiStereo = diStereo, DiArtificialHead = diArtificialHead,
                DiCompressed = diCompressed, DiDynamicPty = diDynamicPty,
                HasRtPlus = hasRtPlus, HasEon = hasEon, HasTmc = hasTmc, HasOda = hasOda,
                Eon = EonInJsOrder(),
                OdaList = new List<OdaEntry>(odaList),
                RtPlus = GetRtPlusData().Select(t => new RtPlusTag { ContentType = t.ContentType, Start = t.Start, Length = t.Length, Text = t.Text, IsCached = t.IsCached, Timestamp = t.Timestamp }).ToList(),
                GroupStats = GetGroupStats(),
                Ber = GetBer(),
            };
            s.StableFlags = GetStableFlags();
            return s;
        }
    }
}
