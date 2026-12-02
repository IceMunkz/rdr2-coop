// Trading between players (community build, [Gameplay] Trading; the game side is src/Mod/Trading.cs) and the list of
// goods the mod moves at all, shared with the host's story rewards (src/Net/Rewards.cs). Only goods the natives move
// by a plain hash and count: cash, the common shop weapons, ammo by type, satchel consumables, herbs and valuables.
// Never documents, story weapons (Arthur's, Dutch's...), kits, the lasso, the fishing rod, horses or clothes.
//
// One NoticeKind.Trade line per message (older builds ignore the kind), the first word the verb, ids 1-8 hex digits
// chosen by the giver, hashes as 1-8 hex digits, kind 1 money (cents, hash 0), 2 weapon, 3 ammo, 4 item, 5 satchel:
//   offer <id> <kind> <hash> <count>   giver -> receiver: nothing moves yet; the receiver is asked Y/N (30 s)
//   yes <id> / no <id>                 receiver -> giver: the answer (yes sent again every 2 s until the goods come)
//   gone <id>                          giver -> receiver: on yes, the giver no longer had it all: nothing moves
//   cancel <id>                        giver -> receiver: nobody answered in 30 s: the offer is off
//   give <id> <count>                  giver -> receiver: taken from the giver's game (the goods are in escrow), again
//                                      every 2 s until answered
//   got <id> <count>                   receiver -> giver: that many added (sent again for every repeat give); fewer than
//                                      given (a full satchel, ammo at its most) or 0 (never accepted, not known): the
//                                      giver gets the rest back
// The receiver adds goods once per id (a repeat give is only answered), and never for an offer it didn't accept. The
// giver takes once per id (a repeat yes resends the give). Goods in escrow go back to the giver when no got comes in
// 2 minutes, the receiver leaves, or the session ends: a receiver that added them and lost every answer and the link
// in the same moment is the one way to end with both (UDP; no reliable channel), the far rarer case than a lost item.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RDR2Coop.Net
{
    public enum GoodsKind : byte { Money = 1, Weapon = 2, Ammo = 3, Item = 4, Satchel = 5 }

    public struct Goods
    {
        public GoodsKind Kind;
        public uint Hash;     // 0 for money
        public int Count;     // cents for money
        public Goods(GoodsKind kind, uint hash, int count) { Kind = kind; Hash = hash; Count = count; }
        public Goods With(int count) => new Goods(Kind, Hash, count);
        public long Key => GoodsCatalog.Key(Kind, Hash);
    }

    public sealed class GoodsEntry
    {
        public GoodsKind Kind;
        public string Name, Label;
        public uint Hash;
        public bool Trade, Share;   // in the trade menu; shared from the host's story
    }

    public static class GoodsCatalog
    {
        // One message, at most (a reward is one gain of the host's; a trade is one offer).
        public const int MaxMoneyTrade = 10_000_00, MaxMoneyReward = 500_00, MaxAmmoTrade = 500, MaxAmmoReward = 200, MaxItemTrade = 50, MaxItemReward = 25;

        public static long Key(GoodsKind k, uint hash) => ((long)k << 32) | hash;

        /// <summary>The game's name hash (Jenkins one-at-a-time over the lower-cased name), as GET_HASH_KEY.</summary>
        public static uint Joaat(string s)
        {
            uint h = 0;
            foreach (char c in s.ToLowerInvariant()) { h += c; h += h << 10; h ^= h >> 6; }
            h += h << 3; h ^= h >> 11; h += h << 15;
            return h;
        }

        // Plain shop weapons (femga/rdr3_discoveries weapons.lua; the characters' own and the unique ones left out).
        static readonly string[,] Weapons =
        {
            { "weapon_revolver_cattleman", "Cattleman Revolver" }, { "weapon_revolver_doubleaction", "Double-Action Revolver" },
            { "weapon_revolver_schofield", "Schofield Revolver" }, { "weapon_revolver_lemat", "LeMat Revolver" },
            { "weapon_pistol_volcanic", "Volcanic Pistol" }, { "weapon_pistol_m1899", "M1899 Pistol" },
            { "weapon_pistol_semiauto", "Semi-Automatic Pistol" }, { "weapon_pistol_mauser", "Mauser Pistol" },
            { "weapon_repeater_carbine", "Carbine Repeater" }, { "weapon_repeater_winchester", "Lancaster Repeater" },
            { "weapon_repeater_henry", "Litchfield Repeater" }, { "weapon_repeater_evans", "Evans Repeater" },
            { "weapon_rifle_varmint", "Varmint Rifle" }, { "weapon_rifle_springfield", "Springfield Rifle" },
            { "weapon_rifle_boltaction", "Bolt Action Rifle" }, { "weapon_sniperrifle_rollingblock", "Rolling Block Rifle" },
            { "weapon_sniperrifle_carcano", "Carcano Rifle" }, { "weapon_shotgun_doublebarrel", "Double-Barreled Shotgun" },
            { "weapon_shotgun_sawedoff", "Sawed-Off Shotgun" }, { "weapon_shotgun_pump", "Pump-Action Shotgun" },
            { "weapon_shotgun_repeating", "Repeating Shotgun" }, { "weapon_shotgun_semiauto", "Semi-Auto Shotgun" },
            { "weapon_bow", "Bow" }, { "weapon_melee_knife", "Hunting Knife" }, { "weapon_melee_machete", "Machete" },
            { "weapon_melee_hatchet", "Hatchet" }, { "weapon_melee_hatchet_hunter", "Hunter Hatchet" },
            { "weapon_melee_hatchet_double_bit", "Double Bit Hatchet" }, { "weapon_melee_cleaver", "Cleaver" },
            { "weapon_thrown_tomahawk", "Tomahawk" }, { "weapon_thrown_throwing_knives", "Throwing Knives" },
            { "weapon_thrown_dynamite", "Dynamite" }, { "weapon_thrown_molotov", "Fire Bottle" },
        };

        // Ammo by type (femga ammo_types.lua): what the shops and the story's own weapons use.
        static readonly string[,] Ammo =
        {
            { "AMMO_REVOLVER", "Revolver ammo" }, { "AMMO_REVOLVER_EXPRESS", "Express revolver ammo" },
            { "AMMO_REVOLVER_HIGH_VELOCITY", "High velocity revolver ammo" }, { "AMMO_REVOLVER_SPLIT_POINT", "Split point revolver ammo" },
            { "AMMO_REVOLVER_EXPRESS_EXPLOSIVE", "Explosive revolver ammo" },
            { "AMMO_PISTOL", "Pistol ammo" }, { "AMMO_PISTOL_EXPRESS", "Express pistol ammo" },
            { "AMMO_PISTOL_HIGH_VELOCITY", "High velocity pistol ammo" }, { "AMMO_PISTOL_SPLIT_POINT", "Split point pistol ammo" },
            { "AMMO_PISTOL_EXPRESS_EXPLOSIVE", "Explosive pistol ammo" },
            { "AMMO_REPEATER", "Repeater ammo" }, { "AMMO_REPEATER_EXPRESS", "Express repeater ammo" },
            { "AMMO_REPEATER_HIGH_VELOCITY", "High velocity repeater ammo" }, { "AMMO_REPEATER_SPLIT_POINT", "Split point repeater ammo" },
            { "AMMO_REPEATER_EXPRESS_EXPLOSIVE", "Explosive repeater ammo" },
            { "AMMO_RIFLE", "Rifle ammo" }, { "AMMO_RIFLE_EXPRESS", "Express rifle ammo" },
            { "AMMO_RIFLE_HIGH_VELOCITY", "High velocity rifle ammo" }, { "AMMO_RIFLE_SPLIT_POINT", "Split point rifle ammo" },
            { "AMMO_RIFLE_EXPRESS_EXPLOSIVE", "Explosive rifle ammo" }, { "AMMO_22", "Varmint ammo" },
            { "AMMO_SHOTGUN", "Shotgun shells" }, { "AMMO_SHOTGUN_SLUG", "Shotgun slugs" },
            { "AMMO_SHOTGUN_BUCKSHOT_INCENDIARY", "Incendiary buckshot" }, { "AMMO_SHOTGUN_SLUG_EXPLOSIVE", "Explosive slugs" },
            { "AMMO_ARROW", "Arrows" }, { "AMMO_ARROW_IMPROVED", "Improved arrows" }, { "AMMO_ARROW_SMALL_GAME", "Small game arrows" },
            { "AMMO_ARROW_FIRE", "Fire arrows" }, { "AMMO_ARROW_POISON", "Poison arrows" }, { "AMMO_ARROW_DYNAMITE", "Dynamite arrows" },
            { "AMMO_DYNAMITE", "Dynamite" }, { "AMMO_DYNAMITE_VOLATILE", "Volatile dynamite" },
            { "AMMO_MOLOTOV", "Fire bottles" }, { "AMMO_MOLOTOV_VOLATILE", "Volatile fire bottles" },
            { "AMMO_THROWING_KNIVES", "Throwing knives" }, { "AMMO_THROWING_KNIVES_IMPROVED", "Improved throwing knives" },
            { "AMMO_THROWING_KNIVES_POISON", "Poison throwing knives" },
            { "AMMO_TOMAHAWK", "Tomahawks" }, { "AMMO_TOMAHAWK_IMPROVED", "Improved tomahawks" }, { "AMMO_TOMAHAWK_HOMING", "Homing tomahawks" },
            { "AMMO_HATCHET", "Hatchets" }, { "AMMO_HATCHET_HUNTER", "Hunter hatchets" }, { "AMMO_HATCHET_DOUBLE_BIT", "Double bit hatchets" },
            { "AMMO_HATCHET_CLEAVER", "Cleavers" },
        };

        // Satchel items as the 1491.50 story scripts name them (wilderness_chest, generic_single_use_item). The game side
        // also checks each is a real item that fits the satchel before moving it, so a wrong name is only skipped.
        static readonly string[] Items =
        {
            "consumable_tonic", "consumable_potent_tonic", "consumable_special_tonic_crafted", "consumable_medicine", "consumable_potent_medicine",
            "consumable_snake_oil", "consumable_potent_snake_oil", "consumable_special_snake_oil_crafted", "consumable_restorative",
            "consumable_potent_restorative", "consumable_special_restorative_crafted", "consumable_antidote", "consumable_potent_antidote",
            "consumable_ginseng_elixier", "consumable_valerian_root", "consumable_cover_scent", "consumable_herbivore_bait",
            "consumable_potent_herbivore_bait", "consumable_predator_bait", "consumable_potent_predator_bait", "consumable_horse_medicine",
            "consumable_special_horse_medicine", "consumable_special_horse_reviver_crafted", "consumable_special_horse_stimulant_crafted",
            "consumable_haycube", "consumable_sugarcube", "consumable_hair_tonic", "consumable_hair_grease", "consumable_coffee_gnds_reg",
            "consumable_oat_cakes", "consumable_chocolate_bar", "consumable_whiskey", "consumable_moonshine", "consumable_chewing_tobacco",
            "consumable_cigarette_box", "consumable_cocaine_chewing_gum",
            "consumable_herb_bay_bolete", "consumable_herb_black_berry", "consumable_herb_burdock_root", "consumable_herb_chanterelles",
            "consumable_herb_common_bulrush", "consumable_herb_creeping_thyme", "consumable_herb_currant", "consumable_herb_english_mace",
            "consumable_herb_evergreen_huckleberry", "consumable_herb_ginseng", "consumable_herb_indian_tobacco", "consumable_herb_milkweed",
            "consumable_herb_oleander_sage", "consumable_herb_oregano", "consumable_herb_parasol_mushroom", "consumable_herb_prairie_poppy",
            "consumable_herb_rams_head", "consumable_herb_red_raspberry", "consumable_herb_sage", "consumable_herb_vanilla_flower",
            "consumable_herb_violet_snowdrop", "consumable_herb_wild_carrots", "consumable_herb_wild_feverfew", "consumable_herb_wild_mint",
            "consumable_herb_wintergreen_berry", "consumable_herb_yarrow",
            "upgrade_fsh_bait_worm", "upgrade_fsh_bait_cricket", "upgrade_fsh_bait_lure_river", "upgrade_fsh_bait_lure_lake", "upgrade_fsh_bait_lure_swamp",
            "provision_bracelet_gold", "provision_bracelet_silver", "provision_earring_gold", "provision_earring_silver",
            "provision_heron_feather", "provision_spoonbill_feather", "provision_egret_plume_little", "provision_egret_plume_reddish",
            "provision_egret_plume_snowy", "provision_gator_egg",
            "provision_talisman_alligator_tooth", "provision_talisman_bear_claw", "provision_talisman_boar_tusk", "provision_talisman_buffalo_horn",
            "provision_talisman_eagle_talon", "provision_talisman_raven_claw",
            "provision_trinket_beaver_tooth", "provision_trinket_bison_horn", "provision_trinket_buck_antler", "provision_trinket_cat_eye",
            "provision_trinket_cougar_fang", "provision_trinket_coyote_fang", "provision_trinket_crow_beak", "provision_trinket_elk_antler",
            "provision_trinket_fox_claw", "provision_trinket_hawk_talon", "provision_trinket_lion_paw", "provision_trinket_moose_antler",
            "provision_trinket_owl_feather", "provision_trinket_panther_eye", "provision_trinket_pronghorn_antler", "provision_trinket_ram_horn",
            "provision_trinket_wolf_heart",
        };

        // The satchels Pearson makes (wilderness_chest maps the satchel clothing to these). Shared from the host's story only.
        static readonly string[] Satchels =
        {
            "kit_pouch_provisions", "kit_pouch_remedies", "kit_pouch_ingredients", "kit_pouch_kit", "kit_pouch_materials",
            "kit_pouch_valuables", "kit_pouch_legendary",
        };

        public static readonly List<GoodsEntry> All = Build();
        static Dictionary<long, GoodsEntry> _byKey;

        static List<GoodsEntry> Build()
        {
            var all = new List<GoodsEntry> { new GoodsEntry { Kind = GoodsKind.Money, Name = "money", Label = "Money", Hash = 0, Trade = true, Share = true } };
            for (int i = 0; i < Weapons.GetLength(0); i++)
                // Thrown weapons are traded as their ammo (sticks of dynamite, knives), not as an empty weapon.
                all.Add(new GoodsEntry { Kind = GoodsKind.Weapon, Name = Weapons[i, 0], Label = Weapons[i, 1], Hash = Joaat(Weapons[i, 0]),
                                         Trade = !Weapons[i, 0].StartsWith("weapon_thrown_", StringComparison.Ordinal), Share = true });
            for (int i = 0; i < Ammo.GetLength(0); i++)
                all.Add(new GoodsEntry { Kind = GoodsKind.Ammo, Name = Ammo[i, 0], Label = Ammo[i, 1], Hash = Joaat(Ammo[i, 0]), Trade = true, Share = true });
            foreach (var n in Items) all.Add(new GoodsEntry { Kind = GoodsKind.Item, Name = n, Label = LabelOf(n), Hash = Joaat(n), Trade = true, Share = true });
            foreach (var n in Satchels) all.Add(new GoodsEntry { Kind = GoodsKind.Satchel, Name = n, Label = LabelOf(n), Hash = Joaat(n), Trade = false, Share = true });
            return all;
        }

        public static GoodsEntry Find(GoodsKind kind, uint hash)
        {
            if (_byKey == null)
            {
                var d = new Dictionary<long, GoodsEntry>();
                foreach (var e in All) d[Key(e.Kind, e.Hash)] = e;
                _byKey = d;
            }
            return _byKey.TryGetValue(Key(kind, hash), out var x) ? x : null;
        }

        /// <summary>"consumable_herb_wild_mint" -> "Wild Mint", "kit_pouch_remedies" -> "Remedies Satchel".</summary>
        public static string LabelOf(string name)
        {
            string n = name.ToLowerInvariant(), tail = "";
            foreach (var p in new[] { "consumable_herb_", "consumable_", "provision_", "upgrade_fsh_", "kit_pouch_" })
                if (n.StartsWith(p, StringComparison.Ordinal)) { if (p == "kit_pouch_") tail = " Satchel"; n = n.Substring(p.Length); break; }
            n = n.Replace("_crafted", "").Replace("elixier", "elixir").Replace("gnds_reg", "grounds");
            var words = n.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1));
            return string.Join(" ", words) + tail;
        }

        /// <summary>Most one message may carry of this kind (0: not at all).</summary>
        public static int Cap(GoodsKind kind, bool trade)
        {
            switch (kind)
            {
                case GoodsKind.Money: return trade ? MaxMoneyTrade : MaxMoneyReward;
                case GoodsKind.Weapon: return 1;
                case GoodsKind.Ammo: return trade ? MaxAmmoTrade : MaxAmmoReward;
                case GoodsKind.Item: return trade ? MaxItemTrade : MaxItemReward;
                case GoodsKind.Satchel: return trade ? 0 : 1;
                default: return 0;
            }
        }

        /// <summary>Goods a message may carry: in the list, allowed for trades or rewards, 1..cap.</summary>
        public static bool Valid(Goods g, bool trade)
        {
            var e = Find(g.Kind, g.Hash);
            return e != null && (trade ? e.Trade : e.Share) && g.Count >= 1 && g.Count <= Cap(g.Kind, trade);
        }

        /// <summary>"$12.50", "Cattleman Revolver", "50 Revolver ammo", "3 x Tonic".</summary>
        public static string Describe(Goods g)
        {
            if (g.Kind == GoodsKind.Money) return "$" + g.Count / 100 + "." + (g.Count % 100).ToString("00", CultureInfo.InvariantCulture);
            var e = Find(g.Kind, g.Hash);
            string label = e?.Label ?? "something";
            if (g.Kind == GoodsKind.Weapon || g.Kind == GoodsKind.Satchel) return label;
            if (g.Kind == GoodsKind.Ammo) return g.Count + " " + label;
            return g.Count + " x " + label;
        }

        // ---- the line format, shared by trades and rewards ----

        public static string Hex(uint v) => v.ToString("x", CultureInfo.InvariantCulture);

        public static bool ParseHex(string s, out uint v)
        {
            v = 0;
            return s != null && s.Length >= 1 && s.Length <= 8 && uint.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v);
        }

        public static bool ParseCount(string s, out int n) =>
            int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n) && s.Length <= 9;

        /// <summary>"kind hash count" fields (from index at) as goods, or false.</summary>
        public static bool ParseGoods(string[] f, int at, bool trade, out Goods g)
        {
            g = default(Goods);
            if (f.Length < at + 3 || !int.TryParse(f[at], NumberStyles.None, CultureInfo.InvariantCulture, out int k) || k < 1 || k > 5
                || !ParseHex(f[at + 1], out uint hash) || !ParseCount(f[at + 2], out int n)) return false;
            g = new Goods((GoodsKind)k, hash, n);
            return Valid(g, trade);
        }

        public static string GoodsText(Goods g) => ((int)g.Kind).ToString(CultureInfo.InvariantCulture) + " " + Hex(g.Hash) + " " + g.Count.ToString(CultureInfo.InvariantCulture);
    }

    public enum TradeNote
    {
        Offered,     // receiver: a partner offers us goods (ask Y/N)
        Withdrawn,   // receiver: their offer is off (cancelled, or they no longer have it)
        Received,    // receiver: Count added to our game
        Accepted,    // giver: they said yes: Count taken from our game and on its way
        Declined,    // giver: they said no (or didn't answer)
        Gone,        // giver: they said yes, but we no longer have it all: nothing moved
        Delivered,   // giver: they took Count
        Refunded,    // giver: Count back in our game (their game took less, or nothing answered)
        Expired,     // giver: nobody answered our offer in time
        Missed,      // receiver: we didn't answer in time (counts as no)
    }

    public struct TradeEvent
    {
        public TradeNote Note;
        public byte Who;
        public uint Id;
        public Goods Goods;   // Count: how many this event is about
        public string Why;
    }

    /// <summary>What a trade does to a player's game: Take removes all of it or nothing (the count removed); Put adds
    /// what fits (the count added), both 0 when the game can't now (in a mission, a cutscene...); Return gives our own
    /// goods back from escrow (the game side keeps them until it can, so none are lost to a busy moment).</summary>
    public interface ITradeGame
    {
        int Take(Goods g);
        int Put(Goods g);
        void Return(Goods g);
    }

    public sealed class TradeBook
    {
        public const int AnswerMs = 30000, ResendMs = 2000, DeliverMs = 120000, ForgetMs = 600000, MaxIncoming = 3, PerSecond = 10;

        enum OutState { Offered, Sent }
        sealed class Out { public uint Id; public byte To; public Goods Goods; public OutState State; public int Sent; public long Ms, SentMs; }
        enum InState { Pending, Accepted, Declined, Received, Closed }
        sealed class In { public uint Id; public byte From; public Goods Goods; public InState State; public int Added; public long Ms, SentMs; }

        readonly Dictionary<uint, Out> _out = new Dictionary<uint, Out>();
        readonly Dictionary<long, In> _in = new Dictionary<long, In>();   // (from << 32) | id
        readonly Dictionary<byte, (long since, int n)> _rate = new Dictionary<byte, (long, int)>();
        readonly Random _rng;

        public TradeBook(Random rng = null) { _rng = rng ?? new Random(); }

        public List<(byte to, string text)> Send { get; } = new List<(byte, string)>();
        public List<TradeEvent> Events { get; } = new List<TradeEvent>();

        public int Outgoing => _out.Count;
        public bool Busy(byte to) => _out.Values.Any(o => o.To == to);

        /// <summary>The offer waiting for our Y/N (the oldest), or null.</summary>
        public (byte from, uint id, Goods goods)? Asking
        {
            get
            {
                In first = null;
                foreach (var i in _in.Values) if (i.State == InState.Pending && (first == null || i.Ms < first.Ms)) first = i;
                return first == null ? ((byte, uint, Goods)?)null : (first.From, first.Id, first.Goods);
            }
        }

        /// <summary>Offer goods to `to` (nothing taken yet). False when they aren't tradable or one of ours to them waits.</summary>
        public bool Offer(byte to, Goods g, long now)
        {
            if (!GoodsCatalog.Valid(g, true) || Busy(to)) return false;
            uint id;
            do id = (uint)_rng.Next(1, int.MaxValue); while (_out.ContainsKey(id));
            _out[id] = new Out { Id = id, To = to, Goods = g, State = OutState.Offered, Ms = now };
            Send.Add((to, "offer " + GoodsCatalog.Hex(id) + " " + GoodsCatalog.GoodsText(g)));
            return true;
        }

        /// <summary>Our Y or N to the offer we're asked about. False when there's none.</summary>
        public bool Answer(bool yes, long now)
        {
            var a = Asking;
            if (a == null) return false;
            var i = _in[InKey(a.Value.from, a.Value.id)];
            i.State = yes ? InState.Accepted : InState.Declined;
            i.Ms = now; i.SentMs = now;
            Reply(i.From, (yes ? "yes " : "no ") + GoodsCatalog.Hex(i.Id));
            return true;
        }

        /// <summary>A Trade line from a player in the roster.</summary>
        public void Hear(byte from, string text, long now, ITradeGame game)
        {
            (long since, int n) r = _rate.TryGetValue(from, out var x) && now - x.since < 1000 ? x : (now, 0);
            _rate[from] = (r.since, r.n + 1);
            if (r.n >= PerSecond || text == null || text.Length > 80) return;
            var f = text.Split(' ');
            if (f.Length < 2 || !GoodsCatalog.ParseHex(f[1], out uint id) || id == 0) return;
            switch (f[0])
            {
                case "offer": HearOffer(from, id, f, now); break;
                case "yes": HearYes(from, id, now, game); break;
                case "no": if (_out.TryGetValue(id, out var o) && o.To == from && o.State == OutState.Offered) { _out.Remove(id); Note(TradeNote.Declined, o, o.Goods.Count); } break;
                case "got": if (f.Length >= 3 && GoodsCatalog.ParseCount(f[2], out int took)) HearGot(from, id, took, game); break;
                case "give": if (f.Length >= 3 && GoodsCatalog.ParseCount(f[2], out int n)) HearGive(from, id, n, now, game); break;
                case "gone":
                case "cancel":
                    if (_in.TryGetValue(InKey(from, id), out var i) && (i.State == InState.Pending || i.State == InState.Accepted))
                    {
                        i.State = InState.Closed;
                        Events.Add(new TradeEvent { Note = TradeNote.Withdrawn, Who = from, Id = id, Goods = i.Goods, Why = f[0] });
                    }
                    break;
            }
        }

        void HearOffer(byte from, uint id, string[] f, long now)
        {
            if (_in.TryGetValue(InKey(from, id), out var known))
            {
                if (known.State == InState.Accepted) Reply(from, "yes " + GoodsCatalog.Hex(id));   // our yes got lost
                else if (known.State == InState.Declined || known.State == InState.Closed) Reply(from, "no " + GoodsCatalog.Hex(id));
                return;
            }
            if (!GoodsCatalog.ParseGoods(f, 2, true, out var g)) { Reply(from, "no " + GoodsCatalog.Hex(id)); return; }
            // One open offer per partner, a few at all: anything more is a no (a flood can't stack prompts).
            bool open = _in.Values.Any(i => i.From == from && (i.State == InState.Pending || i.State == InState.Accepted));
            if (open || _in.Values.Count(i => i.State == InState.Pending) >= MaxIncoming) { Reply(from, "no " + GoodsCatalog.Hex(id)); return; }
            _in[InKey(from, id)] = new In { Id = id, From = from, Goods = g, State = InState.Pending, Ms = now };
            Events.Add(new TradeEvent { Note = TradeNote.Offered, Who = from, Id = id, Goods = g });
        }

        void HearYes(byte from, uint id, long now, ITradeGame game)
        {
            if (!_out.TryGetValue(id, out var o) || o.To != from) return;
            if (o.State == OutState.Sent) { Give(o, now); return; }   // their yes again: the give got lost
            int taken = game.Take(o.Goods);
            if (taken <= 0)
            {
                _out.Remove(id);
                Send.Add((from, "gone " + GoodsCatalog.Hex(id)));
                Note(TradeNote.Gone, o, o.Goods.Count);
                return;
            }
            o.State = OutState.Sent; o.Sent = Math.Min(taken, o.Goods.Count); o.Ms = now;
            Give(o, now);
            Note(TradeNote.Accepted, o, o.Sent);
        }

        void Give(Out o, long now) { o.SentMs = now; Send.Add((o.To, "give " + GoodsCatalog.Hex(o.Id) + " " + o.Sent.ToString(CultureInfo.InvariantCulture))); }

        void HearGot(byte from, uint id, int took, ITradeGame game)
        {
            if (!_out.TryGetValue(id, out var o) || o.To != from || o.State != OutState.Sent) return;   // late repeat: settled already
            _out.Remove(id);
            took = Math.Max(0, Math.Min(took, o.Sent));
            if (took > 0) Note(TradeNote.Delivered, o, took);
            if (o.Sent - took > 0) Back(o, o.Sent - took, "their game took " + took, game);
        }

        void HearGive(byte from, uint id, int n, long now, ITradeGame game)
        {
            string hid = GoodsCatalog.Hex(id);
            if (!_in.TryGetValue(InKey(from, id), out var i) || i.State == InState.Pending || i.State == InState.Declined || i.State == InState.Closed)
            {
                Reply(from, "got " + hid + " 0");   // never accepted (or forgotten): nothing added, they keep theirs
                if (i != null && i.State == InState.Pending) { i.State = InState.Closed; Events.Add(new TradeEvent { Note = TradeNote.Withdrawn, Who = from, Id = id, Goods = i.Goods, Why = "sent before we answered" }); }
                return;
            }
            if (i.State == InState.Accepted)
            {
                int want = Math.Max(0, Math.Min(n, i.Goods.Count));
                i.Added = want > 0 ? Math.Max(0, Math.Min(want, game.Put(i.Goods.With(want)))) : 0;
                i.State = InState.Received; i.Ms = now;
                Events.Add(new TradeEvent { Note = TradeNote.Received, Who = from, Id = id, Goods = i.Goods.With(i.Added), Why = want > i.Added ? "only " + i.Added + " of " + want + " fitted" : null });
            }
            Reply(from, "got " + hid + " " + i.Added.ToString(CultureInfo.InvariantCulture));   // a repeat give: the same answer, nothing added
        }

        /// <summary>Every tick: resends, offers nobody answered, goods in escrow nobody took (back to us). present: in the roster.</summary>
        public void Tick(long now, Func<byte, bool> present, ITradeGame game)
        {
            foreach (var o in _out.Values.ToList())
            {
                if (o.State == OutState.Offered)
                {
                    if (now - o.Ms >= AnswerMs || !present(o.To))
                    {
                        _out.Remove(o.Id);
                        if (present(o.To)) Send.Add((o.To, "cancel " + GoodsCatalog.Hex(o.Id)));
                        Note(TradeNote.Expired, o, o.Goods.Count);
                    }
                    continue;
                }
                if (now - o.Ms >= DeliverMs || !present(o.To)) { _out.Remove(o.Id); Back(o, o.Sent, present(o.To) ? "no answer" : "they left", game); continue; }
                if (now - o.SentMs >= ResendMs) Give(o, now);
            }
            foreach (var kv in _in.ToList())
            {
                var i = kv.Value;
                if (i.State == InState.Pending && (now - i.Ms >= AnswerMs || !present(i.From)))
                {
                    i.State = InState.Declined; i.Ms = now;
                    if (present(i.From)) Reply(i.From, "no " + GoodsCatalog.Hex(i.Id));
                    Events.Add(new TradeEvent { Note = TradeNote.Missed, Who = i.From, Id = i.Id, Goods = i.Goods });
                }
                else if (i.State == InState.Accepted)
                {
                    // Our yes again until the goods come; after that a late give is answered with 0 (they keep theirs).
                    if (now - i.Ms >= AnswerMs) i.State = InState.Closed;
                    else if (now - i.SentMs >= ResendMs) { i.SentMs = now; Reply(i.From, "yes " + GoodsCatalog.Hex(i.Id)); }
                }
                else if (now - i.Ms >= ForgetMs) _in.Remove(kv.Key);
            }
        }

        /// <summary>The session is over: offers are off, goods in escrow come back to us, what we heard is forgotten.</summary>
        public void Clear(ITradeGame game)
        {
            foreach (var o in _out.Values.ToList()) if (o.State == OutState.Sent) Back(o, o.Sent, "the session ended", game);
            _out.Clear(); _in.Clear(); _rate.Clear();
        }

        void Back(Out o, int n, string why, ITradeGame game)
        {
            if (n <= 0) return;
            game.Return(o.Goods.With(n));
            Events.Add(new TradeEvent { Note = TradeNote.Refunded, Who = o.To, Id = o.Id, Goods = o.Goods.With(n), Why = why });
        }

        void Note(TradeNote note, Out o, int n) => Events.Add(new TradeEvent { Note = note, Who = o.To, Id = o.Id, Goods = o.Goods.With(n) });
        void Reply(byte to, string text) => Send.Add((to, text));
        static long InKey(byte from, uint id) => ((long)from << 32) | id;
    }
}
