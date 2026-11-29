// GTA6 SaveEditor - main window (Avalonia). Layout, files, blocks, the value tree and the value editor.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Gta6SaveEditor
{
    sealed class ModRec { public string Raw; public int Block; public int[] Path; public bool Added; }   // Added: a value appended by a structured edit (Raw is null)

    /// <summary>Records the changes a structured edit (money, ammo, guns) makes in a file's edit list.</summary>
    sealed class ModLog : IEditLog
    {
        readonly Dictionary<JNode, ModRec> mods;
        public ModLog(Dictionary<JNode, ModRec> mods) { this.mods = mods; }
        public void Set(JNode n, int block, int[] path, string raw)
        {
            ModRec r;
            if (mods.TryGetValue(n, out r)) { if (!r.Added && r.Raw == raw) mods.Remove(n); }
            else if (n.Raw != raw) mods[n] = new ModRec { Raw = n.Raw, Block = block, Path = path };
        }
        public void Added(JNode n, int block, int[] path) { mods[n] = new ModRec { Raw = null, Block = block, Path = path, Added = true }; }
    }

    /// <summary>What a tree node shows.</summary>
    sealed class Ref
    {
        public string Kind;          // leaf, wrap, vec, tarr, obj, arr, chunk
        public JNode Node;           // the JSON node (array for chunks)
        public int Block;
        public int[] Path;           // child indices from the block's inner object
        public int Step = -1;        // index within the parent JSON node (-1 for chunks)
        public string Label;
        public int From, To;         // chunk range
        public int DataIdx = -1;     // typed arrays: index of "$data"
        public TreeViewItem Parent;
        public JNode EditNode { get { return Kind == "wrap" ? Node.Items[0] : (Kind == "leaf" ? Node : null); } }
    }

    public sealed partial class MainWindow : Window
    {
        const int Chunk = 100, GridChunk = 128, MaxResults = 1000, MaxDiffs = 20000;
        const string AppTitle = "GTA6 SaveEditor";

        // Names whose hashes were found in real saves. "?" marks names inferred by comparing saves, not recovered from hashes.
        static readonly string[] BuiltinNames = { "version", "id", "flags", "keys", "owner", "position", "rotation", "score", "unlock", "vehicles",
            "relationship", "lucia", "jason", "player_lucia", "player_jason", "male", "female", "bank", "impound", "head", "hats",
            "attributes", "money", "ammo", "clock", "objective",
            // found in the stat tables' name pools (see the Stats tab)
            "cash", "wallet", "pocket", "atm", "card", "buckme", "total", "health", "armour", "armor", "stamina", "rank", "character", "sp_player",
            "time", "weapon", "weapons", "clothes", "clothing", "outfits", "properties", "collectibles", "shooting", "stealth", "sprinting",
            "accuracy", "attempts", "busted", "completed", "deaths", "found", "headshots", "hits", "kills", "shots", "started", "stolen",
            "activities", "ammo_pistol", "ammo_rifle", "ammo_shotgun", "ammo_smg", "ammo_sniper", "animal", "animals", "barber", "bike", "boat",
            "car", "combat", "fall", "fish", "hair", "heli", "investment", "melee", "misc", "packages", "pickups", "plane", "player", "rifle",
            "robberies", "robbery", "shop", "shotgun", "story", "tattoo", "tattoos", "trophy", "vehicle", "wasted",
            // trophy counters (Quick edit)
            "stuntscompleted", "stuntjumps", "basejumps", "knifeflights", "underthebridge", "totalstunts", "challengescompleted",
            "robbedvaults", "numcollected", "collectiblecards", "allsets", "discoverablesfound" };
        static readonly Dictionary<uint, string> Inferred = new Dictionary<uint, string>
        {
            { 0xc8893d05, "clock_hour?" }, { 0xfb8c5018, "clock_minute?" }, { 0xae65d6cb, "clock_second?" },
            { 0xdbcb068b, "clock_day?" }, { 0xbb64a995, "clock_month?" }, { 0x9ebbbabf, "clock_year?" },
            { 0x5b5eeffe, "both?" },  // stat qualifier 0: always equals the two other qualifiers added together
            { 0xb3634b85, "lucia?" }, { 0x25350e5c, "jason?" },   // stat qualifiers 1 and 2: the owner column of the money stats (inventory 0 / 1)
            { 0x4e97df33, "active_character?" }, { 0x0c928991, "player_coords?" }, { 0x0834e1d0, "player_heading?" }, { 0x4802abf7, "player_health?" },
        };
        static readonly Dictionary<uint, string> BlockDesc = new Dictionary<uint, string>
        {
            { 0x765fb4e3, "In-game clock" }, { 0xe528fe31, "Active player (character, position)" }, { 0x7e56d644, "Vehicles" },
            { 0x22a87829, "Lucia & Jason (relationship, skills)" }, { 0x0635cbd9, "Large stats arrays" },
            { 0xd3f59a5e, "Inventories (money, ammo, guns)" }, { 0x6296c122, "Bank ledgers" },
        };

        /// <summary>One open file with its own edits and view state.</summary>
        sealed class Doc
        {
            public SaveFile Save;
            public Dictionary<JNode, ModRec> Mods = new Dictionary<JNode, ModRec>();
            public Dictionary<uint, int> Counts;
            public List<HashSet<uint>> BlockHashes;
            public int CurrentBlock = -1;
            public string FolderLabel;
        }
        readonly List<Doc> docs = new List<Doc>();
        Doc doc;
        string openFolder;
        bool asavWarned, closeConfirmed;

        SaveFile save;
        readonly Dictionary<uint, string> names = new Dictionary<uint, string>();
        readonly List<string> userNames = new List<string>();
        Dictionary<JNode, ModRec> mods = new Dictionary<JNode, ModRec>();
        Dictionary<uint, int> counts = new Dictionary<uint, int>();
        List<HashSet<uint>> blockHashes = new List<HashSet<uint>>();
        readonly List<int> visibleBlocks = new List<int>();
        int currentBlock = -1;
        bool suppressBlockSelect, suppressFileSelect;
        static readonly string NamesFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GTA6SaveEditor", "names.txt");

        // controls
        TextBlock statusLbl, changesLbl;
        MenuItem miSave, miSaveAll, miSaveAs, miExport, miRevert;
        ListBox fileList, blockList;
        TextBox blockFilter;
        TextBlock treeTitle; TreeView tree;
        TextBlock edPath, edInfo; TextBox edValue; ComboBox edBool; Button edApply, edUndo;
        TabControl tabs;

        public MainWindow() : this(null) { }

        public MainWindow(string startPath)
        {
            Title = AppTitle;
            Width = 1400; Height = 860; MinWidth = 900; MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFeatures = new FontFeatureCollection { FontFeature.Parse("-calt") };   // Inter would draw "0x" in hashes as "0×"
            BuildUi();
            LoadUserNames();
            RebuildNames();
            RenderNames();
#pragma warning disable CS0618     // the IDataObject drag-and-drop API: marked obsolete in 11.3 but works on every platform
            DragDrop.SetAllowDrop(this, true);
            AddHandler(DragDrop.DragOverEvent, (s, e) => { e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None; });
            AddHandler(DragDrop.DropEvent, async (s, e) =>
            {
                var items = e.Data.GetFiles();
                var first = items == null ? null : items.FirstOrDefault();
                string p = first == null ? null : first.TryGetLocalPath();
                if (p != null) await OpenPath(p);
            });
#pragma warning restore CS0618
            Closing += async (s, e) =>
            {
                if (closeConfirmed || docs.Sum(d => d.Mods.Count) == 0) return;
                e.Cancel = true;
                if (await ConfirmDiscard()) { closeConfirmed = true; Close(); }
            };
            if (!string.IsNullOrEmpty(startPath)) Opened += async (s, e) => await OpenPath(startPath);
        }

        static KeyModifiers CmdKey { get { return OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control; } }

        MenuItem Item(string header, Action run, Key key = Key.None, bool shift = false)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => run();
            if (key != Key.None)
            {
                var g = new KeyGesture(key, CmdKey | (shift ? KeyModifiers.Shift : KeyModifiers.None));
                mi.InputGesture = g;
                KeyBindings.Add(new KeyBinding { Gesture = g, Command = new Command(run) });
            }
            return mi;
        }

        // ------------------------------------------------------------------ UI construction
        void BuildUi()
        {
            miSave = Item("_Save this file", () => { var _ = SaveCurrent(); }, Key.S);
            miSaveAll = Item("Save _all edited files", () => { var _ = SaveAll(); }, Key.S, true);
            miSaveAs = Item("Save this file _as…", () => { var _ = SaveAs(); });
            miExport = Item("_Export readable JSON…", () => { var _ = ExportJson(); });
            miRevert = Item("_Revert all edits", () => { var _ = RevertAll(); });
            var menu = new Menu
            {
                Items =
                {
                    new MenuItem { Header = "_File", Items = {
                        Item("Open _folder…", () => { var _ = OpenFolderDialog(); }, Key.O, true),
                        Item("_Open file…", () => { var _ = OpenDialog(); }, Key.O),
                        new Separator(), miSave, miSaveAll, miSaveAs, new Separator(), miExport, new Separator(),
                        Item("E_xit", Close) } },
                    new MenuItem { Header = "_Edit", Items = { miRevert, Item("_Find…", () => { tabs.SelectedIndex = 0; searchBox.Focus(); }, Key.F) } },
                    new MenuItem { Header = "_Help", Items = { Item("_How to use", () => { var _ = ShowHelp(); }) } },
                }
            };

            statusLbl = new TextBlock { Text = "Open your save folder (File › Open folder, or drop the folder here). Every save inside opens at once.", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            changesLbl = new TextBlock { Foreground = Ui.Modified, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var statusGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Grid.SetColumn(changesLbl, 1);
            statusGrid.Children.Add(statusLbl); statusGrid.Children.Add(changesLbl);
            var status = new Border { Child = statusGrid, Padding = new Thickness(8, 4), BorderBrush = Ui.Border, BorderThickness = new Thickness(0, 1, 0, 0) };

            // left: files and blocks
            fileList = new ListBox { FontFamily = Ui.Mono, FontSize = 12, Height = 140 };
            fileList.SelectionChanged += (s, e) =>
            {
                if (suppressFileSelect || fileList.SelectedIndex < 0 || fileList.SelectedIndex >= docs.Count) return;
                SwitchDoc(docs[fileList.SelectedIndex]);
            };
            blockFilter = new TextBox { Watermark = "Filter blocks" };
            blockFilter.TextChanged += (s, e) => RenderBlocks();
            blockList = new ListBox { FontFamily = Ui.Mono, FontSize = 12 };
            blockList.SelectionChanged += (s, e) =>
            {
                if (suppressBlockSelect || blockList.SelectedIndex < 0 || blockList.SelectedIndex >= visibleBlocks.Count) return;
                SelectBlock(visibleBlocks[blockList.SelectedIndex]);
            };
            var left = new DockPanel { Margin = new Thickness(6, 4, 0, 0) };
            var filesLbl = Header("Files"); DockPanel.SetDock(filesLbl, Dock.Top); left.Children.Add(filesLbl);
            DockPanel.SetDock(fileList, Dock.Top); left.Children.Add(fileList);
            var blocksLbl = Header("Blocks"); blocksLbl.Margin = new Thickness(2, 10, 0, 4); DockPanel.SetDock(blocksLbl, Dock.Top); left.Children.Add(blocksLbl);
            DockPanel.SetDock(blockFilter, Dock.Top); left.Children.Add(blockFilter);
            left.Children.Add(blockList);

            // center: tree + editor
            treeTitle = new TextBlock { FontWeight = FontWeight.SemiBold, Text = "No file loaded", Margin = new Thickness(4, 6, 4, 6), TextTrimming = TextTrimming.CharacterEllipsis };
            tree = new TreeView { FontFamily = Ui.Mono, FontSize = 12 };
            tree.SelectionChanged += (s, e) => ShowEditor(tree.SelectedItem as TreeViewItem);
            var center = new DockPanel();
            DockPanel.SetDock(treeTitle, Dock.Top); center.Children.Add(treeTitle);
            var editor = BuildEditor(); DockPanel.SetDock(editor, Dock.Bottom); center.Children.Add(editor);
            center.Children.Add(new Border { Child = tree, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) });

            // right: tabs
            tabs = new TabControl { Margin = new Thickness(0, 0, 6, 0) };
            tabs.Items.Add(BuildSearchTab());
            tabs.Items.Add(BuildCompareTab());
            tabs.Items.Add(BuildQuickTab());
            tabs.Items.Add(BuildNamesTab());
            tabs.Items.Add(BuildInfoTab());
            tabs.Items.Add(BuildStatsTab());
            tabs.SelectionChanged += (s, e) => { if (e.Source == tabs && SelectedTab == "Stats") RenderStats(); };

            var main = new Grid { ColumnDefinitions = new ColumnDefinitions("300,6,*,6,480") };
            Grid.SetColumn(left, 0); main.Children.Add(left);
            var sp1 = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent }; Grid.SetColumn(sp1, 1); main.Children.Add(sp1);
            Grid.SetColumn(center, 2); main.Children.Add(center);
            var sp2 = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent }; Grid.SetColumn(sp2, 3); main.Children.Add(sp2);
            Grid.SetColumn(tabs, 4); main.Children.Add(tabs);

            var root = new DockPanel();
            DockPanel.SetDock(menu, Dock.Top); root.Children.Add(menu);
            DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);
            root.Children.Add(main);
            Content = root;
            UpdateActions();
        }

        static TextBlock Header(string text) { return new TextBlock { Text = text, FontWeight = FontWeight.Bold, Margin = new Thickness(2, 2, 0, 4) }; }

        string SelectedTab { get { var t = tabs.SelectedItem as TabItem; return t == null ? null : t.Header as string; } }
        void SelectTab(string name) { foreach (TabItem t in tabs.Items) if ((string)t.Header == name) tabs.SelectedItem = t; }

        Control BuildEditor()
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), Margin = new Thickness(0, 6, 0, 4) };
            edPath = new TextBlock { Text = "Select a value in the tree to edit it.", Margin = new Thickness(2, 2, 2, 6), TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumnSpan(edPath, 4); g.Children.Add(edPath);
            var lbl = new TextBlock { Text = "Value", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) };
            Grid.SetRow(lbl, 1); g.Children.Add(lbl);
            edValue = new TextBox { FontFamily = Ui.Mono, IsEnabled = false };
            edValue.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; ApplyEdit(); } };
            edBool = new ComboBox { FontFamily = Ui.Mono, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "true", "false" } };
            Grid.SetRow(edValue, 1); Grid.SetColumn(edValue, 1); g.Children.Add(edValue);
            Grid.SetRow(edBool, 1); Grid.SetColumn(edBool, 1); g.Children.Add(edBool);
            edApply = new Button { Content = "Apply", IsEnabled = false, Margin = new Thickness(6, 0, 0, 0) };
            edApply.Click += (s, e) => ApplyEdit();
            edUndo = new Button { Content = "Undo edit", IsEnabled = false, Margin = new Thickness(6, 0, 0, 0) };
            edUndo.Click += (s, e) => UndoEdit();
            Grid.SetRow(edApply, 1); Grid.SetColumn(edApply, 2); g.Children.Add(edApply);
            Grid.SetRow(edUndo, 1); Grid.SetColumn(edUndo, 3); g.Children.Add(edUndo);
            edInfo = Ui.Hint("");
            edInfo.Margin = new Thickness(2, 6, 2, 0);
            Grid.SetRow(edInfo, 2); Grid.SetColumnSpan(edInfo, 4); g.Children.Add(edInfo);
            return g;
        }

        /// <summary>A read-only results list with text columns; rows are GridRow (C0..C4, edited rows in bold orange).</summary>
        static DataGrid MakeList(string[] cols, int[] widths)
        {
            var dg = new DataGrid
            {
                IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, CanUserResizeColumns = true, CanUserSortColumns = true,
                GridLinesVisibility = DataGridGridLinesVisibility.None, HeadersVisibility = DataGridHeadersVisibility.Column,
                FontFamily = Ui.Mono, FontSize = 12, RowHeight = 24,
            };
            for (int i = 0; i < cols.Length; i++)
            {
                string prop = "C" + i;
                var col = new DataGridTemplateColumn
                {
                    Header = cols[i], SortMemberPath = prop,
                    Width = i == cols.Length - 1 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(widths[i]),
                    CellTemplate = new FuncDataTemplate<GridRow>((r, ns) =>
                    {
                        var tb = new TextBlock { Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                        tb.Bind(TextBlock.TextProperty, new Binding(prop));
                        tb.Bind(TextBlock.FontWeightProperty, new Binding("Weight"));
                        tb.Bind(TextBlock.ForegroundProperty, new Binding("Brush") { TargetNullValue = AvaloniaProperty.UnsetValue });
                        ToolTip.SetTip(tb, null);
                        return tb;
                    }),
                };
                dg.Columns.Add(col);
            }
            return dg;
        }

        void SetStatus(string s, bool error = false)
        {
            statusLbl.Text = s;
            if (error) statusLbl.Foreground = Ui.Error; else statusLbl.ClearValue(TextBlock.ForegroundProperty);
            ToolTip.SetTip(statusLbl, s);
        }

        void UpdateActions()
        {
            bool ed = save != null && save.Editable;
            miSave.IsEnabled = ed && save.Path != null && save.Kind != SaveKind.PlainJson && mods.Count > 0;
            int total = docs.Sum(d => d.Mods.Count), files = docs.Count(d => d.Mods.Count > 0);
            miSaveAll.IsEnabled = total > 0;
            miSaveAs.IsEnabled = ed;
            miExport.IsEnabled = save != null && save.Root != null;
            miRevert.IsEnabled = mods.Count > 0;
            changesLbl.Text = total == 0 ? "" : total + " unsaved edit" + (total == 1 ? "" : "s") + (files > 1 ? " in " + files + " files" : "");
            RenderFiles();
            RefreshStatsShown();
        }

        // ------------------------------------------------------------------ open files
        string DocLabel(Doc d)
        {
            string name = System.IO.Path.GetFileName(d.Save.Path ?? "(JSON import)");
            string where = string.IsNullOrEmpty(d.FolderLabel) || docs.Count(x => System.IO.Path.GetFileName(x.Save.Path ?? "") == System.IO.Path.GetFileName(d.Save.Path ?? "")) < 2 ? "" : "  (" + d.FolderLabel + ")";
            return (d.Mods.Count > 0 ? "* " : "  ") + name + " · " + d.Save.KindLabel + (d.Mods.Count > 0 ? " (" + d.Mods.Count + " edited)" : "") + where;
        }

        void RenderFiles()
        {
            if (fileList == null) return;
            suppressFileSelect = true;
            var labels = docs.Select(DocLabel).ToList();
            var cur = fileList.ItemsSource as List<string>;
            if (cur == null || !labels.SequenceEqual(cur)) fileList.ItemsSource = labels;
            int sel = doc == null ? -1 : docs.IndexOf(doc);
            if (fileList.SelectedIndex != sel) fileList.SelectedIndex = sel;
            suppressFileSelect = false;
            if (cmpWith != null)
            {
                var others = docs.Where(d => d != doc && d.Save.Root != null && save != null && SameFamily(d.Save, save)).Select(d => System.IO.Path.GetFileName(d.Save.Path)).ToList();
                var was = cmpWith.SelectedItem as string;
                var old = cmpWith.ItemsSource as List<string>;
                if (old == null || !old.SequenceEqual(others))
                {
                    cmpWith.ItemsSource = others;
                    if (was != null && others.Contains(was)) cmpWith.SelectedItem = was;
                    else if (others.Count > 0) cmpWith.SelectedIndex = 0;
                }
                cmpOpenBtn.IsEnabled = others.Count > 0;
            }
        }

        /// <summary>Story saves compare with story saves (and JSON exports); ASAV files only with the same ASAV kind.</summary>
        static bool SameFamily(SaveFile a, SaveFile b)
        {
            bool sa = a.Kind == SaveKind.Jsav || a.Kind == SaveKind.PlainJson, sb = b.Kind == SaveKind.Jsav || b.Kind == SaveKind.PlainJson;
            return sa && sb || a.Kind == b.Kind && a.AsavType == b.AsavType;
        }

        Doc MakeDoc(SaveFile s)
        {
            var d = new Doc { Save = s };
            var keep = Tuple.Create(save, counts, blockHashes);
            save = s; Scan();
            d.Counts = counts; d.BlockHashes = blockHashes;
            save = keep.Item1; counts = keep.Item2; blockHashes = keep.Item3;
            return d;
        }

        void SwitchDoc(Doc d)
        {
            if (doc != null) doc.CurrentBlock = currentBlock;
            doc = d;
            save = d.Save; mods = d.Mods; counts = d.Counts; blockHashes = d.BlockHashes;
            currentBlock = -1;
            diffs = null; cmpRes.ItemsSource = null; cmpInfo.Text = "";
            searchRes.ItemsSource = null; searchInfo.Text = "";
            tree.ItemsSource = null; tree.Items.Clear();
            stats = null; statsShown.Clear(); statsList.ItemsSource = null; statsInfo.Text = "";
            RenderBlocks(); RenderInfo(); RenderNames(); RenderQuick(); ShowEditor(null); UpdateActions();
            if (SelectedTab == "Stats") RenderStats();
            Title = AppTitle + " – " + System.IO.Path.GetFileName(save.Path ?? "JSON import") + (openFolder != null ? "  (" + docs.Count + " files from " + System.IO.Path.GetFileName(openFolder.TrimEnd('\\', '/')) + ")" : "");
            string kind = save.Kind == SaveKind.Jsav ? (save.RoundTrip ? "story save, rebuilds byte-for-byte" : "story save (rebuild differs, see Info)")
                        : save.Kind == SaveKind.PlainJson ? "JSON export (use Save As to write a save file)" : save.KindLabel + " (checksum warning, see Info)";
            SetStatus(System.IO.Path.GetFileName(save.Path ?? "JSON import") + " · " + (save.Original.Length / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB · " + kind);
            if (save.Blocks.Count > 0) SelectBlock(d.CurrentBlock >= 0 && d.CurrentBlock < save.Blocks.Count ? d.CurrentBlock : 0);
            else treeTitle.Text = "No data";
        }

        // ------------------------------------------------------------------ names
        void LoadUserNames()
        {
            try { if (File.Exists(NamesFile)) userNames.AddRange(File.ReadAllLines(NamesFile).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct()); }
            catch { }
        }
        void SaveUserNames()
        {
            try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(NamesFile)); File.WriteAllLines(NamesFile, userNames); }
            catch (Exception ex) { SetStatus("Could not save names: " + ex.Message, true); }
        }
        void RebuildNames()
        {
            names.Clear();
            foreach (var kv in Inferred) names[kv.Key] = kv.Value;
            foreach (var n in BuiltinNames.Concat(userNames)) names[Hash.Joaat(n)] = n;
        }

        string KeyLabel(string k)
        {
            if (Hash.IsHashKey(k)) { string n; return names.TryGetValue(Hash.KeyHash(k), out n) ? n : k.Substring(1); }
            return k.StartsWith("$") ? k.Substring(1) : k;
        }
        string ValueAnnotation(JNode n)
        {
            string name;
            if (n.T == NT.Str && n.Raw.Length == 12 && ValueRules.IsHashString(n.Raw))
                return names.TryGetValue(uint.Parse(n.Raw.Substring(3, 8), NumberStyles.HexNumber), out name) ? name : null;
            if (n.T == NT.Num && n.Raw.Length >= 6 && n.Raw.Length <= 10 && n.Raw.All(char.IsDigit))
            {
                ulong v = ulong.Parse(n.Raw);
                if (v <= uint.MaxValue && names.TryGetValue((uint)v, out name)) return name;
            }
            return null;
        }

        // ------------------------------------------------------------------ open / save
        async Task<IStorageFolder> StartFolder()
        {
            string dir = openFolder ?? (save != null && save.Path != null ? System.IO.Path.GetDirectoryName(save.Path) : null);
            if (dir == null || !Directory.Exists(dir)) return null;
            try { return await StorageProvider.TryGetFolderFromPathAsync(dir); } catch { return null; }
        }

        static readonly FilePickerFileType[] AnyFile = { new FilePickerFileType("All files") { Patterns = new[] { "*" } } };

        async Task OpenDialog()
        {
            var r = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open GTA6 save", AllowMultiple = false, FileTypeFilter = AnyFile, SuggestedStartLocation = await StartFolder() });
            string p = r != null && r.Count > 0 ? r[0].TryGetLocalPath() : null;
            if (p != null) await OpenFile(p);
        }

        async Task OpenFolderDialog()
        {
            var r = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open save folder", AllowMultiple = false, SuggestedStartLocation = await StartFolder() });
            string p = r != null && r.Count > 0 ? r[0].TryGetLocalPath() : null;
            if (p != null) await OpenFolder(p);
        }

        async Task OpenPath(string path)
        {
            if (Directory.Exists(path)) await OpenFolder(path);
            else await OpenFile(path);
        }

        async Task<bool> ConfirmDiscard()
        {
            int total = docs.Sum(d => d.Mods.Count);
            if (total == 0) return true;
            int files = docs.Count(d => d.Mods.Count > 0);
            var r = await Dialogs.Show(this, AppTitle, "You have " + total + " unsaved edit(s) in " + files + " file(s).\n\nSave them first?", "Save", "Don't save", "Cancel");
            if (r == null || r == "Cancel") return false;
            if (r == "Save") return await SaveAll();
            return true;
        }

        async Task OpenFolder(string dir)
        {
            if (!await ConfirmDiscard()) return;
            List<string> files, encrypted;
            try { files = SaveFile.FindSaveFiles(dir, out encrypted); }
            catch (Exception ex) { SetStatus("Could not read the folder: " + ex.Message, true); return; }
            if (files.Count == 0 && encrypted.Count > 0)
            {
                SetStatus("Only encrypted PS5 save images found in " + dir + ". Decrypt them on the PS5 first.", true);
                await Dialogs.Info(this, "Encrypted saves", "This folder holds " + encrypted.Count + " encrypted PS5 save image(s):\n\n  " +
                    string.Join("\n  ", encrypted.Select(System.IO.Path.GetFileName)) + "\n\n" + SaveFile.PfsMessage);
                return;
            }
            if (files.Count == 0)
            {
                SetStatus("No save files found in " + dir, true);
                await Dialogs.Info(this, "Open folder", "No GTA6 save files (JSAV or ASAV) were found in\n" + dir + "\n\nPick the folder that holds the decrypted saves (SARC0000, memory.dat, Player, ...).");
                return;
            }
            var loaded = new List<Doc>();
            var errors = new List<string>();
            Cursor = new Cursor(StandardCursorType.Wait);
            try
            {
                foreach (var f in files)
                {
                    try
                    {
                        var s = SaveFile.Load(f);
                        var d = MakeDoc(s);
                        d.FolderLabel = RelFolder(dir, f);
                        loaded.Add(d);
                    }
                    catch (Exception ex) { errors.Add(System.IO.Path.GetFileName(f) + ": " + ex.Message); }
                }
            }
            finally { Cursor = Cursor.Default; }
            if (loaded.Count == 0) { SetStatus("None of the files could be opened: " + string.Join("; ", errors), true); return; }
            docs.Clear(); doc = null;
            docs.AddRange(loaded);
            openFolder = dir;
            SwitchDoc(docs[0]);
            string msg = "Opened " + loaded.Count + " save file(s) from " + dir + ". Pick a file in the Files list to edit it."
                       + (encrypted.Count > 0 ? " Skipped " + encrypted.Count + " encrypted PS5 save image(s)." : "");
            if (errors.Count > 0)
            {
                msg += " " + errors.Count + " could not be opened.";
                await Dialogs.Info(this, "Open folder", "These files could not be opened:\n\n" + string.Join("\n", errors));
            }
            SetStatus(msg, errors.Count > 0);
        }

        static string RelFolder(string root, string file)
        {
            string dir = System.IO.Path.GetDirectoryName(file) ?? "";
            root = root.TrimEnd('\\', '/');
            if (dir.StartsWith(root, StringComparison.OrdinalIgnoreCase)) dir = dir.Substring(root.Length).TrimStart('\\', '/');
            return dir;
        }

        static StringComparison PathCmp { get { return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal; } }

        async Task OpenFile(string path)
        {
            string full;
            try { full = System.IO.Path.GetFullPath(path); } catch { full = path; }
            var existing = docs.FirstOrDefault(d => d.Save.Path != null && string.Equals(System.IO.Path.GetFullPath(d.Save.Path), full, PathCmp));
            if (existing != null) { SwitchDoc(existing); return; }
            SaveFile s;
            try { Cursor = new Cursor(StandardCursorType.Wait); s = SaveFile.Load(path); }
            catch (Exception ex) { SetStatus("Could not open " + System.IO.Path.GetFileName(path) + ": " + ex.Message, true); await Dialogs.Info(this, "Could not open file", ex.Message); return; }
            finally { Cursor = Cursor.Default; }
            if (s.Kind == SaveKind.PlainJson) s.Path = null;
            var nd = MakeDoc(s);
            nd.FolderLabel = System.IO.Path.GetDirectoryName(full);
            docs.Add(nd);
            SwitchDoc(nd);
        }

        void Scan()
        {
            counts = new Dictionary<uint, int>();
            blockHashes = new List<HashSet<uint>>();
            foreach (var b in save.Blocks)
            {
                var set = new HashSet<uint>();
                var stack = new Stack<JNode>();
                stack.Push(b.Inner);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    if (n.T == NT.Obj)
                    {
                        for (int j = 0; j < n.Items.Count; j++)
                        {
                            if (Hash.IsHashKey(n.Keys[j])) Bump(set, Hash.KeyHash(n.Keys[j]));
                            stack.Push(n.Items[j]);
                        }
                    }
                    else if (n.T == NT.Arr) foreach (var x in n.Items) stack.Push(x);
                    else if (n.T == NT.Str && n.Raw.Length == 12 && ValueRules.IsHashString(n.Raw)) Bump(set, uint.Parse(n.Raw.Substring(3, 8), NumberStyles.HexNumber));
                    else if (n.T == NT.Num && n.Raw.Length >= 6 && n.Raw.Length <= 10 && n.Raw.All(char.IsDigit))
                    {
                        ulong v = ulong.Parse(n.Raw);
                        if (v <= uint.MaxValue) Bump(set, (uint)v);
                    }
                }
                blockHashes.Add(set);
            }
        }
        void Bump(HashSet<uint> set, uint h) { set.Add(h); int c; counts.TryGetValue(h, out c); counts[h] = c + 1; }

        async Task<string> PickSavePath(string title, string suggested, string dir)
        {
            IStorageFolder start = null;
            if (dir != null && Directory.Exists(dir)) { try { start = await StorageProvider.TryGetFolderFromPathAsync(dir); } catch { } }
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = suggested, ShowOverwritePrompt = true, SuggestedStartLocation = start });
            return f == null ? null : f.TryGetLocalPath();
        }

        async Task SaveAs()
        {
            if (doc == null) return;
            string p = await PickSavePath("Save edited file as", save.Path != null ? System.IO.Path.GetFileName(save.Path) : "SARC0000", save.Path != null ? System.IO.Path.GetDirectoryName(save.Path) : null);
            if (p != null && await SaveDoc(doc, p))
                SetStatus("Saved " + System.IO.Path.GetFileName(p) + " (" + save.Original.Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes)");
        }

        async Task SaveCurrent()
        {
            if (doc == null) return;
            if (save.Path == null || save.Kind == SaveKind.PlainJson) { await SaveAs(); return; }
            int n = mods.Count;
            string bak = save.Path + ".bak";
            bool hadBak = File.Exists(bak);
            if (await SaveDoc(doc, save.Path))
                SetStatus("Saved " + System.IO.Path.GetFileName(save.Path) + " (" + n + " edit(s))" + (!hadBak && File.Exists(bak) ? ". Original kept as " + System.IO.Path.GetFileName(bak) : ""));
        }

        /// <summary>Writes every file with edits. Returns false if any save failed or was cancelled.</summary>
        async Task<bool> SaveAll()
        {
            var todo = docs.Where(d => d.Mods.Count > 0).ToList();
            if (todo.Count == 0) { SetStatus("Nothing to save."); return true; }
            var done = new List<string>(); bool ok = true;
            foreach (var d in todo)
            {
                if (d.Save.Path == null || d.Save.Kind == SaveKind.PlainJson)
                {
                    SwitchDoc(d);
                    string p = await PickSavePath("Save edited JSON import as", "SARC0000", null);
                    if (p == null) { ok = false; continue; }
                    if (await SaveDoc(d, p)) done.Add(System.IO.Path.GetFileName(p)); else ok = false;
                    continue;
                }
                int n = d.Mods.Count;
                if (await SaveDoc(d, d.Save.Path)) done.Add(System.IO.Path.GetFileName(d.Save.Path) + " (" + n + ")");
                else ok = false;
            }
            if (done.Count > 0) SetStatus("Saved " + string.Join(", ", done) + (ok ? "" : ". Some files were not saved."), !ok);
            return ok;
        }

        async Task<bool> ConfirmAsav()
        {
            if (asavWarned) return true;
            bool yes = await Dialogs.YesNo(this, "ASAV checksum",
                "Player and SettingsProfileSettings are ASAV files. Their header holds a 32-bit value at 0x160 that looks like a checksum, " +
                "but its algorithm is unknown, so the editor keeps it unchanged.\n\n" +
                "The game may reject or reset an edited ASAV file. A .bak copy of the original is made the first time you save.\n\nSave anyway?");
            if (!yes) return false;
            asavWarned = true;
            return true;
        }

        async Task<bool> SaveDoc(Doc d, string path)
        {
            var s = d.Save;
            if (s.IsAsav && !await ConfirmAsav()) return false;
            try
            {
                byte[] outb = s.Build();
                var check = SaveFile.Load(outb, path);           // the rebuilt file must parse again
                if (File.Exists(path))
                {
                    string backup = path + ".bak";
                    if (!File.Exists(backup)) File.Copy(path, backup);
                }
                // Write a temporary file first and swap it in, so a failed write never leaves a half-written save.
                string tmp = path + ".tmp";
                File.WriteAllBytes(tmp, outb);
                File.Move(tmp, path, true);
                s.Path = path;
                s.Original = outb;
                s.Entries = check.Entries;
                d.Mods.Clear();
                if (d == doc) { RefreshLabels(); RenderBlocks(); RenderQuick(); ShowEditor(tree.SelectedItem as TreeViewItem); }
                UpdateActions();
                return true;
            }
            catch (Exception ex)
            {
                string name = System.IO.Path.GetFileName(path);
                SetStatus("Save of " + name + " failed: " + ex.Message, true);
                await Dialogs.Info(this, "Save failed", name + ": " + ex.Message);
                return false;
            }
        }

        async Task ExportJson()
        {
            if (save == null || save.Root == null) return;
            string p = await PickSavePath("Export readable JSON", (save.Path != null ? System.IO.Path.GetFileName(save.Path) : "save") + ".json", save.Path != null ? System.IO.Path.GetDirectoryName(save.Path) : null);
            if (p == null) return;
            File.WriteAllText(p, save.ExportJson(), new UTF8Encoding(false));
            SetStatus("Exported " + p);
        }

        async Task RevertAll()
        {
            if (mods.Count == 0 || !await Dialogs.YesNo(this, AppTitle, "Revert all " + mods.Count + " edit(s)?")) return;
            if (mods.Values.Any(x => x.Added)) { ReloadDoc(); return; }
            foreach (var kv in mods) kv.Key.Raw = kv.Value.Raw;
            mods.Clear();
            RefreshLabels(); RenderBlocks(); RenderQuick(); UpdateActions();
        }

        /// <summary>Drops every edit of the current file by reading it again from its last saved bytes (needed once rows were added).</summary>
        void ReloadDoc()
        {
            var fresh = SaveFile.Load(save.Original, save.Path);
            var nd = MakeDoc(fresh);
            nd.FolderLabel = doc.FolderLabel; nd.CurrentBlock = currentBlock;
            int i = docs.IndexOf(doc);
            docs[i] = nd; doc = null;
            SwitchDoc(nd);
            SetStatus("All edits of " + System.IO.Path.GetFileName(save.Path ?? "file") + " reverted.");
        }

        // ------------------------------------------------------------------ blocks
        string BlockTitle(int i)
        {
            var b = save.Blocks[i];
            if (save.Kind == SaveKind.AsavJson) return save.AsavTitle ?? "Settings";
            if (save.Kind == SaveKind.AsavBinary) return (save.AsavTitle ?? "Player") + " (32-bit words)";
            string h = b.Hash.HasValue ? Hash.Hex8(b.Hash.Value) : "?";
            string d;
            if (b.Hash.HasValue && BlockDesc.TryGetValue(b.Hash.Value, out d)) h += "  " + d;
            return (b.Group == 0 ? "C" : "S") + b.GroupIndex.ToString().PadLeft(2) + "  " + h;
        }

        void RenderBlocks()
        {
            suppressBlockSelect = true;
            visibleBlocks.Clear();
            var lines = new List<string>();
            if (save != null)
            {
                string f = (blockFilter.Text ?? "").Trim().ToLowerInvariant();
                for (int i = 0; i < save.Blocks.Count; i++)
                {
                    var tags = blockHashes[i].Select(h => { string n; return names.TryGetValue(h, out n) ? n : null; }).Where(n => n != null).Distinct().Take(6).ToList();
                    int edited = mods.Values.Count(m => m.Block == i);
                    string line = BlockTitle(i) + (edited > 0 ? "  [" + edited + " edited]" : "") + (tags.Count > 0 ? "  · " + string.Join(", ", tags) : "");
                    if (f.Length > 0 && !(line.ToLowerInvariant().Contains(f) || (save.Blocks[i].Group == 0 ? "code" : "script").Contains(f))) continue;
                    visibleBlocks.Add(i);
                    lines.Add(line);
                }
            }
            blockList.ItemsSource = lines;
            int sel = visibleBlocks.IndexOf(currentBlock);
            blockList.SelectedIndex = sel;
            suppressBlockSelect = false;
        }

        void SelectBlock(int idx)
        {
            if (save == null || idx < 0 || idx >= save.Blocks.Count) return;
            currentBlock = idx;
            var b = save.Blocks[idx];
            int sel = visibleBlocks.IndexOf(idx);
            if (sel < 0) { blockFilter.Text = ""; RenderBlocks(); sel = visibleBlocks.IndexOf(idx); }
            suppressBlockSelect = true; blockList.SelectedIndex = sel; suppressBlockSelect = false;
            if (sel >= 0) blockList.ScrollIntoView(sel);
            treeTitle.Text = (save.IsAsav ? (save.AsavTitle ?? System.IO.Path.GetFileName(save.Path)) + (save.Kind == SaveKind.AsavBinary ? " (32-bit words, offsets in the file)" : "") + " · ASAV, checksum kept" : b.GroupName + " block #" + b.GroupIndex + "  " + (b.Hash.HasValue ? Hash.Hex8(b.Hash.Value) : ""))
                           + "  ·  " + Json.Stringify(b.Node).Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes";
            tree.Items.Clear();
            var root = MakeNode(b.Inner, b.Hash.HasValue ? KeyLabel("$" + Hash.Hex8(b.Hash.Value)) : "root", idx, new int[0], -1, null);
            tree.Items.Add(root);
            root.IsExpanded = true;
            ShowEditor(null);
        }

        // ------------------------------------------------------------------ tree
        static string Classify(JNode n)
        {
            if (!n.IsContainer) return "leaf";
            if (n.T == NT.Obj)
            {
                var k = n.Keys;
                if (k.Count == 1 && k[0] == "$data" && !n.Items[0].IsContainer) return "wrap";
                if ((k.Count == 3 || k.Count == 4) && k[0] == "$x" && k[1] == "$y" && k[2] == "$z" && (k.Count == 3 || k[3] == "$w") && n.Items.All(x => x.T == NT.Num)) return "vec";
                int ci = k.IndexOf("$content");
                if (ci >= 0 && n.Items[ci].T == NT.Str)
                {
                    int di = k.IndexOf("$data");
                    if (di < 0 || (n.Items[di].T == NT.Arr && n.Items[di].Items.All(x => !x.IsContainer))) return "tarr";
                }
                return "obj";
            }
            return "arr";
        }

        static string Ellipsis(string s, int max) { return s.Length <= max ? s : s.Substring(0, max) + "…"; }

        static int[] Append(int[] p, int i) { var r = new int[p.Length + 1]; p.CopyTo(r, 0); r[p.Length] = i; return r; }

        static bool IsPlaceholder(TreeViewItem tn) { return tn.Items.Count == 1 && tn.Items[0] is TreeViewItem && ((TreeViewItem)tn.Items[0]).Tag == null; }

        TreeViewItem NewItem(Ref r)
        {
            var tn = new TreeViewItem { Tag = r };
            tn.PropertyChanged += (s, e) => { if (e.Property == TreeViewItem.IsExpandedProperty && tn.IsExpanded) Populate(tn); };
            return tn;
        }

        TreeViewItem MakeNode(JNode n, string label, int block, int[] path, int step, TreeViewItem parent)
        {
            var r = new Ref { Kind = Classify(n), Node = n, Block = block, Path = path, Step = step, Label = label, Parent = parent };
            if (r.Kind == "tarr") r.DataIdx = n.Keys.IndexOf("$data");
            var tn = NewItem(r);
            UpdateText(tn);
            if (r.Kind != "leaf" && r.Kind != "wrap" && RefHasChildren(r)) tn.Items.Add(new TreeViewItem { Header = "…" });
            return tn;
        }

        static bool RefHasChildren(Ref r)
        {
            if (r.Kind == "chunk") return r.To > r.From;
            if (r.Kind == "tarr") return r.DataIdx >= 0 && r.Node.Items[r.DataIdx].Count > 0 || r.Node.Keys.Any(k => k != "$content" && k != "$data" && k != "$bits");
            return r.Node.Count > 0;
        }

        TreeViewItem MakeChunk(JNode arr, int from, int to, int block, int[] basePath, TreeViewItem parent)
        {
            var r = new Ref { Kind = "chunk", Node = arr, Block = block, Path = basePath, From = from, To = to, Label = "[" + from + "…" + (to - 1) + "]", Parent = parent };
            var tn = NewItem(r);
            UpdateText(tn);
            tn.Items.Add(new TreeViewItem { Header = "…" });
            return tn;
        }

        void Populate(TreeViewItem tn)
        {
            var r = tn.Tag as Ref;
            if (r == null || !IsPlaceholder(tn)) return;
            var kids = new List<TreeViewItem>();
            var n = r.Node;
            switch (r.Kind)
            {
                case "obj":
                case "vec":
                    for (int j = 0; j < n.Count; j++) kids.Add(MakeNode(n.Items[j], KeyLabel(n.Keys[j]), r.Block, Append(r.Path, j), j, tn));
                    break;
                case "arr":
                    AddElements(kids, tn, n, r.Block, r.Path, Chunk);
                    break;
                case "tarr":
                    for (int j = 0; j < n.Count; j++)
                        if (n.Keys[j] != "$content" && n.Keys[j] != "$data" && n.Keys[j] != "$bits") kids.Add(MakeNode(n.Items[j], KeyLabel(n.Keys[j]), r.Block, Append(r.Path, j), j, tn));
                    if (r.DataIdx >= 0) AddElements(kids, tn, n.Items[r.DataIdx], r.Block, Append(r.Path, r.DataIdx), GridChunk);
                    break;
                case "chunk":
                    for (int j = r.From; j < r.To; j++) kids.Add(MakeNode(n.Items[j], "[" + j + "]", r.Block, Append(r.Path, j), j, tn));
                    break;
            }
            tn.Items.Clear();
            foreach (var k in kids) tn.Items.Add(k);
        }

        void AddElements(List<TreeViewItem> kids, TreeViewItem tn, JNode arr, int block, int[] basePath, int chunk)
        {
            int c = arr.Count;
            if (c > chunk) for (int s = 0; s < c; s += chunk) kids.Add(MakeChunk(arr, s, Math.Min(c, s + chunk), block, basePath, tn));
            else for (int j = 0; j < c; j++) kids.Add(MakeNode(arr.Items[j], "[" + j + "]", block, Append(basePath, j), j, tn));
        }

        bool IsModified(Ref r)
        {
            if (r.Kind == "leaf" || r.Kind == "wrap") return mods.ContainsKey(r.EditNode);
            if (r.Kind == "vec") return r.Node.Items.Any(x => mods.ContainsKey(x));
            if (r.Kind == "tarr" && r.Node.Get("$bits") != null && r.DataIdx >= 0) return r.Node.Items[r.DataIdx].Items.Any(x => mods.ContainsKey(x));
            return false;
        }

        void UpdateText(TreeViewItem tn)
        {
            var r = (Ref)tn.Tag;
            var n = r.Node;
            string text;
            switch (r.Kind)
            {
                case "leaf":
                case "wrap":
                    {
                        var v = r.EditNode;
                        string a = ValueAnnotation(v);
                        text = r.Label + ": " + ValueRules.Display(v) + (a != null ? "   = " + a : "");
                        break;
                    }
                case "vec":
                    text = r.Label + ": (" + string.Join(", ", n.Items.Select(x => x.Raw)) + ")";
                    break;
                case "tarr":
                    {
                        string type = Json.DecodeString(n.Get("$content").Raw);
                        var bits = n.Get("$bits");
                        text = r.Label + ": " + type + "[" + (r.DataIdx >= 0 ? n.Items[r.DataIdx].Count : 0) + "]"
                             + (bits != null ? "  " + bits.Raw + " bits" + (Bits.IsBitset(n) ? ", on: " + Ellipsis(Bits.Format(Bits.SetBits(n)), 60) : "") : "");
                        break;
                    }
                case "obj": text = r.Label + "  {" + n.Count + "}"; break;
                case "arr": text = r.Label + "  [" + n.Count + "]"; break;
                default: text = r.Label; break;
            }
            bool m = IsModified(r);
            var tb = new TextBlock { Text = text };
            if (m) { tb.Foreground = Ui.Modified; tb.FontWeight = FontWeight.Bold; }
            else if (!(r.Kind == "leaf" || r.Kind == "wrap" || r.Kind == "vec")) tb.Foreground = Ui.Container;
            tn.Header = tb;
        }

        void RefreshLabels()
        {
            if (currentBlock < 0 || save == null) return;
            foreach (var tn in tree.Items.OfType<TreeViewItem>()) RefreshRec(tn);
            RenderBlocks();
            ShowEditor(tree.SelectedItem as TreeViewItem);
        }
        void RefreshRec(TreeViewItem tn)
        {
            var r = tn.Tag as Ref;
            if (r == null) return;
            if (r.Kind != "chunk" && r.Step >= 0)
            {
                var parent = r.Parent != null ? r.Parent.Tag as Ref : null;
                if (parent != null && parent.Node.T == NT.Obj && parent.Kind != "chunk") r.Label = KeyLabel(parent.Node.Keys[r.Step]);
            }
            UpdateText(tn);
            foreach (var c in tn.Items.OfType<TreeViewItem>()) RefreshRec(c);
        }

        // ------------------------------------------------------------------ editing
        TreeViewItem editing;
        bool editingBits;

        void ShowEditor(TreeViewItem tn)
        {
            editing = null; editingBits = false;
            var r = tn != null ? tn.Tag as Ref : null;
            var v = r != null ? r.EditNode : null;
            edValue.IsVisible = true; edBool.IsVisible = false;
            if (r != null && r.Kind == "tarr" && Bits.IsBitset(r.Node))
            {
                editing = tn; editingBits = true;
                edPath.Text = PathLabel(r.Block, r.Path);
                var set = Bits.SetBits(r.Node);
                edValue.Text = Bits.Format(set); edValue.IsEnabled = true; edValue.IsReadOnly = false;
                edApply.IsEnabled = true;
                var words = r.Node.Get("$data").Items;
                edUndo.IsEnabled = words.Any(w => mods.ContainsKey(w));
                edInfo.Text = "Bitset: " + Bits.Count(r.Node) + " bits, " + set.Count + " set. Enter the bit numbers that should be on, e.g. 0, 3, 10-12 (or none).";
                return;
            }
            if (r == null || v == null || v.T == NT.Null)
            {
                edPath.Text = r == null ? "Select a value in the tree to edit it." : PathLabel(r.Block, r.Path);
                edValue.Text = ""; edValue.IsEnabled = false; edApply.IsEnabled = false; edUndo.IsEnabled = false;
                edInfo.Text = r != null && r.Kind == "vec" ? "Expand to edit x / y / z." : "";
                return;
            }
            editing = tn;
            edPath.Text = PathLabel(r.Block, r.Path);
            bool ro = !save.Editable;
            if (v.T == NT.Bool) { edValue.IsVisible = false; edBool.IsVisible = true; edBool.SelectedItem = v.Raw; edBool.IsEnabled = !ro; }
            else { edValue.Text = ValueRules.Display(v); edValue.IsEnabled = true; edValue.IsReadOnly = ro; }
            edApply.IsEnabled = !ro;
            ModRec m;
            bool mod = mods.TryGetValue(v, out m);
            edUndo.IsEnabled = mod && !m.Added;
            string type = v.T == NT.Num ? (v.Raw.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0 ? "float" : "integer") : v.T == NT.Str ? (ValueRules.IsHashString(v.Raw) ? "hash (enter 0x… or a name)" : "text") : "true/false";
            string ann = ValueAnnotation(v);
            edInfo.Text = "Type: " + type + (ann != null ? "   Name: " + ann : "") + (mod ? (m.Added ? "   Added by a quick edit" : "   Original: " + ValueRules.Display(new JNode { T = v.T, Raw = m.Raw })) : "") + (ro ? "   (read-only file)" : "");
        }

        void ApplyBits()
        {
            var r = (Ref)editing.Tag;
            var data = r.Node.Get("$data");
            int di = r.Node.IndexOfKey("$data");
            uint[] want;
            try { want = Bits.Parse(edValue.Text ?? "", Bits.Count(r.Node), data.Count); }
            catch (FormatException ex) { SetStatus(ex.Message, true); return; }
            int changed = 0;
            for (int w = 0; w < data.Count; w++)
            {
                var node = data.Items[w];
                if (Bits.Word(node) == want[w]) continue;
                string input = node.T == NT.Str ? "0x" + want[w].ToString("x8") : want[w].ToString(CultureInfo.InvariantCulture);
                string warn;
                if (!Commit(node, r.Block, Append(Append(r.Path, di), w), input, out warn)) return;
                changed++;
            }
            UpdateText(editing);
            ShowEditor(editing);
            RenderBlocks();
            SetStatus(changed == 0 ? "No change." : "Bitset updated (" + changed + " word(s) changed).");
        }

        void ApplyEdit()
        {
            if (editing == null || !save.Editable) return;
            if (editingBits) { ApplyBits(); return; }
            var r = (Ref)editing.Tag;
            string input = edBool.IsVisible ? edBool.SelectedItem as string : edValue.Text;
            string warn;
            if (Commit(r.EditNode, r.Block, r.Kind == "wrap" ? Append(r.Path, 0) : r.Path, input ?? "", out warn))
            {
                UpdateText(editing);
                if (r.Parent != null && ((Ref)r.Parent.Tag).Kind == "vec") UpdateText(r.Parent);
                ShowEditor(editing);
                RenderBlocks();
                RenderQuick();
                SetStatus(warn != null ? "Edited. Warning: " + warn : "Edited " + edPath.Text, warn != null);
            }
        }

        bool Commit(JNode v, int block, int[] path, string input, out string warn)
        {
            warn = null;
            ModRec rec;
            bool had = mods.TryGetValue(v, out rec);
            string orig = had ? rec.Raw : v.Raw;
            string raw;
            try { raw = ValueRules.Normalize(v.T, orig, input, out warn); }
            catch (FormatException ex) { SetStatus(ex.Message, true); return false; }
            v.Raw = raw;
            if (raw == orig) mods.Remove(v);
            else if (!had) mods[v] = new ModRec { Raw = orig, Block = block, Path = path };
            UpdateActions();
            return true;
        }

        void UndoEdit()
        {
            if (editing == null) return;
            var r = (Ref)editing.Tag;
            if (editingBits)
            {
                foreach (var w in r.Node.Get("$data").Items) { ModRec mr; if (mods.TryGetValue(w, out mr)) { w.Raw = mr.Raw; mods.Remove(w); } }
                UpdateText(editing); ShowEditor(editing); RenderBlocks(); UpdateActions();
                return;
            }
            var v = r.EditNode;
            ModRec m;
            if (!mods.TryGetValue(v, out m)) return;
            if (m.Added) { SetStatus("This value was added by a quick edit. Use Edit › Revert all edits to remove it.", true); return; }
            v.Raw = m.Raw; mods.Remove(v);
            UpdateText(editing);
            if (r.Parent != null && ((Ref)r.Parent.Tag).Kind == "vec") UpdateText(r.Parent);
            ShowEditor(editing); RenderBlocks(); RenderQuick(); UpdateActions();
        }

        // ------------------------------------------------------------------ paths / jump
        string PathLabel(int block, int[] path) { return PathLabel(save, block, path); }

        string PathLabel(SaveFile save, int block, int[] path)
        {
            var b = save.Blocks[block];
            var parts = new List<string> { save.IsAsav ? (save.AsavTitle ?? System.IO.Path.GetFileName(save.Path)) : (b.Group == 0 ? "C" : "S") + b.GroupIndex + " " + (b.Hash.HasValue ? KeyLabel("$" + Hash.Hex8(b.Hash.Value)) : "") };
            var n = b.Inner;
            foreach (int i in path)
            {
                if (n == null) break;
                if (n.T == NT.Obj)
                {
                    if (!(n.Keys[i] == "$data" && (Classify(n) == "wrap" || Classify(n) == "tarr"))) parts.Add(KeyLabel(n.Keys[i]));
                    n = i < n.Count ? n.Items[i] : null;
                }
                else if (n.T == NT.Arr) { parts.Add("[" + i + "]"); n = i < n.Count ? n.Items[i] : null; }
            }
            return string.Join(" › ", parts);
        }

        void Reveal(int block, int[] path)
        {
            if (currentBlock != block) SelectBlock(block);
            if (tree.Items.Count == 0) return;
            var tn = (TreeViewItem)tree.Items[0];
            int i = 0;
            while (i < path.Length)
            {
                var r = (Ref)tn.Tag;
                if (r.Kind == "leaf" || r.Kind == "wrap") break;
                int step = path[i];
                if (r.Kind == "tarr" && step == r.DataIdx) { i++; if (i >= path.Length) break; step = path[i]; }
                Populate(tn); tn.IsExpanded = true;
                var next = FindChild(tn, step);
                if (next == null) break;
                tn = next; i++;
            }
            tree.SelectedItem = tn;
            var target = tn;
            Dispatcher.UIThread.Post(() => { target.BringIntoView(); target.Focus(); }, DispatcherPriority.Background);
        }

        TreeViewItem FindChild(TreeViewItem tn, int step)
        {
            foreach (var c in tn.Items.OfType<TreeViewItem>())
            {
                var r = c.Tag as Ref;
                if (r == null) continue;
                if (r.Kind == "chunk")
                {
                    if (step >= r.From && step < r.To) { Populate(c); c.IsExpanded = true; return FindChild(c, step); }
                }
                else if (r.Step == step) return c;
            }
            return null;
        }

        // ------------------------------------------------------------------ info / help
        void RenderInfo()
        {
            var sb = new StringBuilder();
            sb.AppendLine("File:       " + save.Path);
            sb.AppendLine("Size:       " + save.Original.Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes");
            switch (save.Kind)
            {
                case SaveKind.Jsav:
                    sb.AppendLine("Container:  JSAV version " + save.Version);
                    sb.AppendLine("Blocks:     " + save.Blocks.Count(b => b.Group == 0) + " code + " + save.Blocks.Count(b => b.Group == 1) + " script");
                    sb.AppendLine("Round trip: " + (save.RoundTrip ? "exact (an unedited rebuild is byte-identical)" : "NOT identical"));
                    break;
                case SaveKind.PlainJson: sb.AppendLine("Container:  plain JSON export (Save As writes a new JSAV file)"); break;
                default:
                    sb.AppendLine("Container:  ASAV (type " + save.AsavType + ")");
                    sb.AppendLine("Title:      " + save.AsavTitle);
                    sb.AppendLine("Name:       " + save.AsavName);
                    sb.AppendLine("Saved:      " + DateTimeOffset.FromUnixTimeSeconds(save.AsavTimestamp).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC");
                    sb.AppendLine("Value@0x160: " + Hash.Hex8(save.AsavCheck) + "  (probably a checksum, algorithm unknown)");
                    sb.AppendLine("Payload:    " + save.AsavPayload.Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes, " + (save.Kind == SaveKind.AsavJson ? "JSON" : "binary"));
                    break;
            }
            sb.AppendLine();
            sb.AppendLine("Warnings:");
            if (save.Warnings.Count == 0) sb.AppendLine("  none");
            foreach (var w in save.Warnings) sb.AppendLine("  - " + w);
            if (save.Kind == SaveKind.AsavBinary)
            {
                sb.AppendLine();
                sb.AppendLine("Payload (hex):");
                var p = save.AsavPayload;
                int last = p.Length; while (last > 0 && p[last - 1] == 0) last--;
                for (int o = 0; o < Math.Max(16, (last + 15) / 16 * 16) && o < p.Length; o += 16)
                {
                    sb.Append((0x170 + o).ToString("X6")).Append("  ");
                    for (int j = 0; j < 16; j++) sb.Append(o + j < p.Length ? p[o + j].ToString("X2") + " " : "   ");
                    sb.Append(" ");
                    for (int j = 0; j < 16 && o + j < p.Length; j++) sb.Append(p[o + j] >= 32 && p[o + j] < 127 ? (char)p[o + j] : '.');
                    sb.AppendLine();
                }
                if (last < p.Length) sb.AppendLine("(" + (p.Length - last) + " trailing zero bytes)");
            }
            sb.AppendLine();
            sb.AppendLine("JSAV layout: 16-byte header (\"JSAV\", version, code block count, script block count),");
            sb.AppendLine("20 bytes per block (block hash, 1, 0, absolute offset, size), zero padding to 16 bytes,");
            sb.AppendLine("then the JSON text, a terminating zero byte and padding to 4 bytes. Saving recalculates");
            sb.AppendLine("every offset and size. There is no checksum inside a decrypted JSAV save.");
            infoBox.Text = sb.ToString().Replace("\r\n", "\n");
        }

        Task ShowHelp()
        {
            return Dialogs.Info(this, "How to use",
                "1. Back up your save folder.\n" +
                "2. File › Open folder and pick the decrypted save folder (or drop it on the window). Every save inside opens at once and is listed under Files: SARC0000/SARC0001 (story slots), memory.dat, Player, SettingsProfileSettings.\n" +
                "3. Click a file under Files, pick a block, expand the tree and select a value. Edit it below the tree and press Enter or Apply. Each file keeps its own edits (marked with *).\n" +
                "4. File › Save this file or Save all edited files. The first save in place keeps the original as <name>.bak.\n" +
                "5. Put the files back on the PS5 with the same tool you used to decrypt them.\n\n" +
                "Field names are hashed. Use Compare (two saves before and after a change) or Search (a value you know) to find fields. " +
                "Names you add in the Names tab label matching fields.\n\n" +
                "Player and SettingsProfileSettings (ASAV files) can be edited too, but their header value at 0x160 (probably a checksum, algorithm unknown) is kept unchanged, so the game may reject an edited copy.");
        }
    }
}
