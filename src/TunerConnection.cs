// Connection to an fm-dx-webserver: the /text websocket (tuner data and
// commands), the /rds websocket, tuner info, ping and audio. A port of
// src/lib/connection.js from fm-dx-console. All events are raised on the
// UI thread.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FmDxAccessible
{
    class TunerConnection
    {
        const int ThrottleMs = 125;     // 8 commands a second
        const int RdsRequestMs = 500;
        const int PingMs = 5000;

        readonly SynchronizationContext ui;
        readonly string userAgent;
        readonly bool debug;
        int generation;

        public string Url { get; private set; } = "";
        public string WsAddr { get; private set; } = "";
        public Dictionary<string, object> Data { get; private set; }
        public RdsSnapshot Rds { get; private set; }
        public TunerInfo TunerInfo { get; private set; } = new TunerInfo();
        public int? PingTime { get; private set; }
        public int Volume { get; private set; } = 100;
        public bool AudioPlaying { get; private set; }

        public event Action<string> Connecting;
        public event Action Opened;
        public event Action<Dictionary<string, object>> DataReceived;
        public event Action<RdsSnapshot> RdsReceived;
        public event Action<TunerInfo> TunerInfoReceived;
        public event Action<int> PingReceived;
        public event Action<int, int> Reconnecting;   // attempt, delay ms
        public event Action<bool> AudioChanged;
        public event Action<string> AudioProblem;
        public event Action<string> Log;

        readonly ConcurrentQueue<string> commands = new ConcurrentQueue<string>();
        readonly RdsDecoder decoder = new RdsDecoder();
        ClientWebSocket mainWs;
        CancellationTokenSource socketsCts;
        Timer pumpTimer, rdsTimer, pingTimer;
        int pumping;
        bool userDisconnected;
        int reconnectAttempts;
        Timer reconnectTimer;
        AudioPlayer audio;
        bool audioWanted;

        public TunerConnection(SynchronizationContext ui, string userAgent, bool debug, int volume)
        {
            this.ui = ui;
            this.userAgent = userAgent;
            this.debug = debug;
            Volume = Math.Max(0, Math.Min(100, volume));
        }

        void Post(int gen, Action a)
        {
            ui.Post(_ => { if (gen == generation) a(); }, null);
        }

        void DebugLog(int gen, string s) { if (debug) Post(gen, () => Log?.Invoke(s)); }

        static string FormatWebSocketUrl(string url)
        {
            var u = url.EndsWith("/") ? url.Substring(0, url.Length - 1) : url;
            if (u.StartsWith("http://")) u = "ws://" + u.Substring(7);
            else if (u.StartsWith("https://")) u = "wss://" + u.Substring(8);
            return u;
        }

        public void Connect(string url)
        {
            Disconnect();
            int gen = ++generation;
            userDisconnected = false;
            reconnectAttempts = 0;
            Url = Web.NormalizeUrl(url);
            WsAddr = FormatWebSocketUrl(Url);
            Data = null;
            Rds = null;
            TunerInfo = new TunerInfo();
            PingTime = null;
            lock (decoder) decoder.ResetState();
            Connecting?.Invoke(Url);
            StartSockets(gen);
            _ = RefreshTunerInfo();
            pumpTimer = new Timer(_ => Pump(gen), null, ThrottleMs, ThrottleMs);
            rdsTimer = new Timer(_ =>
            {
                RdsSnapshot snap;
                lock (decoder) snap = decoder.Snapshot();
                Post(gen, () => { Rds = snap; RdsReceived?.Invoke(snap); });
            }, null, RdsRequestMs, RdsRequestMs);
            pingTimer = new Timer(_ => DoPing(gen), null, 0, PingMs);
        }

        public void Disconnect()
        {
            generation++;
            userDisconnected = true;
            reconnectTimer?.Dispose(); reconnectTimer = null;
            pumpTimer?.Dispose(); pumpTimer = null;
            rdsTimer?.Dispose(); rdsTimer = null;
            pingTimer?.Dispose(); pingTimer = null;
            try { socketsCts?.Cancel(); } catch { }
            socketsCts = null;
            mainWs = null;
            StopAudioInternal();
            audioWanted = false;
            AudioPlaying = false;
            while (commands.TryDequeue(out _)) { }
        }

        void StartSockets(int gen)
        {
            try { socketsCts?.Cancel(); } catch { }
            socketsCts = new CancellationTokenSource();
            var token = socketsCts.Token;
            Task.Run(() => RunMain(gen, token));
            Task.Run(() => RunRds(gen, token));
        }

        ClientWebSocket NewSocket(string tag)
        {
            var ws = new ClientWebSocket();
            try { ws.Options.SetRequestHeader("User-Agent", $"{userAgent} ({tag})"); } catch { }
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            return ws;
        }

        static async Task<string> ReceiveText(ClientWebSocket ws, byte[] buf, MemoryStream ms, CancellationToken token)
        {
            ms.SetLength(0);
            while (true)
            {
                var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), token).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close) return null;
                ms.Write(buf, 0, r.Count);
                if (r.EndOfMessage) return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }

        async Task RunMain(int gen, CancellationToken token)
        {
            var ws = NewSocket("control");
            try
            {
                await ws.ConnectAsync(new Uri(WsAddr + "/text"), token).ConfigureAwait(false);
                mainWs = ws;
                DebugLog(gen, "main ws open");
                Post(gen, () => { reconnectAttempts = 0; Opened?.Invoke(); });
                var buf = new byte[16384];
                var ms = new MemoryStream();
                while (!token.IsCancellationRequested)
                {
                    var s = await ReceiveText(ws, buf, ms, token).ConfigureAwait(false);
                    if (s == null) break;
                    Dictionary<string, object> j;
                    try { j = Json.ParseObject(s); } catch (Exception e) { DebugLog(gen, "json parse error: " + e.Message); continue; }
                    if (j == null) continue;
                    Post(gen, () => { Data = j; DataReceived?.Invoke(j); });
                }
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested) DebugLog(gen, "main ws error: " + e.Message);
            }
            finally
            {
                if (mainWs == ws) mainWs = null;
                try { ws.Abort(); ws.Dispose(); } catch { }
            }
            if (!token.IsCancellationRequested)
            {
                DebugLog(gen, "main ws closed");
                Post(gen, ScheduleReconnect);
            }
        }

        async Task RunRds(int gen, CancellationToken token)
        {
            var ws = NewSocket("rds");
            try
            {
                await ws.ConnectAsync(new Uri(WsAddr + "/rds"), token).ConfigureAwait(false);
                DebugLog(gen, "rds ws open");
                var buf = new byte[16384];
                var ms = new MemoryStream();
                while (!token.IsCancellationRequested)
                {
                    var s = await ReceiveText(ws, buf, ms, token).ConfigureAwait(false);
                    if (s == null) break;
                    lock (decoder) decoder.ParseMessage(s);
                }
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested) DebugLog(gen, "rds ws error: " + e.Message);
            }
            finally
            {
                try { ws.Abort(); ws.Dispose(); } catch { }
            }
        }

        void ScheduleReconnect()
        {
            if (userDisconnected || reconnectTimer != null) return;
            reconnectAttempts++;
            int delay = (int)Math.Min(30000, 1000 * Math.Pow(2, reconnectAttempts - 1));
            Reconnecting?.Invoke(reconnectAttempts, delay);
            int gen = generation;
            reconnectTimer = new Timer(_ => Post(gen, () =>
            {
                reconnectTimer?.Dispose();
                reconnectTimer = null;
                if (userDisconnected) return;
                StartSockets(gen);
            }), null, delay, Timeout.Infinite);
        }

        async void Pump(int gen)
        {
            if (Interlocked.Exchange(ref pumping, 1) == 1) return;
            try
            {
                var ws = mainWs;
                if (ws == null || ws.State != WebSocketState.Open || gen != generation) return;
                if (!commands.TryDequeue(out var cmd)) return;
                DebugLog(gen, "send " + cmd);
                var b = Encoding.UTF8.GetBytes(cmd);
                await ws.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception e) { DebugLog(gen, "send error: " + e.Message); }
            finally { Interlocked.Exchange(ref pumping, 0); }
        }

        async void DoPing(int gen)
        {
            try
            {
                int ms = await Web.GetPingTime(Url).ConfigureAwait(false);
                Post(gen, () => { PingTime = ms; PingReceived?.Invoke(ms); });
            }
            catch (Exception e) { DebugLog(gen, "ping error: " + e.Message); }
        }

        public async Task RefreshTunerInfo()
        {
            int gen = generation;
            try
            {
                var info = await Web.GetTunerInfo(Url);
                if (gen != generation) return;
                TunerInfo = info;
                TunerInfoReceived?.Invoke(info);
            }
            catch (Exception e) { if (debug) Log?.Invoke("tunerinfo error: " + e.Message); }
        }

        // ----- actions -----

        public void Enqueue(string cmd) => commands.Enqueue(cmd);

        void Set(string key, object value) { if (Data != null) Data[key] = value; }

        // Forget everything about the previous station after tuning.
        void ResetRdsState()
        {
            lock (decoder) decoder.ResetState();
            Rds = null;
            RdsReceived?.Invoke(null);
            if (Data != null)
            {
                foreach (var k in new[] { "pi", "ps", "ms", "rt0", "rt1" }) Data[k] = "";
                Data["pty"] = 0; Data["tp"] = 0; Data["ta"] = 0;
                Data["af"] = new object[0];
                Data["st"] = 0; Data["sig"] = 0;
                Data["txInfo"] = new Dictionary<string, object>();
                DataReceived?.Invoke(Data);
            }
        }

        public double Freq => Data.Num("freq") ?? 0;

        public void Tune(double mhz)
        {
            Enqueue("T" + Math.Round(mhz * 1000).ToString(System.Globalization.CultureInfo.InvariantCulture));
            ResetRdsState();
        }

        public void TuneToCurrent()
        {
            if (Data == null || Freq == 0) return;
            Tune(Freq);
        }

        public void SetAntenna(int idx) { Enqueue("Z" + idx); Set("ant", idx.ToString()); DataReceived?.Invoke(Data); }

        public int CurrentAntenna => (int)(Data.Num("ant") ?? 0);

        public void CycleAntenna()
        {
            if (Data == null) return;
            int count = Math.Max(TunerInfo.AntNames.Count, 1);
            SetAntenna((CurrentAntenna + 1) % count);
        }

        public void SetBandwidth(Bandwidth bw)
        {
            Enqueue("F" + (bw.Value2.HasValue ? bw.Value2.Value.ToString() : ""));
            Enqueue("W" + bw.Value);
            Set("bw", bw.Value.ToString());
            if (Data != null) DataReceived?.Invoke(Data);
        }

        public void SetAgc(int value)
        {
            Enqueue("A" + value);
            Set("agc", value.ToString());
            if (Data != null) DataReceived?.Invoke(Data);
        }

        public bool ForcedStereo => Data.Truthy("stForced");
        public bool Eq => Data.Truthy("eq");
        public bool Ims => Data.Truthy("ims");

        public void ToggleForcedStereo()
        {
            if (Data == null) return;
            var next = ForcedStereo ? "0" : "1";
            Enqueue("B" + next);
            Set("stForced", next);
            DataReceived?.Invoke(Data);
        }

        public void ToggleEq()
        {
            if (Data == null) return;
            int eq = Eq ? 0 : 1, ims = Ims ? 1 : 0;
            Enqueue($"G{eq}{ims}");
            Set("eq", eq);
            DataReceived?.Invoke(Data);
        }

        public void ToggleIms()
        {
            if (Data == null) return;
            int eq = Eq ? 1 : 0, ims = Ims ? 0 : 1;
            Enqueue($"G{eq}{ims}");
            Set("ims", ims);
            DataReceived?.Invoke(Data);
        }

        public void SendRaw(string s) { if (!string.IsNullOrEmpty(s)) Enqueue(s); }

        // ----- audio -----

        public void StartAudio()
        {
            audioWanted = true;
            if (audio != null) return;
            int gen = generation;
            var a = new AudioPlayer(WsAddr + "/audio", userAgent, Volume);
            a.Log += s => DebugLog(gen, s);
            a.Ended += reason => Post(gen, () =>
            {
                if (audio != a) return;
                audio = null;
                if (!audioWanted) return;
                AudioPlaying = false;
                AudioChanged?.Invoke(false);
                AudioProblem?.Invoke(reason + " Trying again in 3 seconds.");
                var t = new Timer(_ => Post(gen, () => { if (audioWanted && audio == null) StartAudio(); }), null, 3000, Timeout.Infinite);
                retryTimers.Add(t);
            });
            audio = a;
            a.Start();
            AudioPlaying = true;
            AudioChanged?.Invoke(true);
        }

        readonly List<Timer> retryTimers = new List<Timer>();

        void StopAudioInternal()
        {
            foreach (var t in retryTimers) t.Dispose();
            retryTimers.Clear();
            var a = audio;
            audio = null;
            a?.Stop();
        }

        public void StopAudio()
        {
            audioWanted = false;
            StopAudioInternal();
            AudioPlaying = false;
            AudioChanged?.Invoke(false);
        }

        public void ToggleAudio()
        {
            if (AudioPlaying || audioWanted) StopAudio(); else StartAudio();
        }

        public void SetVolume(int v)
        {
            Volume = Math.Max(0, Math.Min(100, v));
            audio?.SetVolume(Volume);
        }

        public (double L, double R)? Peak() => audio?.Peak();
    }
}
