// GTA6 Save Editor - guns.
//
// A gun is a row in the weapons list (Items list 3) under the character's weapon container, plus rows in the main list
// under it: its kit, and the kit's parts. The column meanings and the values the game writes for a newly bought gun
// follow Save Garage's notes (github.com/NotHGM/save-garage). Instead of a table of recipes, this editor copies the
// rows of the same gun from a save that has it (the other character, or another open save), so every gun it adds has a
// shape the game itself wrote. The weapon names are the game's identifiers; their hashes are what the save stores.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Gta6SaveEditor
{
    public sealed class GunOffer
    {
        public uint Item;
        public string Name, Label, From;    // From: where the copy comes from, for the list
        public SaveFile Source;
        public int SourceInv, SourceRow, Rows;
        public bool Thrown;
    }

    public static class Guns
    {
        const int WeaponsList = 3, CharacterList = 5;
        const string G = "$0xb4bfeab1", P = "$0xc5730137", I = "$0xbe8e255c", S = "$0x12ae4287", Q = "$0xe3fead7a", F = "$0x63b44f39";
        const string Damage = "$0x4b22373a", Attach = "$0xc0251e62", X73 = "$0x73d707b5", Locations = "$0xce559722", Sources = "$0x37cd3fc1",
                     Favourite = "$0xc84eb3e9", X08 = "$0x0882cd47", X59 = "$0x590ad213";
        const string History = "$0x62edb0ef";
        static readonly uint OwnedSlot = Hash.Joaat("slotid_owned_weapons_0"), UnownedSlot = Hash.Joaat("slotid_unowned_weapons_0");
        static readonly uint Container = Hash.Joaat("weapon_container"), ContainerSlot = Hash.Joaat("slotid_weapon_container");
        static readonly uint CharacterItem = Hash.Joaat("character"), AmmoSlot = Hash.Joaat("slotid_ammo");
        // thrown weapons are their own ammo: the game adds an ammo row with them (amount as the game wrote it)
        static readonly Dictionary<uint, Tuple<uint, int>> ThrownAmmo = new Dictionary<uint, Tuple<uint, int>>
        {
            { Hash.Joaat("weaponspec_thrown_grenade_default"), Tuple.Create(Hash.Joaat("ammo_thrown_grenade"), 5) },
            { Hash.Joaat("weaponspec_thrown_bomb_default"), Tuple.Create(Hash.Joaat("ammo_thrown_bomb"), 4) },
        };

        static readonly string[] Names =
        {
            "autorifle_assault_default", "autorifle_assault_short", "autorifle_battle_default", "autorifle_bullpup_default", "autorifle_carbine_default",
            "autorifle_special_default", "heavy_combatmg_default", "heavy_gpmg_default", "launched_compactgl_default", "launched_grenade_default",
            "launched_rpg_default", "launched_rpg_homing", "launched_speargun_default", "melee_bat_default", "melee_bat_metal", "melee_baton_default",
            "melee_crowbar_01a", "melee_golfclub_default", "melee_hammer_default", "melee_knife_default", "melee_knife_diver", "melee_knife_edc",
            "melee_knife_fixed", "melee_knuckle_default", "melee_machete_default", "melee_pipewrench_default", "melee_poolcue_default",
            "melee_shovel_01a", "melee_shovel_02a", "melee_sledgehammer_01a", "melee_spade_01a", "melee_spade_02a", "melee_switchblade_default",
            "pistol_civilian_default", "pistol_fiftycal_default", "pistol_military_burst", "pistol_military_default", "pistol_polymer_auto",
            "pistol_polymer_default", "pistol_service_default", "pistol_tactical_default", "proximity_mine_default", "revolver_civilian_default",
            "revolver_compact_default", "revolver_heavy_default", "revolver_long_default", "revolver_magnum_default", "shotgun_assault_default",
            "shotgun_auto_default", "shotgun_combat_default", "shotgun_double_default", "shotgun_double_short", "shotgun_pumpaction_default",
            "shotgun_pumpaction_short", "shotgun_sbs_default", "shotgun_sbs_short", "shotgun_semiauto_default", "shotgun_semiauto_short",
            "smg_assault_default", "smg_combatpdw_default", "smg_compact_default", "smg_compact_short", "smg_heavy_default", "smg_machine_default",
            "smg_micro_default", "smg_tactical_default", "sniper_country_default", "sniper_heavy_default", "sniper_hunter_adv", "sniper_hunter_default",
            "sniper_service_default", "special_flaregun_default", "special_stungun_default", "tacrifle_carbine_default", "tacrifle_hunting_default",
            "tacrifle_marksman_adv", "tacrifle_marksman_default", "tacrifle_sporting_default", "thrown_bomb_default", "thrown_flashbang_default",
            "thrown_grenade_default", "thrown_molotov_default",
        };
        static readonly Dictionary<uint, string> ByHash = Names.ToDictionary(n => Hash.Joaat("weaponspec_" + n), n => n);
        static readonly Dictionary<string, string> Words = new Dictionary<string, string>
        {
            { "autorifle", "Assault rifle" }, { "tacrifle", "Tactical rifle" }, { "smg", "SMG" }, { "heavy", "Heavy" }, { "launched", "Launcher" },
            { "melee", "" }, { "special", "" }, { "thrown", "" }, { "sbs", "SBS" }, { "combatmg", "combat MG" }, { "gpmg", "GPMG" },
            { "combatpdw", "combat PDW" }, { "rpg", "RPG" }, { "compactgl", "compact GL" }, { "fiftycal", ".50 cal" }, { "edc", "EDC" },
        };

        /// <summary>"autorifle_assault_short" -> "Assault rifle · assault short".</summary>
        public static string Label(string name)
        {
            var parts = name.Split('_').ToList();
            if (parts.Count > 1 && parts[parts.Count - 1] == "default") parts.RemoveAt(parts.Count - 1);
            string head; string kind = Words.TryGetValue(parts[0], out head) ? head : Cap(parts[0]);
            var rest = parts.Skip(1).Select(w => { string x; return w != "heavy" && Words.TryGetValue(w, out x) ? x : w; }).Where(w => w.Length > 0);
            string tail = string.Join(" ", rest);
            if (kind.Length == 0) return Cap(tail);
            return tail.Length == 0 ? kind : kind + " · " + tail;
        }
        static string Cap(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        public static string NameOf(uint item) { string n; return ByHash.TryGetValue(item, out n) ? n : null; }

        static int Root(Inventory inv)
        {
            var it = inv.Col(CharacterList, I); var sl = inv.Col(CharacterList, S);
            if (it == null || it.Arr == null) return -1;
            uint slot = Hash.Joaat("slotid_character_" + inv.Index);
            for (int r = 0; r < it.Count; r++) if (it.U32(r) == CharacterItem && sl.U32(r) == slot) return r;
            return -1;
        }

        static int ContainerRow(Inventory inv)
        {
            for (int r = 0; r < inv.Rows; r++) if (inv.Item.U32(r) == Container && inv.Slot.U32(r) == ContainerSlot) return r;
            return -1;
        }

        /// <summary>Weapon items in a character's weapons list (any slot).</summary>
        public static HashSet<uint> Owned(Inventory inv)
        {
            var res = new HashSet<uint>();
            var it = inv.Col(WeaponsList, I);
            if (it != null && it.Arr != null) for (int r = 0; r < it.Count; r++) res.Add(it.U32(r));
            return res;
        }

        public static List<string> OwnedNames(Inventory inv)
        {
            return Owned(inv).Select(NameOf).Where(n => n != null).Select(Label).OrderBy(x => x).ToList();
        }

        /// <summary>The main-list rows under a weapon, breadth first, or null when part of it lies in another list.</summary>
        static List<int> Subtree(Inventory inv, long guid)
        {
            var res = new List<int>();
            var queue = new Queue<long>(); queue.Enqueue(guid);
            while (queue.Count > 0)
            {
                long g = queue.Dequeue();
                for (int l = 2; l <= 5; l++) if (inv.Lists[l] != null && inv.ChildrenOf(l, g).Count > 0) return null;
                foreach (int r in inv.ChildrenOf(1, g)) { res.Add(r); queue.Enqueue(inv.Guid.Long(r)); if (res.Count > 64) return null; }
            }
            return res;
        }

        /// <summary>Guns the character `invIndex` of `target` lacks, each with the best copy found in `sources`.</summary>
        public static List<GunOffer> Offers(SaveFile target, int invIndex, IEnumerable<Tuple<SaveFile, string>> sources)
        {
            var tinv = Inventory.Find(target).FirstOrDefault(x => x.Index == invIndex);
            if (tinv == null || tinv.Lists[WeaponsList] == null || Root(tinv) < 0 || ContainerRow(tinv) < 0) return new List<GunOffer>();
            var owned = Owned(tinv);
            var best = new Dictionary<uint, Tuple<int[], GunOffer>>();
            foreach (var src in sources)
                foreach (var sinv in Inventory.Find(src.Item1).Where(x => x.Index < 2 && x.Lists[WeaponsList] != null))
                {
                    var it = sinv.Col(WeaponsList, I); var sl = sinv.Col(WeaponsList, S); var gc = sinv.Col(WeaponsList, G);
                    if (it == null || it.Arr == null) continue;
                    for (int r = 0; r < it.Count; r++)
                    {
                        uint item = it.U32(r);
                        if (owned.Contains(item) || NameOf(item) == null) continue;
                        var sub = Subtree(sinv, gc.Long(r));
                        if (sub == null) continue;
                        bool thrown = ThrownAmmo.ContainsKey(item) || NameOf(item).StartsWith("thrown_");
                        if (thrown && !ThrownAmmo.ContainsKey(item)) continue;      // only the thrown weapons whose ammo row is known
                        if (thrown && sub.Count > 0) continue;
                        bool kit = sub.Any(x => sinv.ChildrenOf(1, sinv.Guid.Long(x)).Count > 0);
                        // prefer a gun carried (not stored), with a kit and its parts, with the fewest extras (closest to a new gun), then from the same character
                        var score = new[] { sl.U32(r) == OwnedSlot || sl.U32(r) == UnownedSlot ? 0 : 1, kit ? 0 : 1, sub.Count, sinv.Index == invIndex ? 0 : 1 };
                        Tuple<int[], GunOffer> cur;
                        if (best.TryGetValue(item, out cur) && !Less(score, cur.Item1)) continue;
                        best[item] = Tuple.Create(score, new GunOffer
                        {
                            Item = item, Name = NameOf(item), Label = Label(NameOf(item)), Source = src.Item1, SourceInv = sinv.Index, SourceRow = r,
                            Rows = 1 + sub.Count + (thrown ? 1 : 0), Thrown = thrown, From = src.Item2 + ", " + sinv.Who,
                        });
                    }
                }
            return best.Values.Select(x => x.Item2).OrderBy(x => x.Label).ToList();
        }

        static bool Less(int[] a, int[] b) { for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return a[i] < b[i]; return false; }

        static string Like(string sample, uint value)
        {
            return sample != null && sample.StartsWith("-") ? unchecked((int)value).ToString(CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Adds one gun to character `invIndex` of `target`. Returns the number of rows added.</summary>
        public static int Add(SaveFile target, int invIndex, GunOffer o, IEditLog log)
        {
            var tinv = Inventory.Find(target).First(x => x.Index == invIndex);
            if (Owned(tinv).Contains(o.Item)) return 0;
            var sinv = Inventory.Find(o.Source).First(x => x.Index == o.SourceInv);
            int root = Root(tinv), cont = ContainerRow(tinv);
            if (root < 0 || cont < 0) throw new InvalidOperationException(tinv.Who + "'s inventory has no weapon container.");
            var sub = Subtree(sinv, sinv.Col(WeaponsList, G).Long(o.SourceRow));
            if (sub == null) throw new InvalidOperationException("The copy of " + o.Label + " changed; reopen the file.");
            uint ammoItem = 0; int ammoAmount = 0;
            if (o.Thrown)
            {
                ammoItem = ThrownAmmo[o.Item].Item1; ammoAmount = ThrownAmmo[o.Item].Item2;
                long rg = tinv.Col(CharacterList, G).Long(root);
                if (tinv.ChildrenOf(1, rg).Any(r => tinv.Item.U32(r) == ammoItem)) ammoItem = 0;   // the ammo row is already there
            }
            int need = 1 + sub.Count + (ammoItem != 0 ? 1 : 0);
            if (need > tinv.FreeItems) throw new InvalidOperationException("Not enough free inventory items for " + o.Label + " (" + tinv.FreeItems + " free).");

            // the weapons-list row: the source row's values, set the way the game writes a gun it gives a character
            var inv = CultureInfo.InvariantCulture;
            var values = new Dictionary<string, string>();
            foreach (var k in tinv.Lists[WeaponsList].Keys)
            {
                var sc = sinv.Col(WeaponsList, k);
                if (sc == null || sc.Arr == null || o.SourceRow >= sc.Count) throw new InvalidOperationException("The weapons lists of the two saves differ; can't copy " + o.Label + ".");
                values[k] = sc.Arr.Items[o.SourceRow].Raw;
            }
            Func<string, string> sample = k => { var c = tinv.Col(WeaponsList, k); return c != null && c.Arr != null && c.Count > 0 ? c.Arr.Items[0].Raw : null; };
            long guid = tinv.NewGuid();
            uint id = unchecked((uint)tinv.InventoryId);
            values[G] = guid.ToString(inv);
            values[P] = tinv.ParentIndex(tinv.Guid.Long(cont), log).ToString(inv);
            values[S] = Like(sample(S), o.Thrown ? UnownedSlot : OwnedSlot);
            values[Q] = "1"; values[F] = "false";
            if (values.ContainsKey(Damage)) values[Damage] = "0";
            if (values.ContainsKey(Attach)) values[Attach] = Like(sample(Attach), 0xFFFFFFFF);
            if (values.ContainsKey(X73)) values[X73] = "0";
            if (values.ContainsKey(Locations)) values[Locations] = o.Thrown ? Like(sample(Sources), id) : "0";
            if (values.ContainsKey(Sources)) values[Sources] = o.Thrown ? "0" : Like(sample(Sources), id);
            if (values.ContainsKey(Favourite)) values[Favourite] = "true";
            if (values.ContainsKey(X08)) values[X08] = "true";
            if (values.ContainsKey(X59)) values[X59] = "false";
            tinv.AddListRow(WeaponsList, values, log);

            // the kit and its parts, copied row for row
            var newGuid = new Dictionary<long, long> { { sinv.Col(WeaponsList, G).Long(o.SourceRow), guid } };
            foreach (int r in sub)
            {
                long parentGuid = sinv.Parents.Long((int)sinv.Parent.Long(r));
                long np;
                if (!newGuid.TryGetValue(parentGuid, out np)) throw new InvalidOperationException("Unexpected row order while copying " + o.Label + ".");
                bool eq = sinv.Flag.Arr.Items[r].Raw == "true" || sinv.Flag.Arr.Items[r].Raw == "1";
                int nr = tinv.AddRowUnder(np, sinv.Item.U32(r), sinv.Slot.U32(r), sinv.Qty.Long(r), eq, log);
                newGuid[sinv.Guid.Long(r)] = tinv.Guid.Long(nr);
            }
            if (ammoItem != 0) tinv.AddRowUnder(tinv.Col(CharacterList, G).Long(root), ammoItem, AmmoSlot, ammoAmount, false, log);
            if (!o.Thrown) AddHistory(tinv, o.Item, log);
            return need;
        }

        /// <summary>OwnedWeaponsHistory: a sorted list of {"$data": "0x…"}; the gun goes in its sorted place.</summary>
        static void AddHistory(Inventory inv, uint item, IEditLog log)
        {
            int hi = inv.Obj.IndexOfKey(History);
            if (hi < 0 || inv.Obj.Items[hi].T != NT.Arr) return;
            var h = inv.Obj.Items[hi];
            int at = h.Count;
            for (int i = 0; i < h.Count; i++)
            {
                var d = h.Items[i].T == NT.Obj ? h.Items[i].Get("$data") : null;
                if (d == null || d.T != NT.Str) return;      // not the layout seen so far: leave it
                uint v = uint.Parse(Json.DecodeString(d.Raw).Substring(2), NumberStyles.HexNumber);
                if (v == item) return;
                if (v > item && at == h.Count) at = i;
            }
            var node = new JNode { T = NT.Obj, KeyRaw = new List<string> { "\"$data\"" }, Keys = new List<string> { "$data" },
                                   Items = new List<JNode> { new JNode { T = NT.Str, Raw = "\"0x" + item.ToString("x8") + "\"" } } };
            h.Items.Insert(at, node);
            var basePath = inv.Guid.Path.Take(2).ToList();     // [list key, inventory index]
            basePath.Add(hi); basePath.Add(at);
            log.Added(node, inv.Block, basePath.ToArray());
        }
    }
}
