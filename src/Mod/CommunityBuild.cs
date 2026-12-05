// This is a community build of RDR2 Co-op (https://github.com/IceMunkz/rdr2-coop, branch freeroam), not the official
// mod by BigCheeseThe3st. The original's CONTRIBUTING.md asks that modified builds don't ship under its name or update
// channel, so this build:
// - never checks for or offers the official update, or the switch to its beta/rc channels (either would replace
//   these fixes with the official DLL);
// - never uploads logs to the original developer's log store (they'd be logs of code they didn't write);
// - leaves the original's online room list off unless ListServer= in RDR2Coop.ini names one (join with a join code,
//   by address or on your own network instead), so its players don't land in official players' games unasked;
// - never uses the original's joining without port forwarding (STUN, the rendezvous through its room list and a
//   Cloudflare TURN relay): joins go straight to the host's address (its router's, Tailscale's or the home network's).
// Everything else works as in the official mod, and players on the official 0.9.1 (protocol 14) can still join a
// community host by address, and the other way round. GPL-3.0, like the original (LICENSE, NOTICE).
namespace RDR2Coop.Mod
{
    static class CommunityBuild
    {
        public static readonly bool On = true;   // not const: the official code paths stay compiled (and warning-free)
        public const string Name = "RDR2 Co-op Community (unofficial)";
    }
}
