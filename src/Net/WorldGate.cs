// Whether the game's world can take new entities this frame. While the guest's story is being swapped (the game's own
// restore restarts the world under us) or a loading screen is up, CREATE_PED threw inside the game and took the whole
// script down: a guest who rejoined right after a session that had left the host's save loaded (a tester's logs,
// 4 Dec: "taking our own story back" ran while the copies of the host's people were being made, and 20 s into the
// restore the script aborted in CREATE_PED). Closed while busy, and for SettleMs after, so the first frames of the
// rebuilt world don't get ours either. Pure so the tests can run it; the game side feeds it once a tick.
namespace RDR2Coop.Net
{
    public sealed class WorldGate
    {
        public const int SettleMs = 2000;
        long _freeSince;   // -1 = busy now
        bool _open = true;

        /// <summary>False while the world is being rebuilt and for <see cref="SettleMs"/> after: make nothing then.</summary>
        public bool Open => _open;
        /// <summary>Times the gate closed (diagnostics and tests).</summary>
        public int Closings { get; private set; }

        /// <summary>Once a tick. Returns +1 when the gate just opened, -1 when it just closed, 0 otherwise.</summary>
        public int Update(long now, bool busy)
        {
            if (busy)
            {
                _freeSince = -1;
                if (!_open) return 0;
                _open = false;
                Closings++;
                return -1;
            }
            if (_open) return 0;
            if (_freeSince < 0) _freeSince = now;
            if (now - _freeSince < SettleMs) return 0;
            _open = true;
            return 1;
        }
    }
}
