// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Runs the shared web server on the phone's Wi-Fi address while Web access is on.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RawPhotos.Core;
using Windows.ApplicationModel.ExtendedExecution;
using Windows.ApplicationModel.ExtendedExecution.Foreground;
using Windows.Networking;
using Windows.Networking.Connectivity;
using Windows.Networking.Sockets;
using Windows.Storage;
using Windows.System.Display;
using Windows.UI.Core;

namespace RawPhotos
{
    public sealed class WebHost
    {
        public const string Port = "8096";
        const int MaxConnections = 24;
        static readonly TimeSpan Idle = TimeSpan.FromMinutes(2);

        readonly PhotoLibrary _photos;
        readonly CoreDispatcher _ui;
        readonly ApplicationDataContainer _settings = ApplicationData.Current.LocalSettings;
        readonly Dictionary<StreamSocket, DateTime> _open = new Dictionary<StreamSocket, DateTime>();
        readonly DisplayRequest _screen = new DisplayRequest();
        readonly SemaphoreSlim _switching = new SemaphoreSlim(1);
        StreamSocketListener _listener;
        WebServer _server;
        Timer _sweep;
        int _downloads;
        IDisposable _session;

        public Pairing Pairing { get; private set; }
        /// <summary>Why it isn't running although it is on, in plain words; null when all is well.</summary>
        public string Problem { get; private set; }
        /// <summary>Raised on the UI thread.</summary>
        public event Action Changed;

        public WebHost(PhotoLibrary photos, CoreDispatcher ui)
        {
            _photos = photos;
            _ui = ui;
            Pairing = new Pairing(_settings.Values["pairing"] as string);
            SavePairing();
            Pairing.Changed += () => { SavePairing(); Tell(); };
            NetworkInformation.NetworkStatusChanged += s => Tell();
        }

        void SavePairing() { _settings.Values["pairing"] = Pairing.State; }

        async void Tell() { await _ui.RunAsync(CoreDispatcherPriority.Normal, () => Changed?.Invoke()); }

        public bool On { get { return _settings.Values["web"] as bool? ?? false; } }

        public async Task SetOnAsync(bool on)
        {
            _settings.Values["web"] = on;
            if (on) await ResumeAsync(); else Pause();
            Tell();
        }

        /// <summary>The phone's address on the local network, or null.</summary>
        public static string Address
        {
            get
            {
                var all = NetworkInformation.GetHostNames().Where(h => h.Type == HostNameType.Ipv4 && h.IPInformation?.NetworkAdapter != null).ToList();
                // 71: Wi-Fi, 6: Ethernet (the PC, a dock)
                return (all.FirstOrDefault(h => h.IPInformation.NetworkAdapter.IanaInterfaceType == 71)
                     ?? all.FirstOrDefault(h => h.IPInformation.NetworkAdapter.IanaInterfaceType == 6))?.CanonicalName;
            }
        }

        public async Task ResumeAsync()
        {
            if (!On) return;
            await _switching.WaitAsync();
            try
            {
                await StayAwakeAsync();
                if (_listener != null) return;
                if (_server == null)
                {
                    var page = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///index.html"));
                    using (var s = await page.OpenStreamForReadAsync())
                    using (var m = new MemoryStream())
                    {
                        await s.CopyToAsync(m);
                        _server = new WebServer(_photos, Pairing, m.ToArray());
                    }
                    _server.Downloading += CountDownload;
                }
                var l = new StreamSocketListener();
                l.ConnectionReceived += (s, a) =>
                {
                    var unused = Task.Factory.StartNew(() => Serve(a.Socket), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                };
                await l.BindServiceNameAsync(Port);
                _listener = l;
                _sweep = new Timer(s => Sweep(DateTime.UtcNow - Idle), null, 30000, 30000);
                Problem = null;
            }
            catch (Exception)
            {
                Problem = "Web access couldn't start. Turn it off and on again.";
            }
            finally { _switching.Release(); }
            Tell();
        }

        public void Pause()
        {
            _listener?.Dispose();
            _listener = null;
            _sweep?.Dispose();
            _sweep = null;
            Sweep(DateTime.MaxValue);
            var s = _session;
            _session = null;
            s?.Dispose();
        }

        /// <summary>Asks Windows to let the app go on answering while another app is in front.</summary>
        async Task StayAwakeAsync()
        {
            if (_session != null) return;
            try
            {
                var s = new ExtendedExecutionForegroundSession { Reason = ExtendedExecutionForegroundReason.Unconstrained, Description = "Web access" };
                s.Revoked += (o, a) => _session = null;
                if (await s.RequestExtensionAsync() == ExtendedExecutionForegroundResult.Allowed) { _session = s; return; }
                s.Dispose();
            }
            catch (Exception) { }   // not on this version of Windows: ask for the ordinary kind
            try
            {
                var s = new ExtendedExecutionSession { Reason = ExtendedExecutionReason.Unspecified, Description = "Web access" };
                s.Revoked += (o, a) => _session = null;
                if (await s.RequestExtensionAsync() == ExtendedExecutionResult.Allowed) { _session = s; return; }
                s.Dispose();
            }
            catch (Exception) { }   // works only while the app is in front, then
        }

        async void CountDownload(int change)
        {
            // the screen going off would drop Wi-Fi in the middle of a copy
            await _ui.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                int before = _downloads;
                _downloads += change;
                if (before == 0 && _downloads == 1) _screen.RequestActive();
                else if (before == 1 && _downloads == 0) _screen.RequestRelease();
            });
        }

        void Serve(StreamSocket socket)
        {
            using (socket)
            {
                lock (_open)
                {
                    if (_open.Count >= MaxConnections) return;
                    _open[socket] = DateTime.UtcNow;
                }
                try
                {
                    _server.Serve(new Watched(this, socket, socket.InputStream.AsStreamForRead(0)),
                                  new Watched(this, socket, socket.OutputStream.AsStreamForWrite(0)));
                }
                catch (Exception e) { System.Diagnostics.Debug.WriteLine("connection ended: " + e.Message); }
                finally { lock (_open) _open.Remove(socket); }
            }
        }

        void Sweep(DateTime quietSince)
        {
            List<StreamSocket> old;
            lock (_open) old = _open.Where(p => p.Value <= quietSince).Select(p => p.Key).ToList();
            foreach (var s in old) s.Dispose();   // its thread then ends with an error and cleans up
        }

        /// <summary>Notes when a connection last did something.</summary>
        sealed class Watched : Stream
        {
            readonly WebHost _host;
            readonly StreamSocket _socket;
            readonly Stream _s;
            public Watched(WebHost host, StreamSocket socket, Stream s) { _host = host; _socket = socket; _s = s; }

            void Note() { lock (_host._open) if (_host._open.ContainsKey(_socket)) _host._open[_socket] = DateTime.UtcNow; }

            public override int Read(byte[] b, int o, int n) { int r = _s.Read(b, o, n); Note(); return r; }
            public override void Write(byte[] b, int o, int n) { _s.Write(b, o, n); Note(); }
            public override void Flush() { _s.Flush(); }
            public override bool CanRead { get { return _s.CanRead; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return _s.CanWrite; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override long Seek(long o, SeekOrigin w) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }
    }
}
