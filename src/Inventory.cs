// GTA6 Save Editor - inventories, money and ammo.
//
// Layout facts (which keys hold what, box capacities, the stat and ledger copies) come from the research published by
// Save Garage (github.com/NotHGM/save-garage) and CoreyLyu76's gta6-save-editor, who tested them on a PS5. This file is
// an independent implementation; no code was copied.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Gta6SaveEditor
{
    /// <summary>Receives every change a structured edit makes, so the editor can mark it and undo it.</summary>
    public interface IEditLog
    {
        void Set(JNode node, int block, int[] path, string raw);   // called before node.Raw changes
        void Added(JNode node, int block, int[] path);             // called after node was appended
    }

    /// <summary>One column of an inventory list: the JSON array that holds its values and its path from the block.</summary>
    public sealed class InvCol
    {
        public JNode Holder;     // the object {"$content": ..., "$data": [...]} or the plain array
        public int[] Path;       // path to Holder from the block's inner object
        public JNode Arr { get { return Holder.T == NT.Arr ? Holder : Holder.Get("$data"); } }
        public int Count { get { var a = Arr; return a == null ? 0 : a.Count; } }
        public int[] ItemPath(int i)
        {
            var p = new List<int>(Path);
            if (Holder.T == NT.Obj) p.Add(Holder.IndexOfKey("$data"));
            p.Add(i);
            return p.ToArray();
        }
        public long Long(int i) { long v; return long.TryParse(Arr.Items[i].Raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v) ? v : 0; }
        public uint U32(int i) { return unchecked((uint)Long(i)); }

        public void Set(int i, string raw, int block, IEditLog log)
        {
            var n = Arr.Items[i];
            if (n.Raw == raw) return;
            log.Set(n, block, ItemPath(i), raw);
            n.Raw = raw;
        }

        public void Append(string raw, NT type, int block, IEditLog log)
        {
            if (Holder.T == NT.Obj && Holder.Get("$data") == null)
                throw new InvalidOperationException("This inventory list is empty, so new rows cannot be added to it.");
            var n = new JNode { T = type, Raw = raw };
            Arr.Items.Add(n);
            log.Added(n, block, ItemPath(Arr.Count - 1));
        }
    }

    /// <summary>
    /// One character's inventory (block 0xd3f59a5e). The main list is six parallel arrays (Guid, parent index, item,
    /// slot, quantity, equipped flag). The parent index points into ParentGuids, which holds the parent row's Guid.
    /// Every row is also listed in Items as (row &lt;&lt; 4) | 1.
    /// </summary>
    public sealed class Inventory
    {
        const string KList = "$0x789bdd41", KMain = "$0xfc8f2620", KItems = "$0xabb1e011", KParents = "$0xd558e4da";
        const string KGuid = "$0xb4bfeab1", KParent = "$0xc5730137", KItem = "$0xbe8e255c", KSlot = "$0x12ae4287", KQty = "$0xe3fead7a", KFlag = "$0x63b44f39";
        static readonly string[] Sublists = { "$0x6ebbccb1", "$0xc500ddf4", "$0x9098d12e", "$0x1085013f" };
        public const int ItemLimit = 4095, ItemReserve = 300;

        public int Index, Block;
        public JNode Obj;
        public InvCol Guid, Parent, Item, Slot, Qty, Flag, Items, Parents;
        public long InventoryId;
        // the five lists in Items numbering: 1 main, 2 vehicles, 3 weapons, 4 wardrobe, 5 character
        public readonly JNode[] Lists = new JNode[6];
        public readonly int[][] ListPaths = new int[6][];
        readonly Dictionary<long, List<int>>[] listKids = new Dictionary<long, List<int>>[6];
        readonly HashSet<long> used = new HashSet<long>();
        Dictionary<long, List<int>> kids;
        Dictionary<long, int> parentIdx;

        /// <summary>inventory 0 = Lucia, 1 = Jason (Save Garage, checked against the owner ids in the ledgers).</summary>
        public string Who { get { return Index == 0 ? "Lucia" : Index == 1 ? "Jason" : "Inventory " + Index; } }
        public int Rows { get { return Guid.Count; } }
        public int FreeItems { get { return ItemLimit - ItemReserve - Items.Count; } }

        public static List<Inventory> Find(SaveFile s)
        {
            var res = new List<Inventory>();
            if (s == null || s.Kind == SaveKind.AsavBinary) return res;
            foreach (var b in s.Blocks)
            {
                if (b.Inner == null || b.Inner.T != NT.Obj) continue;
                int li = b.Inner.IndexOfKey(KList);
                if (li < 0 || b.Inner.Items[li].T != NT.Arr) continue;
                var list = b.Inner.Items[li];
                for (int n = 0; n < list.Count; n++)
                {
                    var o = list.Items[n];
                    if (o.T != NT.Obj) continue;
                    int mi = o.IndexOfKey(KMain);
                    if (mi < 0 || o.Items[mi].T != NT.Obj) continue;
                    var basePath = new[] { li, n };
                    var main = o.Items[mi];
                    Func<JNode, int[], string, InvCol> col = (parent, path, key) =>
                    {
                        int k = parent.IndexOfKey(key);
                        if (k < 0) return null;
                        var p = new List<int>(path) { k };
                        return new InvCol { Holder = parent.Items[k], Path = p.ToArray() };
                    };
                    var mp = new[] { li, n, mi };
                    var inv = new Inventory
                    {
                        Index = n, Block = b.Index, Obj = o,
                        Guid = col(main, mp, KGuid), Parent = col(main, mp, KParent), Item = col(main, mp, KItem),
                        Slot = col(main, mp, KSlot), Qty = col(main, mp, KQty), Flag = col(main, mp, KFlag),
                        Items = col(o, basePath, KItems), Parents = col(o, basePath, KParents),
                    };
                    var cols = new[] { inv.Guid, inv.Parent, inv.Item, inv.Slot, inv.Qty, inv.Flag, inv.Items, inv.Parents };
                    if (cols.Any(c => c == null)) continue;
                    if (inv.Guid.Arr == null) continue;     // an empty inventory (the third one in story saves)
                    int rows = inv.Guid.Count;
                    if (new[] { inv.Parent, inv.Item, inv.Slot, inv.Qty, inv.Flag }.Any(c => c.Count != rows)) continue;
                    inv.Reindex();
                    inv.Lists[1] = main; inv.ListPaths[1] = mp;
                    var idn = o.Get("$0x3e226822");
                    if (idn != null && idn.T == NT.Num) { long id; long.TryParse(idn.Raw, out id); inv.InventoryId = id & 0xffffffffL; }
                    for (int si = 0; si < Sublists.Length; si++)
                    {
                        var k = Sublists[si];
                        var sub = o.Get(k);
                        if (sub != null && sub.T == NT.Obj) { inv.Lists[si + 2] = sub; inv.ListPaths[si + 2] = new[] { li, n, o.IndexOfKey(k) }; }
                        var g = sub != null && sub.T == NT.Obj ? col(sub, inv.ListPaths[si + 2] ?? new int[0], KGuid) : null;
                        if (g != null && g.Arr != null) for (int i = 0; i < g.Count; i++) inv.used.Add(g.Long(i));
                    }
                    res.Add(inv);
                }
            }
            return res;
        }

        void Reindex()
        {
            kids = new Dictionary<long, List<int>>();
            for (int r = 0; r < Rows; r++)
            {
                long p = Parent.Long(r);
                List<int> l;
                if (!kids.TryGetValue(p, out l)) kids[p] = l = new List<int>();
                l.Add(r);
            }
            parentIdx = new Dictionary<long, int>();
            if (Parents.Arr != null) for (int i = 0; i < Parents.Count; i++) { long g = Parents.Long(i); if (!parentIdx.ContainsKey(g)) parentIdx[g] = i; }
            for (int r = 0; r < Rows; r++) used.Add(Guid.Long(r));
            foreach (var g in parentIdx.Keys) used.Add(g);
        }

        /// <summary>Rows whose parent is the given row.</summary>
        public List<int> Children(int row)
        {
            int pi; List<int> l;
            if (!parentIdx.TryGetValue(Guid.Long(row), out pi) || !kids.TryGetValue(pi, out l)) return new List<int>();
            return l.Where(r => r != row).ToList();
        }

        public int FindItem(uint item) { for (int r = 0; r < Rows; r++) if (Item.U32(r) == item) return r; return -1; }

        /// <summary>A column of one of the five lists (1-5), or null.</summary>
        public InvCol Col(int list, string key)
        {
            var o = Lists[list];
            if (o == null) return null;
            int k = o.IndexOfKey(key);
            return k < 0 ? null : new InvCol { Holder = o.Items[k], Path = new List<int>(ListPaths[list]) { k }.ToArray() };
        }

        /// <summary>Rows of list `list` whose parent is the given Guid.</summary>
        public List<int> ChildrenOf(int list, long guid)
        {
            int pi;
            if (!parentIdx.TryGetValue(guid, out pi)) return new List<int>();
            if (listKids[list] == null)
            {
                var map = new Dictionary<long, List<int>>();
                var pc = Col(list, KParent);
                if (pc != null && pc.Arr != null)
                    for (int r = 0; r < pc.Count; r++) { List<int> l; long p = pc.Long(r); if (!map.TryGetValue(p, out l)) map[p] = l = new List<int>(); l.Add(r); }
                listKids[list] = map;
            }
            List<int> rows;
            if (!listKids[list].TryGetValue(pi, out rows)) return new List<int>();
            var gc = Col(list, KGuid);
            return rows.Where(r => gc.Long(r) != guid).ToList();
        }

        public long NewGuid()
        {
            long g = used.Count == 0 ? 1 : used.Max() + 1;
            while (used.Contains(g)) g++;
            used.Add(g);
            return g;
        }

        /// <summary>Appends one row to list `list` (2-5); values are raw texts by column key, in the list's own column order. Returns the row.</summary>
        public int AddListRow(int list, Dictionary<string, string> values, IEditLog log)
        {
            if (FreeItems <= 0) throw new InvalidOperationException("The inventory is full (the game allows " + ItemLimit + " items; " + ItemReserve + " are kept free).");
            var o = Lists[list];
            int row = Col(list, KGuid).Count;
            foreach (var k in o.Keys)
            {
                var c = Col(list, k);
                string raw;
                if (!values.TryGetValue(k, out raw)) throw new InvalidOperationException("No value for column " + k + ".");
                bool b = raw == "true" || raw == "false";
                c.Append(raw, b ? NT.Bool : NT.Num, Block, log);
            }
            Items.Append(((row << 4) | list).ToString(CultureInfo.InvariantCulture), NT.Num, Block, log);
            listKids[list] = null;
            return row;
        }

        /// <summary>Index of a Guid in ParentGuids; appended when missing.</summary>
        public int ParentIndex(long guid, IEditLog log)
        {
            int i;
            if (parentIdx.TryGetValue(guid, out i)) return i;
            Parents.Append(guid.ToString(CultureInfo.InvariantCulture), NT.Num, Block, log);
            parentIdx[guid] = i = Parents.Count - 1;
            return i;
        }

        /// <summary>Adds a row under the given parent row; returns the new row index.</summary>
        public int AddRow(int parentRow, uint item, uint slot, long qty, IEditLog log) { return AddRowUnder(Guid.Long(parentRow), item, slot, qty, false, log); }

        /// <summary>Adds a main-list row under the row (in any list) with the given Guid; returns the new row index.</summary>
        public int AddRowUnder(long parentGuid, uint item, uint slot, long qty, bool equipped, IEditLog log)
        {
            if (FreeItems <= 0) throw new InvalidOperationException("The inventory is full (the game allows " + ItemLimit + " items; " + ItemReserve + " are kept free).");
            long g = NewGuid();
            int pi = ParentIndex(parentGuid, log);
            int row = Rows;
            var inv = CultureInfo.InvariantCulture;
            Guid.Append(g.ToString(inv), NT.Num, Block, log);
            Parent.Append(pi.ToString(inv), NT.Num, Block, log);
            Item.Append(item.ToString(inv), NT.Num, Block, log);
            Slot.Append(slot.ToString(inv), NT.Num, Block, log);
            Qty.Append(qty.ToString(inv), NT.Num, Block, log);
            bool boolFlags = Flag.Count == 0 || Flag.Arr.Items[0].T == NT.Bool;
            Flag.Append(boolFlags ? (equipped ? "true" : "false") : (equipped ? "1" : "0"), boolFlags ? NT.Bool : NT.Num, Block, log);
            Items.Append(((row << 4) | 1).ToString(inv), NT.Num, Block, log);
            List<int> l;
            if (!kids.TryGetValue(pi, out l)) kids[pi] = l = new List<int>();
            l.Add(row);
            listKids[1] = null;
            return row;
        }
    }

    public enum MoneyKind { Cash, Checking, Savings }

    /// <summary>One amount shown in the Money panel.</summary>
    public sealed class MoneyAccount
    {
        public MoneyKind Kind;
        public int Inv;
        public string Label;
        public long Value;          // what the game shows (BuckMe shows every box under checking)
        public long Max;            // the most the boxes can hold
        public long Stuck;          // checking: money in boxes the game does not spend from
        public int Row = -1;        // cash: the money row
    }

    /// <summary>
    /// Money is the item currency_cash; its quantity is the amount. Money rows sit in money boxes, and boxes hang under an
    /// account row (bank_checking, bank_savings). Cash is a money row in the slot slotid_currency_cash_20000. The game
    /// caps an account at the total capacity of its boxes. Three copies must follow: the stats (ids 262 checking,
    /// 274 cash plus checking, 275 savings, 265 cash) and the newest entry of the checking and savings ledgers.
    /// </summary>
    public static class Money
    {
        public static readonly uint MoneyItem = Hash.Joaat("currency_cash");
        public static readonly uint BoxSlot = Hash.Joaat("slotid_currency_cash_container");
        public static readonly uint CashSlot = Hash.Joaat("slotid_currency_cash_20000");
        public const long CashMax = 20000, StackMax = 85000, BankCeiling = 999999999;
        const uint StackBox = 0x33894998, StackSlot = 0x81cc2559;
        // checking's own boxes in the order the game fills them: box item, money slot, capacity
        static readonly Tuple<uint, uint, long>[] CheckingBoxes =
        {
            Tuple.Create(0x26457c8eu, 0x006854cfu, 15000L),
            Tuple.Create(StackBox, StackSlot, StackMax),
            Tuple.Create(0x00fc0216u, 0x9e5f7b71u, 123844L),     // the largest amount seen from normal play; a box holding more counts as that
        };
        static readonly Tuple<uint, uint, long>[] SavingsBoxes =
        {
            Tuple.Create(0xcfefdcf1u, Hash.Joaat("slotid_currency_cash_5000"), 5000L),
            Tuple.Create(0xb84a2da6u, Hash.Joaat("slotid_currency_cash_95000"), 95000L),
            Tuple.Create(0xa61b8949u, Hash.Joaat("slotid_currency_cash_400000"), 400000L),
            Tuple.Create(0x6ab81283u, Hash.Joaat("slotid_currency_cash_500000"), 500000L),
            Tuple.Create(0x88e64edfu, Hash.Joaat("slotid_currency_cash_1000000"), 1000000L),
        };
        static readonly uint CheckingRoot = Hash.Joaat("bank_checking"), SavingsRoot = Hash.Joaat("bank_savings");
        const int StatChecking = 262, StatCashChecking = 274, StatSavings = 275, StatCash = 265;
        const string LedgerBook = "$0x45a134ec", LedgerChecking = "$0x1e1e8a08", LedgerSavings = "$0xf4a14422";
        const string KEntry = "$0x9d8e7980", KOwner = "$0x6d0bd92f", KDelta = "$0xa662d8be", KBalance = "$0x818f6f6d";
        const long OwnerLucia = 0xc0000002, OwnerJason = 0xc0000003;

        sealed class Box
        {
            public uint Item; public int Row; public List<int> Money = new List<int>(); public long Qty; public long? Cap;
            public bool Own, Foreign;     // Own: one of the account's known boxes. Foreign: a savings box under checking
            public uint MoneySlot;
        }

        static List<Box> Boxes(Inventory inv, int root, bool checking)
        {
            var res = new List<Box>();
            var table = checking ? CheckingBoxes : SavingsBoxes;
            foreach (int r in inv.Children(root))
            {
                if (inv.Slot.U32(r) != BoxSlot) continue;
                var b = new Box { Item = inv.Item.U32(r), Row = r };
                foreach (int c in inv.Children(r)) if (inv.Item.U32(c) == MoneyItem) { b.Money.Add(c); b.Qty += inv.Qty.Long(c); }
                var t = table.FirstOrDefault(x => x.Item1 == b.Item);
                if (t != null) { b.Own = true; b.Cap = t.Item3; b.MoneySlot = t.Item2; }
                if (checking && SavingsBoxes.Any(x => x.Item1 == b.Item)) b.Foreign = true;
                if (checking && b.Own && b.Money.Count > 0) b.Cap = Math.Max(b.Cap.Value, inv.Qty.Long(b.Money[0]));
                res.Add(b);
            }
            return res;
        }

        static long CheckingMax(Inventory inv, List<Box> boxes)
        {
            long lim = 0;
            foreach (var t in CheckingBoxes) { var b = boxes.FirstOrDefault(x => x.Item == t.Item1); if (b != null) lim += b.Cap.Value; }
            lim += boxes.Where(b => !b.Own && !b.Foreign).Sum(b => b.Qty);
            var stack = boxes.FirstOrDefault(b => b.Item == StackBox);
            if (stack == null) return lim;
            lim += StackMax * Math.Max(0, stack.Money.Count - 1);
            int need = CheckingBoxes.Count(t => boxes.Any(b => b.Item == t.Item1 && b.Money.Count == 0));
            long free = Math.Max(0, inv.FreeItems - need);
            return Math.Min(BankCeiling, lim + StackMax * free);
        }

        public static List<MoneyAccount> Scan(SaveFile s)
        {
            var res = new List<MoneyAccount>();
            foreach (var inv in Inventory.Find(s))
            {
                var seen = new HashSet<int>();
                int cr = inv.FindItem(CheckingRoot);
                if (cr >= 0)
                {
                    var boxes = Boxes(inv, cr, true);
                    foreach (var b in boxes) seen.UnionWith(b.Money);
                    res.Add(new MoneyAccount { Kind = MoneyKind.Checking, Inv = inv.Index, Label = "BuckMe checking", Value = boxes.Sum(b => b.Qty), Stuck = boxes.Where(b => b.Foreign).Sum(b => b.Qty), Max = CheckingMax(inv, boxes) });
                }
                int sr = inv.FindItem(SavingsRoot);
                if (sr >= 0)
                {
                    var boxes = Boxes(inv, sr, false);
                    foreach (var b in boxes) seen.UnionWith(b.Money);
                    res.Add(new MoneyAccount { Kind = MoneyKind.Savings, Inv = inv.Index, Label = "Family Savings", Value = boxes.Sum(b => b.Qty), Max = SavingsBoxes.Sum(t => t.Item3) + boxes.Where(b => !b.Own).Sum(b => b.Qty) });
                }
                for (int r = 0; r < inv.Rows; r++)
                    if (inv.Item.U32(r) == MoneyItem && inv.Slot.U32(r) == CashSlot && !seen.Contains(r))
                        res.Add(new MoneyAccount { Kind = MoneyKind.Cash, Inv = inv.Index, Label = inv.Who + " cash", Value = inv.Qty.Long(r), Max = CashMax, Row = r });
            }
            return res;
        }

        static string N(long v) { return v.ToString(CultureInfo.InvariantCulture); }

        /// <summary>Sets an account to target. Checks everything before changing anything. Returns what was changed.</summary>
        public static List<string> Set(SaveFile s, MoneyAccount a, long target, IEditLog log)
        {
            var report = new List<string>();
            if (target < 0) throw new InvalidOperationException("Amounts cannot be negative.");
            if (target > a.Max) throw new InvalidOperationException(a.Label + " can hold at most " + a.Max.ToString("N0") + " in this save.");
            var inv = Inventory.Find(s).FirstOrDefault(x => x.Index == a.Inv);
            if (inv == null) throw new InvalidOperationException("The inventory was not found.");
            var stats = StatTable(s);
            long old = a.Value;
            if (target == old && a.Stuck == 0) return report;

            if (a.Kind == MoneyKind.Cash)
            {
                if (a.Row < 0 || a.Row >= inv.Rows || inv.Qty.Long(a.Row) != old) throw new InvalidOperationException("The cash row changed; reopen the file.");
                inv.Qty.Set(a.Row, N(target), inv.Block, log);
                report.Add(inv.Who + " cash " + old.ToString("N0") + " → " + target.ToString("N0"));
                if (stats != null) SetStats(stats, StatCash, a.Inv + 1, v => v == old ? target : (long?)null, log, report, "stat 265 (cash)");
                return report;
            }

            bool checking = a.Kind == MoneyKind.Checking;
            int root = inv.FindItem(checking ? CheckingRoot : SavingsRoot);
            var boxes = Boxes(inv, root, checking);
            var table = checking ? CheckingBoxes : SavingsBoxes;
            long spendable = boxes.Where(b => !b.Foreign).Sum(b => b.Qty);

            // plan: (row, amount) for existing money rows, new boxes / rows to add
            var sets = new Dictionary<int, long>();
            var addBox = new List<Tuple<uint, uint, long>>();          // savings: box missing, add box + money row
            var addMoney = new List<Tuple<Box, uint, long>>();          // box present without a money row
            long left = target;
            foreach (var b in boxes.Where(b => b.Foreign)) foreach (int r in b.Money) sets[r] = 0;
            foreach (var t in table)
            {
                var b = boxes.FirstOrDefault(x => x.Item == t.Item1);
                if (b == null && checking) continue;     // the game adds checking's boxes as the story goes on; never add one
                long cap = b != null ? b.Cap.Value : t.Item3;
                long amt = Math.Min(cap, left); left -= amt;
                if (b == null) { if (amt > 0) addBox.Add(Tuple.Create(t.Item1, t.Item2, amt)); continue; }
                if (b.Money.Count == 0) { if (amt > 0) addMoney.Add(Tuple.Create(b, t.Item2, amt)); }
                else sets[b.Money[0]] = amt;
                if (!(checking && b.Item == StackBox)) foreach (int r in b.Money.Skip(1)) sets[r] = 0;   // a second row in a box would be counted twice
            }
            foreach (var b in boxes.Where(b => !b.Own && !b.Foreign))     // boxes not known (left by other editors): only ever shrink
                foreach (int r in b.Money) { long amt = Math.Min(inv.Qty.Long(r), left); left -= amt; sets[r] = amt; }
            var stack = checking ? boxes.FirstOrDefault(b => b.Item == StackBox) : null;
            if (stack != null) foreach (int r in stack.Money.Skip(1)) { long amt = Math.Min(StackMax, left); left -= amt; sets[r] = amt; }
            var newStacks = new List<long>();
            if (stack != null) while (left > 0) { long amt = Math.Min(StackMax, left); left -= amt; newStacks.Add(amt); }
            if (left > 0) throw new InvalidOperationException(a.Label + " cannot hold that much in this save.");
            int newRows = addBox.Count * 2 + addMoney.Count + newStacks.Count;
            if (newRows > inv.FreeItems) throw new InvalidOperationException("Not enough free inventory items for that amount (" + inv.FreeItems + " free).");

            // apply
            foreach (var kv in sets) if (inv.Qty.Long(kv.Key) != kv.Value) inv.Qty.Set(kv.Key, N(kv.Value), inv.Block, log);
            foreach (var m in addMoney) inv.AddRow(m.Item1.Row, MoneyItem, m.Item2, m.Item3, log);
            foreach (var nb in addBox) { int br = inv.AddRow(root, nb.Item1, BoxSlot, 1, log); inv.AddRow(br, MoneyItem, nb.Item2, nb.Item3, log); }
            if (newStacks.Count > 0)
            {
                foreach (var amt in newStacks) inv.AddRow(stack.Row, MoneyItem, StackSlot, amt, log);
                report.Add("added " + newStacks.Count + " money stack(s) of up to 85,000 under checking");
            }
            if (addBox.Count > 0) report.Add("added " + addBox.Count + " savings box(es)");
            if (boxes.Any(b => b.Foreign && b.Qty > 0)) report.Add("moved " + a.Stuck.ToString("N0") + " out of savings boxes under checking (the game cannot spend it there)");
            report.Insert(0, a.Label + " " + old.ToString("N0") + " → " + target.ToString("N0"));

            if (checking)
            {
                if (stats != null)
                {
                    // 262 is checking, 274 is cash plus checking. Both move together, and only when 262 still holds the old
                    // balance: a save where the game left them behind the inventory is kept as the game left it.
                    long? s262 = StatValue(stats, StatChecking, a.Inv + 1);
                    if (s262 != null && (s262 == old || s262 == spendable))
                    {
                        long basis = s262.Value;
                        SetStats(stats, StatChecking, a.Inv + 1, v => target, log, report, "stat 262 (checking)");
                        SetStats(stats, StatCashChecking, a.Inv + 1, v => v >= basis ? v - basis + target : (long?)null, log, report, "stat 274 (cash + checking)");
                    }
                    else if (s262 != null) report.Add("stats 262 / 274 left as they were (they did not match the old balance)");
                }
                SetLedger(s, LedgerChecking, true, target, log, report);
            }
            else
            {
                if (stats != null) SetStats(stats, StatSavings, -1, v => v == old ? target : (long?)null, log, report, "stat 275 (savings)");
                SetLedger(s, LedgerSavings, false, target, log, report);
            }
            return report;
        }

        sealed class StatCols { public int Block; public InvCol Ids, Owner, Values; }

        static StatCols StatTable(SaveFile s)
        {
            foreach (var b in s.Blocks)
            {
                if (b.Inner == null || b.Inner.T != NT.Obj || b.Inner.Get("$0x592f1d24") == null) continue;
                int ti = b.Inner.IndexOfKey("$0x97232209");
                if (ti < 0 || b.Inner.Items[ti].T != NT.Obj) continue;
                var t = b.Inner.Items[ti];
                Func<string, InvCol> col = k => { int i = t.IndexOfKey(k); return i < 0 ? null : new InvCol { Holder = t.Items[i], Path = new[] { ti, i } }; };
                var sc = new StatCols { Block = b.Index, Ids = col("$0x92f37a48"), Owner = col("$0x46be9d78"), Values = col("$0x450ce2f0") };
                if (sc.Ids == null || sc.Owner == null || sc.Values == null || sc.Ids.Arr == null || sc.Values.Arr == null) continue;
                return sc;
            }
            return null;
        }

        static long? StatValue(StatCols st, int id, int owner)
        {
            int n = Math.Min(st.Ids.Count, Math.Min(st.Owner.Count, st.Values.Count));
            for (int i = 0; i < n; i++) if (st.Ids.Long(i) == id && st.Owner.Long(i) == owner) return st.Values.Long(i);
            return null;
        }

        static void SetStats(StatCols st, int id, int owner, Func<long, long?> f, IEditLog log, List<string> report, string what)
        {
            int n = Math.Min(st.Ids.Count, Math.Min(st.Owner.Count, st.Values.Count)), changed = 0, seen = 0;
            for (int i = 0; i < n; i++)
            {
                if (st.Ids.Long(i) != id || (owner >= 0 && st.Owner.Long(i) != owner)) continue;
                seen++;
                long? nv = f(st.Values.Long(i));
                if (nv == null) continue;
                if (nv.Value != st.Values.Long(i)) { st.Values.Set(i, N(nv.Value), st.Block, log); changed++; }
            }
            if (seen > 0) report.Add(changed > 0 ? "updated " + what : what + " left as it was (it did not match the old amount)");
        }

        static void SetLedger(SaveFile s, string listKey, bool checking, long target, IEditLog log, List<string> report)
        {
            foreach (var b in s.Blocks)
            {
                if (b.Inner == null || b.Inner.T != NT.Obj) continue;
                int bi = b.Inner.IndexOfKey(LedgerBook);
                if (bi < 0 || b.Inner.Items[bi].T != NT.Obj) continue;
                var book = b.Inner.Items[bi];
                int li = book.IndexOfKey(listKey);
                if (li < 0 || book.Items[li].T != NT.Arr || book.Items[li].Count == 0) continue;
                var list = book.Items[li];
                int pick = -1; long best = long.MinValue;
                for (int e = 0; e < list.Count; e++)
                {
                    var o = list.Items[e];
                    if (o.T != NT.Obj || o.Get(KBalance) == null || o.Get(KDelta) == null) continue;
                    if (!checking) { pick = e; continue; }      // savings: the last entry
                    long own = L(o.Get(KOwner)), id = L(o.Get(KEntry));
                    if ((own == OwnerLucia || own == OwnerJason) && id >= best) { best = id; pick = e; }   // checking is shared: the newest entry of either
                }
                if (pick < 0) return;
                var en = list.Items[pick];
                int ki = en.IndexOfKey(KBalance), di = en.IndexOfKey(KDelta);
                long bal = L(en.Items[ki]), delta = L(en.Items[di]);
                if (bal == target) return;
                int[] p = { bi, li, pick };
                log.Set(en.Items[di], b.Index, Append(p, di), N(delta + target - bal)); en.Items[di].Raw = N(delta + target - bal);
                log.Set(en.Items[ki], b.Index, Append(p, ki), N(target)); en.Items[ki].Raw = N(target);
                report.Add("updated the newest " + (checking ? "checking" : "savings") + " ledger entry");
                return;
            }
        }

        static long L(JNode n) { long v; return n != null && long.TryParse(n.Raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v) ? v : 0; }
        static int[] Append(int[] p, int i) { var r = new int[p.Length + 1]; p.CopyTo(r, 0); r[p.Length] = i; return r; }
    }

    public sealed class AmmoRow { public int Inv, Row; public string Type, Label; public long Value; public int Full; }

    /// <summary>Ammo: rows with item ammo_&lt;type&gt; in the slot slotid_ammo; the quantity is the round count.</summary>
    public static class Ammo
    {
        public const int Max = 9999;
        static readonly uint AmmoSlot = Hash.Joaat("slotid_ammo");
        // type, label, full load (0 = unknown). Full loads as published by Save Garage.
        static readonly Tuple<string, string, int>[] Types =
        {
            Tuple.Create("pistol", "Pistol", 100), Tuple.Create("revolver", "Revolver", 100), Tuple.Create("smg", "SMG", 300),
            Tuple.Create("rifle", "Assault rifle", 300), Tuple.Create("shotgun", "Shotgun", 100), Tuple.Create("sniper", "Sniper", 80),
            Tuple.Create("marksman", "Marksman / tactical rifle", 120), Tuple.Create("mg", "Machine gun", 200), Tuple.Create("minigun", "Minigun", 300),
            Tuple.Create("sporting", "Sporting", 200), Tuple.Create("thrown_grenade", "Grenades", 0), Tuple.Create("thrown_bomb", "Sticky bombs", 0),
            Tuple.Create("launched_rpg", "RPG", 0),
        };
        static readonly Dictionary<uint, Tuple<string, string, int>> ByItem = Types.ToDictionary(t => Hash.Joaat("ammo_" + t.Item1), t => t);

        public static List<AmmoRow> Find(SaveFile s)
        {
            var res = new List<AmmoRow>();
            foreach (var inv in Inventory.Find(s).Where(i => i.Index < 2))
                for (int r = 0; r < inv.Rows; r++)
                {
                    Tuple<string, string, int> t;
                    uint item = inv.Item.U32(r);
                    if (inv.Slot.U32(r) != AmmoSlot) continue;
                    if (!ByItem.TryGetValue(item, out t)) t = item == 0x785b097b ? Tuple.Create("speargun", "Speargun", 0) : null;
                    if (t == null) continue;
                    res.Add(new AmmoRow { Inv = inv.Index, Row = r, Type = t.Item1, Label = t.Item2, Value = inv.Qty.Long(r), Full = t.Item3 });
                }
            return res;
        }

        public static void Set(SaveFile s, AmmoRow a, long value, IEditLog log)
        {
            if (value < 1 || value > Max) throw new InvalidOperationException("Ammo must be 1-" + Max + ".");
            var inv = Inventory.Find(s).First(i => i.Index == a.Inv);
            if (inv.Qty.Long(a.Row) != a.Value) throw new InvalidOperationException("The ammo row changed; reopen the file.");
            inv.Qty.Set(a.Row, value.ToString(CultureInfo.InvariantCulture), inv.Block, log);
        }
    }
}
