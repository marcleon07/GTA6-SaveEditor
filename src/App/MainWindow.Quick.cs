// GTA6 SaveEditor - the Quick edit tab: money, ammo, guns, clock, player, Lucia and Jason, skills and trophy counters.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gta6SaveEditor
{
    public sealed partial class MainWindow
    {
        StackPanel quickPanel;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        TabItem BuildQuickTab()
        {
            quickPanel = new StackPanel { Margin = new Thickness(4, 8, 14, 8), Spacing = 10 };
            return Tab("Quick edit", new ScrollViewer { Content = quickPanel, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        }

        QuickGrid QuickGroup(string title)
        {
            var g = new QuickGrid();
            var body = new StackPanel { Children = { new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 14 }, g.Grid } };
            quickPanel.Children.Add(new Border { Child = body, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8) });
            return g;
        }

        static TextBox QuickField(QuickGrid grid, string label, string value)
        {
            var tb = new TextBox { Text = value, FontFamily = Ui.Mono, HorizontalAlignment = HorizontalAlignment.Stretch };
            grid.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }, tb);
            return tb;
        }

        static Button QuickButton(string text, Action run)
        {
            var b = new Button { Content = text };
            b.Click += (s, e) => run();
            return b;
        }

        static void Buttons(QuickGrid grid, params Button[] buttons)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
            foreach (var b in buttons) { b.Margin = new Thickness(0, 0, 6, 4); row.Children.Add(b); }
            grid.Span(row);
        }

        static void Link(QuickGrid grid, string text, Action run)
        {
            var t = new TextBlock { Text = text, Foreground = Ui.Container, TextDecorations = TextDecorations.Underline, Cursor = new Cursor(StandardCursorType.Hand), HorizontalAlignment = HorizontalAlignment.Left };
            t.PointerPressed += (s, e) => { e.Handled = true; run(); };
            grid.Span(t);
        }

        // ------------------------------------------------------------------ quick edit (fields identified by comparing saves)
        void RenderQuick()
        {
            if (quickPanel == null) return;
            quickPanel.Children.Clear();
            quickPanel.Children.Add(Ui.Hint("Fields identified by comparing saves. The names are inferred from how the values change, so check the result in-game."));
            if (save == null || !save.Editable || save.IsAsav)
            {
                string why = save != null && save.IsAsav ? System.IO.Path.GetFileName(save.Path) + " has no quick-edit fields. Edit its values in the tree, or pick a story save (SARC0000, SARC0001 or memory.dat) under Files."
                                                         : "Open a story save (SARC0000, SARC0001 or memory.dat), or open the whole save folder.";
                quickPanel.Children.Add(new TextBlock { Text = why, TextWrapping = TextWrapping.Wrap });
                return;
            }

            RenderMoney();
            RenderAmmo();
            RenderGuns();

            // In-game clock: objects with hour/minute/second keys (the clock block, and a copy in another block)
            var clockKeys = new[] { 0xc8893d05u, 0xfb8c5018u, 0xae65d6cbu, 0xdbcb068bu, 0xbb64a995u, 0x9ebbbabfu };
            var clockLabels = new[] { "Hour", "Minute", "Second", "Day", "Month (0-11)", "Year" };
            var clocks = FindObjects(o => clockKeys.Take(3).All(h => o.Keys.Contains("$" + Hash.Hex8(h))));
            if (clocks.Count > 0)
            {
                var main = clocks[0].Item1;
                var fields = new List<Tuple<string, uint, TextBox>>();
                var grid = QuickGroup("In-game clock");
                for (int i = 0; i < clockKeys.Length; i++)
                {
                    var v = main.Get("$" + Hash.Hex8(clockKeys[i]));
                    if (v == null || v.T != NT.Num) continue;
                    fields.Add(Tuple.Create(clockLabels[i], clockKeys[i], QuickField(grid, clockLabels[i], v.Raw)));
                }
                Buttons(grid, QuickButton("Apply clock", () =>
                {
                    foreach (var c in clocks)
                        foreach (var f in fields)
                        {
                            int idx = c.Item1.IndexOfKey("$" + Hash.Hex8(f.Item2));
                            if (idx < 0) continue;
                            string warn;
                            if (!Commit(c.Item1.Items[idx], c.Item2, Append(c.Item3, idx), f.Item3.Text ?? "", out warn)) return;
                        }
                    AfterQuick("Clock updated in " + clocks.Count + " place(s).");
                }));
            }

            // Active player: object with active_character + coordinates
            var players = FindObjects(o => o.Keys.Contains("$0x4e97df33") && o.Keys.Contains("$0x0c928991"));
            if (players.Count > 0)
            {
                var p = players[0];
                var grid = QuickGroup("Active player");
                var ch = p.Item1.Get("$0x4e97df33");
                string chName = ValueAnnotation(ch) ?? ch.Raw;
                grid.Add(new TextBlock { Text = "Character", VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = chName + "  (read-only)", VerticalAlignment = VerticalAlignment.Center });
                int ci = p.Item1.IndexOfKey("$0x0c928991");
                var pos = p.Item1.Items[ci];
                var boxes = new List<Tuple<int, TextBox>>();
                if (Classify(pos) == "vec")
                    for (int j = 0; j < pos.Count; j++) boxes.Add(Tuple.Create(j, QuickField(grid, "Position " + pos.Keys[j].Substring(1).ToUpperInvariant(), pos.Items[j].Raw)));
                int hi = p.Item1.IndexOfKey("$0x0834e1d0");
                TextBox heading = hi >= 0 ? QuickField(grid, "Heading (degrees)", p.Item1.Items[hi].Raw) : null;
                int he = p.Item1.IndexOfKey("$0x4802abf7");
                TextBox health = he >= 0 ? QuickField(grid, "Health? (100 = full)", p.Item1.Items[he].Raw) : null;
                Buttons(grid, QuickButton("Apply player", () =>
                {
                    string warn;
                    foreach (var bx in boxes) if (!Commit(pos.Items[bx.Item1], p.Item2, Append(Append(p.Item3, ci), bx.Item1), bx.Item2.Text ?? "", out warn)) return;
                    if (heading != null && !Commit(p.Item1.Items[hi], p.Item2, Append(p.Item3, hi), heading.Text ?? "", out warn)) return;
                    if (health != null && !Commit(p.Item1.Items[he], p.Item2, Append(p.Item3, he), health.Text ?? "", out warn)) return;
                    AfterQuick("Player values updated. Moving the position teleports the player when the save loads.");
                }));
                Link(grid, "Show in tree", () => Reveal(p.Item2, p.Item3));
            }

            RenderRelationship();
            RenderSkills();
            RenderTrophyCounters();
        }

        // Lucia & Jason: the object holding the real "relationship" key (joaat 0xab1347a3) next to the character list
        void RenderRelationship()
        {
            var rels = FindObjects(o => o.Keys.Contains("$0xab1347a3"));
            if (rels.Count == 0) return;
            var r = rels[0];
            int ri = r.Item1.IndexOfKey("$0xab1347a3");
            var grid = QuickGroup("Lucia and Jason");
            // the story sets the allowed range (relationshipScriptLowerCap / relationshipScriptCap) and can lock it
            Func<string, long?> num = k => { var n = r.Item1.Get(k); long x; return n != null && n.T == NT.Num && long.TryParse(n.Raw, NumberStyles.AllowLeadingSign, Inv, out x) ? x : (long?)null; };
            Func<string, bool> flag = k => { var n = r.Item1.Get(k); return n != null && n.T == NT.Bool && n.Raw == "true"; };
            long relLow = num("$0xe32a3fbf") ?? 0, relCap = num("$0x41319109") ?? 100;
            if (relLow > relCap || relLow < 0 || relCap > 100) { relLow = 0; relCap = 100; }
            bool relLocked = flag("$0x5a51aa09") || flag("$0xa166f47a");
            long? relLevel = num("$0x650b110b");
            var rel = QuickField(grid, "Relationship (" + relLow + "-" + relCap + ")", r.Item1.Items[ri].Raw);
            grid.Note("This save has " + r.Item1.Items[ri].Raw + (relLevel.HasValue ? " (level " + relLevel.Value + ")" : "") + ". "
                + (relCap < 100 ? "At this point in the story the game keeps it between " + relLow + " and " + relCap + "; it allows up to 100 later. "
                                : "The game allows " + relLow + " to " + relCap + " at this point in the story. ")
                + (relLocked ? "The story has locked the relationship in this save, so the game may reset a changed value. " : "")
                + "Game saves have 52-100." + (relLevel.HasValue ? " Apply leaves the level as it is." : ""));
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
                    grid.Note("The criminal profile is the temperament score the game shows in the Jason & Lucia menu (Professional, Hardened, Violent, Psycho, Irredeemable). Game saves have " + ProfileMin + " to +3; a new game starts Lucia at -25. Which score gives which profile isn't known yet, so check it in the game.");
            }
            var apply = new Button { Content = profiles.Count > 0 ? "Apply relationship and profiles" : "Apply relationship" };
            apply.Click += async (s, e) =>
            {
                int v;
                if (int.TryParse((rel.Text ?? "").Trim(), NumberStyles.AllowLeadingSign, Inv, out v) && (v < relLow || v > relCap) &&
                    !await Dialogs.YesNo(this, AppTitle, "This save allows a relationship of " + relLow + "-" + relCap + ". Use " + v + " anyway?")) return;
                var newProfiles = new List<string>();
                foreach (var p in profiles)
                {
                    double d;
                    if (!double.TryParse((p.Item4.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, Inv, out d) || double.IsNaN(d) || d < ProfileMin || d > ProfileMax)
                    { SetStatus("Criminal profile · " + p.Item1 + ": enter a number from " + ProfileMin + " to " + ProfileMax + ".", true); p.Item4.Focus(); return; }
                    if (d > 3 && !await Dialogs.YesNo(this, AppTitle, "The highest criminal profile in a game save is +3. Use " + d.ToString(Inv) + " for " + p.Item1 + " anyway?")) return;
                    newProfiles.Add(FormatProfile(d));
                }
                string warn;
                if (!Commit(r.Item1.Items[ri], r.Item2, Append(r.Item3, ri), rel.Text ?? "", out warn)) return;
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
            Buttons(grid, apply);
            Link(grid, "Show in tree", () => Reveal(r.Item2, Append(r.Item3, ri)));
        }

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
            if (s.StartsWith("0x") ? !uint.TryParse(s.Substring(2), NumberStyles.HexNumber, Inv, out h) : !uint.TryParse(s, NumberStyles.None, Inv, out h)) return null;
            return h == Hash.Joaat("lucia") ? "Lucia" : h == Hash.Joaat("jason") ? "Jason" : null;
        }

        /// <summary>The game writes the profile as a float32 with six decimals, e.g. -69.675003.</summary>
        static string FormatProfile(double d)
        {
            float f = (float)d;
            if (f == 0) f = 0;      // no "-0.000000"
            return ((double)f).ToString("F6", Inv);
        }

        static string FormatProfile(string raw)
        {
            double d;
            return double.TryParse(raw, NumberStyles.Float, Inv, out d) ? FormatProfile(d) : raw;
        }

        // skills and special meter: attributes $0x749dbb9e (int_array of 37) in each attributeSet entry. Slots as
        // published by Save Garage (names from GarlicSaves): skills 9, 10, 13, 14, 15, 19, 20, 35; special meter 24.
        const string CharAttrs = "$0x749dbb9e";
        const int AttrCount = 37, MeterSlot = 24, MeterFull = 100, SkillMax = 99;
        static readonly int[] SkillSlots = { 9, 10, 13, 14, 15, 19, 20, 35 };

        sealed class CharAttrRow { public string Who; public JNode Data; public int[] DataPath; public TextBox Skills, Meter; public string SkillsShown, MeterShown; }

        void RenderSkills()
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
                    if (data.T != NT.Arr || data.Count != AttrCount || data.Items.Any(x => x.T != NT.Num || !long.TryParse(x.Raw, NumberStyles.AllowLeadingSign, Inv, out dummy))) continue;
                    rows.Add(new CharAttrRow { Who = who, Data = data, DataPath = Append(Append(Append(Append(h.Item3, si), n), ai), di) });
                }
            if (rows.Count == 0) return;
            var grid = QuickGroup("Skills and special meter (experimental)");
            foreach (var r in rows)
            {
                var vals = SkillSlots.Select(i => long.Parse(r.Data.Items[i].Raw, Inv)).ToList();
                r.SkillsShown = vals.Min() == vals.Max() ? vals.Min().ToString(Inv) : vals.Min() + "-" + vals.Max();
                r.MeterShown = r.Data.Items[MeterSlot].Raw;
                r.Skills = QuickField(grid, "Skills · " + r.Who + " (1-" + SkillMax + ")", r.SkillsShown);
                r.Meter = QuickField(grid, "Special meter · " + r.Who, r.MeterShown);
            }
            grid.Note("Skills sets the eight skill slots (9, 10, 13, 14, 15, 19, 20, 35) to one value; a range like 40-50 means they differ, and leaving it as shown keeps them. Game saves have at most 60 in a skill; 99 is what GarlicSaves writes and reports working. The special meter takes 0-100 and is full at 100. The game's own names for the slots aren't known, and none of this has been tested on a PS5 yet.");
            var apply = QuickButton("Apply skills and meter", () =>
            {
                var plan = new List<Tuple<CharAttrRow, int[], int, string>>();     // row, slots, value, label
                foreach (var r in rows)
                {
                    int v;
                    string sk = (r.Skills.Text ?? "").Trim();
                    if (sk != r.SkillsShown)
                    {
                        if (!int.TryParse(sk, NumberStyles.None, Inv, out v) || v < 1 || v > SkillMax)
                        { SetStatus("Skills · " + r.Who + ": enter a whole number from 1 to " + SkillMax + ".", true); r.Skills.Focus(); return; }
                        plan.Add(Tuple.Create(r, SkillSlots, v, r.Who + " skills " + v));
                    }
                    string me = (r.Meter.Text ?? "").Trim();
                    if (me != r.MeterShown)
                    {
                        if (!int.TryParse(me, NumberStyles.None, Inv, out v) || v > MeterFull)
                        { SetStatus("Special meter · " + r.Who + ": enter a whole number from 0 to " + MeterFull + ".", true); r.Meter.Focus(); return; }
                        plan.Add(Tuple.Create(r, new[] { MeterSlot }, v, r.Who + " meter " + v));
                    }
                }
                if (plan.Count == 0) { SetStatus("No skill or meter change."); return; }
                string warn;
                foreach (var p in plan)
                    foreach (int i in p.Item2)
                        if (!Commit(p.Item1.Data.Items[i], h.Item2, Append(p.Item1.DataPath, i), p.Item3.ToString(Inv), out warn)) return;
                AfterQuick("Set " + string.Join(", ", plan.Select(p => p.Item4)) + ".");
            });
            var max = QuickButton("Fill in the maximums", () => { foreach (var r in rows) { r.Skills.Text = SkillMax.ToString(Inv); r.Meter.Text = MeterFull.ToString(Inv); } });
            Buttons(grid, apply, max);
            Link(grid, "Show " + rows[0].Who + "'s attributes in tree", () => Reveal(h.Item2, rows[0].DataPath.Take(rows[0].DataPath.Length - 1).ToArray()));
        }

        // trophy counters: game-wide stat rows (qualifier "both"), names and game totals as published by Save Garage
        sealed class TrophyCounter
        {
            public string Cat, Name, Label; public int Total;     // Total 0 = the game's total isn't known
            public TrophyCounter(string cat, string name, string label, int total) { Cat = cat; Name = name; Label = label; Total = total; }
        }
        static readonly TrophyCounter[] TrophyCounters =
        {
            new TrophyCounter("stuntscompleted", "stuntjumps", "Stunt jumps", 130),
            new TrophyCounter("stuntscompleted", "basejumps", "Base jumps", 25),
            new TrophyCounter("stuntscompleted", "knifeflights", "Knife flights", 40),
            new TrophyCounter("stuntscompleted", "underthebridge", "Under-the-bridge flights", 202),
            new TrophyCounter("stuntscompleted", "totalstunts", "All stunts", 397),
            new TrophyCounter("challengescompleted", "", "Challenges", 80),
            new TrophyCounter("robbedvaults", "", "Vaults robbed", 8),
            new TrophyCounter("numcollected", "collectiblecards", "Collectible cards", 480),
            new TrophyCounter("numcollected", "allsets", "Complete card sets", 18),
            new TrophyCounter("numcollected", "collectibles", "Collectibles", 0),
            new TrophyCounter("discoverablesfound", "", "Discoverables found", 0),
        };
        const int TrophyCounterMax = 99999;
        static readonly uint QualBoth = 0x5b5eeffe;

        void RenderTrophyCounters()
        {
            List<StatRow> all;
            try { all = Stats.Find(save); } catch { return; }
            var rows = new List<Tuple<TrophyCounter, StatRow, TextBox, long>>();
            QuickGrid grid = null;
            foreach (var t in TrophyCounters)
            {
                uint c = Hash.Joaat(t.Cat), n = t.Name.Length == 0 ? 0 : Hash.Joaat(t.Name);
                var hits = all.Where(r => r.Cat == c && r.Name == n && r.Qual == QualBoth && r.Value != null && r.Value.T == NT.Num).ToList();
                long v;
                if (hits.Count != 1 || !long.TryParse(hits[0].Value.Raw, NumberStyles.AllowLeadingSign, Inv, out v)) continue;
                if (grid == null) grid = QuickGroup("Trophy counters (experimental)");
                rows.Add(Tuple.Create(t, hits[0], QuickField(grid, t.Label + (t.Total > 0 ? " (of " + t.Total + ")" : ""), v.ToString(Inv)), v));
            }
            if (grid == null) return;
            grid.Note("A save can't unlock a trophy by itself: the game awards it while you play. Set a counter one short of its target, load the save and do the last one in the game. Whether the game also awards a trophy for a counter that is already at its target when the save loads isn't known. Save Garage tested on a PS5 that the game keeps edited counters and counts on from them. The 100% checklist keeps its own list of which stunts are done, so stunt counters don't change it. All stunts follows the four stunt types when you change them. Trophy sites such as PSNProfiles may flag trophies earned this way.");
            var oneShort = QuickButton("One short of each target", () =>
            {
                foreach (var r in rows)
                {
                    long cur;
                    if (r.Item1.Total <= 0 || r.Item1.Name == "totalstunts") continue;
                    if (!long.TryParse((r.Item3.Text ?? "").Trim(), NumberStyles.AllowLeadingSign, Inv, out cur) || cur < r.Item1.Total - 1) r.Item3.Text = (r.Item1.Total - 1).ToString(Inv);
                }
                SetStatus("Filled in one short of each known target (a counter already at or past it is kept). Press Apply counters to write them.");
            });
            var apply = QuickButton("Apply counters", () =>
            {
                var want = new Dictionary<TrophyCounter, long>();
                foreach (var r in rows)
                {
                    long v; int max = r.Item1.Total > 0 ? r.Item1.Total : TrophyCounterMax;
                    string text = (r.Item3.Text ?? "").Trim().Replace(",", "").Replace(".", "");
                    if (!long.TryParse(text, NumberStyles.None, Inv, out v) || v > max && v != r.Item4)
                    { SetStatus(r.Item1.Label + ": enter a whole number from 0 to " + max + ".", true); r.Item3.Focus(); return; }
                    want[r.Item1] = v;
                }
                // All stunts = the four stunt types: if it wasn't changed by hand, move it by the same amount they moved
                var total = rows.FirstOrDefault(r => r.Item1.Name == "totalstunts");
                if (total != null && want[total.Item1] == total.Item4)
                {
                    long delta = rows.Where(r => r.Item1.Cat == "stuntscompleted" && r.Item1.Name != "totalstunts").Sum(r => want[r.Item1] - r.Item4);
                    want[total.Item1] = Math.Max(0, Math.Min(total.Item1.Total, total.Item4 + delta));
                }
                var changed = new List<string>();
                string warn;
                foreach (var r in rows)
                {
                    long v = want[r.Item1];
                    if (v == r.Item4) continue;
                    if (!Commit(r.Item2.Value, r.Item2.Block, r.Item2.Path, v.ToString(Inv), out warn)) return;
                    changed.Add(r.Item1.Label + " " + r.Item4 + "→" + v);
                }
                AfterQuick(changed.Count == 0 ? "No counter change." : "Counters: " + string.Join(", ", changed) + ".");
            });
            Buttons(grid, apply, oneShort);
        }

        // ------------------------------------------------------------------ money, ammo and guns (layout from Save Garage's research, see Inventory.cs)
        static bool ParseAmount(string text, out long v)
        {
            v = 0;
            text = text ?? "";
            var digits = new string(text.Where(char.IsDigit).ToArray());     // allow 1,000,000 / 1.000.000 / 1 000 000
            return digits.Length > 0 && digits.Length <= 12 && text.IndexOf('-') < 0 && long.TryParse(digits, NumberStyles.None, Inv, out v);
        }

        void RenderMoney()
        {
            List<MoneyAccount> accounts;
            try { accounts = Money.Scan(save); } catch (Exception ex) { accounts = new List<MoneyAccount>(); SetStatus("Money: " + ex.Message, true); }
            if (accounts.Count == 0) return;
            var grid = QuickGroup("Money");
            var fields = new List<Tuple<MoneyAccount, TextBox>>();
            foreach (var a in accounts.OrderBy(x => x.Kind == MoneyKind.Cash ? 0 : x.Kind == MoneyKind.Checking ? 1 : 2).ThenBy(x => x.Inv))
            {
                string label = a.Kind == MoneyKind.Cash ? a.Label : a.Label + " (shared)";
                fields.Add(Tuple.Create(a, QuickField(grid, label, a.Value.ToString("N0", Inv))));
                grid.Note("max " + a.Max.ToString("N0", Inv) + (a.Stuck > 0 ? ". " + a.Stuck.ToString("N0", Inv) + " sits in savings boxes under checking, which the game can't spend; Apply moves it." : ""));
            }
            var noCash = new[] { "Lucia", "Jason" }.Where(who => !accounts.Any(a => a.Kind == MoneyKind.Cash && a.Label.StartsWith(who))).ToList();
            if (noCash.Count > 0)
                grid.Note(string.Join(" and ", noCash) + (noCash.Count > 1 ? " carry" : " carries") + " no cash in this save, so there is no cash row to set (the game adds one when they get cash).");
            grid.Note("Money is stored as items in the inventory. Apply also updates the stat copies (262, 274, 275, 265) and the newest ledger entry, so BuckMe and the stats agree. Large bank amounts are stored as extra 85,000 stacks, the way the game does it.");
            var apply = new Button { Content = "Apply money" };
            apply.Click += async (s, e) =>
            {
                var plan = new List<Tuple<MoneyAccount, long>>();
                foreach (var f in fields)
                {
                    long v;
                    if (!ParseAmount(f.Item2.Text, out v)) { SetStatus(f.Item1.Label + ": enter a whole amount, 0 or more.", true); f.Item2.Focus(); return; }
                    if (v > f.Item1.Max) { SetStatus(f.Item1.Label + " can hold at most " + f.Item1.Max.ToString("N0", Inv) + " in this save.", true); f.Item2.Focus(); return; }
                    if (v != f.Item1.Value || f.Item1.Stuck > 0) plan.Add(Tuple.Create(f.Item1, v));
                }
                if (plan.Count == 0) { SetStatus("No money change."); return; }
                var log = new ModLog(mods); var report = new List<string>();
                string error = null;
                try { foreach (var p in plan) report.AddRange(Money.Set(save, p.Item1, p.Item2, log)); }
                catch (Exception ex) { error = ex.Message; }
                AfterStructural(report.Count > 0 ? string.Join("; ", report) + "." : "No money change.");
                if (error != null) { SetStatus("Money: " + error, true); await Dialogs.Info(this, "Money", error); }
            };
            var max = QuickButton("Fill in the maximums", () => { foreach (var f in fields) f.Item2.Text = f.Item1.Max.ToString("N0", Inv); });
            Buttons(grid, apply, max);
        }

        void RenderAmmo()
        {
            List<AmmoRow> rows;
            try { rows = Ammo.Find(save); } catch { rows = new List<AmmoRow>(); }
            if (rows.Count == 0) return;
            var grid = QuickGroup("Ammo");
            var fields = new List<Tuple<AmmoRow, TextBox>>();
            foreach (var a in rows.OrderBy(x => x.Inv).ThenBy(x => x.Label))
                fields.Add(Tuple.Create(a, QuickField(grid, (a.Inv == 0 ? "Lucia" : "Jason") + " · " + a.Label + (a.Full > 0 ? " (full " + a.Full + ")" : ""), a.Value.ToString(Inv))));
            grid.Note("Rounds each character carries. A full load is the most the game sells; up to " + Ammo.Max + " can be written, but amounts above a full load are untested.");
            var apply = QuickButton("Apply ammo", () =>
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
                string error = null;
                try { foreach (var p in plan) Ammo.Set(save, p.Item1, p.Item2, log); }
                catch (Exception ex) { error = ex.Message; }
                AfterStructural("Ammo updated (" + plan.Count + " type(s)).");
                if (error != null) SetStatus("Ammo: " + error, true);
            });
            var full = QuickButton("Fill to full load", () => { foreach (var f in fields) { long v; if (f.Item1.Full > 0 && (!ParseAmount(f.Item2.Text, out v) || v < f.Item1.Full)) f.Item2.Text = f.Item1.Full.ToString(Inv); } });
            Buttons(grid, apply, full);
        }

        void RenderGuns()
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
            var grid = QuickGroup("Guns (experimental)");
            var lists = new List<Tuple<Inventory, List<CheckBox>, List<GunOffer>>>();
            foreach (var inv in invs)
            {
                List<GunOffer> offers;
                try { offers = Guns.Offers(save, inv.Index, sources); } catch (Exception ex) { SetStatus("Guns: " + ex.Message, true); offers = new List<GunOffer>(); }
                var owned = Guns.OwnedNames(inv);
                var head = new TextBlock { Text = inv.Who + " has " + owned.Count + " guns. " + (offers.Count == 0 ? "No other gun was found in the open saves." : "Guns from the open saves " + (inv.Index == 0 ? "she" : "he") + " doesn't have:"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 2) };
                if (owned.Count > 0) ToolTip.SetTip(head, string.Join("\n", owned));
                grid.Span(head);
                if (offers.Count == 0) continue;
                var boxes = new List<CheckBox>();
                var stack = new StackPanel();
                foreach (var o in offers)
                {
                    var cb = new CheckBox { Content = o.Label + "   (copy from " + o.From + ")", MinHeight = 26, Padding = new Thickness(6, 0, 0, 0) };
                    boxes.Add(cb); stack.Children.Add(cb);
                }
                grid.Span(new Border { Child = new ScrollViewer { Content = stack, MaxHeight = 190 }, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 2) });
                lists.Add(Tuple.Create(inv, boxes, offers));
            }
            grid.Note("Each gun is copied from a save that has it: the weapon with its kit and parts, set up the way the game writes a gun it gives you. Grenades and sticky bombs come with their first few. Not tested on a PS5 yet, and the gun isn't marked as discovered in the compendium. Keep the .bak.");
            if (lists.Count == 0) return;
            var add = new Button { Content = "Add checked guns" };
            add.Click += async (s, e) =>
            {
                var log = new ModLog(mods); var done = new List<string>(); int rows = 0;
                string error = null;
                try
                {
                    foreach (var l in lists)
                    {
                        var added = new List<string>();
                        for (int i = 0; i < l.Item2.Count; i++)
                        {
                            if (l.Item2[i].IsChecked != true) continue;
                            int n = Guns.Add(save, l.Item1.Index, l.Item3[i], log);
                            if (n > 0) { rows += n; added.Add(l.Item3[i].Label); }
                        }
                        if (added.Count > 0) done.Add(l.Item1.Who + ": " + string.Join(", ", added));
                    }
                }
                catch (Exception ex) { error = ex.Message; }
                AfterStructural(done.Count == 0 ? "No gun added." : "Added " + string.Join("; ", done) + " (" + rows + " rows).");
                if (error != null) { SetStatus("Guns: " + error, true); await Dialogs.Info(this, "Guns", error); }
            };
            var all = QuickButton("Check all", () => { foreach (var l in lists) foreach (var cb in l.Item2) cb.IsChecked = true; });
            Buttons(grid, add, all);
        }

        /// <summary>After an edit that may have added rows: rebuild the tree (array sizes changed) and every view.</summary>
        void AfterStructural(string msg)
        {
            stats = null;
            UpdateActions();
            if (currentBlock >= 0) SelectBlock(currentBlock);
            RenderBlocks(); RenderQuick();
            if (SelectedTab == "Stats") RenderStats();
            SetStatus(msg);
        }

        void AfterQuick(string msg)
        {
            foreach (var tn in tree.Items.OfType<TreeViewItem>()) RefreshRec(tn);
            RenderBlocks(); UpdateActions(); RenderQuick(); ShowEditor(tree.SelectedItem as TreeViewItem);
            SetStatus(msg);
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
    }
}
