// Plays a tuner's /audio stream. The server sends MP3 over a websocket;
// Windows' own MP3 decoder (ACM, through NAudio) turns it into sound.
// Replaces ffplay and the ffmpeg level meter used by the console version.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace FmDxAccessible
{
    class AudioPlayer
    {
        readonly string url;
        readonly string userAgent;
        float volume;
        CancellationTokenSource cts;
        ByteQueueStream stream;
        VolumeWaveProvider16 volumeProvider;
        volatile bool stopping;

        // Peak level in dBFS over the last 1.5 seconds, per channel.
        readonly object peakLock = new object();
        double peakL = -100, peakR = -100;
        DateTime peakSince = DateTime.UtcNow;

        public event Action<string> Ended;   // stream stopped by itself (reason); raised on a worker thread
        public event Action<string> Log;

        public AudioPlayer(string url, string userAgent, int volumePercent)
        {
            this.url = url;
            this.userAgent = userAgent;
            volume = volumePercent / 100f;
        }

        public void SetVolume(int percent)
        {
            volume = Math.Max(0, Math.Min(100, percent)) / 100f;
            var v = volumeProvider;
            if (v != null) v.Volume = volume;
        }

        public (double L, double R) Peak()
        {
            lock (peakLock) return (peakL, peakR);
        }

        public void Start()
        {
            stopping = false;
            cts = new CancellationTokenSource();
            stream = new ByteQueueStream();
            var token = cts.Token;
            var s = stream;
            Task.Run(() => Receive(s, token));
            var t = new Thread(() => Decode(s)) { IsBackground = true, Name = "audio decode" };
            t.Start();
        }

        public void Stop()
        {
            stopping = true;
            try { cts?.Cancel(); } catch { }
            stream?.Complete();
        }

        async Task Receive(ByteQueueStream s, CancellationToken token)
        {
            string reason = "Audio stream ended.";
            var ws = new ClientWebSocket();
            try
            {
                try { ws.Options.SetRequestHeader("User-Agent", userAgent + " (audio)"); } catch { }
                await ws.ConnectAsync(new Uri(url), token).ConfigureAwait(false);
                var hello = Encoding.UTF8.GetBytes("{\"type\":\"fallback\",\"data\":\"mp3\"}");
                await ws.SendAsync(new ArraySegment<byte>(hello), WebSocketMessageType.Text, true, token).ConfigureAwait(false);
                var buf = new byte[65536];
                while (!token.IsCancellationRequested)
                {
                    var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), token).ConfigureAwait(false);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    if (r.MessageType == WebSocketMessageType.Binary && r.Count > 0) s.Write(buf, 0, r.Count);
                }
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested) { reason = "Audio connection failed: " + e.Message; Log?.Invoke("audio ws: " + e.Message); }
            }
            finally
            {
                try { ws.Abort(); ws.Dispose(); } catch { }
                s.Complete();
                if (!stopping) Ended?.Invoke(reason);
            }
        }

        void Decode(ByteQueueStream s)
        {
            IMp3FrameDecompressor decompressor = null;
            BufferedWaveProvider buffered = null;
            WaveOutEvent waveOut = null;
            var pcm = new byte[65536];
            int formatKey = 0;
            try
            {
                while (true)
                {
                    Mp3Frame frame;
                    try { frame = Mp3Frame.LoadFromStream(s); }
                    catch (EndOfStreamException) { break; }
                    if (frame == null) break;

                    int channels = frame.ChannelMode == ChannelMode.Mono ? 1 : 2;
                    int key = frame.SampleRate * 10 + channels;
                    if (decompressor == null || key != formatKey)
                    {
                        // First frame, or the station changed format: (re)build the chain.
                        waveOut?.Dispose();
                        decompressor?.Dispose();
                        formatKey = key;
                        var wf = new Mp3WaveFormat(frame.SampleRate, channels, frame.FrameLength, frame.BitRate);
                        decompressor = new AcmMp3FrameDecompressor(wf);
                        buffered = new BufferedWaveProvider(decompressor.OutputFormat)
                        {
                            BufferDuration = TimeSpan.FromSeconds(5),
                            DiscardOnBufferOverflow = true,
                        };
                        volumeProvider = new VolumeWaveProvider16(buffered) { Volume = volume };
                        waveOut = new WaveOutEvent { DesiredLatency = 250, NumberOfBuffers = 3 };
                        waveOut.Init(volumeProvider);
                        waveOut.Play();
                    }

                    int n;
                    try { n = decompressor.DecompressFrame(frame, pcm, 0); }
                    catch (Exception e) { Log?.Invoke("mp3 decode: " + e.Message); continue; }
                    if (n <= 0) continue;
                    MeasurePeak(pcm, n, decompressor.OutputFormat.Channels);
                    // Keep playback close to real time: if we've fallen behind, drop the backlog.
                    if (buffered.BufferedDuration > TimeSpan.FromSeconds(1.5)) buffered.ClearBuffer();
                    buffered.AddSamples(pcm, 0, n);
                }
            }
            catch (Exception e)
            {
                Log?.Invoke("audio: " + e.Message);
                if (!stopping) { stopping = true; try { cts?.Cancel(); } catch { } Ended?.Invoke("Audio could not play: " + e.Message); }
            }
            finally
            {
                try { waveOut?.Stop(); } catch { }
                waveOut?.Dispose();
                decompressor?.Dispose();
                volumeProvider = null;
                lock (peakLock) { peakL = peakR = -100; }
            }
        }

        void MeasurePeak(byte[] pcm, int count, int channels)
        {
            int maxL = 0, maxR = 0;
            int step = 2 * channels;
            for (int i = 0; i + step <= count; i += step)
            {
                int l = Math.Abs((int)BitConverter.ToInt16(pcm, i));
                if (l > maxL) maxL = l;
                if (channels > 1)
                {
                    int r = Math.Abs((int)BitConverter.ToInt16(pcm, i + 2));
                    if (r > maxR) maxR = r;
                }
            }
            if (channels == 1) maxR = maxL;
            double dl = maxL > 0 ? 20 * Math.Log10(maxL / 32768.0) : -100;
            double dr = maxR > 0 ? 20 * Math.Log10(maxR / 32768.0) : -100;
            lock (peakLock)
            {
                var now = DateTime.UtcNow;
                if ((now - peakSince).TotalMilliseconds > 1500) { peakL = peakR = -100; peakSince = now; }
                peakL = Math.Max(peakL, dl);
                peakR = Math.Max(peakR, dr);
            }
        }
    }

    // A pipe between the websocket and the MP3 frame reader. Read blocks until
    // the requested bytes arrive or the stream is completed.
    class ByteQueueStream : Stream
    {
        readonly object l = new object();
        readonly Queue<byte[]> q = new Queue<byte[]>();
        byte[] cur;
        int curPos;
        long queued, pos;
        bool done;
        const long MaxQueued = 512 * 1024;

        public void Complete() { lock (l) { done = true; Monitor.PulseAll(l); } }

        public override void Write(byte[] buffer, int offset, int count)
        {
            var c = new byte[count];
            Buffer.BlockCopy(buffer, offset, c, 0, count);
            lock (l)
            {
                if (done) return;
                q.Enqueue(c);
                queued += count;
                while (queued > MaxQueued && q.Count > 1) queued -= q.Dequeue().Length;
                Monitor.PulseAll(l);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int total = 0;
            lock (l)
            {
                while (total < count)
                {
                    if (cur == null || curPos >= cur.Length)
                    {
                        while (q.Count == 0 && !done) Monitor.Wait(l);
                        if (q.Count == 0) break;
                        cur = q.Dequeue();
                        queued -= cur.Length;
                        curPos = 0;
                    }
                    int n = Math.Min(count - total, cur.Length - curPos);
                    Buffer.BlockCopy(cur, curPos, buffer, offset + total, n);
                    curPos += n;
                    total += n;
                }
            }
            pos += total;
            return total;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
