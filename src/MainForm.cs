// GTA6 Save Editor - Windows Forms UI.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Windows.Forms;

namespace Gta6SaveEditor
{
    sealed class ModRec { public string Raw; public int Block; public int[] Path; public bool Added; }   // Added: a value appended by a money edit (Raw is null)

    /// <summary>Records the changes a structured edit (money, ammo) makes in a file's edit list.</summary>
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
        public JNode EditNode { get { return Kind == "wrap" ? Node.Items[0] : (Kind == "leaf" ? Node : null); } }
    }

    public sealed class MainForm : Form
    {
        const int Chunk = 100, GridChunk = 128, MaxResults = 1000, MaxDiffs = 20000;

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
            "robberies", "robbery", "shop", "shotgun", "story", "tattoo", "tattoos", "trophy", "vehicle", "wasted" };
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
            { 0x22a87829, "Lucia & Jason relationship" }, { 0x0635cbd9, "Large stats arrays" },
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
        bool asavWarned;

        SaveFile save;
        readonly Dictionary<uint, string> names = new Dictionary<uint, string>();
        readonly List<string> userNames = new List<string>();
        Dictionary<JNode, ModRec> mods = new Dictionary<JNode, ModRec>();
        Dictionary<uint, int> counts = new Dictionary<uint, int>();
        List<HashSet<uint>> blockHashes = new List<HashSet<uint>>();
        readonly List<int> visibleBlocks = new List<int>();
        int currentBlock = -1;
        bool suppressBlockSelect;
        static readonly string NamesFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GTA6SaveEditor", "names.txt");

        // controls
        ToolStripStatusLabel statusLbl, changesLbl;
        ToolStripMenuItem miSave, miSaveAll, miSaveAs, miExport, miRevert;
        ListBox fileList; bool suppressFileSelect;
        TextBox blockFilter; ListBox blockList;
        Label treeTitle; TreeView tree;
        Label edPath, edInfo; TextBox edValue; ComboBox edBool; Button edApply, edUndo;
        TextBox searchBox; Label searchInfo; ListView searchRes;
        CheckBox cmpNumOnly; TextBox cmpFilter; Label cmpInfo; ListView cmpRes; ComboBox cmpWith; Button cmpOpenBtn;
        List<Diff> diffs; string cmpName;
        TextBox hashIn; Label hashOut; TextBox namesIn; ListView namesList;
        TextBox infoBox;
        TextBox statsFilter; Label statsInfo; ListView statsList; List<StatRow> stats; CheckBox searchAll;
        FlowLayoutPanel quickPanel;

        readonly Font mono = new Font("Consolas", 9.75f);
        readonly Color modColor = Color.FromArgb(200, 110, 0);

        public MainForm(string startFile)
        {
            Text = "GTA6 Save Editor";
            Width = 1400; Height = 860;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            AllowDrop = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildUi();
            LoadUserNames();
            RebuildNames();
            RenderNames();
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { var f = (string[])e.Data.GetData(DataFormats.FileDrop); if (f != null && f.Length > 0) OpenPath(f[0]); };
            FormClosing += (s, e) => { if (!ConfirmDiscard()) e.Cancel = true; };
            if (!string.IsNullOrEmpty(startFile)) Shown += (s, e) => OpenPath(startFile);
        }

        // ------------------------------------------------------------------ UI construction
        void BuildUi()
        {
            var menu = new MenuStrip();
            var mFile = new ToolStripMenuItem("&File");
            mFile.DropDownItems.Add(new ToolStripMenuItem("Open &folder…", null, (s, e) => OpenFolderDialog(), Keys.Control | Keys.Shift | Keys.O));
            mFile.DropDownItems.Add(new ToolStripMenuItem("&Open file…", null, (s, e) => OpenDialog(), Keys.Control | Keys.O));
            miSave = new ToolStripMenuItem("&Save this file", null, (s, e) => SaveCurrent(), Keys.Control | Keys.S);
            miSaveAll = new ToolStripMenuItem("Save &all edited files", null, (s, e) => SaveAll(), Keys.Control | Keys.Shift | Keys.S);
            miSaveAs = new ToolStripMenuItem("Save this file &as…", null, (s, e) => SaveAs());
            miExport = new ToolStripMenuItem("&Export readable JSON…", null, (s, e) => ExportJson());
            mFile.DropDownItems.AddRange(new ToolStripItem[] { new ToolStripSeparator(), miSave, miSaveAll, miSaveAs, new ToolStripSeparator(), miExport, new ToolStripSeparator(),
                new ToolStripMenuItem("E&xit", null, (s, e) => Close()) });
            var mEdit = new ToolStripMenuItem("&Edit");
            miRevert = new ToolStripMenuItem("&Revert all edits", null, (s, e) => RevertAll());
            mEdit.DropDownItems.Add(miRevert);
            mEdit.DropDownItems.Add(new ToolStripMenuItem("&Find…", null, (s, e) => { tabs.SelectedIndex = 0; searchBox.Focus(); }, Keys.Control | Keys.F));
            var mHelp = new ToolStripMenuItem("&Help");
            mHelp.DropDownItems.Add(new ToolStripMenuItem("&How to use", null, (s, e) => ShowHelp()));
            menu.Items.AddRange(new ToolStripItem[] { mFile, mEdit, mHelp });
            MainMenuStrip = menu;

            var status = new StatusStrip();
            statusLbl = new ToolStripStatusLabel("Open your save folder (File › Open folder, or drop the folder here). Every save inside opens at once.") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            changesLbl = new ToolStripStatusLabel("") { ForeColor = modColor, Font = new Font(Font, FontStyle.Bold) };
            status.Items.AddRange(new ToolStripItem[] { statusLbl, changesLbl });

            // left: blocks
            var left = new Panel { Dock = DockStyle.Fill };
            blockFilter = new TextBox { Dock = DockStyle.Top };
            SetCue(blockFilter, "Filter blocks");
            blockFilter.TextChanged += (s, e) => RenderBlocks();
            blockList = new ListBox { Dock = DockStyle.Fill, Font = mono, IntegralHeight = false, HorizontalScrollbar = true };
            blockList.SelectedIndexChanged += (s, e) =>
            {
                if (suppressBlockSelect || blockList.SelectedIndex < 0) return;
                SelectBlock(visibleBlocks[blockList.SelectedIndex]);
            };
            fileList = new ListBox { Dock = DockStyle.Top, Height = Scale(130), Font = mono, IntegralHeight = false, HorizontalScrollbar = true };
            fileList.SelectedIndexChanged += (s, e) =>
            {
                if (suppressFileSelect || fileList.SelectedIndex < 0 || fileList.SelectedIndex >= docs.Count) return;
                SwitchDoc(docs[fileList.SelectedIndex]);
            };
            var filesLbl = new Label { Text = "Files", Dock = DockStyle.Top, Height = Scale(20), Font = new Font(Font, FontStyle.Bold), Padding = new Padding(2, 3, 0, 0) };
            var blocksLbl = new Label { Text = "Blocks", Dock = DockStyle.Top, Height = Scale(22), Font = new Font(Font, FontStyle.Bold), Padding = new Padding(2, 5, 0, 0) };
            left.Controls.Add(blockList);
            left.Controls.Add(blockFilter);
            left.Controls.Add(blocksLbl);
            left.Controls.Add(fileList);
            left.Controls.Add(filesLbl);

            // center: tree + editor
            treeTitle = new Label { Dock = DockStyle.Top, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(4, 0, 0, 0), Font = new Font(Font, FontStyle.Bold), Text = "No file loaded" };
            tree = new TreeView { Dock = DockStyle.Fill, Font = mono, HideSelection = false, FullRowSelect = true };
            tree.BeforeExpand += (s, e) => Populate(e.Node);
            tree.AfterSelect += (s, e) => ShowEditor(e.Node);
            var editor = BuildEditor();
            var center = new Panel { Dock = DockStyle.Fill };
            center.Controls.Add(tree);
            center.Controls.Add(editor);
            center.Controls.Add(treeTitle);

            // right: tabs
            tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildSearchTab());
            tabs.TabPages.Add(BuildCompareTab());
            tabs.TabPages.Add(BuildQuickTab());
            tabs.TabPages.Add(BuildNamesTab());
            tabs.TabPages.Add(BuildInfoTab());
            tabs.TabPages.Add(BuildStatsTab());
            tabs.SelectedIndexChanged += (s, e) => { if (tabs.SelectedTab != null && tabs.SelectedTab.Text == "Stats") RenderStats(); };

            var splitRight = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel2 };
            splitRight.Panel1.Controls.Add(center);
            splitRight.Panel2.Controls.Add(tabs);
            var splitMain = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel1 };
            splitMain.Panel1.Controls.Add(left);
            splitMain.Panel2.Controls.Add(splitRight);

            Controls.Add(splitMain);
            Controls.Add(status);
            Controls.Add(menu);
            Load += (s, e) =>
            {
                splitMain.SplitterDistance = Scale(300);
                splitRight.SplitterDistance = Math.Max(Scale(300), splitRight.Width - Scale(470));
            };
            UpdateActions();
        }
        TabControl tabs;

        int Scale(int px) { return (int)(px * DeviceDpi / 96.0); }

        Control BuildEditor()
        {
            var p = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = Scale(96), ColumnCount = 4, RowCount = 3, Padding = new Padding(4) };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            edPath = new Label { AutoSize = true, Text = "Select a value in the tree to edit it.", Margin = new Padding(3, 4, 3, 4) };
            p.Controls.Add(edPath, 0, 0); p.SetColumnSpan(edPath, 4);
            p.Controls.Add(new Label { Text = "Value", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
            edValue = new TextBox { Dock = DockStyle.Fill, Font = mono, Enabled = false };
            edValue.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyEdit(); } };
            edBool = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Visible = false, Font = mono };
            edBool.Items.AddRange(new object[] { "true", "false" });
            var cell = new Panel { Dock = DockStyle.Fill, Height = edValue.Height };
            cell.Controls.Add(edValue); cell.Controls.Add(edBool);
            p.Controls.Add(cell, 1, 1);
            edApply = new Button { Text = "Apply", AutoSize = true, Enabled = false };
            edApply.Click += (s, e) => ApplyEdit();
            edUndo = new Button { Text = "Undo edit", AutoSize = true, Enabled = false };
            edUndo.Click += (s, e) => UndoEdit();
            p.Controls.Add(edApply, 2, 1); p.Controls.Add(edUndo, 3, 1);
            edInfo = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 4, 3, 4) };
            p.Controls.Add(edInfo, 0, 2); p.SetColumnSpan(edInfo, 4);
            return p;
        }

        TabPage BuildSearchTab()
        {
            var t = new TabPage("Search");
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Scale(86), ColumnCount = 2, Padding = new Padding(4) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchBox = new TextBox { Dock = DockStyle.Fill };
            SetCue(searchBox, "number, 0xHASH or name (e.g. 25000, 0x2fe5af54, lucia)");
            searchBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoSearch(); } };
            var b = new Button { Text = "Find", AutoSize = true };
            b.Click += (s, e) => DoSearch();
            top.Controls.Add(searchBox, 0, 0); top.Controls.Add(b, 1, 0);
            var hint = new Label { Text = "Finds every field holding a number (floats match to ±0.001). A name is hashed and matched against keys, hash values and integers.", AutoSize = true, MaximumSize = new Size(Scale(440), 0), ForeColor = SystemColors.GrayText };
            top.Controls.Add(hint, 0, 1); top.SetColumnSpan(hint, 2);
            searchAll = new CheckBox { Text = "search every open file", AutoSize = true, Checked = true };
            top.Controls.Add(searchAll, 0, 2); top.SetColumnSpan(searchAll, 2);
            top.Height = Scale(108);
            searchInfo = new Label { Dock = DockStyle.Top, Height = Scale(22), Padding = new Padding(4, 2, 0, 0) };
            searchRes = MakeList(new[] { "Location", "Value" }, new[] { 300, 140 });
            searchRes.DoubleClick += (s, e) => JumpFromList(searchRes);
            searchRes.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) JumpFromList(searchRes); };
            t.Controls.Add(searchRes); t.Controls.Add(searchInfo); t.Controls.Add(top);
            return t;
        }

        TabPage BuildCompareTab()
        {
            var t = new TabPage("Compare");
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Scale(110), ColumnCount = 2, Padding = new Padding(4) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var hint = new Label { Text = "Lists every value that differs from another save: pick an open file, or load one from disk. Tip: save in-game, change something (e.g. spend money), save to another slot, then compare.", AutoSize = true, MaximumSize = new Size(Scale(440), 0), ForeColor = SystemColors.GrayText };
            top.Controls.Add(hint, 0, 0); top.SetColumnSpan(hint, 2);
            top.Height = Scale(140);
            cmpOpenBtn = new Button { Text = "Compare with", AutoSize = true, Enabled = false };
            cmpOpenBtn.Click += (s, e) =>
            {
                var name = cmpWith.SelectedItem as string;
                var other = docs.FirstOrDefault(d => d != doc && System.IO.Path.GetFileName(d.Save.Path) == name);
                if (other != null) CompareWith(other.Save, name);
            };
            cmpWith = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Font = mono };
            top.Controls.Add(cmpOpenBtn, 0, 1); top.Controls.Add(cmpWith, 1, 1);
            var b = new Button { Text = "Other file…", AutoSize = true };
            b.Click += (s, e) => CompareDialog();
            cmpNumOnly = new CheckBox { Text = "numbers only", Checked = true, AutoSize = true, Anchor = AnchorStyles.Left };
            cmpNumOnly.CheckedChanged += (s, e) => RenderCompare();
            top.Controls.Add(b, 0, 2); top.Controls.Add(cmpNumOnly, 1, 2);
            cmpFilter = new TextBox { Dock = DockStyle.Fill };
            SetCue(cmpFilter, "filter results");
            cmpFilter.TextChanged += (s, e) => RenderCompare();
            top.Controls.Add(cmpFilter, 0, 3); top.SetColumnSpan(cmpFilter, 2);
            cmpInfo = new Label { Dock = DockStyle.Top, Height = Scale(36), Padding = new Padding(4, 2, 0, 0) };
            cmpRes = MakeList(new[] { "Location", "Open save", "Other save", "Change" }, new[] { 230, 90, 90, 70 });
            cmpRes.DoubleClick += (s, e) => JumpFromList(cmpRes);
            cmpRes.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) JumpFromList(cmpRes); };
            t.Controls.Add(cmpRes); t.Controls.Add(cmpInfo); t.Controls.Add(top);
            return t;
        }

        TabPage BuildQuickTab()
        {
            var t = new TabPage("Quick edit");
            quickPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(6) };
            t.Controls.Add(quickPanel);
            return t;
        }

        TabPage BuildNamesTab()
        {
            var t = new TabPage("Names");
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Scale(220), ColumnCount = 3, Padding = new Padding(4) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(new Label { Text = "Hash", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            hashIn = new TextBox { Dock = DockStyle.Fill };
            SetCue(hashIn, "type a name to see its hash");
            hashIn.TextChanged += (s, e) => UpdateHashOut();
            top.Controls.Add(hashIn, 1, 0);
            hashOut = new Label { AutoSize = true, Font = mono, Anchor = AnchorStyles.Left };
            top.Controls.Add(hashOut, 2, 0);
            var hint = new Label { Text = "Add field names, one per line. Any name whose hash appears in the save becomes that field's label. Names are stored in " + NamesFile, AutoSize = true, MaximumSize = new Size(Scale(440), 0), ForeColor = SystemColors.GrayText };
            top.Controls.Add(hint, 0, 1); top.SetColumnSpan(hint, 3);
            namesIn = new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, Font = mono };
            top.Controls.Add(namesIn, 0, 2); top.SetColumnSpan(namesIn, 3);
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var btns = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            var add = new Button { Text = "Add names", AutoSize = true };
            add.Click += (s, e) => AddNames();
            var clear = new Button { Text = "Remove my names", AutoSize = true };
            clear.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "Remove all names you added?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                userNames.Clear(); SaveUserNames(); RebuildNames(); RenderNames(); RefreshLabels();
            };
            btns.Controls.Add(add); btns.Controls.Add(clear);
            top.Controls.Add(btns, 0, 3); top.SetColumnSpan(btns, 3);
            namesList = MakeList(new[] { "Name", "Hash", "In save", "Source" }, new[] { 150, 90, 80, 80 });
            t.Controls.Add(namesList); t.Controls.Add(top);
            return t;
        }

        TabPage BuildStatsTab()
        {
            var t = new TabPage("Stats");
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Scale(96), ColumnCount = 1, Padding = new Padding(4) };
            var hint = new Label { Text = "The game's stat tables, decoded. Each stat is category.name.qualifier (hashes; known names are shown). Id is the stat's number (262 checking, 274 cash + checking, 275 savings, 265 cash) and Character whose stat it is (both = the two added together). Filter by #262 or lucia. Double-click to edit the value in the tree.", AutoSize = true, MaximumSize = new Size(Scale(440), 0), ForeColor = SystemColors.GrayText };
            statsFilter = new TextBox { Dock = DockStyle.Fill };
            SetCue(statsFilter, "filter: name, hash or value (e.g. buckme, pocket, 0x5b5eeffe)");
            statsFilter.TextChanged += (s, e) => RenderStats();
            top.Controls.Add(hint, 0, 0); top.Controls.Add(statsFilter, 0, 1);
            statsInfo = new Label { Dock = DockStyle.Top, Height = Scale(22), Padding = new Padding(4, 2, 0, 0) };
            statsList = MakeList(new[] { "Stat", "Type", "Value", "Id", "Character" }, new[] { 260, 70, 110, 50, 80 });
            statsList.DoubleClick += (s, e) => JumpFromList(statsList);
            statsList.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) JumpFromList(statsList); };
            t.Controls.Add(statsList); t.Controls.Add(statsInfo); t.Controls.Add(top);
            return t;
        }

        string HashName(uint h) { string n; return names.TryGetValue(h, out n) ? n : Hash.Hex8(h); }
        readonly List<StatRow> statsShown = new List<StatRow>();

        /// <summary>Updates the values and edit marks of the listed stats after an edit, without rebuilding the list.</summary>
        void RefreshStatsShown()
        {
            if (statsList == null || statsList.Items.Count != statsShown.Count) return;
            statsList.BeginUpdate();
            for (int i = 0; i < statsShown.Count; i++)
            {
                var it = statsList.Items[i]; var r = statsShown[i];
                string val = ValueRules.Display(r.Value);
                if (it.SubItems[2].Text != val) it.SubItems[2].Text = val;
                bool m = mods.ContainsKey(r.Value);
                it.ForeColor = m ? modColor : SystemColors.WindowText;
                it.Font = m ? new Font(mono, FontStyle.Bold) : mono;
            }
            statsList.EndUpdate();
        }

        void RenderStats()
        {
            if (statsList == null) return;
            if (stats == null) stats = save != null ? Stats.Find(save) : new List<StatRow>();
            string f = statsFilter.Text.Trim().ToLowerInvariant();
            var items = new List<ListViewItem>();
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
                if (items.Count >= 3000) continue;
                var it = new ListViewItem(new[] { name, r.Type.Replace("_array", ""), val, r.Id.ToString(), who }) { Tag = Tuple.Create(r.Block, r.Path) };
                if (mods.ContainsKey(r.Value)) { it.ForeColor = modColor; it.Font = new Font(mono, FontStyle.Bold); }
                items.Add(it);
                statsShown.Add(r);
            }
            statsList.BeginUpdate();
            statsList.Items.Clear();
            statsList.Items.AddRange(items.ToArray());
            statsList.EndUpdate();
            statsInfo.Text = stats.Count == 0 ? (save == null ? "" : "This file has no stat tables.")
                           : shown + " of " + stats.Count.ToString("N0") + " stats" + (shown > items.Count ? " (first " + items.Count + " listed, filter to narrow)" : "") + ".";
        }

        TabPage BuildInfoTab()
        {
            var t = new TabPage("Info");
            infoBox = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, Font = mono, WordWrap = false };
            t.Controls.Add(infoBox);
            return t;
        }

        ListView MakeList(string[] cols, int[] widths)
        {
            var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, Font = mono };
            for (int i = 0; i < cols.Length; i++) lv.Columns.Add(cols[i], Scale(widths[i]));
            return lv;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        static void SetCue(TextBox tb, string cue) { tb.HandleCreated += (s, e) => SendMessage(tb.Handle, 0x1501, (IntPtr)1, cue); }

        void SetStatus(string s, bool error = false) { statusLbl.Text = s; statusLbl.ForeColor = error ? Color.Firebrick : SystemColors.ControlText; }

        void UpdateActions()
        {
            bool ed = save != null && save.Editable;
            miSave.Enabled = ed && save.Path != null && save.Kind != SaveKind.PlainJson && mods.Count > 0;
            int total = docs.Sum(d => d.Mods.Count), files = docs.Count(d => d.Mods.Count > 0);
            miSaveAll.Enabled = total > 0;
            miSaveAs.Enabled = ed;
            miExport.Enabled = save != null && save.Root != null;
            miRevert.Enabled = mods.Count > 0;
            changesLbl.Text = total == 0 ? "" : total + " unsaved edit" + (total == 1 ? "" : "s") + (files > 1 ? " in " + files + " files" : "");
            RenderFiles();
            RefreshStatsShown();
        }

        // ------------------------------------------------------------------ open files
        string DocLabel(Doc d)
        {
            string name = System.IO.Path.GetFileName(d.Save.Path ?? "(JSON import)");
            return (d.Mods.Count > 0 ? "* " : "  ") + name + " · " + d.Save.KindLabel + (d.Mods.Count > 0 ? " (" + d.Mods.Count + " edited)" : "");
        }

        void RenderFiles()
        {
            if (fileList == null) return;
            suppressFileSelect = true;
            fileList.BeginUpdate();
            var labels = docs.Select(DocLabel).ToList();
            if (fileList.Items.Count != labels.Count || !labels.SequenceEqual(fileList.Items.Cast<string>()))
            {
                fileList.Items.Clear();
                foreach (var l in labels) fileList.Items.Add(l);
            }
            int sel = doc == null ? -1 : docs.IndexOf(doc);
            if (fileList.SelectedIndex != sel) fileList.SelectedIndex = sel;
            fileList.EndUpdate();
            suppressFileSelect = false;
            if (cmpWith != null)
            {
                var others = docs.Where(d => d != doc && d.Save.Root != null && save != null && SameFamily(d.Save, save)).ToList();
                var cur = cmpWith.SelectedItem as string;
                cmpWith.BeginUpdate();
                cmpWith.Items.Clear();
                foreach (var d in others) cmpWith.Items.Add(System.IO.Path.GetFileName(d.Save.Path));
                if (cur != null && cmpWith.Items.Contains(cur)) cmpWith.SelectedItem = cur;
                else if (cmpWith.Items.Count > 0) cmpWith.SelectedIndex = 0;
                cmpWith.EndUpdate();
                cmpOpenBtn.Enabled = cmpWith.Items.Count > 0;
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
            diffs = null; cmpRes.Items.Clear(); cmpInfo.Text = "";
            searchRes.Items.Clear(); searchInfo.Text = "";
            tree.Nodes.Clear();
            stats = null; if (statsList != null) { statsList.Items.Clear(); statsInfo.Text = ""; }
            RenderBlocks(); RenderInfo(); RenderNames(); RenderQuick(); ShowEditor(null); UpdateActions();
            if (tabs.SelectedTab != null && tabs.SelectedTab.Text == "Stats") RenderStats();
            Text = "GTA6 Save Editor – " + System.IO.Path.GetFileName(save.Path ?? "JSON import") + (openFolder != null ? "  (" + docs.Count + " files from " + System.IO.Path.GetFileName(openFolder.TrimEnd('\\', '/')) + ")" : "");
            string kind = save.Kind == SaveKind.Jsav ? (save.RoundTrip ? "story save, rebuilds byte-for-byte" : "story save (rebuild differs, see Info)")
                        : save.Kind == SaveKind.PlainJson ? "JSON export (use Save As to write a save file)" : save.KindLabel + " (checksum warning, see Info)";
            SetStatus(System.IO.Path.GetFileName(save.Path ?? "JSON import") + " · " + (save.Original.Length / 1024.0).ToString("0.#") + " KB · " + kind);
            if (save.Blocks.Count > 0) SelectBlock(d.CurrentBlock >= 0 && d.CurrentBlock < save.Blocks.Count ? d.CurrentBlock : 0);
            else { treeTitle.Text = "No data"; }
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
        void RenderNames()
        {
            namesList.BeginUpdate();
            namesList.Items.Clear();
            Action<string, uint, string> add = (n, h, src) =>
            {
                int c; counts.TryGetValue(h, out c);
                namesList.Items.Add(new ListViewItem(new[] { n, Hash.Hex8(h), save == null ? "" : (c > 0 ? c + "×" : "no"), src }));
            };
            foreach (var n in BuiltinNames) add(n, Hash.Joaat(n), "built-in");
            foreach (var kv in Inferred) add(kv.Value, kv.Key, "inferred");
            foreach (var n in userNames) add(n, Hash.Joaat(n), "yours");
            namesList.EndUpdate();
        }
        void AddNames()
        {
            var lines = namesIn.Lines.Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            int added = 0, found = 0;
            foreach (var n in lines)
            {
                if (userNames.Contains(n) || BuiltinNames.Contains(n)) continue;
                userNames.Add(n); added++;
                if (counts.ContainsKey(Hash.Joaat(n))) found++;
            }
            SaveUserNames(); RebuildNames(); RenderNames(); RefreshLabels();
            if (tabs.SelectedTab != null && tabs.SelectedTab.Text == "Stats") RenderStats();
            namesIn.Clear();
            SetStatus(added + " name(s) added, " + found + " of them found in this save.");
        }
        void UpdateHashOut()
        {
            string v = hashIn.Text;
            if (v.Length == 0) { hashOut.Text = ""; return; }
            uint h = Hash.Joaat(v);
            int c; counts.TryGetValue(h, out c);
            hashOut.Text = Hash.Hex8(h) + (save != null ? (c > 0 ? "  " + c + "× in save" : "  not in save") : "");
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
        void OpenDialog()
        {
            using (var d = new OpenFileDialog { Title = "Open GTA6 save", Filter = "GTA6 saves|SARC*;memory.dat;*.json;Player;SettingsProfileSettings|All files|*.*" })
            {
                if (save != null && save.Path != null) d.InitialDirectory = System.IO.Path.GetDirectoryName(save.Path);
                if (d.ShowDialog(this) == DialogResult.OK) OpenFile(d.FileName);
            }
        }

        void OpenFolderDialog()
        {
            string start = openFolder ?? (save != null && save.Path != null ? System.IO.Path.GetDirectoryName(save.Path) : null);
            string picked = FolderPicker.Pick(this, "Open save folder", start);
            if (picked != null) OpenFolder(picked);
        }

        void OpenPath(string path)
        {
            if (Directory.Exists(path)) OpenFolder(path);
            else OpenFile(path);
        }

        bool ConfirmDiscard()
        {
            int total = docs.Sum(d => d.Mods.Count);
            if (total == 0) return true;
            int files = docs.Count(d => d.Mods.Count > 0);
            var r = MessageBox.Show(this, "You have " + total + " unsaved edit(s) in " + files + " file(s).\n\nSave them first?", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return SaveAll();
            return true;
        }

        void OpenFolder(string dir)
        {
            if (!ConfirmDiscard()) return;
            List<string> files, encrypted;
            try { files = SaveFile.FindSaveFiles(dir, out encrypted); }
            catch (Exception ex) { SetStatus("Could not read the folder: " + ex.Message, true); return; }
            if (files.Count == 0 && encrypted.Count > 0)
            {
                SetStatus("Only encrypted PS5 save images found in " + dir + ". Decrypt them on the PS5 first.", true);
                MessageBox.Show(this, "This folder holds " + encrypted.Count + " encrypted PS5 save image(s):\n\n  " +
                    string.Join("\n  ", encrypted.Select(System.IO.Path.GetFileName)) + "\n\n" + SaveFile.PfsMessage, "Encrypted saves", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (files.Count == 0)
            {
                SetStatus("No save files found in " + dir, true);
                MessageBox.Show(this, "No GTA6 save files (JSAV or ASAV) were found in\n" + dir + "\n\nPick the folder that holds the decrypted saves (SARC0000, memory.dat, Player, ...).", "Open folder", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var loaded = new List<Doc>();
            var errors = new List<string>();
            try
            {
                Cursor = Cursors.WaitCursor;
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
            finally { Cursor = Cursors.Default; }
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
                MessageBox.Show(this, "These files could not be opened:\n\n" + string.Join("\n", errors), "Open folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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

        void OpenFile(string path)
        {
            string full;
            try { full = System.IO.Path.GetFullPath(path); } catch { full = path; }
            var existing = docs.FirstOrDefault(d => d.Save.Path != null && string.Equals(System.IO.Path.GetFullPath(d.Save.Path), full, StringComparison.OrdinalIgnoreCase));
            if (existing != null) { SwitchDoc(existing); return; }
            SaveFile s;
            try { Cursor = Cursors.WaitCursor; s = SaveFile.Load(path); }
            catch (Exception ex) { SetStatus("Could not open " + System.IO.Path.GetFileName(path) + ": " + ex.Message, true); MessageBox.Show(this, ex.Message, "Could not open file", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            finally { Cursor = Cursors.Default; }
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

        void SaveAs()
        {
            if (doc == null) return;
            using (var d = new SaveFileDialog { Title = "Save edited file as", FileName = save.Path != null ? System.IO.Path.GetFileName(save.Path) : "SARC0000", Filter = "All files|*.*" })
            {
                if (save.Path != null) d.InitialDirectory = System.IO.Path.GetDirectoryName(save.Path);
                if (d.ShowDialog(this) == DialogResult.OK && SaveDoc(doc, d.FileName))
                    SetStatus("Saved " + System.IO.Path.GetFileName(d.FileName) + " (" + save.Original.Length.ToString("N0") + " bytes)");
            }
        }

        void SaveCurrent()
        {
            if (doc == null) return;
            if (save.Path == null || save.Kind == SaveKind.PlainJson) { SaveAs(); return; }
            int n = mods.Count;
            string bak = save.Path + ".bak";
            bool hadBak = File.Exists(bak);
            if (SaveDoc(doc, save.Path))
                SetStatus("Saved " + System.IO.Path.GetFileName(save.Path) + " (" + n + " edit(s))" + (!hadBak && File.Exists(bak) ? ". Original kept as " + System.IO.Path.GetFileName(bak) : ""));
        }

        /// <summary>Writes every file with edits. Returns false if any save failed or was cancelled.</summary>
        bool SaveAll()
        {
            var todo = docs.Where(d => d.Mods.Count > 0).ToList();
            if (todo.Count == 0) { SetStatus("Nothing to save."); return true; }
            var done = new List<string>(); bool ok = true;
            foreach (var d in todo)
            {
                if (d.Save.Path == null || d.Save.Kind == SaveKind.PlainJson)
                {
                    SwitchDoc(d);
                    using (var dlg = new SaveFileDialog { Title = "Save edited JSON import as", FileName = "SARC0000", Filter = "All files|*.*" })
                    {
                        if (dlg.ShowDialog(this) != DialogResult.OK) { ok = false; continue; }
                        if (SaveDoc(d, dlg.FileName)) done.Add(System.IO.Path.GetFileName(dlg.FileName)); else ok = false;
                    }
                    continue;
                }
                int n = d.Mods.Count;
                if (SaveDoc(d, d.Save.Path)) done.Add(System.IO.Path.GetFileName(d.Save.Path) + " (" + n + ")");
                else ok = false;
            }
            if (done.Count > 0) SetStatus("Saved " + string.Join(", ", done) + (ok ? "" : ". Some files were not saved."), !ok);
            return ok;
        }

        bool ConfirmAsav()
        {
            if (asavWarned) return true;
            var r = MessageBox.Show(this,
                "Player and SettingsProfileSettings are ASAV files. Their header holds a 32-bit value at 0x160 that looks like a checksum, " +
                "but its algorithm is unknown, so the editor keeps it unchanged.\n\n" +
                "The game may reject or reset an edited ASAV file. A .bak copy of the original is made the first time you save.\n\nSave anyway?",
                "ASAV checksum", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r != DialogResult.Yes) return false;
            asavWarned = true;
            return true;
        }

        bool SaveDoc(Doc d, string path)
        {
            var s = d.Save;
            if (s.IsAsav && !ConfirmAsav()) return false;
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
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                s.Path = path;
                s.Original = outb;
                s.Entries = check.Entries;
                d.Mods.Clear();
                if (d == doc) { RefreshLabels(); RenderBlocks(); RenderQuick(); ShowEditor(tree.SelectedNode); }
                UpdateActions();
                return true;
            }
            catch (Exception ex)
            {
                string name = System.IO.Path.GetFileName(path);
                SetStatus("Save of " + name + " failed: " + ex.Message, true);
                MessageBox.Show(this, name + ": " + ex.Message, "Save failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        void ExportJson()
        {
            using (var d = new SaveFileDialog { Title = "Export readable JSON", FileName = (save.Path != null ? System.IO.Path.GetFileName(save.Path) : "save") + ".json", Filter = "JSON|*.json" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                File.WriteAllText(d.FileName, save.ExportJson(), new UTF8Encoding(false));
                SetStatus("Exported " + d.FileName);
            }
        }

        void RevertAll()
        {
            if (mods.Count == 0 || MessageBox.Show(this, "Revert all " + mods.Count + " edit(s)?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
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
            blockList.BeginUpdate();
            blockList.Items.Clear();
            visibleBlocks.Clear();
            if (save != null)
            {
                string f = blockFilter.Text.Trim().ToLowerInvariant();
                for (int i = 0; i < save.Blocks.Count; i++)
                {
                    var tags = blockHashes[i].Select(h => { string n; return names.TryGetValue(h, out n) ? n : null; }).Where(n => n != null).Distinct().Take(6).ToList();
                    int edited = mods.Values.Count(m => m.Block == i);
                    string line = BlockTitle(i) + (edited > 0 ? "  [" + edited + " edited]" : "") + (tags.Count > 0 ? "  · " + string.Join(", ", tags) : "");
                    if (f.Length > 0 && !(line.ToLowerInvariant().Contains(f) || (save.Blocks[i].Group == 0 ? "code" : "script").Contains(f))) continue;
                    visibleBlocks.Add(i);
                    blockList.Items.Add(line);
                }
                int sel = visibleBlocks.IndexOf(currentBlock);
                if (sel >= 0) blockList.SelectedIndex = sel;
            }
            blockList.EndUpdate();
            suppressBlockSelect = false;
        }

        void SelectBlock(int idx)
        {
            if (save == null || idx < 0 || idx >= save.Blocks.Count) return;
            currentBlock = idx;
            var b = save.Blocks[idx];
            int sel = visibleBlocks.IndexOf(idx);
            if (sel < 0) { blockFilter.Text = ""; sel = visibleBlocks.IndexOf(idx); }
            suppressBlockSelect = true; blockList.SelectedIndex = sel; suppressBlockSelect = false;
            treeTitle.Text = (save.IsAsav ? (save.AsavTitle ?? System.IO.Path.GetFileName(save.Path)) + (save.Kind == SaveKind.AsavBinary ? " (32-bit words, offsets in the file)" : "") + " · ASAV, checksum kept" :b.GroupName + " block #" + b.GroupIndex + "  " + (b.Hash.HasValue ? Hash.Hex8(b.Hash.Value) : ""))
                           + "  ·  " + Json.Stringify(b.Node).Length.ToString("N0") + " bytes";
            tree.BeginUpdate();
            tree.Nodes.Clear();
            var root = MakeNode(b.Inner, b.Hash.HasValue ? KeyLabel("$" + Hash.Hex8(b.Hash.Value)) : "root", idx, new int[0], -1);
            tree.Nodes.Add(root);
            root.Expand();
            tree.EndUpdate();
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

        TreeNode MakeNode(JNode n, string label, int block, int[] path, int step)
        {
            var r = new Ref { Kind = Classify(n), Node = n, Block = block, Path = path, Step = step, Label = label };
            if (r.Kind == "tarr") r.DataIdx = n.Keys.IndexOf("$data");
            var tn = new TreeNode { Tag = r };
            UpdateText(tn);
            if (r.Kind != "leaf" && r.Kind != "wrap" && RefHasChildren(r)) tn.Nodes.Add(new TreeNode("…"));
            return tn;
        }

        static bool RefHasChildren(Ref r)
        {
            if (r.Kind == "chunk") return r.To > r.From;
            if (r.Kind == "tarr") return r.DataIdx >= 0 && r.Node.Items[r.DataIdx].Count > 0 || r.Node.Keys.Any(k => k != "$content" && k != "$data" && k != "$bits");
            return r.Node.Count > 0;
        }

        TreeNode MakeChunk(JNode arr, int from, int to, int block, int[] basePath)
        {
            var r = new Ref { Kind = "chunk", Node = arr, Block = block, Path = basePath, From = from, To = to, Label = "[" + from + "…" + (to - 1) + "]" };
            var tn = new TreeNode(r.Label) { Tag = r };
            tn.Nodes.Add(new TreeNode("…"));
            return tn;
        }

        void Populate(TreeNode tn)
        {
            var r = tn.Tag as Ref;
            if (r == null || tn.Nodes.Count != 1 || tn.Nodes[0].Tag != null) return;
            tree.BeginUpdate();
            tn.Nodes.Clear();
            var n = r.Node;
            switch (r.Kind)
            {
                case "obj":
                case "vec":
                    for (int j = 0; j < n.Count; j++) tn.Nodes.Add(MakeNode(n.Items[j], KeyLabel(n.Keys[j]), r.Block, Append(r.Path, j), j));
                    break;
                case "arr":
                    AddElements(tn, n, r.Block, r.Path, Chunk);
                    break;
                case "tarr":
                    for (int j = 0; j < n.Count; j++)
                        if (n.Keys[j] != "$content" && n.Keys[j] != "$data" && n.Keys[j] != "$bits") tn.Nodes.Add(MakeNode(n.Items[j], KeyLabel(n.Keys[j]), r.Block, Append(r.Path, j), j));
                    if (r.DataIdx >= 0) AddElements(tn, n.Items[r.DataIdx], r.Block, Append(r.Path, r.DataIdx), GridChunk);
                    break;
                case "chunk":
                    for (int j = r.From; j < r.To; j++) tn.Nodes.Add(MakeNode(n.Items[j], "[" + j + "]", r.Block, Append(r.Path, j), j));
                    break;
            }
            tree.EndUpdate();
        }

        void AddElements(TreeNode tn, JNode arr, int block, int[] basePath, int chunk)
        {
            int c = arr.Count;
            if (c > chunk) for (int s = 0; s < c; s += chunk) tn.Nodes.Add(MakeChunk(arr, s, Math.Min(c, s + chunk), block, basePath));
            else for (int j = 0; j < c; j++) tn.Nodes.Add(MakeNode(arr.Items[j], "[" + j + "]", block, Append(basePath, j), j));
        }

        bool IsModified(Ref r)
        {
            if (r.Kind == "leaf" || r.Kind == "wrap") return mods.ContainsKey(r.EditNode);
            if (r.Kind == "vec") return r.Node.Items.Any(x => mods.ContainsKey(x));
            if (r.Kind == "tarr" && r.Node.Get("$bits") != null && r.DataIdx >= 0) return r.Node.Items[r.DataIdx].Items.Any(x => mods.ContainsKey(x));
            return false;
        }

        void UpdateText(TreeNode tn)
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
            tn.Text = text;
            bool m = IsModified(r);
            tn.ForeColor = m ? modColor : (r.Kind == "leaf" || r.Kind == "wrap" || r.Kind == "vec" ? SystemColors.WindowText : Color.FromArgb(30, 90, 170));
            tn.NodeFont = m ? new Font(mono, FontStyle.Bold) : null;
        }

        void RefreshLabels()
        {
            if (currentBlock < 0 || save == null) return;
            tree.BeginUpdate();
            foreach (TreeNode tn in tree.Nodes) RefreshRec(tn);
            tree.EndUpdate();
            RenderBlocks();
            ShowEditor(tree.SelectedNode);
        }
        void RefreshRec(TreeNode tn)
        {
            var r = tn.Tag as Ref;
            if (r == null) return;
            if (r.Kind != "chunk" && r.Step >= 0)
            {
                var parent = tn.Parent != null ? tn.Parent.Tag as Ref : null;
                if (parent != null && parent.Node.T == NT.Obj && parent.Kind != "chunk") r.Label = KeyLabel(parent.Node.Keys[r.Step]);
            }
            UpdateText(tn);
            foreach (TreeNode c in tn.Nodes) RefreshRec(c);
        }

        // ------------------------------------------------------------------ editing
        TreeNode editing;

        void ShowEditor(TreeNode tn)
        {
            editing = null; editingBits = false;
            var r = tn != null ? tn.Tag as Ref : null;
            var v = r != null ? r.EditNode : null;
            edValue.Visible = true; edBool.Visible = false;
            if (r != null && r.Kind == "tarr" && Bits.IsBitset(r.Node))
            {
                editing = tn; editingBits = true;
                edPath.Text = PathLabel(r.Block, r.Path);
                var set = Bits.SetBits(r.Node);
                edValue.Text = Bits.Format(set); edValue.Enabled = true; edValue.ReadOnly = false;
                edApply.Enabled = true;
                var words = r.Node.Get("$data").Items;
                edUndo.Enabled = words.Any(w => mods.ContainsKey(w));
                edInfo.Text = "Bitset: " + Bits.Count(r.Node) + " bits, " + set.Count + " set. Enter the bit numbers that should be on, e.g. 0, 3, 10-12 (or none).";
                return;
            }
            if (r == null || v == null || v.T == NT.Null)
            {
                edPath.Text = r == null ? "Select a value in the tree to edit it." : PathLabel(r.Block, r.Path);
                edValue.Text = ""; edValue.Enabled = false; edApply.Enabled = false; edUndo.Enabled = false;
                edInfo.Text = r != null && r.Kind == "vec" ? "Expand to edit x / y / z." : "";
                return;
            }
            editing = tn;
            edPath.Text = PathLabel(r.Block, r.Path);
            bool ro = !save.Editable;
            if (v.T == NT.Bool) { edValue.Visible = false; edBool.Visible = true; edBool.SelectedItem = v.Raw; edBool.Enabled = !ro; }
            else { edValue.Text = ValueRules.Display(v); edValue.Enabled = true; edValue.ReadOnly = ro; }
            edApply.Enabled = !ro;
            ModRec m;
            bool mod = mods.TryGetValue(v, out m);
            edUndo.Enabled = mod && !m.Added;
            string type = v.T == NT.Num ? (v.Raw.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0 ? "float" : "integer") : v.T == NT.Str ? (ValueRules.IsHashString(v.Raw) ? "hash (enter 0x… or a name)" : "text") : "true/false";
            string ann = ValueAnnotation(v);
            edInfo.Text = "Type: " + type + (ann != null ? "   Name: " + ann : "") + (mod ? (m.Added ? "   Added by a money edit" : "   Original: " + ValueRules.Display(new JNode { T = v.T, Raw = m.Raw })) : "") + (ro ? "   (read-only file)" : "");
        }

        bool editingBits;

        void ApplyBits()
        {
            var r = (Ref)editing.Tag;
            var data = r.Node.Get("$data");
            int di = r.Node.IndexOfKey("$data");
            uint[] want;
            try { want = Bits.Parse(edValue.Text, Bits.Count(r.Node), data.Count); }
            catch (FormatException ex) { SetStatus(ex.Message, true); System.Media.SystemSounds.Beep.Play(); return; }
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
            string input = edBool.Visible ? (string)edBool.SelectedItem : edValue.Text;
            string warn;
            if (Commit(r.EditNode, r.Block, r.Kind == "wrap" ? Append(r.Path, 0) : r.Path, input, out warn))
            {
                UpdateText(editing);
                if (editing.Parent != null && ((Ref)editing.Parent.Tag).Kind == "vec") UpdateText(editing.Parent);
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
            catch (FormatException ex) { SetStatus(ex.Message, true); System.Media.SystemSounds.Beep.Play(); return false; }
            v.Raw = raw;
            if (raw == orig) mods.Remove(v);
            else if (!had) mods[v] = new ModRec { Raw = orig, Block = block, Path = path };
            UpdateActions();
            return true;
        }

        void UndoEdit()
        {
            if (editing == null) return;
            if (editingBits)
            {
                foreach (var w in ((Ref)editing.Tag).Node.Get("$data").Items) { ModRec mr; if (mods.TryGetValue(w, out mr)) { w.Raw = mr.Raw; mods.Remove(w); } }
                UpdateText(editing); ShowEditor(editing); RenderBlocks(); UpdateActions();
                return;
            }
            var v = ((Ref)editing.Tag).EditNode;
            ModRec m;
            if (!mods.TryGetValue(v, out m)) return;
            if (m.Added) { SetStatus("This value was added by a money edit. Use Edit › Revert all edits to remove it.", true); return; }
            v.Raw = m.Raw; mods.Remove(v);
            UpdateText(editing);
            if (editing.Parent != null && ((Ref)editing.Parent.Tag).Kind == "vec") UpdateText(editing.Parent);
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

        void JumpFromList(ListView lv)
        {
            if (lv.SelectedItems.Count == 0) return;
            var tag = lv.SelectedItems[0].Tag;
            var x = tag as Tuple<Doc, int, int[]>;
            if (x != null)
            {
                if (!docs.Contains(x.Item1)) { SetStatus("That file is no longer open.", true); return; }
                if (x.Item1 != doc) { var keep = searchRes.Items.Cast<ListViewItem>().ToArray(); var info = searchInfo.Text; SwitchDoc(x.Item1); searchRes.Items.AddRange(keep); searchInfo.Text = info; }
                Reveal(x.Item2, x.Item3);
                return;
            }
            var t = tag as Tuple<int, int[]>;
            if (t != null) Reveal(t.Item1, t.Item2);
        }

        void Reveal(int block, int[] path)
        {
            if (currentBlock != block) SelectBlock(block);
            if (tree.Nodes.Count == 0) return;
            TreeNode tn = tree.Nodes[0];
            int i = 0;
            while (i < path.Length)
            {
                var r = (Ref)tn.Tag;
                if (r.Kind == "leaf" || r.Kind == "wrap") break;
                int step = path[i];
                if (r.Kind == "tarr" && step == r.DataIdx) { i++; if (i >= path.Length) break; step = path[i]; }
                Populate(tn); tn.Expand();
                TreeNode next = FindChild(tn, step);
                if (next == null) break;
                tn = next; i++;
            }
            tree.SelectedNode = tn;
            tn.EnsureVisible();
            tree.Focus();
        }

        TreeNode FindChild(TreeNode tn, int step)
        {
            foreach (TreeNode c in tn.Nodes)
            {
                var r = c.Tag as Ref;
                if (r == null) continue;
                if (r.Kind == "chunk")
                {
                    if (step >= r.From && step < r.To) { Populate(c); c.Expand(); return FindChild(c, step); }
                }
                else if (r.Step == step) return c;
            }
            return null;
        }

        // ------------------------------------------------------------------ search
        void DoSearch()
        {
            if (save == null || save.Root == null) return;
            string q = searchBox.Text.Trim();
            if (q.Length == 0) return;
            var inv = CultureInfo.InvariantCulture;
            bool isNum = System.Text.RegularExpressions.Regex.IsMatch(q, @"^-?\d+(\.\d+)?$");
            bool isFloatQ = isNum && q.Contains(".");
            uint? hashQ = null;
            if (!isNum)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(q, "^0x[0-9a-fA-F]{1,8}$")) hashQ = uint.Parse(q.Substring(2), NumberStyles.HexNumber);
                else hashQ = Hash.Joaat(q);
            }
            BigInteger qBig = isNum && !isFloatQ ? BigInteger.Parse(q, inv) : BigInteger.Zero;
            double qNum = isNum ? double.Parse(q, inv) : 0;
            string hStr = hashQ.HasValue ? Hash.Hex8(hashQ.Value) : null;
            var results = new List<ListViewItem>();
            int total = 0, filesHit = 0;
            var targets = searchAll.Checked && docs.Count > 1 ? docs.Where(dd => dd.Save.Root != null && dd.Save.Kind != SaveKind.AsavBinary || dd == doc).ToList() : new List<Doc> { doc };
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
                        else if (hashQ.HasValue && !nf && n.Raw.Length <= 10 && n.Raw[0] != '-') hit = ulong.Parse(n.Raw) == hashQ.Value;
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
                    results.Add(new ListViewItem(new[] { loc, (f.Item3 == "key" ? "key · " : "") + val }) { Tag = Tuple.Create(sd, b.Index, f.Item1) });
                }
            }
            if (total > before) filesHit++;
            }
            searchRes.BeginUpdate();
            searchRes.Items.Clear();
            searchRes.Items.AddRange(results.ToArray());
            searchRes.EndUpdate();
            searchInfo.Text = total + " match" + (total == 1 ? "" : "es") + (targets.Count > 1 ? " in " + filesHit + " of " + targets.Count + " files" : "") + (hashQ.HasValue ? " for hash " + hStr : "") + (total > results.Count ? " (showing " + results.Count + ")" : "") + ". Double-click to jump.";
        }

        // ------------------------------------------------------------------ compare
        sealed class Diff { public int Block; public int[] Path; public JNode A, B; public string Kind, Key; }

        void CompareDialog()
        {
            if (save == null || save.Root == null) { SetStatus("Open a save first.", true); return; }
            using (var d = new OpenFileDialog { Title = "Compare with another save", Filter = "GTA6 saves|SARC*;memory.dat;*.json;Player;SettingsProfileSettings|All files|*.*" })
            {
                if (save.Path != null) d.InitialDirectory = System.IO.Path.GetDirectoryName(save.Path);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { CompareWith(SaveFile.Load(d.FileName), System.IO.Path.GetFileName(d.FileName)); }
                catch (Exception ex) { SetStatus("Compare failed: " + ex.Message, true); }
            }
        }

        void CompareWith(SaveFile other, string name)
        {
            if (save == null || save.Root == null) { SetStatus("Open a save first.", true); return; }
            try
            {
                Cursor = Cursors.WaitCursor;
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
            finally { Cursor = Cursors.Default; }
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
            string f = cmpFilter.Text.Trim().ToLowerInvariant();
            var inv = CultureInfo.InvariantCulture;
            var items = new List<ListViewItem>();
            int shown = 0;
            foreach (var d in diffs)
            {
                bool numeric = d.Kind == "value" && d.A.T == NT.Num;
                if (cmpNumOnly.Checked && !numeric) continue;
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
                if (items.Count < MaxResults) items.Add(new ListViewItem(new[] { loc, a, b, change }) { Tag = Tuple.Create(d.Block, d.Path) });
            }
            cmpRes.BeginUpdate();
            cmpRes.Items.Clear();
            cmpRes.Items.AddRange(items.ToArray());
            cmpRes.EndUpdate();
            cmpInfo.Text = "Compared with " + cmpName + ": " + diffs.Count + (diffs.Count >= MaxDiffs ? "+" : "") + " differences, " + shown + " shown" + (shown > items.Count ? " (first " + items.Count + " listed)" : "") + ". Double-click to jump.";
        }

        // ------------------------------------------------------------------ quick edit (fields identified by comparing saves)
        void RenderQuick()
        {
            quickPanel.SuspendLayout();
            quickPanel.Controls.Clear();
            int w = Scale(430);
            quickPanel.Controls.Add(new Label { Text = "Fields identified by comparing saves. The names are inferred from how the values change, so check the result in-game.", AutoSize = true, MaximumSize = new Size(w, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 8) });
            if (save == null || !save.Editable || save.IsAsav)
            {
                string why = save != null && save.IsAsav ? System.IO.Path.GetFileName(save.Path) + " has no quick-edit fields. Edit its values in the tree, or pick a story save (SARC0000, SARC0001 or memory.dat) under Files."
                                                         : "Open a story save (SARC0000, SARC0001 or memory.dat), or open the whole save folder.";
                quickPanel.Controls.Add(new Label { Text = why, AutoSize = true, MaximumSize = new Size(w, 0) });
                quickPanel.ResumeLayout(); return;
            }

            RenderMoney(w);
            RenderAmmo(w);
            RenderGuns(w);

            // In-game clock: objects with hour/minute/second keys (the clock block, and a copy in another block)
            var clockKeys = new[] { 0xc8893d05u, 0xfb8c5018u, 0xae65d6cbu, 0xdbcb068bu, 0xbb64a995u, 0x9ebbbabfu };
            var clockLabels = new[] { "Hour", "Minute", "Second", "Day", "Month (0-11)", "Year" };
            var clocks = FindObjects(o => clockKeys.Take(3).All(h => o.Keys.Contains("$" + Hash.Hex8(h))));
            if (clocks.Count > 0)
            {
                var main = clocks[0].Item1;
                var fields = new List<Tuple<string, uint, TextBox>>();
                var grid = QuickGroup("In-game clock", w);
                for (int i = 0; i < clockKeys.Length; i++)
                {
                    var v = main.Get("$" + Hash.Hex8(clockKeys[i]));
                    if (v == null || v.T != NT.Num) continue;
                    var tb = QuickField(grid, clockLabels[i], v.Raw);
                    fields.Add(Tuple.Create(clockLabels[i], clockKeys[i], tb));
                }
                var apply = new Button { Text = "Apply clock", AutoSize = true };
                apply.Click += (s, e) =>
                {
                    int changed = 0;
                    foreach (var c in clocks)
                        foreach (var f in fields)
                        {
                            int idx = c.Item1.IndexOfKey("$" + Hash.Hex8(f.Item2));
                            if (idx < 0) continue;
                            string warn;
                            if (!Commit(c.Item1.Items[idx], c.Item2, Append(c.Item3, idx), f.Item3.Text, out warn)) return;
                            changed++;
                        }
                    AfterQuick("Clock updated in " + clocks.Count + " place(s).");
                };
                grid.Controls.Add(apply); grid.SetColumnSpan(apply, 2);
            }

            // Active player: object with active_character + coordinates
            var players = FindObjects(o => o.Keys.Contains("$0x4e97df33") && o.Keys.Contains("$0x0c928991"));
            if (players.Count > 0)
            {
                var p = players[0];
                var grid = QuickGroup("Active player", w);
                var ch = p.Item1.Get("$0x4e97df33");
                string chName = ValueAnnotation(ch) ?? ch.Raw;
                grid.Controls.Add(new Label { Text = "Character", AutoSize = true, Anchor = AnchorStyles.Left });
                grid.Controls.Add(new Label { Text = chName + "  (read-only)", AutoSize = true, Anchor = AnchorStyles.Left });
                int ci = p.Item1.IndexOfKey("$0x0c928991");
                var pos = p.Item1.Items[ci];
                var boxes = new List<Tuple<int, TextBox>>();
                if (Classify(pos) == "vec")
                    for (int j = 0; j < pos.Count; j++) boxes.Add(Tuple.Create(j, QuickField(grid, "Position " + pos.Keys[j].Substring(1).ToUpperInvariant(), pos.Items[j].Raw)));
                int hi = p.Item1.IndexOfKey("$0x0834e1d0");
                TextBox heading = hi >= 0 ? QuickField(grid, "Heading (degrees)", p.Item1.Items[hi].Raw) : null;
                int he = p.Item1.IndexOfKey("$0x4802abf7");
                TextBox health = he >= 0 ? QuickField(grid, "Health? (100 = full)", p.Item1.Items[he].Raw) : null;
                var apply = new Button { Text = "Apply player", AutoSize = true };
                apply.Click += (s, e) =>
                {
                    string warn;
                    foreach (var bx in boxes) if (!Commit(pos.Items[bx.Item1], p.Item2, Append(Append(p.Item3, ci), bx.Item1), bx.Item2.Text, out warn)) return;
                    if (heading != null && !Commit(p.Item1.Items[hi], p.Item2, Append(p.Item3, hi), heading.Text, out warn)) return;
                    if (health != null && !Commit(p.Item1.Items[he], p.Item2, Append(p.Item3, he), health.Text, out warn)) return;
                    AfterQuick("Player values updated. Moving the position teleports the player when the save loads.");
                };
                grid.Controls.Add(apply); grid.SetColumnSpan(apply, 2);
                var go = new LinkLabel { Text = "Show in tree", AutoSize = true };
                go.LinkClicked += (s, e) => Reveal(p.Item2, p.Item3);
                grid.Controls.Add(go); grid.SetColumnSpan(go, 2);
            }

            // Lucia & Jason: the object holding the real "relationship" key (joaat 0xab1347a3) next to the character list
            var rels = FindObjects(o => o.Keys.Contains("$0xab1347a3"));
            if (rels.Count > 0)
            {
                var r = rels[0];
                int ri = r.Item1.IndexOfKey("$0xab1347a3");
                var grid = QuickGroup("Lucia and Jason", w);
                // the story sets the allowed range (relationshipScriptLowerCap / relationshipScriptCap) and can lock it
                Func<string, long?> num = k => { var n = r.Item1.Get(k); long x; return n != null && n.T == NT.Num && long.TryParse(n.Raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out x) ? x : (long?)null; };
                Func<string, bool> flag = k => { var n = r.Item1.Get(k); return n != null && n.T == NT.Bool && n.Raw == "true"; };
                long relLow = num("$0xe32a3fbf") ?? 0, relCap = num("$0x41319109") ?? 100;
                if (relLow > relCap || relLow < 0 || relCap > 100) { relLow = 0; relCap = 100; }
                bool relLocked = flag("$0x5a51aa09") || flag("$0xa166f47a");
                long? relLevel = num("$0x650b110b");
                var rel = QuickField(grid, "Relationship (" + relLow + "-" + relCap + ")", r.Item1.Items[ri].Raw);
                string relText = "This save has " + r.Item1.Items[ri].Raw + (relLevel.HasValue ? " (level " + relLevel.Value + ")" : "") + ". "
                    + (relCap < 100 ? "At this point in the story the game keeps it between " + relLow + " and " + relCap + "; it allows up to 100 later. "
                                    : "The game allows " + relLow + " to " + relCap + " at this point in the story. ")
                    + (relLocked ? "The story has locked the relationship in this save, so the game may reset a changed value. " : "")
                    + "Game saves have 52-100." + (relLevel.HasValue ? " Apply leaves the level as it is." : "");
                var note = new Label { Text = relText, AutoSize = true, MaximumSize = new Size(Scale(390), 0), ForeColor = SystemColors.GrayText };
                grid.Controls.Add(note); grid.SetColumnSpan(note, 2);
                // criminal profile: attributeSet $0xdad204f6, one entry per character (name $0xacec22be), value $0x177caa16 (float)
                var profiles = new List<Tuple<string, JNode, int[], TextBox>>();
                int si = r.Item1.IndexOfKey(CharSets);
                if (si >= 0 && r.Item1.Items[si].T == NT.Arr)
                {
                    var sets = r.Item1.Items[si];
                    foreach (var who in new[] { "Lucia", "Jason" })
                        for (int n = 0; n < sets.Count; n++)
                        {
                            var e = sets.Items[n];
                            if (e.T != NT.Obj || CharName(e.Get(CharNameKey)) != who) continue;
                            int pi = e.IndexOfKey(CriminalProfile);
                            if (pi < 0 || e.Items[pi].T != NT.Num) continue;
                            profiles.Add(Tuple.Create(who, e.Items[pi], Append(Append(Append(r.Item3, si), n), pi),
                                                      QuickField(grid, "Criminal profile · " + who, FormatProfile(e.Items[pi].Raw))));
                        }
                    if (profiles.Count > 0)
                    {
                        var pnote = new Label { Text = "The criminal profile is the temperament score the game shows in the Jason & Lucia menu (Professional, Hardened, Violent, Psycho, Irredeemable). Game saves have " + ProfileMin + " to +3; a new game starts Lucia at -25. Which score gives which profile isn't known yet, so check it in the game.", UseMnemonic = false, AutoSize = true, MaximumSize = new Size(Scale(390), 0), ForeColor = SystemColors.GrayText };
                        grid.Controls.Add(pnote); grid.SetColumnSpan(pnote, 2);
                    }
                }
                var apply = new Button { Text = profiles.Count > 0 ? "Apply relationship and profiles" : "Apply relationship", AutoSize = true };
                apply.Click += (s, e) =>
                {
                    int v;
                    if (int.TryParse(rel.Text.Trim(), out v) && (v < relLow || v > relCap) &&
                        MessageBox.Show(this, "This save allows a relationship of " + relLow + "-" + relCap + ". Use " + v + " anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                    var newProfiles = new List<string>();
                    foreach (var p in profiles)
                    {
                        double d;
                        if (!double.TryParse(p.Item4.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d) || double.IsNaN(d) || d < ProfileMin || d > ProfileMax)
                        { SetStatus("Criminal profile · " + p.Item1 + ": enter a number from " + ProfileMin + " to " + ProfileMax + ".", true); p.Item4.Focus(); return; }
                        if (d > 3 && MessageBox.Show(this, "The highest criminal profile in a game save is +3. Use " + d.ToString(CultureInfo.InvariantCulture) + " for " + p.Item1 + " anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                        newProfiles.Add(FormatProfile(d));
                    }
                    string warn;
                    if (!Commit(r.Item1.Items[ri], r.Item2, Append(r.Item3, ri), rel.Text, out warn)) return;
                    var changed = new List<string>();
                    for (int k = 0; k < profiles.Count; k++)
                    {
                        var p = profiles[k];
                        if (FormatProfile(p.Item2.Raw) == newProfiles[k]) continue;     // same float32 value: keep the game's text
                        if (!Commit(p.Item2, r.Item2, p.Item3, newProfiles[k], out warn)) return;
                        changed.Add(p.Item1 + " " + newProfiles[k]);
                    }
                    AfterQuick("Relationship " + r.Item1.Items[ri].Raw + (changed.Count > 0 ? "; criminal profile " + string.Join(", ", changed) : "") + ".");
                };
                grid.Controls.Add(apply); grid.SetColumnSpan(apply, 2);
                var go = new LinkLabel { Text = "Show in tree", AutoSize = true };
                go.LinkClicked += (s, e) => Reveal(r.Item2, Append(r.Item3, ri));
                grid.Controls.Add(go); grid.SetColumnSpan(go, 2);
            }
            RenderSkills(w);
            quickPanel.ResumeLayout();
        }

        // ------------------------------------------------------------------ money and ammo (layout from Save Garage's research, see Inventory.cs)
        // criminal profile (layout as described by Save Garage: PlayerCharacter block 0x22a87829)
        const string CharSets = "$0xdad204f6", CharNameKey = "$0xacec22be", CriminalProfile = "$0x177caa16";
        const int ProfileMin = -100, ProfileMax = 100;

        static string CharName(JNode n)
        {
            if (n == null) return null;
            if (n.T == NT.Obj) n = n.Get("$data");
            if (n == null) return null;
            string s = n.T == NT.Str ? Json.DecodeString(n.Raw) : n.Raw;
            uint h;
            if (s.StartsWith("0x") ? !uint.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h) : !uint.TryParse(s, out h)) return null;
            return h == Hash.Joaat("lucia") ? "Lucia" : h == Hash.Joaat("jason") ? "Jason" : null;
        }

        /// <summary>The game writes the profile as a float32 with six decimals, e.g. -69.675003.</summary>
        static string FormatProfile(double d)
        {
            float f = (float)d;
            if (f == 0) f = 0;      // no "-0.000000"
            return ((double)f).ToString("F6", CultureInfo.InvariantCulture);
        }

        static string FormatProfile(string raw)
        {
            double d;
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? FormatProfile(d) : raw;
        }

        // skills and special meter: attributes $0x749dbb9e (int_array of 37) in each attributeSet entry. Slots as
        // published by Save Garage (names from GarlicSaves): skills 9, 10, 13, 14, 15, 19, 20, 35; special meter 24.
        const string CharAttrs = "$0x749dbb9e";
        const int AttrCount = 37, MeterSlot = 24, MeterFull = 100, SkillMax = 99;
        static readonly int[] SkillSlots = { 9, 10, 13, 14, 15, 19, 20, 35 };

        sealed class CharAttrRow { public string Who; public JNode Data; public int[] DataPath; public TextBox Skills, Meter; public string SkillsShown, MeterShown; }

        void RenderSkills(int w)
        {
            var holders = FindObjects(o => o.Keys.Contains(CharSets));
            if (holders.Count == 0) return;
            var h = holders[0];
            int si = h.Item1.IndexOfKey(CharSets);
            var sets = h.Item1.Items[si];
            if (sets.T != NT.Arr) return;
            var rows = new List<CharAttrRow>();
            foreach (var who in new[] { "Lucia", "Jason" })
                for (int n = 0; n < sets.Count; n++)
                {
                    var e = sets.Items[n];
                    if (e.T != NT.Obj || CharName(e.Get(CharNameKey)) != who) continue;
                    int ai = e.IndexOfKey(CharAttrs);
                    if (ai < 0 || e.Items[ai].T != NT.Obj) continue;
                    var a = e.Items[ai];
                    int di = a.IndexOfKey("$data");
                    var c = a.Get("$content");
                    if (di < 0 || c == null || c.T != NT.Str || Json.DecodeString(c.Raw) != "int_array") continue;
                    var data = a.Items[di];
                    long dummy;
                    if (data.T != NT.Arr || data.Count != AttrCount || data.Items.Any(x => x.T != NT.Num || !long.TryParse(x.Raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out dummy))) continue;
                    rows.Add(new CharAttrRow { Who = who, Data = data, DataPath = Append(Append(Append(Append(h.Item3, si), n), ai), di) });
                }
            if (rows.Count == 0) return;
            var grid = QuickGroup("Skills and special meter (experimental)", w);
            foreach (var r in rows)
            {
                var vals = SkillSlots.Select(i => long.Parse(r.Data.Items[i].Raw, CultureInfo.InvariantCulture)).ToList();
                r.SkillsShown = vals.Min() == vals.Max() ? vals.Min().ToString() : vals.Min() + "-" + vals.Max();
                r.MeterShown = r.Data.Items[MeterSlot].Raw;
                r.Skills = QuickField(grid, "Skills · " + r.Who + " (1-" + SkillMax + ")", r.SkillsShown);
                r.Meter = QuickField(grid, "Special meter · " + r.Who, r.MeterShown);
            }
            var note = new Label { Text = "Skills sets the eight skill slots (9, 10, 13, 14, 15, 19, 20, 35) to one value; a range like 40-50 means they differ, and leaving it as shown keeps them. Game saves have at most 60 in a skill; 99 is what GarlicSaves writes and reports working. The special meter takes 0-100 and is full at 100. The game's own names for the slots aren't known, and none of this has been tested on a PS5 yet.", AutoSize = true, MaximumSize = new Size(Scale(390), 0), ForeColor = SystemColors.GrayText };
            grid.Controls.Add(note); grid.SetColumnSpan(note, 2);
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
            var apply = new Button { Text = "Apply skills and meter", AutoSize = true };
            var max = new Button { Text = "Fill in the maximums", AutoSize = true };
            max.Click += (s, e) => { foreach (var r in rows) { r.Skills.Text = SkillMax.ToString(); r.Meter.Text = MeterFull.ToString(); } };
            apply.Click += (s, e) =>
            {
                var plan = new List<Tuple<CharAttrRow, int[], int, string>>();     // row, slots, value, label
                foreach (var r in rows)
                {
                    int v;
                    string sk = r.Skills.Text.Trim();
                    if (sk != r.SkillsShown)
                    {
                        if (!int.TryParse(sk, NumberStyles.None, CultureInfo.InvariantCulture, out v) || v < 1 || v > SkillMax)
                        { SetStatus("Skills · " + r.Who + ": enter a whole number from 1 to " + SkillMax + ".", true); r.Skills.Focus(); return; }
                        plan.Add(Tuple.Create(r, SkillSlots, v, r.Who + " skills " + v));
                    }
                    string me = r.Meter.Text.Trim();
                    if (me != r.MeterShown)
                    {
                        if (!int.TryParse(me, NumberStyles.None, CultureInfo.InvariantCulture, out v) || v > MeterFull)
                        { SetStatus("Special meter · " + r.Who + ": enter a whole number from 0 to " + MeterFull + ".", true); r.Meter.Focus(); return; }
                        plan.Add(Tuple.Create(r, new[] { MeterSlot }, v, r.Who + " meter " + v));
                    }
                }
                if (plan.Count == 0) { SetStatus("No skill or meter change."); return; }
                string warn;
                foreach (var p in plan)
                    foreach (int i in p.Item2)
                        if (!Commit(p.Item1.Data.Items[i], h.Item2, Append(p.Item1.DataPath, i), p.Item3.ToString(CultureInfo.InvariantCulture), out warn)) return;
                AfterQuick("Set " + string.Join(", ", plan.Select(p => p.Item4)) + ".");
            };
            buttons.Controls.Add(apply); buttons.Controls.Add(max);
            grid.Controls.Add(buttons); grid.SetColumnSpan(buttons, 2);
            var go = new LinkLabel { Text = "Show " + rows[0].Who + "'s attributes in tree", AutoSize = true };
            go.LinkClicked += (s, e) => Reveal(h.Item2, rows[0].DataPath.Take(rows[0].DataPath.Length - 1).ToArray());
            grid.Controls.Add(go); grid.SetColumnSpan(go, 2);
        }

        static bool ParseAmount(string text, out long v)
        {
            v = 0;
            var digits = new string(text.Where(char.IsDigit).ToArray());     // allow 1,000,000 / 1.000.000 / 1 000 000
            return digits.Length > 0 && digits.Length <= 12 && text.IndexOf('-') < 0 && long.TryParse(digits, out v);
        }

        void RenderMoney(int w)
        {
            List<MoneyAccount> accounts;
            try { accounts = Money.Scan(save); } catch (Exception ex) { accounts = new List<MoneyAccount>(); SetStatus("Money: " + ex.Message, true); }
            if (accounts.Count == 0) return;
            var grid = QuickGroup("Money", w);
            var fields = new List<Tuple<MoneyAccount, TextBox>>();
            Action<string> note = text => { var l = new Label { Text = text, AutoSize = true, MaximumSize = new Size(Scale(390), 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 0, 3, 6) }; grid.Controls.Add(l); grid.SetColumnSpan(l, 2); };
            foreach (var a in accounts.OrderBy(x => x.Kind == MoneyKind.Cash ? 0 : x.Kind == MoneyKind.Checking ? 1 : 2).ThenBy(x => x.Inv))
            {
                string label = a.Kind == MoneyKind.Cash ? a.Label : a.Label + " (shared)";
                fields.Add(Tuple.Create(a, QuickField(grid, label, a.Value.ToString("N0"))));
                note("max " + a.Max.ToString("N0") + (a.Stuck > 0 ? ". " + a.Stuck.ToString("N0") + " sits in savings boxes under checking, which the game can't spend; Apply moves it." : ""));
            }
            var noCash = new[] { "Lucia", "Jason" }.Where(who => !accounts.Any(a => a.Kind == MoneyKind.Cash && a.Label.StartsWith(who))).ToList();
            if (noCash.Count > 0)
                note(string.Join(" and ", noCash) + (noCash.Count > 1 ? " carry" : " carries") + " no cash in this save, so there is no cash row to set (the game adds one when they get cash).");
            note("Money is stored as items in the inventory. Apply also updates the stat copies (262, 274, 275, 265) and the newest ledger entry, so BuckMe and the stats agree. Large bank amounts are stored as extra 85,000 stacks, the way the game does it.");
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
            var apply = new Button { Text = "Apply money", AutoSize = true };
            var max = new Button { Text = "Fill in the maximums", AutoSize = true };
            max.Click += (s, e) => { foreach (var f in fields) f.Item2.Text = f.Item1.Max.ToString("N0"); };
            apply.Click += (s, e) =>
            {
                var plan = new List<Tuple<MoneyAccount, long>>();
                foreach (var f in fields)
                {
                    long v;
                    if (!ParseAmount(f.Item2.Text, out v)) { SetStatus(f.Item1.Label + ": enter a whole amount, 0 or more.", true); f.Item2.Focus(); return; }
                    if (v > f.Item1.Max) { SetStatus(f.Item1.Label + " can hold at most " + f.Item1.Max.ToString("N0") + " in this save.", true); f.Item2.Focus(); return; }
                    if (v != f.Item1.Value || f.Item1.Stuck > 0) plan.Add(Tuple.Create(f.Item1, v));
                }
                if (plan.Count == 0) { SetStatus("No money change."); return; }
                var log = new ModLog(mods); var report = new List<string>();
                try { foreach (var p in plan) report.AddRange(Money.Set(save, p.Item1, p.Item2, log)); }
                catch (Exception ex) { SetStatus("Money: " + ex.Message, true); MessageBox.Show(this, ex.Message, "Money", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                AfterStructural(report.Count > 0 ? string.Join("; ", report) + "." : "No money change.");
            };
            buttons.Controls.Add(apply); buttons.Controls.Add(max);
            grid.Controls.Add(buttons); grid.SetColumnSpan(buttons, 2);
        }

        void RenderAmmo(int w)
        {
            List<AmmoRow> rows;
            try { rows = Ammo.Find(save); } catch { rows = new List<AmmoRow>(); }
            if (rows.Count == 0) return;
            var grid = QuickGroup("Ammo", w);
            var fields = new List<Tuple<AmmoRow, TextBox>>();
            foreach (var a in rows.OrderBy(x => x.Inv).ThenBy(x => x.Label))
                fields.Add(Tuple.Create(a, QuickField(grid, (a.Inv == 0 ? "Lucia" : "Jason") + " · " + a.Label + (a.Full > 0 ? " (full " + a.Full + ")" : ""), a.Value.ToString())));
            var hint = new Label { Text = "Rounds each character carries. A full load is the most the game sells; up to " + Ammo.Max + " can be written, but amounts above a full load are untested.", AutoSize = true, MaximumSize = new Size(Scale(390), 0), ForeColor = SystemColors.GrayText };
            grid.Controls.Add(hint); grid.SetColumnSpan(hint, 2);
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
            var apply = new Button { Text = "Apply ammo", AutoSize = true };
            var full = new Button { Text = "Fill to full load", AutoSize = true };
            full.Click += (s, e) => { foreach (var f in fields) { long v; if (f.Item1.Full > 0 && (!ParseAmount(f.Item2.Text, out v) || v < f.Item1.Full)) f.Item2.Text = f.Item1.Full.ToString(); } };
            apply.Click += (s, e) =>
            {
                var plan = new List<Tuple<AmmoRow, long>>();
                foreach (var f in fields)
                {
                    long v;
                    if (!ParseAmount(f.Item2.Text, out v) || v < 1 || v > Ammo.Max) { SetStatus(f.Item1.Label + ": enter 1-" + Ammo.Max + ".", true); f.Item2.Focus(); return; }
                    if (v != f.Item1.Value) plan.Add(Tuple.Create(f.Item1, v));
                }
                if (plan.Count == 0) { SetStatus("No ammo change."); return; }
                var log = new ModLog(mods);
                try { foreach (var p in plan) Ammo.Set(save, p.Item1, p.Item2, log); }
                catch (Exception ex) { SetStatus("Ammo: " + ex.Message, true); }
                AfterStructural("Ammo updated (" + plan.Count + " type(s)).");
            };
            buttons.Controls.Add(apply); buttons.Controls.Add(full);
            grid.Controls.Add(buttons); grid.SetColumnSpan(buttons, 2);
        }

        void RenderGuns(int w)
        {
            var invs = Inventory.Find(save).Where(i => i.Index < 2).ToList();
            if (invs.Count == 0) return;
            // every open story save can give a copy of a gun; the copy keeps the shape the game wrote for it
            var sources = new List<Tuple<SaveFile, string>>();
            foreach (var d in docs.Where(d => d.Save.Kind == SaveKind.Jsav))
            {
                string name = System.IO.Path.GetFileName(d.Save.Path ?? "save");
                bool dup = docs.Count(x => x.Save.Kind == SaveKind.Jsav && System.IO.Path.GetFileName(x.Save.Path ?? "save") == name) > 1;
                string folder = d.FolderLabel == null ? "" : System.IO.Path.GetFileName(d.FolderLabel.TrimEnd('\\', '/'));
                sources.Add(Tuple.Create(d.Save, d.Save == save ? "this save" : name + (dup && folder.Length > 0 ? " in " + folder : "")));
            }
            if (!sources.Any(x => x.Item1 == save)) sources.Insert(0, Tuple.Create(save, "this save"));
            var grid = QuickGroup("Guns (experimental)", w);
            var lists = new List<Tuple<Inventory, CheckedListBox, List<GunOffer>>>();
            foreach (var inv in invs)
            {
                List<GunOffer> offers;
                try { offers = Guns.Offers(save, inv.Index, sources); } catch (Exception ex) { SetStatus("Guns: " + ex.Message, true); offers = new List<GunOffer>(); }
                var owned = Guns.OwnedNames(inv);
                var head = new Label { Text = inv.Who + " has " + owned.Count + " guns. " + (offers.Count == 0 ? "No other gun was found in the open saves." : "Guns from the open saves " + (inv.Index == 0 ? "she" : "he") + " doesn't have:"), AutoSize = true, MaximumSize = new Size(Scale(390), 0), Margin = new Padding(3, 6, 3, 2) };
                var tip = new ToolTip(); tip.SetToolTip(head, string.Join("\n", owned));
                grid.Controls.Add(head); grid.SetColumnSpan(head, 2);
                if (offers.Count == 0) continue;
                var cl = new CheckedListBox { CheckOnClick = true, Width = Scale(390), Height = Scale(Math.Min(10, offers.Count) * 17 + 6), IntegralHeight = false };
                foreach (var o in offers) cl.Items.Add(o.Label + "   (copy from " + o.From + ")");
                grid.Controls.Add(cl); grid.SetColumnSpan(cl, 2);
                lists.Add(Tuple.Create(inv, cl, offers));
            }
            var note = new Label { Text = "Each gun is copied from a save that has it: the weapon with its kit and parts, set up the way the game writes a gun it gives you. Grenades and sticky bombs come with their first few. Not tested on a PS5 yet, and the gun isn't marked as discovered in the compendium. Keep the .bak.", AutoSize = true, MaximumSize = new Size(Scale(390), 0), ForeColor = SystemColors.GrayText };
            grid.Controls.Add(note); grid.SetColumnSpan(note, 2);
            if (lists.Count == 0) return;
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
            var add = new Button { Text = "Add checked guns", AutoSize = true };
            var all = new Button { Text = "Check all", AutoSize = true };
            all.Click += (s, e) => { foreach (var l in lists) for (int i = 0; i < l.Item2.Items.Count; i++) l.Item2.SetItemChecked(i, true); };
            add.Click += (s, e) =>
            {
                var log = new ModLog(mods); var done = new List<string>(); int rows = 0;
                try
                {
                    foreach (var l in lists)
                    {
                        var names = new List<string>();
                        foreach (int i in l.Item2.CheckedIndices.Cast<int>().ToList()) { int n = Guns.Add(save, l.Item1.Index, l.Item3[i], log); if (n > 0) { rows += n; names.Add(l.Item3[i].Label); } }
                        if (names.Count > 0) done.Add(l.Item1.Who + ": " + string.Join(", ", names));
                    }
                }
                catch (Exception ex) { SetStatus("Guns: " + ex.Message, true); MessageBox.Show(this, ex.Message, "Guns", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                AfterStructural(done.Count == 0 ? "No gun added." : "Added " + string.Join("; ", done) + " (" + rows + " rows).");
            };
            buttons.Controls.Add(add); buttons.Controls.Add(all);
            grid.Controls.Add(buttons); grid.SetColumnSpan(buttons, 2);
        }

        /// <summary>After an edit that may have added rows: rebuild the tree (array sizes changed) and every view.</summary>
        void AfterStructural(string msg)
        {
            stats = null;
            UpdateActions();
            if (currentBlock >= 0) SelectBlock(currentBlock);
            RenderBlocks(); RenderQuick();
            if (tabs.SelectedTab != null && tabs.SelectedTab.Text == "Stats") RenderStats();
            SetStatus(msg);
        }

        void AfterQuick(string msg)
        {
            if (tree.Nodes.Count > 0) { tree.BeginUpdate(); foreach (TreeNode tn in tree.Nodes) RefreshRec(tn); tree.EndUpdate(); }
            RenderBlocks(); UpdateActions(); RenderQuick(); ShowEditor(tree.SelectedNode);
            SetStatus(msg);
        }

        TableLayoutPanel QuickGroup(string title, int w)
        {
            var gb = new GroupBox { Text = title, Width = w, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6), Margin = new Padding(0, 0, 0, 10) };
            var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(150)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(240)));
            gb.Controls.Add(grid);
            quickPanel.Controls.Add(gb);
            return grid;
        }

        TextBox QuickField(TableLayoutPanel grid, string label, string value)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            var tb = new TextBox { Text = value, Width = Scale(220), Font = mono };
            grid.Controls.Add(tb);
            return tb;
        }

        /// <summary>All objects (with block index and path) matching a predicate.</summary>
        List<Tuple<JNode, int, int[]>> FindObjects(Func<JNode, bool> pred)
        {
            var res = new List<Tuple<JNode, int, int[]>>();
            foreach (var b in save.Blocks)
            {
                var stack = new Stack<Tuple<JNode, int[]>>();
                stack.Push(Tuple.Create(b.Inner, new int[0]));
                while (stack.Count > 0)
                {
                    var t = stack.Pop();
                    var n = t.Item1;
                    if (!n.IsContainer) continue;
                    if (n.T == NT.Obj && pred(n)) res.Add(Tuple.Create(n, b.Index, t.Item2));
                    for (int j = 0; j < n.Count; j++) if (n.Items[j].IsContainer) stack.Push(Tuple.Create(n.Items[j], Append(t.Item2, j)));
                }
            }
            return res;
        }

        // ------------------------------------------------------------------ info / help
        void RenderInfo()
        {
            var sb = new StringBuilder();
            sb.AppendLine("File:       " + save.Path);
            sb.AppendLine("Size:       " + save.Original.Length.ToString("N0") + " bytes");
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
                    sb.AppendLine("Saved:      " + DateTimeOffset.FromUnixTimeSeconds(save.AsavTimestamp).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss") + " UTC");
                    sb.AppendLine("Value@0x160: " + Hash.Hex8(save.AsavCheck) + "  (probably a checksum, algorithm unknown)");
                    sb.AppendLine("Payload:    " + save.AsavPayload.Length.ToString("N0") + " bytes, " + (save.Kind == SaveKind.AsavJson ? "JSON" : "binary"));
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
            infoBox.Text = sb.ToString().Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
        }

        void ShowHelp()
        {
            MessageBox.Show(this,
                "1. Back up your save folder.\n" +
                "2. File › Open folder and pick the decrypted save folder (or drop it on the window). Every save inside opens at once and is listed under Files: SARC0000/SARC0001 (story slots), memory.dat, Player, SettingsProfileSettings.\n" +
                "3. Click a file under Files, pick a block, expand the tree and select a value. Edit it below the tree and press Enter or Apply. Each file keeps its own edits (marked with *).\n" +
                "4. File › Save this file (Ctrl+S) or Save all edited files (Ctrl+Shift+S). The first save in place keeps the original as <name>.bak.\n" +
                "5. Put the files back on the PS5 with the same tool you used to decrypt them.\n\n" +
                "Field names are hashed. Use Compare (two saves before and after a change) or Search (a value you know) to find fields. " +
                "Names you add in the Names tab label matching fields.\n\n" +
                "Player and SettingsProfileSettings (ASAV files) can be edited too, but their header value at 0x160 (probably a checksum, algorithm unknown) is kept unchanged, so the game may reject an edited copy.",
                "How to use", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args.Length > 0 ? args[0].TrimEnd('"') : null));   // a file or a folder
        }
    }
}
