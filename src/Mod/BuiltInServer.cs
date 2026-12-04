// RunServer=Yes: this game runs the co-op server (Net/Relay.cs) and, with
// UPnP=Yes, asks the router to open its port so friends can join over the
// internet; with Public=Yes it also lists the room in the online server
// browser. Router and list talk happen on a background thread; the game picks
// up what to tell the player with TakeNote() from its tick.
using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RDR2Coop.Net;

namespace RDR2Coop.Mod
{
    sealed class BuiltInServer : IDisposable
    {
        const int RenewMs = 30 * 60 * 1000, AnnounceMs = 60 * 1000;

        readonly RelayHost _host;
        readonly int _port;
        readonly string _roomName, _listServer;   // _listServer null: not listed online
        readonly ManualResetEvent _stop = new ManualResetEvent(false);
        volatile Upnp _upnp;
        readonly ConcurrentQueue<string> _notes = new ConcurrentQueue<string>();   // a queue, not one slot: a second note must not erase an unread first one

        public string Status { get; private set; }
        public string ListedAs { get; private set; }   // our address in the online list, once listed
        public string RouterIp => _upnp != null && _opened && !Shared(_upnp.PublicIp) ? _upnp.PublicIp : null;   // the internet address friends join (the co-op menu's join code)
        volatile bool _opened;   // the router opened the port (and gave an address)
        public int Port => _port;

        BuiltInServer(RelayHost host, int port, bool upnp, string roomName, string listServer)
        {
            _host = host;
            _port = port;
            _roomName = roomName;
            _listServer = listServer;
            Status = $"server '{roomName}' on UDP {port}";
            if (!upnp) { CoopScript.Log($"Co-op server running (UDP {port}). UPnP is off: Tailscale, or UDP {port} forwarded to this PC by hand."); _notes.Enqueue(Ready); }
            if (upnp || listServer != null) new Thread(() => Background(upnp)) { IsBackground = true, Name = "RDR2Coop.ServerNet" }.Start();
        }

        // null (and a note saying why) when it can't run.
        // freeWorld ([Coop] FreeWorld=Yes, test mode): the server runs a free world instead of story co-op (src/Net/FreeWorld.cs);
        // worldFile: where it keeps what lasts (bodies, loose horses, wagons) and the time of day between runs.
        public static BuiltInServer Start(int port, string password, bool upnp, string roomName, string listServer, out string why, bool freeWorld = false, string worldFile = null)
        {
            why = null;
            if (string.IsNullOrEmpty(password)) { why = "Co-op: set a Password in RDR2Coop.ini to run the server"; return null; }
            if (freeWorld) CoopScript.Log("server: a free world (test mode): no host, every player in their own save, the server's clock");
            try { return new BuiltInServer(new RelayHost(port, password, l => CoopScript.Log("server: " + l), roomName, freeWorld, freeWorld ? worldFile : null), port, upnp, roomName, listServer); }
            catch (SocketException e)
            {
                why = $"Co-op: can't run the server, UDP {port} is in use ({e.SocketErrorCode}); joining whatever runs there";
                return null;
            }
        }

        const string Ready = "Co-op: your game is open for friends. F10 twice / Invite a friend shows your join code.";   // the address stays off the screen (streams)

        public string TakeNote() => _notes.TryDequeue(out string note) ? note : null;

        void Note(string text)
        {
            CoopScript.Log(text);
            _notes.Enqueue(text);
        }

        void Background(bool upnp)
        {
            try
            {
                if (upnp) OpenPort();
                var clock = System.Diagnostics.Stopwatch.StartNew();   // not TickCount: past 24.9 days of uptime it wraps and the lease was never renewed (from Erekle2909's fork)
                long nextRenew = clock.ElapsedMilliseconds + RenewMs;
                string lastError = "", lastRenewError = null, lastIp = _upnp?.PublicIp;
                do
                {
                    if (_listServer != null && !(_upnp != null && Shared(_upnp.PublicIp)))   // a shared (CGNAT) address can't be joined: not listed (OpenPort said why)
                    {
                        string err = RoomList.Announce(_listServer, _roomName, _port, _host.PlayerCount, 4, _upnp?.PublicIp, out string listedAs);
                        if (listedAs != null) ListedAs = listedAs;
                        if (err != null && err != lastError) Note("Co-op: your room couldn't be listed online: " + err);
                        else if (err == null && lastError != null) CoopScript.Log("listed online as '" + _roomName + "'");
                        lastError = err;
                    }
                    if (_upnp != null && clock.ElapsedMilliseconds >= nextRenew)   // keep the lease alive
                    {
                        string err = _upnp.Open(_port);
                        nextRenew = clock.ElapsedMilliseconds + RenewMs;
                        if (err != null && err != lastRenewError) Note("Co-op: the router stopped opening UDP " + _port + " (" + err + "): friends can't join until it's open again or forwarded by hand.");
                        lastRenewError = err;
                        _opened = err == null && !string.IsNullOrWhiteSpace(_upnp.PublicIp);
                        if (err == null && _upnp.PublicIp != lastIp)   // the provider gave a new address: the old join address is wrong now
                        {
                            lastIp = _upnp.PublicIp;
                            if (Shared(lastIp)) { Status = $"server '{_roomName}' on UDP {_port}, port open but {lastIp} is shared"; Note($"Co-op server running, but your internet address ({lastIp}) is shared by your provider (CGNAT), so friends can't reach it and it isn't listed online."); }
                            else { Status = $"server '{_roomName}' on UDP {_port}, friends join {lastIp}:{_port}"; Note($"Co-op server open to the internet: friends join {lastIp} port {_port}"); }
                        }
                    }
                }
                while (!_stop.WaitOne(_listServer != null ? AnnounceMs : RenewMs));
            }
            catch (Exception e) { Status += ", server network stopped"; Note("Co-op: the server's router/list work stopped: " + e.Message); }
        }

        void OpenPort()
        {
            var u = Upnp.Find();
            CoopScript.Log(Upnp.LastSearch);
            if (u == null)
            {
                Status += ", no UPnP router";
                Note($"Co-op server running. No UPnP router answered: forward UDP {_port} to this PC for friends over the internet (same network: they use this PC's address).");
                return;
            }
            string err = u.Open(_port);
            if (err == null && string.IsNullOrWhiteSpace(u.PublicIp)) err = "the router gave no internet address";   // never show an empty join address
            _upnp = u;   // kept even on failure: the renewal loop retries, a router that was busy at start can still open the port later
            if (err != null && err.Contains("gave no internet address"))
            {
                Status += ", UPnP gave no address";
                Note($"Co-op server running. The router opened UDP {_port} but gave no internet address ({err}): friends over the internet have no address to join. Same network: they use this PC's address.");
                return;
            }
            if (err != null)
            {
                Status += ", UPnP refused";
                Note($"Co-op server running. The router refused to open UDP {_port} ({err}): forward it to {u.LocalIp} by hand.");
                return;
            }
            if (Shared(u.PublicIp))
            {
                Status += $", port open but {u.PublicIp} is shared";
                Note($"Co-op server running, but your internet address ({u.PublicIp}) is shared by your provider (CGNAT), so friends can't reach it and it isn't listed online. Start a free dedicated server in the Discord's #find-a-partner, or use Tailscale or ZeroTier.");
            }
            else
            {
                _opened = true;
                Status += $", friends join {u.PublicIp}:{_port}";
                CoopScript.Log($"Co-op server open to the internet: friends join {u.PublicIp} port {_port}");
                _notes.Enqueue(Ready);
            }
        }

        static bool Shared(string ip)
        {
            if (!IPAddress.TryParse(ip ?? "", out var a) || a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] < 128)
                || (b[0] == 169 && b[1] == 254) || a.Equals(IPAddress.Any);   // link-local and 0.0.0.0 are not joinable either
        }

        public void Dispose()
        {
            _stop.Set();
            _host.Dispose();
            try { _upnp?.Close(_port); } catch (Exception) { }
            if (_listServer != null) RoomList.Remove(_listServer, _port);
        }
    }
}
