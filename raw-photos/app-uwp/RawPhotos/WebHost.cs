// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
//
// Runs the shared server that linked computers copy from, on the phone's Wi-Fi address, while syncing is on.
//
// With background sync on, Windows' socket broker keeps the listening port when the app is paused or
// closed. A computer that connects then starts the app for half a minute without its window, and the
// port goes back to the broker. The phone does nothing by itself, and nobody can connect while it
// sleeps with Wi-Fi off, so it costs battery only while photos are copied.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RawPhotos.Core;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Background;
using Windows.ApplicationModel.ExtendedExecution;
using Windows.ApplicationModel.ExtendedExecution.Foreground;
using Windows.Networking;
using Windows.Networking.Connectivity;
using Windows.Networking.ServiceDiscovery.Dnssd;
using Windows.Networking.Sockets;
using Windows.Security.ExchangeActiveSyncProvisioning;
using Windows.Storage;
using Windows.System.Display;
using Windows.UI.Core;

namespace RawPhotos
{
    public sealed class WebHost
    {
        public const string Port = "8096";
        const int MaxConnections = 24;
        static readonly TimeSpan Idle = TimeSpan.FromMinutes(2), Greeting = TimeSpan.FromSeconds(10);

        // Windows allows a background task 30 seconds
        static readonly TimeSpan LastStart = TimeSpan.FromSeconds(17), LastMoment = TimeSpan.FromSeconds(26), Quiet = TimeSpan.FromSeconds(3);
        const string SocketId = "web", ConnectedTask = "web-connected", AwakeTask = "web-awake", StartTask = "web-start";

        readonly PhotoLibrary _photos;
        CoreDispatcher _ui;   // null while there is no window
        bool _inFront;
        readonly ApplicationDataContainer _settings = ApplicationData.Current.LocalSettings;
        readonly Dictionary<StreamSocket, Visit> _open = new Dictionary<StreamSocket, Visit>();
        readonly DisplayRequest _screen = new DisplayRequest();
        readonly SemaphoreSlim _switching = new SemaphoreSlim(1);
        StreamSocketListener _listener;
        DnssdServiceInstance _announced;   // ends with the listener it was made for
        string _announcedAt;               // the phone's address then
        WebServer _server;
        Timer _sweep;
        int _downloads;
        bool _screenOn, _asking;
        IDisposable _session;   // lets the app run behind others
        DateTime _lastUse;      // when the last connection ended
        Func<bool> _closing;    // set while a background task runs

        public Pairing Pairing { get; private set; }
        /// <summary>Why it isn't running although it is on, in plain words; null when all is well.</summary>
        public string Problem { get; private set; }
        /// <summary>Raised on the UI thread.</summary>
        public event Action Changed;

        public WebHost(PhotoLibrary photos)
        {
            _photos = photos;
            // links from before syncing was encrypted don't count any more: their keys went over the network
            _settings.Values.Remove("pairing");
            Pairing = new Pairing(_settings.Values["links"] as string);
            SavePairing();
            Pairing.Changed += () => { SavePairing(); Tell(); };
            NetworkInformation.NetworkStatusChanged += s => { Tell(); var unused = AnnounceAsync(); };
        }

        void SavePairing() { _settings.Values["links"] = Pairing.State; }

        /// <summary>On the UI thread. Copying may be under way already.</summary>
        public void ShowIn(CoreDispatcher ui) { _ui = ui; KeepScreenOn(); }

        async void Tell()
        {
            if (_ui != null) await _ui.RunAsync(CoreDispatcherPriority.Normal, () => Changed?.Invoke());
        }

        public bool On { get { return _settings.Values["web"] as bool? ?? false; } }

        public async Task SetOnAsync(bool on)
        {
            _settings.Values["web"] = on;
            if (on) await ResumeAsync(); else { Unregister(); await PauseAsync(); }
            Tell();
        }

        /// <summary>Whether linked computers can copy photos while the app is closed.</summary>
        public bool Background { get { return _settings.Values["background"] as bool? ?? false; } }

        /// <summary>False when Windows doesn't allow it.</summary>
        public async Task<bool> SetBackgroundAsync(bool on)
        {
            if (on)
            {
                var allowed = await BackgroundExecutionManager.RequestAccessAsync();
                if (allowed == BackgroundAccessStatus.DeniedByUser || allowed == BackgroundAccessStatus.DeniedBySystemPolicy || allowed == BackgroundAccessStatus.Unspecified) return false;
            }
            _settings.Values["background"] = on;
            if (!on) Unregister();
            // a port can be lent to the broker only if that was said before it was opened
            await _switching.WaitAsync();
            try { Close(); } finally { _switching.Release(); }
            await ResumeAsync();
            return true;
        }

        static IBackgroundTaskRegistration Registered(string name)
        {
            return BackgroundTaskRegistration.AllTasks.Values.FirstOrDefault(t => t.Name == name);
        }

        /// <summary>The task that runs when a computer connects. The other two only put the port back
        /// with the broker, which forgets it when the phone restarts or the app is updated.</summary>
        static IBackgroundTaskRegistration Register()
        {
            if (Registered(AwakeTask) == null) Register(AwakeTask, new SystemTrigger(SystemTriggerType.UserPresent, false));
            if (Registered(StartTask) == null) Register(StartTask, new SystemTrigger(SystemTriggerType.SessionConnected, false));
            return Registered(ConnectedTask) ?? Register(ConnectedTask, new SocketActivityTrigger());
        }

        static IBackgroundTaskRegistration Register(string name, IBackgroundTrigger trigger)
        {
            var b = new BackgroundTaskBuilder { Name = name, IsNetworkRequested = name == ConnectedTask };
            b.SetTrigger(trigger);
            return b.Register();
        }

        static void Unregister()
        {
            foreach (var t in BackgroundTaskRegistration.AllTasks.Values.ToList()) t.Unregister(true);
        }

        /// <summary>One of the background tasks: takes the port, serves whoever connected until it is
        /// quiet or time is up, and gives the port back.</summary>
        public async Task RunInBackgroundAsync(IBackgroundTaskInstance task)
        {
            var clock = Stopwatch.StartNew();
            var stop = new CancellationTokenSource();
            task.Canceled += (s, reason) => { Debug.WriteLine("background task: " + reason); stop.Cancel(); };
            if (_inFront || !On || !Background) return;
            if (task.Task.Name != ConnectedTask)
            {
                // while a computer is served, that task has the port and gives it back
                if (_closing != null || SocketActivityInformation.AllSockets.ContainsKey(SocketId)) return;
                await ListenAsync();
                if (_closing != null) return;
            }
            else
            {
                _closing = () => !_inFront && clock.Elapsed > LastStart;
                try
                {
                    await ListenAsync();
                    _lastUse = DateTime.UtcNow;
                    while (!_inFront && !stop.IsCancellationRequested && clock.Elapsed < LastMoment && DateTime.UtcNow - LastUse() < Quiet)
                        await Task.Delay(250);
                    if (!_inFront && !stop.IsCancellationRequested && clock.Elapsed < LastStart) await _photos.ClearAsync();
                }
                finally { _closing = null; }
            }
            if (!_inFront) await PauseAsync();
        }

        DateTime LastUse()
        {
            lock (_open) return _open.Count == 0 ? _lastUse : _open.Values.Max(v => v.Last);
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

        /// <summary>The app is in front, or on again.</summary>
        public async Task ResumeAsync()
        {
            _inFront = true;
            if (!On) return;
            string version = Package.Current.Id.Version.Minor + "." + Package.Current.Id.Version.Build;
            if (Background && (_settings.Values["allowed"] as string) != version)
            {
                // an updated app has to ask again
                _settings.Values["allowed"] = version;
                BackgroundExecutionManager.RemoveAccess();
                await BackgroundExecutionManager.RequestAccessAsync();
            }
            await ListenAsync();
            // with background sync Windows wakes the app instead, and it only stays awake while photos are copied
            if (!Background) await StayAwakeAsync();
        }

        async Task ListenAsync()
        {
            bool fresh = false;
            await _switching.WaitAsync();
            try
            {
                if (_listener != null) return;
                if (_server == null)
                {
                    _server = new WebServer(_photos, Pairing);
                    _server.Name = new EasClientDeviceInformation().FriendlyName;
                    _server.Clearing = _photos.Clearing;
                    _server.Downloading += CountDownload;
                    _server.Closing = () => _closing?.Invoke() == true;
                }
                // the broker may have it
                SocketActivityInformation lent;
                var l = SocketActivityInformation.AllSockets.TryGetValue(SocketId, out lent) ? lent.StreamSocketListener : null;
                bool open = l != null;
                if (!open)
                {
                    l = new StreamSocketListener();
                    if (Background) l.EnableTransferOwnership(Register().TaskId, SocketActivityConnectedStandbyAction.DoNotWake);
                }
                l.ConnectionReceived += (s, a) =>
                {
                    var unused = Task.Factory.StartNew(() => Serve(a.Socket), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                };
                if (!open) await l.BindServiceNameAsync(Port);
                _listener = l;
                _announcedAt = null;
                fresh = !open;
                _sweep = new Timer(s => Tidy(), null, 30000, 30000);
                Problem = null;
            }
            catch (Exception)
            {
                Problem = "Syncing couldn't start. Turn it off and on again.";
            }
            finally { _switching.Release(); }
            Tell();
            // a computer that woke the app has found it already
            if (fresh || _inFront) { var unused = AnnounceAsync(); }
        }

        /// <summary>Tells the network by Bonjour (DNS-SD) that Rawzy is here, again after the phone's address
        /// changed, so that linked computers find it. Without it they look through the network themselves.</summary>
        async Task AnnounceAsync()
        {
            await _switching.WaitAsync();
            try
            {
                string at = Address;
                if (_listener == null || at == null || at == _announcedAt) return;
                var phone = NetworkInformation.GetHostNames().FirstOrDefault(h => h.Type == HostNameType.DomainName && h.RawName.EndsWith(".local", StringComparison.OrdinalIgnoreCase));
                var service = new DnssdServiceInstance("Rawzy._rawzy._tcp.local", phone, ushort.Parse(Port));
                var result = await service.RegisterStreamSocketListenerAsync(_listener);
                if (result.Status != DnssdRegistrationStatus.Success) { Debug.WriteLine("announcing: " + result.Status); return; }
                _announced = service;
                _announcedAt = at;
            }
            catch (Exception e) { Debug.WriteLine("announcing: " + e.Message); }
            finally { _switching.Release(); }
        }

        /// <summary>The app is about to be paused, or syncing is off.</summary>
        public async Task PauseAsync()
        {
            _inFront = false;
            await _switching.WaitAsync();
            try
            {
                var l = _listener;
                if (l != null && On && Background)
                {
                    try
                    {
                        await l.CancelIOAsync();
                        l.TransferOwnership(SocketId);
                        _listener = null;
                    }
                    catch (Exception e) { Debug.WriteLine("lending the port: " + e); }   // it opens again when the phone is next used
                }
                Close();
            }
            finally { _switching.Release(); }
        }

        void Close()
        {
            if (_listener != null)
            {
                _listener.Dispose();
                _listener = null;
                _announced = null;
            }
            _sweep?.Dispose();
            _sweep = null;
            Sweep(v => true);
            Interlocked.Exchange(ref _session, null)?.Dispose();
        }

        /// <summary>Asks Windows to let the app go on answering while another app is in front.</summary>
        async Task StayAwakeAsync()
        {
            if (_session != null || _asking) return;
            _asking = true;
            try
            {
                var s = await AskToStayAwakeAsync();
                // it may have been turned off meanwhile
                if (_listener == null) s?.Dispose(); else _session = s;
            }
            finally { _asking = false; }
        }

        /// <summary>Null when Windows doesn't let it.</summary>
        async Task<IDisposable> AskToStayAwakeAsync()
        {
            try
            {
                var s = new ExtendedExecutionForegroundSession { Reason = ExtendedExecutionForegroundReason.Unconstrained, Description = "Syncing" };
                s.Revoked += (o, a) => { Interlocked.CompareExchange(ref _session, null, s); s.Dispose(); };
                if (await s.RequestExtensionAsync() == ExtendedExecutionForegroundResult.Allowed) return s;
                s.Dispose();
            }
            catch (Exception) { }   // not on this version of Windows: ask for the ordinary kind
            try
            {
                var s = new ExtendedExecutionSession { Reason = ExtendedExecutionReason.Unspecified, Description = "Syncing" };
                s.Revoked += (o, a) => { Interlocked.CompareExchange(ref _session, null, s); s.Dispose(); };
                if (await s.RequestExtensionAsync() == ExtendedExecutionResult.Allowed) return s;
                s.Dispose();
            }
            catch (Exception) { }   // works only while the app is in front, then
            return null;
        }

        async void CountDownload(int change)
        {
            Interlocked.Add(ref _downloads, change);
            if (_ui != null) await _ui.RunAsync(CoreDispatcherPriority.Normal, KeepScreenOn);
        }

        /// <summary>The screen going off would drop Wi-Fi in the middle of a copy.</summary>
        void KeepScreenOn()
        {
            bool copying = Volatile.Read(ref _downloads) > 0;
            if (copying && _inFront && Background) { var unused = StayAwakeAsync(); }   // until Tidy finds it quiet
            if (copying == _screenOn) return;
            _screenOn = copying;
            if (copying) _screen.RequestActive(); else _screen.RequestRelease();
        }

        void Serve(StreamSocket socket)
        {
            using (socket)
            {
                var visit = new Visit { Came = DateTime.UtcNow, Last = DateTime.UtcNow };
                StreamSocket last = null;
                lock (_open)
                {
                    if (_open.Count >= MaxConnections)
                    {
                        // whoever hasn't shown a link makes room, so that nobody can keep linked computers out
                        last = _open.Where(p => !p.Value.Linked).OrderBy(p => p.Value.Came).Select(p => p.Key).FirstOrDefault();
                        if (last == null) return;
                        _open.Remove(last);
                    }
                    _open[socket] = visit;
                }
                last?.Dispose();
                try
                {
                    _server.Serve(new Watched(this, visit, socket.InputStream.AsStreamForRead(0)),
                                  new Watched(this, visit, socket.OutputStream.AsStreamForWrite(0)), () => visit.Linked = true);
                }
                catch (Exception e) { Debug.WriteLine("connection ended: " + e.Message); }
                finally { lock (_open) { _open.Remove(socket); _lastUse = DateTime.UtcNow; } }
            }
        }

        /// <summary>Every half minute: ends idle connections, and lets the app sleep when nothing is copied.</summary>
        void Tidy()
        {
            var now = DateTime.UtcNow;
            Sweep(v => now - v.Last > Idle || !v.Linked && now - v.Came > Greeting);
            if (Background && now - LastUse() > Quiet) Interlocked.Exchange(ref _session, null)?.Dispose();
        }

        void Sweep(Func<Visit, bool> which)
        {
            List<StreamSocket> old;
            lock (_open) old = _open.Where(p => which(p.Value)).Select(p => p.Key).ToList();
            foreach (var s in old) s.Dispose();   // its thread then ends with an error and cleans up
        }

        /// <summary>One connection.</summary>
        sealed class Visit
        {
            public DateTime Came, Last;   // Last: when it last did something
            public bool Linked;           // a linked computer, as its key showed
        }

        /// <summary>Notes when a connection last did something.</summary>
        sealed class Watched : Stream
        {
            readonly WebHost _host;
            readonly Visit _visit;
            readonly Stream _s;
            public Watched(WebHost host, Visit visit, Stream s) { _host = host; _visit = visit; _s = s; }

            void Note() { lock (_host._open) _visit.Last = DateTime.UtcNow; }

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
