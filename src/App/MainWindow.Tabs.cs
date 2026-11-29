// GTA6 SaveEditor - the Search, Compare, Names, Info and Stats tabs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gta6SaveEditor
{
    public sealed partial class MainWindow
    {
        TextBox searchBox; TextBlock searchInfo; DataGrid searchRes; CheckBox searchAll;
        CheckBox cmpNumOnly; TextBox cmpFilter; TextBlock cmpInfo; DataGrid cmpRes; ComboBox cmpWith; Button cmpOpenBtn;
        List<Diff> diffs; string cmpName;
        TextBox hashIn; TextBlock hashOut; TextBox namesIn; DataGrid namesList;
        TextBox infoBox;
        TextBox statsFilter; TextBlock statsInfo; DataGrid statsList; List<StatRow> stats;
        readonly List<StatRow> statsShown = new List<StatRow>();
        List<GridRow> statsRows = new List<GridRow>();

        static TabItem Tab(string header, Control content) { return new TabItem { Header = header, Content = content }; }

        /// <summary>A tab with a top area, an info line and a results list that fills the rest.</summary>
        static Control TabLayout(Control top, TextBlock info, Control list)
        {
            var d = new DockPanel { Margin = new Thickness(2, 8, 2, 4) };
            DockPanel.SetDock(top, Dock.Top); d.Children.Add(top);
            info.Margin = new Thickness(2, 6, 2, 6); info.TextWrapping = TextWrapping.Wrap;
            DockPanel.SetDock(info, Dock.Top); d.Children.Add(info);
            d.Children.Add(list);
            return d;
        }

        void HookJump(DataGrid dg)
        {
            dg.DoubleTapped += (s, e) => JumpFromList(dg);
            dg.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; JumpFromList(dg); } };
        }

        TabItem BuildSearchTab()
        {
            searchBox = new TextBox { Watermark = "number, 0xHASH or name (e.g. 25000, 0x2fe5af54, lucia)" };
            searchBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; DoSearch(); } };
            var b = new Button { Content = "Find", Margin = new Thickness(6, 0, 0, 0) };
            b.Click += (s, e) => DoSearch();
            var row = new DockPanel();
            DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); row.Children.Add(searchBox);
            searchAll = new CheckBox { Content = "search every open file", IsChecked = true };
            var top = new StackPanel { Spacing = 6, Children = { row, Ui.Hint("Finds every field holding a number (floats match to ±0.001). A name is hashed and matched against keys, hash values and integers."), searchAll } };
            searchInfo = new TextBlock();
            searchRes = MakeList(new[] { "Location", "Value" }, new[] { 320, 140 });
            HookJump(searchRes);
            return Tab("Search", TabLayout(top, searchInfo, searchRes));
        }

        TabItem BuildCompareTab()
        {
            cmpOpenBtn = new Button { Content = "Compare with", IsEnabled = false, MinWidth = 110 };
            cmpOpenBtn.Click += (s, e) =>
            {
                var name = cmpWith.SelectedItem as string;
                var other = docs.FirstOrDefault(d => d != doc && System.IO.Path.GetFileName(d.Save.Path) == name);
                if (other != null) CompareWith(other.Save, name);
            };
            cmpWith = new ComboBox { FontFamily = Ui.Mono, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(6, 0, 0, 0) };
            var r1 = new DockPanel(); DockPanel.SetDock(cmpOpenBtn, Dock.Left); r1.Children.Add(cmpOpenBtn); r1.Children.Add(cmpWith);
            var other = new Button { Content = "Other file…", MinWidth = 110 };
            other.Click += async (s, e) => await CompareDialog();
            cmpNumOnly = new CheckBox { Content = "numbers only", IsChecked = true, Margin = new Thickness(10, 0, 0, 0) };
            cmpNumOnly.IsCheckedChanged += (s, e) => RenderCompare();
            var r2 = new StackPanel { Orientation = Orientation.Horizontal, Children = { other, cmpNumOnly } };
            cmpFilter = new TextBox { Watermark = "filter results" };
            cmpFilter.TextChanged += (s, e) => RenderCompare();
            var top = new StackPanel { Spacing = 6, Children = {
                Ui.Hint("Lists every value that differs from another save: pick an open file, or load one from disk. Tip: save in-game, change something (e.g. spend money), save to another slot, then compare."),
                r1, r2, cmpFilter } };
            cmpInfo = new TextBlock();
            cmpRes = MakeList(new[] { "Location", "Open save", "Other save", "Change" }, new[] { 230, 90, 90, 70 });
            HookJump(cmpRes);
            return Tab("Compare", TabLayout(top, cmpInfo, cmpRes));
        }

        TabItem BuildNamesTab()
        {
            hashIn = new TextBox { Watermark = "type a name to see its hash" };
            hashIn.TextChanged += (s, e) => UpdateHashOut();
            hashOut = new TextBlock { FontFamily = Ui.Mono, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), MinWidth = 150 };
            var hl = new TextBlock { Text = "Hash", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var r1 = new DockPanel();
            DockPanel.SetDock(hl, Dock.Left); r1.Children.Add(hl);
            DockPanel.SetDock(hashOut, Dock.Right); r1.Children.Add(hashOut);
            r1.Children.Add(hashIn);
            namesIn = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = Ui.Mono, Height = 110, Watermark = "one name per line" };
            var add = new Button { Content = "Add names" };
            add.Click += (s, e) => AddNames();
            var clear = new Button { Content = "Remove my names" };
            clear.Click += async (s, e) =>
            {
                if (!await Dialogs.YesNo(this, AppTitle, "Remove all names you added?")) return;
                userNames.Clear(); SaveUserNames(); RebuildNames(); RenderNames(); RefreshLabels();
            };
            var top = new StackPanel { Spacing = 6, Children = {
                r1,
                Ui.Hint("Add field names, one per line. Any name whose hash appears in the save becomes that field's label. Names are stored in " + NamesFile),
                namesIn, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { add, clear } } } };
            namesList = MakeList(new[] { "Name", "Hash", "In save", "Source" }, new[] { 170, 100, 80, 80 });
            return Tab("Names", TabLayout(top, new TextBlock { IsVisible = false }, namesList));
        }

        TabItem BuildStatsTab()
        {
            statsFilter = new TextBox { Watermark = "filter: name, hash or value (e.g. buckme, pocket, 0x5b5eeffe)" };
            statsFilter.TextChanged += (s, e) => RenderStats();
            var top = new StackPanel { Spacing = 6, Children = {
                Ui.Hint("The game's stat tables, decoded. Each stat is category.name.qualifier (hashes; known names are shown). Id is the stat's number (262 checking, 274 cash + checking, 275 savings, 265 cash) and Character whose stat it is (both = the two added together). Filter by #262 or lucia. Double-click to edit the value in the tree."),
                statsFilter } };
            statsInfo = new TextBlock();
            statsList = MakeList(new[] { "Stat", "Type", "Value", "Id", "Character" }, new[] { 260, 70, 110, 50, 80 });
            HookJump(statsList);
            return Tab("Stats", TabLayout(top, statsInfo, statsList));
        }

        TabItem BuildInfoTab()
        {
            infoBox = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = Ui.Mono, FontSize = 12, Margin = new Thickness(2, 8, 2, 4) };
            ScrollViewer.SetHorizontalScrollBarVisibility(infoBox, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            return Tab("Info", infoBox);
        }

        void JumpFromList(DataGrid dg)
        {
            var row = dg.SelectedItem as GridRow;
            if (row == null) return;
            var x = row.Tag as Tuple<Doc, int, int[]>;
            if (x != null)
            {
                if (!docs.Contains(x.Item1)) { SetStatus("That file is no longer open.", true); return; }
                if (x.Item1 != doc)
                {
                    var keep = searchRes.ItemsSource; var info = searchInfo.Text;
                    SwitchDoc(x.Item1);
                    searchRes.ItemsSource = keep; searchInfo.Text = info;
                }
                Reveal(x.Item2, x.Item3);
                return;
            }
            var t = row.Tag as Tuple<int, int[]>;
            if (t != null) Reveal(t.Item1, t.Item2);
        }

        // ------------------------------------------------------------------ names
        void RenderNames()
        {
            if (namesList == null) return;
            var rows = new List<GridRow>();
            Action<string, uint, string> add = (n, h, src) =>
            {
                int c; counts.TryGetValue(h, out c);
                rows.Add(new GridRow(n, Hash.Hex8(h), save == null ? "" : (c > 0 ? c + "×" : "no"), src));
            };
            foreach (var n in BuiltinNames) add(n, Hash.Joaat(n), "built-in");
            foreach (var kv in Inferred) add(kv.Value, kv.Key, "inferred");
            foreach (var n in userNames) add(n, Hash.Joaat(n), "yours");
            namesList.ItemsSource = rows;
        }

        void AddNames()
        {
            var lines = (namesIn.Text ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            int added = 0, found = 0;
            foreach (var n in lines)
            {
                if (userNames.Contains(n) || BuiltinNames.Contains(n)) continue;
                userNames.Add(n); added++;
                if (counts.ContainsKey(Hash.Joaat(n))) found++;
            }
            SaveUserNames(); RebuildNames(); RenderNames(); RefreshLabels();
            if (SelectedTab == "Stats") RenderStats();
            namesIn.Text = "";
            SetStatus(added + " name(s) added, " + found + " of them found in this save.");
        }

        void UpdateHashOut()
        {
            string v = hashIn.Text ?? "";
            if (v.Length == 0) { hashOut.Text = ""; return; }
            uint h = Hash.Joaat(v);
            int c; counts.TryGetValue(h, out c);
            hashOut.Text = Hash.Hex8(h) + (save != null ? (c > 0 ? "  " + c + "× in save" : "  not in save") : "");
        }

        // ------------------------------------------------------------------ stats
        string HashName(uint h) { string n; return names.TryGetValue(h, out n) ? n : Hash.Hex8(h); }

        /// <summary>Updates the values and edit marks of the listed stats after an edit, without rebuilding the list.</summary>
        void RefreshStatsShown()
        {
            if (statsList == null || statsRows.Count != statsShown.Count) return;
            for (int i = 0; i < statsShown.Count; i++)
            {
                var r = statsShown[i];
                statsRows[i].C2 = ValueRules.Display(r.Value);
                statsRows[i].Mod = mods.ContainsKey(r.Value);
            }
        }

        void RenderStats()
        {
            if (statsList == null) return;
            if (stats == null) stats = save != null ? Stats.Find(save) : new List<StatRow>();
            string f = (statsFilter.Text ?? "").Trim().ToLowerInvariant();
            var rows = new List<GridRow>();
            statsShown.Clear();
            int shown = 0;
            foreach (var r in stats)
            {
                string name = HashName(r.Cat) + "." + HashName(r.Name) + "." + HashName(r.Qual);
                string val = ValueRules.Display(r.Value);
                string who = r.Owner == 1 ? "Lucia" : r.Owner == 2 ? "Jason" : r.Owner == 0 ? "both" : "#" + r.Owner;
                if (f.Length > 0 && !(name.ToLowerInvariant().Contains(f) || val == f || r.Type.Contains(f) || "#" + r.Id == f || who.ToLowerInvariant() == f
                    || Hash.Hex8(r.Cat) == f || Hash.Hex8(r.Name) == f || Hash.Hex8(r.Qual) == f)) continue;
                shown++;
                if (rows.Count >= 3000) continue;
                rows.Add(new GridRow(name, r.Type.Replace("_array", ""), val, r.Id.ToString(CultureInfo.InvariantCulture), who) { Tag = Tuple.Create(r.Block, r.Path), Mod = mods.ContainsKey(r.Value) });
                statsShown.Add(r);
            }
            statsRows = rows;
            statsList.ItemsSource = rows;
            statsInfo.Text = stats.Count == 0 ? (save == null ? "" : "This file has no stat tables.")
                           : shown + " of " + stats.Count.ToString("N0", CultureInfo.InvariantCulture) + " stats" + (shown > rows.Count ? " (first " + rows.Count + " listed, filter to narrow)" : "") + ".";
        }

        // ------------------------------------------------------------------ search
        void DoSearch()
        {
            if (save == null || save.Root == null) return;
            string q = (searchBox.Text ?? "").Trim();
            if (q.Length == 0) return;
            var inv = CultureInfo.InvariantCulture;
            bool isNum = Regex.IsMatch(q, @"^-?\d+(\.\d+)?$");
            bool isFloatQ = isNum && q.Contains(".");
            uint? hashQ = null;
            if (!isNum)
            {
                if (Regex.IsMatch(q, "^0x[0-9a-fA-F]{1,8}$")) hashQ = uint.Parse(q.Substring(2), NumberStyles.HexNumber);
                else hashQ = Hash.Joaat(q);
            }
            BigInteger qBig = isNum && !isFloatQ ? BigInteger.Parse(q, inv) : BigInteger.Zero;
            double qNum = isNum ? double.Parse(q, inv) : 0;
            string hStr = hashQ.HasValue ? Hash.Hex8(hashQ.Value) : null;
            var results = new List<GridRow>();
            int total = 0, filesHit = 0;
            var targets = searchAll.IsChecked == true && docs.Count > 1 ? docs.Where(dd => dd.Save.Root != null && dd.Save.Kind != SaveKind.AsavBinary || dd == doc).ToList() : new List<Doc> { doc };
            foreach (var sd in targets)
            {
                var ss = sd.Save;
                int before = total;
                foreach (var b in ss.Blocks)
                {
                    var stack = new Stack<Tuple<JNode, int[]>>();
                    stack.Push(Tuple.Create(b.Inner, new int[0]));
                    var found = new List<Tuple<int[], JNode, string>>();
                    while (stack.Count > 0)
                    {
                        var t = stack.Pop(); var n = t.Item1; var p = t.Item2;
                        if (n.T == NT.Obj)
                        {
                            for (int j = n.Count - 1; j >= 0; j--)
                            {
                                if (hashQ.HasValue && Hash.IsHashKey(n.Keys[j]) && Hash.KeyHash(n.Keys[j]) == hashQ.Value) found.Add(Tuple.Create(Append(p, j), n.Items[j], "key"));
                                stack.Push(Tuple.Create(n.Items[j], Append(p, j)));
                            }
                        }
                        else if (n.T == NT.Arr) { for (int j = n.Count - 1; j >= 0; j--) stack.Push(Tuple.Create(n.Items[j], Append(p, j))); }
                        else if (n.T == NT.Num)
                        {
                            bool hit = false;
                            bool nf = n.Raw.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0;
                            if (isNum) hit = (nf || isFloatQ) ? Math.Abs(double.Parse(n.Raw, inv) - qNum) <= 0.001 : BigInteger.Parse(n.Raw, inv) == qBig;
                            else if (hashQ.HasValue && !nf && n.Raw.Length <= 10 && n.Raw[0] != '-') hit = ulong.Parse(n.Raw, inv) == hashQ.Value;
                            if (hit) found.Add(Tuple.Create(p, n, "value"));
                        }
                        else if (n.T == NT.Str && hStr != null && n.Raw.Length == 12 && string.Equals(n.Raw.Substring(1, 10), hStr, StringComparison.OrdinalIgnoreCase))
                            found.Add(Tuple.Create(p, n, "hash"));
                    }
                    foreach (var f in found)
                    {
                        total++;
                        if (results.Count >= MaxResults) continue;
                        string val = f.Item2.IsContainer ? (f.Item2.T == NT.Obj ? "{…}" : "[…]") : ValueRules.Display(f.Item2);
                        string loc = (targets.Count > 1 ? System.IO.Path.GetFileName(ss.Path ?? "import") + ": " : "") + PathLabel(ss, b.Index, f.Item1);
                        results.Add(new GridRow(loc, (f.Item3 == "key" ? "key · " : "") + val) { Tag = Tuple.Create(sd, b.Index, f.Item1) });
                    }
                }
                if (total > before) filesHit++;
            }
            searchRes.ItemsSource = results;
            searchInfo.Text = total + " match" + (total == 1 ? "" : "es") + (targets.Count > 1 ? " in " + filesHit + " of " + targets.Count + " files" : "") + (hashQ.HasValue ? " for hash " + hStr : "") + (total > results.Count ? " (showing " + results.Count + ")" : "") + ". Double-click to jump.";
        }

        // ------------------------------------------------------------------ compare
        sealed class Diff { public int Block; public int[] Path; public JNode A, B; public string Kind, Key; }

        async System.Threading.Tasks.Task CompareDialog()
        {
            if (save == null || save.Root == null) { SetStatus("Open a save first.", true); return; }
            var start = await StartFolder();
            var r = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Compare with another save", AllowMultiple = false, FileTypeFilter = AnyFile, SuggestedStartLocation = start });
            string p = r != null && r.Count > 0 ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(r[0]) : null;
            if (p == null) return;
            try { CompareWith(SaveFile.Load(p), System.IO.Path.GetFileName(p)); }
            catch (Exception ex) { SetStatus("Compare failed: " + ex.Message, true); }
        }

        void CompareWith(SaveFile other, string name)
        {
            if (save == null || save.Root == null) { SetStatus("Open a save first.", true); return; }
            try
            {
                Cursor = new Cursor(StandardCursorType.Wait);
                if (other.Root == null) throw new InvalidDataException("That file has no data to compare.");
                diffs = new List<Diff>();
                int missing = 0;
                bool sameShape = other.Kind == save.Kind;
                for (int i = 0; i < save.Blocks.Count && diffs.Count < MaxDiffs; i++)
                {
                    var b = save.Blocks[i];
                    var o = sameShape && save.IsAsav ? other.Blocks.FirstOrDefault()
                          : other.Blocks.FirstOrDefault(x => x.Group == b.Group && x.Hash == b.Hash && (b.Hash.HasValue || x.GroupIndex == b.GroupIndex));
                    if (o == null) { missing++; continue; }
                    DiffNodes(b.Inner, o.Inner, new int[0], i);
                }
                cmpName = name + (missing > 0 ? " (" + missing + " block(s) missing there)" : "");
                RenderCompare();
            }
            catch (Exception ex) { SetStatus("Compare failed: " + ex.Message, true); }
            finally { Cursor = Cursor.Default; }
        }

        void DiffNodes(JNode a, JNode b, int[] path, int block)
        {
            if (diffs.Count >= MaxDiffs) return;
            if (a.T != b.T) { diffs.Add(new Diff { Block = block, Path = path, A = a, B = b, Kind = "type" }); return; }
            if (a.T == NT.Obj)
            {
                var bIdx = new Dictionary<string, List<int>>();
                for (int i = 0; i < b.Count; i++) { List<int> l; if (!bIdx.TryGetValue(b.Keys[i], out l)) bIdx[b.Keys[i]] = l = new List<int>(); l.Add(i); }
                var seen = new Dictionary<string, int>();
                for (int i = 0; i < a.Count; i++)
                {
                    int occ; seen.TryGetValue(a.Keys[i], out occ); seen[a.Keys[i]] = occ + 1;
                    List<int> l;
                    if (!bIdx.TryGetValue(a.Keys[i], out l) || occ >= l.Count) diffs.Add(new Diff { Block = block, Path = Append(path, i), A = a.Items[i], Kind = "only here" });
                    else DiffNodes(a.Items[i], b.Items[l[occ]], Append(path, i), block);
                }
                foreach (var kv in bIdx)
                {
                    int c; seen.TryGetValue(kv.Key, out c);
                    if (kv.Value.Count > c) diffs.Add(new Diff { Block = block, Path = path, B = b.Items[kv.Value[c]], Kind = "only there", Key = kv.Key });
                }
            }
            else if (a.T == NT.Arr)
            {
                int n = Math.Min(a.Count, b.Count);
                for (int i = 0; i < n && diffs.Count < MaxDiffs; i++) DiffNodes(a.Items[i], b.Items[i], Append(path, i), block);
                if (a.Count != b.Count) diffs.Add(new Diff { Block = block, Path = path, A = a, B = b, Kind = "length" });
            }
            else if (a.Raw != b.Raw) diffs.Add(new Diff { Block = block, Path = path, A = a, B = b, Kind = "value" });
        }

        static string Short(JNode n)
        {
            if (n == null) return "—";
            if (n.T == NT.Obj) return "{" + n.Count + "}";
            if (n.T == NT.Arr) return "[" + n.Count + "]";
            return ValueRules.Display(n);
        }

        void RenderCompare()
        {
            if (diffs == null) return;
            string f = (cmpFilter.Text ?? "").Trim().ToLowerInvariant();
            var inv = CultureInfo.InvariantCulture;
            var rows = new List<GridRow>();
            int shown = 0;
            foreach (var d in diffs)
            {
                bool numeric = d.Kind == "value" && d.A.T == NT.Num;
                if (cmpNumOnly.IsChecked == true && !numeric) continue;
                string loc = PathLabel(d.Block, d.Path) + (d.Key != null ? " › " + KeyLabel(d.Key) : "");
                string a = Short(d.A), b = Short(d.B), change;
                if (numeric)
                {
                    double delta = double.Parse(d.B.Raw, inv) - double.Parse(d.A.Raw, inv);
                    change = (delta > 0 ? "+" : "") + (Math.Abs(delta - Math.Round(delta)) < 1e-9 && Math.Abs(delta) < 1e15 ? ((long)Math.Round(delta)).ToString(inv) : delta.ToString("0.###", inv));
                }
                else change = d.Kind;
                if (f.Length > 0 && !(loc + " " + a + " " + b).ToLowerInvariant().Contains(f)) continue;
                shown++;
                if (rows.Count < MaxResults) rows.Add(new GridRow(loc, a, b, change) { Tag = Tuple.Create(d.Block, d.Path) });
            }
            cmpRes.ItemsSource = rows;
            cmpInfo.Text = "Compared with " + cmpName + ": " + diffs.Count + (diffs.Count >= MaxDiffs ? "+" : "") + " differences, " + shown + " shown" + (shown > rows.Count ? " (first " + rows.Count + " listed)" : "") + ". Double-click to jump.";
        }
    }
}
