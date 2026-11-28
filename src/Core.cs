// GTA6 Save Editor - core: JSAV/ASAV containers and a raw-preserving JSON model.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace Gta6SaveEditor
{
    public enum NT { Obj, Arr, Num, Str, Bool, Null }

    /// <summary>JSON node that keeps the exact source text of every scalar and the order (and duplicates) of object keys.</summary>
    public sealed class JNode
    {
        public NT T;
        public List<string> KeyRaw;   // objects: raw key text including quotes
        public List<string> Keys;     // objects: decoded keys
        public List<JNode> Items;     // objects and arrays
        public string Raw;            // scalars: exact text
        public int Pos = -1, SrcLen;  // scalars: where the text was in the parsed source (used to splice edits into formatted files)

        public bool IsContainer { get { return T == NT.Obj || T == NT.Arr; } }
        public int Count { get { return Items == null ? 0 : Items.Count; } }
        public int IndexOfKey(string k) { return Keys == null ? -1 : Keys.IndexOf(k); }
        public JNode Get(string k) { int i = IndexOfKey(k); return i < 0 ? null : Items[i]; }
    }

    public static class Json
    {
        public static JNode Parse(string text)
        {
            int i = 0, n = text.Length;
            Func<string, Exception> err = m => new FormatException(m + " at offset " + i);
            Action ws = () => { while (i < n) { char c = text[i]; if (c == ' ' || c == '\t' || c == '\n' || c == '\r') i++; else break; } };
            Func<string> str = () =>
            {
                int s = i; i++;
                while (i < n)
                {
                    char c = text[i];
                    if (c == '"') { i++; return text.Substring(s, i - s); }
                    i += c == '\\' ? 2 : 1;
                }
                throw err("Unterminated string");
            };
            Func<JNode> value = null;
            value = () =>
            {
                ws();
                if (i >= n) throw err("Unexpected end");
                char c = text[i];
                if (c == '{')
                {
                    i++;
                    var o = new JNode { T = NT.Obj, KeyRaw = new List<string>(), Keys = new List<string>(), Items = new List<JNode>() };
                    ws();
                    if (i < n && text[i] == '}') { i++; return o; }
                    for (;;)
                    {
                        ws();
                        if (i >= n || text[i] != '"') throw err("Expected key");
                        string r = str();
                        o.KeyRaw.Add(r);
                        o.Keys.Add(DecodeString(r));
                        ws();
                        if (i >= n || text[i] != ':') throw err("Expected ':'");
                        i++;
                        o.Items.Add(value());
                        ws();
                        if (i < n && text[i] == ',') { i++; continue; }
                        if (i < n && text[i] == '}') { i++; return o; }
                        throw err("Expected ',' or '}'");
                    }
                }
                if (c == '[')
                {
                    i++;
                    var a = new JNode { T = NT.Arr, Items = new List<JNode>() };
                    ws();
                    if (i < n && text[i] == ']') { i++; return a; }
                    for (;;)
                    {
                        a.Items.Add(value());
                        ws();
                        if (i < n && text[i] == ',') { i++; continue; }
                        if (i < n && text[i] == ']') { i++; return a; }
                        throw err("Expected ',' or ']'");
                    }
                }
                int p0 = i;
                if (c == '"') { var sn = new JNode { T = NT.Str, Raw = str(), Pos = p0 }; sn.SrcLen = sn.Raw.Length; return sn; }
                if (string.CompareOrdinal(text, i, "true", 0, 4) == 0) { i += 4; return new JNode { T = NT.Bool, Raw = "true", Pos = p0, SrcLen = 4 }; }
                if (string.CompareOrdinal(text, i, "false", 0, 5) == 0) { i += 5; return new JNode { T = NT.Bool, Raw = "false", Pos = p0, SrcLen = 5 }; }
                if (string.CompareOrdinal(text, i, "null", 0, 4) == 0) { i += 4; return new JNode { T = NT.Null, Raw = "null", Pos = p0, SrcLen = 4 }; }
                int st = i;
                if (i < n && text[i] == '-') i++;
                while (i < n && char.IsDigit(text[i])) i++;
                if (i < n && text[i] == '.') { i++; while (i < n && char.IsDigit(text[i])) i++; }
                if (i < n && (text[i] == 'e' || text[i] == 'E'))
                {
                    i++;
                    if (i < n && (text[i] == '+' || text[i] == '-')) i++;
                    while (i < n && char.IsDigit(text[i])) i++;
                }
                if (i == st || (i == st + 1 && text[st] == '-')) throw err("Unexpected character '" + c + "'");
                return new JNode { T = NT.Num, Raw = text.Substring(st, i - st), Pos = st, SrcLen = i - st };
            };
            var root = value();
            ws();
            if (i < n) throw err("Unexpected data after JSON");
            return root;
        }

        public static string DecodeString(string raw)
        {
            if (raw.IndexOf('\\') < 0) return raw.Substring(1, raw.Length - 2);
            var sb = new StringBuilder();
            for (int i = 1; i < raw.Length - 1; i++)
            {
                char c = raw[i];
                if (c != '\\') { sb.Append(c); continue; }
                char e = raw[++i];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(raw.Substring(i + 1, 4), 16)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
            return sb.ToString();
        }

        public static string EncodeString(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        public static void Write(JNode n, StringBuilder sb)
        {
            switch (n.T)
            {
                case NT.Obj:
                    sb.Append('{');
                    for (int j = 0; j < n.Items.Count; j++)
                    {
                        if (j > 0) sb.Append(',');
                        sb.Append(n.KeyRaw[j]).Append(':');
                        Write(n.Items[j], sb);
                    }
                    sb.Append('}');
                    break;
                case NT.Arr:
                    sb.Append('[');
                    for (int j = 0; j < n.Items.Count; j++)
                    {
                        if (j > 0) sb.Append(',');
                        Write(n.Items[j], sb);
                    }
                    sb.Append(']');
                    break;
                default: sb.Append(n.Raw); break;
            }
        }

        public static string Stringify(JNode n) { var sb = new StringBuilder(); Write(n, sb); return sb.ToString(); }

        /// <summary>Copies the original text and replaces only the scalars whose value changed, so formatting stays as it was.</summary>
        public static string Splice(string src, JNode root)
        {
            var changed = new List<JNode>();
            var stack = new Stack<JNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n.IsContainer) { foreach (var x in n.Items) stack.Push(x); continue; }
                if (n.Pos < 0) throw new InvalidOperationException("Value has no source position.");
                if (n.Raw.Length != n.SrcLen || string.CompareOrdinal(src, n.Pos, n.Raw, 0, n.SrcLen) != 0) changed.Add(n);
            }
            changed.Sort((a, b) => a.Pos.CompareTo(b.Pos));
            var sb = new StringBuilder(src.Length + 64);
            int at = 0;
            foreach (var n in changed) { sb.Append(src, at, n.Pos - at).Append(n.Raw); at = n.Pos + n.SrcLen; }
            return sb.Append(src, at, src.Length - at).ToString();
        }

        public static void Pretty(JNode n, string ind, StringBuilder sb)
        {
            if (n.T == NT.Obj)
            {
                if (n.Items.Count == 0) { sb.Append("{}"); return; }
                string ni = ind + "  ";
                sb.Append("{\n");
                for (int j = 0; j < n.Items.Count; j++)
                {
                    sb.Append(ni).Append(n.KeyRaw[j]).Append(": ");
                    Pretty(n.Items[j], ni, sb);
                    sb.Append(j < n.Items.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(ind).Append('}');
            }
            else if (n.T == NT.Arr)
            {
                if (n.Items.Count == 0) { sb.Append("[]"); return; }
                if (n.Items.All(x => !x.IsContainer)) { sb.Append('[').Append(string.Join(", ", n.Items.Select(x => x.Raw))).Append(']'); return; }
                string ni = ind + "  ";
                sb.Append("[\n");
                for (int j = 0; j < n.Items.Count; j++)
                {
                    sb.Append(ni);
                    Pretty(n.Items[j], ni, sb);
                    sb.Append(j < n.Items.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(ind).Append(']');
            }
            else sb.Append(n.Raw);
        }
    }

    public static class Hash
    {
        /// <summary>RAGE "joaat" (Jenkins one-at-a-time) of the lower-cased UTF-8 string.</summary>
        public static uint Joaat(string s)
        {
            uint h = 0;
            foreach (byte b in Encoding.UTF8.GetBytes(s.ToLowerInvariant()))
            {
                h += b; h += h << 10; h ^= h >> 6;
            }
            h += h << 3; h ^= h >> 11; h += h << 15;
            return h;
        }
        public static string Hex8(uint h) { return "0x" + h.ToString("x8"); }
        public static bool IsHashKey(string k)
        {
            if (k.Length != 11 || !k.StartsWith("$0x")) return false;
            for (int i = 3; i < 11; i++) if (!Uri.IsHexDigit(k[i])) return false;
            return true;
        }
        public static uint KeyHash(string k) { return uint.Parse(k.Substring(3), NumberStyles.HexNumber); }
    }

    public sealed class Block
    {
        public int Index;        // position in file order
        public int Group;        // 0 = code, 1 = script
        public int GroupIndex;
        public JNode Node;       // {"$0xTAG": {"$0xHASH": inner}}
        public JNode Inner;      // the block's data object
        public uint? Hash;
        public string GroupName { get { return Group == 0 ? "Code" : "Script"; } }
    }

    public sealed class HeaderEntry { public uint Hash, U1, U2, Offset, Size; }

    public enum SaveKind { Jsav, AsavJson, AsavBinary, PlainJson }

    public sealed class SaveFile
    {
        public static readonly string[] Groups = { "CodeSaveBlocks", "ScriptSaveBlocks" };

        public string Path;
        public SaveKind Kind;
        public byte[] Original;
        public uint Version = 3;
        public int TailAlign = 4;
        public int TailExtra;       // zero bytes after the aligned end, kept as they were
        public List<HeaderEntry> Entries = new List<HeaderEntry>();
        public JNode Root;
        public List<Block> Blocks = new List<Block>();
        public bool RoundTrip;
        public List<string> Warnings = new List<string>();
        public string AsavTitle, AsavName;
        public uint AsavType, AsavTimestamp, AsavCheck;
        public byte[] AsavPayload;
        public int AsavHeaderSize = 0x170;
        public string SourceText;   // ASAV JSON payload as text (edits are spliced into it)

        public bool Editable { get { return true; } }
        public bool IsAsav { get { return Kind == SaveKind.AsavJson || Kind == SaveKind.AsavBinary; } }

        /// <summary>Short description for the file list.</summary>
        public string KindLabel
        {
            get
            {
                switch (Kind)
                {
                    case SaveKind.Jsav: return "story save";
                    case SaveKind.AsavJson: return AsavTitle ?? "settings";
                    case SaveKind.AsavBinary: return (AsavTitle ?? "profile") + " (binary)";
                    default: return "JSON export";
                }
            }
        }

        public static SaveFile Load(string path) { return Load(File.ReadAllBytes(path), path); }

        /// <summary>Every JSAV/ASAV file under a folder (recursively), story saves first. Skips backups, sce_sys and the tool's encrypted chives.dat.</summary>
        public static List<string> FindSaveFiles(string dir) { List<string> enc; return FindSaveFiles(dir, out enc); }

        /// <summary>PS4/PS5 save filesystem image ("sdimg_…" copied straight off the console): PFS magic 0x01332A0B at offset 8.</summary>
        public static bool IsPfsImage(byte[] d) { return d.Length >= 0x40 && BitConverter.ToUInt32(d, 8) == 0x01332A0B && BitConverter.ToUInt32(d, 12) == 0; }

        public const string PfsMessage = "This is an encrypted PS5 save image (a PFS image as copied straight off the console). " +
            "Its key stays on the PS5, so it cannot be read on a PC. Decrypt or export the save on the PS5 with your save tool first, " +
            "then open the decrypted folder (it contains SARC0000, memory.dat, Player, ...).";

        /// <summary>Same as FindSaveFiles, and also lists encrypted PS5 save images that were found (and skipped).</summary>
        public static List<string> FindSaveFiles(string dir, out List<string> encrypted)
        {
            encrypted = new List<string>();
            var found = new List<Tuple<int, string>>();
            if (!Directory.Exists(dir)) throw new IOException("The folder does not exist: " + dir);
            // Walk folder by folder so one unreadable subfolder does not stop the scan; stop after 20,000 files.
            var files = new List<string>();
            var pending = new Stack<string>();
            pending.Push(dir);
            while (pending.Count > 0 && files.Count < 20000)
            {
                string cur = pending.Pop();
                try { files.AddRange(Directory.GetFiles(cur)); } catch { }
                try { foreach (var sub in Directory.GetDirectories(cur)) pending.Push(sub); } catch { }
            }
            foreach (var f in files)
            {
                if (f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                if (f.IndexOf(System.IO.Path.DirectorySeparatorChar + "sce_sys" + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                try
                {
                    var fi = new FileInfo(f);
                    if (fi.Length < 16 || fi.Length > 64L * 1024 * 1024) continue;
                    var head = new byte[0x40];
                    int got;
                    using (var fs = File.OpenRead(f)) got = fs.Read(head, 0, head.Length);
                    string magic = Encoding.ASCII.GetString(head, 0, 4);
                    if (magic == "JSAV") found.Add(Tuple.Create(0, f));
                    else if (magic == "ASAV") found.Add(Tuple.Create(1, f));
                    else if (got == head.Length && IsPfsImage(head)) encrypted.Add(f);
                }
                catch { /* unreadable file: skip */ }
            }
            return found.OrderBy(t => t.Item1).ThenBy(t => System.IO.Path.GetFileName(t.Item2), StringComparer.OrdinalIgnoreCase).Select(t => t.Item2).ToList();
        }

        public static SaveFile Load(byte[] d, string path)
        {
            var s = new SaveFile { Path = path, Original = d };
            if (d.Length >= 8 && Encoding.ASCII.GetString(d, 0, 7) == "SLAYER1")
                throw new InvalidDataException("This is the export tool's encrypted container (chives.dat). Open the decrypted save next to it instead, for example SARC0000 or SARC0001.");
            if (IsPfsImage(d)) throw new InvalidDataException(PfsMessage);
            if (d.Length >= 16 && d[0] == 'J' && d[1] == 'S' && d[2] == 'A' && d[3] == 'V') s.LoadJsav(d);
            else if (d.Length >= 0x170 && d[0] == 'A' && d[1] == 'S' && d[2] == 'A' && d[3] == 'V') s.LoadAsav(d);
            else
            {
                string text = Encoding.UTF8.GetString(d).TrimStart('﻿');
                s.Kind = SaveKind.PlainJson;
                s.Root = Json.Parse(text);
                s.Warnings.Add("Opened as plain JSON. Saving writes a new JSAV file with a rebuilt header (version 3).");
                s.IndexBlocks();
            }
            return s;
        }

        void LoadJsav(byte[] d)
        {
            Kind = SaveKind.Jsav;
            Version = BitConverter.ToUInt32(d, 4);
            if (Version != 3) Warnings.Add("JSAV version " + Version + " (the editor was built for version 3). Check edits carefully.");
            uint nc = BitConverter.ToUInt32(d, 8), ns = BitConverter.ToUInt32(d, 12);
            long total = (long)nc + ns;
            if (16 + total * 20 > d.Length) throw new InvalidDataException("JSAV header lists more blocks than the file can hold.");
            for (int e = 0; e < total; e++)
            {
                int o = 16 + e * 20;
                Entries.Add(new HeaderEntry { Hash = BitConverter.ToUInt32(d, o), U1 = BitConverter.ToUInt32(d, o + 4), U2 = BitConverter.ToUInt32(d, o + 8), Offset = BitConverter.ToUInt32(d, o + 12), Size = BitConverter.ToUInt32(d, o + 16) });
            }
            int js = Align((int)(16 + total * 20), 16);
            while (js < d.Length && d[js] != '{') js++;
            int end = Array.IndexOf(d, (byte)0, js);
            if (end < 0) end = d.Length;
            Root = Json.Parse(Encoding.UTF8.GetString(d, js, end - js));
            // The file ends with a zero byte plus padding: story slots pad to 4 bytes, memory.dat to 16. Keep whichever this file uses.
            TailAlign = 4; TailExtra = 0;
            bool aligned = false;
            foreach (int a in new[] { 16, 8, 4 }) if (d.Length == Align(end + 1, a)) { TailAlign = a; aligned = true; break; }
            // Some saves carry extra zero bytes after that (one story slot had 16 more). Keep them, as long as they are zeros.
            if (!aligned && d.Length > Align(end + 1, 4) && d.Length - Align(end + 1, 4) <= 65536)
            {
                bool zeros = true;
                for (int i = end; i < d.Length && zeros; i++) zeros = d[i] == 0;
                if (zeros) TailExtra = d.Length - Align(end + 1, 4);
            }
            IndexBlocks();
            if (Blocks.Count != Entries.Count) Warnings.Add("Header lists " + Entries.Count + " blocks but the JSON has " + Blocks.Count + ".");
            else for (int b = 0; b < Blocks.Count; b++)
                    if (Blocks[b].Hash.HasValue && Blocks[b].Hash.Value != Entries[b].Hash)
                        Warnings.Add("Block " + b + " hash " + Hash.Hex8(Blocks[b].Hash.Value) + " differs from header " + Hash.Hex8(Entries[b].Hash) + ".");
            byte[] rebuilt = Build();
            RoundTrip = rebuilt.Length == d.Length && rebuilt.SequenceEqual(d);
            if (!RoundTrip) Warnings.Add("An unedited rebuild is not byte-identical to the original. Edited saves may still load, but test carefully.");
        }

        void LoadAsav(byte[] d)
        {
            AsavType = BitConverter.ToUInt32(d, 8);
            int hdr = (int)BitConverter.ToUInt32(d, 0x14);
            if (hdr <= 0 || hdr > d.Length) hdr = 0x170;
            AsavTimestamp = BitConverter.ToUInt32(d, 0x20);
            AsavTitle = Encoding.Unicode.GetString(d, 0x28, 0x100).Split('\0')[0];
            AsavName = Encoding.ASCII.GetString(d, 0x128, 0x38).Split('\0')[0];
            AsavCheck = BitConverter.ToUInt32(d, 0x160);
            AsavHeaderSize = hdr;
            AsavPayload = d.Skip(hdr).ToArray();
            int p = 0;
            while (p < AsavPayload.Length && (AsavPayload[p] == ' ' || AsavPayload[p] == '\r' || AsavPayload[p] == '\n' || AsavPayload[p] == '\t')) p++;
            Warnings.Add("ASAV file: the 32-bit value at 0x160 looks like a checksum with an unknown algorithm. Saving keeps it unchanged, so the game may reject an edited file (a .bak backup is made).");
            if (p < AsavPayload.Length && AsavPayload[p] == '{')
            {
                Kind = SaveKind.AsavJson;
                SourceText = Encoding.UTF8.GetString(AsavPayload);
                Root = Json.Parse(SourceText);
            }
            else
            {
                // Binary payload: show it as little-endian 32-bit words up to the last non-zero word (plus a few spare words).
                Kind = SaveKind.AsavBinary;
                int words = AsavPayload.Length / 4, last = -1;
                for (int w = 0; w < words; w++) if (BitConverter.ToUInt32(AsavPayload, w * 4) != 0) last = w;
                int show = Math.Min(words, last + 1 + 8);
                Root = new JNode { T = NT.Obj, KeyRaw = new List<string>(), Keys = new List<string>(), Items = new List<JNode>() };
                for (int w = 0; w < show; w++)
                {
                    string k = "0x" + (hdr + w * 4).ToString("X4");
                    Root.Keys.Add(k); Root.KeyRaw.Add("\"" + k + "\"");
                    Root.Items.Add(new JNode { T = NT.Num, Raw = BitConverter.ToUInt32(AsavPayload, w * 4).ToString(CultureInfo.InvariantCulture) });
                }
            }
            Blocks.Add(new Block { Index = 0, Group = 0, GroupIndex = 0, Node = Root, Inner = Root });
            byte[] rebuilt = Build();
            RoundTrip = rebuilt.SequenceEqual(d);
            if (!RoundTrip) Warnings.Add("An unedited rebuild is not byte-identical to the original.");
        }

        byte[] BuildAsav()
        {
            byte[] payload;
            if (Kind == SaveKind.AsavJson) payload = new UTF8Encoding(false).GetBytes(Json.Splice(SourceText, Root));
            else
            {
                payload = (byte[])AsavPayload.Clone();
                for (int w = 0; w < Root.Count; w++)
                {
                    BigInteger v = BigInteger.Parse(Root.Items[w].Raw, CultureInfo.InvariantCulture);
                    if (v < 0 || v > uint.MaxValue) throw new InvalidDataException("Word " + Root.Keys[w] + " must be between 0 and 4294967295.");
                    BitConverter.GetBytes((uint)v).CopyTo(payload, w * 4);
                }
            }
            var outb = new byte[AsavHeaderSize + payload.Length];
            Array.Copy(Original, outb, AsavHeaderSize);
            payload.CopyTo(outb, AsavHeaderSize);
            // Both size fields hold the total file length; keep them in step if the length changes.
            if (BitConverter.ToUInt32(Original, 0x1C) == (uint)Original.Length) Put(outb, 0x1C, (uint)outb.Length);
            if (AsavHeaderSize >= 0x170 && BitConverter.ToUInt64(Original, 0x168) == (ulong)Original.Length) BitConverter.GetBytes((ulong)outb.Length).CopyTo(outb, 0x168);
            return outb;
        }

        void IndexBlocks()
        {
            if (Root.T != NT.Obj) throw new InvalidDataException("Save root is not a JSON object.");
            int idx = 0;
            for (int g = 0; g < Groups.Length; g++)
            {
                var arr = Root.Get(Groups[g]);
                if (arr == null || arr.T != NT.Arr) throw new InvalidDataException("Missing \"" + Groups[g] + "\": this is not a GTA6 JSAV save.");
                for (int b = 0; b < arr.Items.Count; b++)
                {
                    var node = arr.Items[b];
                    var blk = new Block { Index = idx++, Group = g, GroupIndex = b, Node = node, Hash = BlockHash(node) };
                    blk.Inner = blk.Hash.HasValue ? node.Items[0].Items[0] : node;
                    Blocks.Add(blk);
                }
            }
        }

        public static uint? BlockHash(JNode b)
        {
            if (b != null && b.T == NT.Obj && b.Count == 1 && b.Items[0].T == NT.Obj && b.Items[0].Count == 1 && Hash.IsHashKey(b.Items[0].Keys[0]))
                return Hash.KeyHash(b.Items[0].Keys[0]);
            return null;
        }

        static int Align(int x, int a) { return (x + a - 1) / a * a; }

        /// <summary>Serialises the JSON compactly (as the game writes it) and rebuilds the JSAV block table.</summary>
        public byte[] Build()
        {
            if (IsAsav) return BuildAsav();
            var sb = new StringBuilder();
            var enc = new UTF8Encoding(false);
            var offs = new List<Tuple<Block, int, int>>();
            int pos = 0;
            Action<string> emit = s => { sb.Append(s); pos += enc.GetByteCount(s); };
            emit("{");
            for (int g = 0; g < Root.Count; g++)
            {
                if (g > 0) emit(",\r\n");
                emit(Root.KeyRaw[g] + ":");
                var arr = Root.Items[g];
                int gi = Array.IndexOf(Groups, Root.Keys[g]);
                if (arr.T != NT.Arr || gi < 0) { emit(Json.Stringify(arr)); continue; }
                emit("[\r\n");
                for (int b = 0; b < arr.Items.Count; b++)
                {
                    if (b > 0) emit(",\r\n");
                    string s = Json.Stringify(arr.Items[b]);
                    var blk = Blocks.First(x => x.Node == arr.Items[b]);
                    offs.Add(Tuple.Create(blk, pos, enc.GetByteCount(s)));
                    emit(s);
                }
                emit("]");
            }
            emit("\r\n}");
            byte[] json = enc.GetBytes(sb.ToString());
            var ordered = offs.OrderBy(t => t.Item1.Group).ThenBy(t => t.Item1.GroupIndex).ToList();
            int nc = ordered.Count(t => t.Item1.Group == 0), ns = ordered.Count - nc;
            int js = Align(16 + ordered.Count * 20, 16);
            var outb = new byte[Align(js + json.Length + 1, TailAlign) + TailExtra];
            Encoding.ASCII.GetBytes("JSAV").CopyTo(outb, 0);
            Put(outb, 4, Version); Put(outb, 8, (uint)nc); Put(outb, 12, (uint)ns);
            for (int e = 0; e < ordered.Count; e++)
            {
                var t = ordered[e];
                uint? h = t.Item1.Hash;
                HeaderEntry orig = e < Entries.Count && (!h.HasValue || Entries[e].Hash == h.Value) ? Entries[e]
                                 : (h.HasValue ? Entries.FirstOrDefault(x => x.Hash == h.Value) : null);
                int o = 16 + e * 20;
                Put(outb, o, h ?? (orig != null ? orig.Hash : 0));
                Put(outb, o + 4, orig != null ? orig.U1 : 1);
                Put(outb, o + 8, orig != null ? orig.U2 : 0);
                Put(outb, o + 12, (uint)(js + t.Item2));
                Put(outb, o + 16, (uint)t.Item3);
            }
            json.CopyTo(outb, js);
            return outb;
        }

        static void Put(byte[] b, int o, uint v) { BitConverter.GetBytes(v).CopyTo(b, o); }

        public string ExportJson()
        {
            var sb = new StringBuilder();
            Json.Pretty(Root, "", sb);
            return sb.Append('\n').ToString();
        }
    }

    /// <summary>One entry of the game's stat tables: a three-part hashed name (category, name, qualifier) and its value.</summary>
    public sealed class StatRow
    {
        public int Block;
        public int[] Path;          // path from the block's inner object to the value
        public string Type;         // int_array, float_array, int64_array, bool, ...
        public uint Cat, Name, Qual;
        public int Id, Owner;        // the raw category index (the stat id) and qualifier index (1 = Lucia, 2 = Jason, 0 = both)
        public JNode Value;
    }

    /// <summary>
    /// Decodes the stat tables (block 0x0635cbd9 in the saves seen so far). Each table object has four parallel arrays:
    /// three indices into three hash pools (category, name, qualifier) and the values, one table per value type.
    /// </summary>
    public static class Stats
    {
        const string ColCat = "$0x92f37a48", ColName = "$0x4d20ff5b", ColQual = "$0x46be9d78", ColValue = "$0x450ce2f0";
        const string PoolCat = "$0x50983a95", PoolName = "$0x592f1d24", PoolQual = "$0xe93457ea";

        static JNode DataArray(JNode n, out int dataIdx)
        {
            dataIdx = -1;
            if (n == null) return null;
            if (n.T == NT.Arr) return n;
            if (n.T == NT.Obj) { dataIdx = n.IndexOfKey("$data"); if (dataIdx >= 0 && n.Items[dataIdx].T == NT.Arr) return n.Items[dataIdx]; }
            return null;
        }

        static bool TryU32(JNode n, out uint v)
        {
            v = 0; long l;
            if (n == null || n.T != NT.Num || !long.TryParse(n.Raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return false;
            v = unchecked((uint)l); return true;
        }

        public static List<StatRow> Find(SaveFile s)
        {
            var rows = new List<StatRow>();
            if (s == null || s.Kind == SaveKind.AsavBinary) return rows;
            foreach (var b in s.Blocks)
            {
                var inner = b.Inner;
                if (inner == null || inner.T != NT.Obj) continue;
                int d;
                JNode pc = DataArray(inner.Get(PoolCat), out d), pn = DataArray(inner.Get(PoolName), out d), pq = DataArray(inner.Get(PoolQual), out d);
                if (pc == null || pn == null || pq == null) continue;
                for (int t = 0; t < inner.Count; t++)
                {
                    var tab = inner.Items[t];
                    if (tab.T != NT.Obj) continue;
                    int vi = tab.IndexOfKey(ColValue);
                    JNode cc = DataArray(tab.Get(ColCat), out d), cn = DataArray(tab.Get(ColName), out d), cq = DataArray(tab.Get(ColQual), out d);
                    if (vi < 0 || cc == null || cn == null || cq == null) continue;
                    int dataIdx;
                    var vals = DataArray(tab.Items[vi], out dataIdx);
                    if (vals == null) continue;
                    string type = tab.Items[vi].T == NT.Obj && tab.Items[vi].Get("$content") != null ? Json.DecodeString(tab.Items[vi].Get("$content").Raw)
                                : (vals.Count > 0 && vals.Items[0].T == NT.Bool ? "bool" : "array");
                    int n = Math.Min(vals.Count, Math.Min(cc.Count, Math.Min(cn.Count, cq.Count)));
                    for (int i = 0; i < n; i++)
                    {
                        uint ic, iname, iq, hc, hn, hq;
                        if (!TryU32(cc.Items[i], out ic) || !TryU32(cn.Items[i], out iname) || !TryU32(cq.Items[i], out iq)) continue;
                        if (ic >= pc.Count || iname >= pn.Count || iq >= pq.Count) continue;
                        if (!TryU32(pc.Items[(int)ic], out hc) || !TryU32(pn.Items[(int)iname], out hn) || !TryU32(pq.Items[(int)iq], out hq)) continue;
                        var path = dataIdx >= 0 ? new[] { t, vi, dataIdx, i } : new[] { t, vi, i };
                        rows.Add(new StatRow { Block = b.Index, Path = path, Type = type, Cat = hc, Name = hn, Qual = hq, Id = (int)ic, Owner = (int)iq, Value = vals.Items[i] });
                    }
                }
            }
            return rows;
        }
    }

    /// <summary>Bitset fields: {"$bits": N, "$content": "int_array", "$data": [32-bit words]}. Bit i lives in word i/32, bit i%32 (lowest bit first).</summary>
    public static class Bits
    {
        public static bool IsBitset(JNode n)
        {
            if (n == null || n.T != NT.Obj) return false;
            var bits = n.Get("$bits"); var data = n.Get("$data");
            int nb;
            return bits != null && bits.T == NT.Num && int.TryParse(bits.Raw, out nb) && nb >= 0 && data != null && data.T == NT.Arr
                   && data.Items.All(x => x.T == NT.Num || (x.T == NT.Str && ValueRules.IsHashString(x.Raw)));
        }

        public static int Count(JNode n) { return int.Parse(n.Get("$bits").Raw, CultureInfo.InvariantCulture); }

        public static uint Word(JNode w)
        {
            if (w.T == NT.Str) return uint.Parse(Json.DecodeString(w.Raw).Substring(2), NumberStyles.HexNumber);
            return unchecked((uint)long.Parse(w.Raw, CultureInfo.InvariantCulture));
        }

        public static List<int> SetBits(JNode n)
        {
            var res = new List<int>();
            var data = n.Get("$data");
            for (int w = 0; w < data.Count; w++)
            {
                uint v = Word(data.Items[w]);
                for (int b = 0; b < 32; b++) if ((v >> b & 1) != 0) res.Add(w * 32 + b);
            }
            return res;
        }

        /// <summary>Parses "1, 4, 10-12" (or "none") into word values. Throws FormatException on bad input.</summary>
        public static uint[] Parse(string input, int bitCount, int words)
        {
            var res = new uint[words];
            string s = (input ?? "").Trim();
            if (s.Length == 0 || s.Equals("none", StringComparison.OrdinalIgnoreCase)) return res;
            foreach (var part in s.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int a, b;
                int dash = part.IndexOf('-', 1);
                if (dash > 0) { if (!int.TryParse(part.Substring(0, dash), out a) || !int.TryParse(part.Substring(dash + 1), out b)) throw new FormatException("Bad range '" + part + "'."); }
                else { if (!int.TryParse(part, out a)) throw new FormatException("'" + part + "' is not a bit number."); b = a; }
                if (a < 0 || b < a) throw new FormatException("Bad range '" + part + "'.");
                if (b >= bitCount || b >= words * 32) throw new FormatException("Bit " + b + " is out of range: this field has bits 0 to " + (Math.Min(bitCount, words * 32) - 1) + ".");
                for (int i = a; i <= b; i++) res[i / 32] |= 1u << (i % 32);
            }
            return res;
        }

        public static string Format(List<int> bits)
        {
            if (bits.Count == 0) return "none";
            var parts = new List<string>();
            for (int i = 0; i < bits.Count; )
            {
                int j = i;
                while (j + 1 < bits.Count && bits[j + 1] == bits[j] + 1) j++;
                parts.Add(j - i >= 2 ? bits[i] + "-" + bits[j] : (j > i ? bits[i] + ", " + bits[j] : bits[i].ToString()));
                i = j + 1;
            }
            return string.Join(", ", parts);
        }
    }

    /// <summary>Validates user input for a scalar and returns the new raw JSON text in the field's original style.</summary>
    public static class ValueRules
    {
        static readonly BigInteger I64Min = -(BigInteger.One << 63), U64End = BigInteger.One << 64;
        static readonly BigInteger I32Min = -(BigInteger.One << 31), U32End = BigInteger.One << 32;

        public static string Display(JNode n) { return n.T == NT.Str ? Json.DecodeString(n.Raw) : n.Raw; }

        public static bool IsHashString(string raw)
        {
            if (raw.Length < 5 || raw[0] != '"' || raw[1] != '0' || (raw[2] != 'x' && raw[2] != 'X')) return false;
            for (int i = 3; i < raw.Length - 1; i++) if (!Uri.IsHexDigit(raw[i])) return false;
            return true;
        }

        public static string Normalize(NT t, string origRaw, string input, out string warn)
        {
            warn = null;
            string s = (input ?? "").Trim();
            var inv = CultureInfo.InvariantCulture;
            if (t == NT.Num)
            {
                if (origRaw.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0)
                {
                    double f;
                    if (!double.TryParse(s, NumberStyles.Float, inv, out f) || double.IsNaN(f) || double.IsInfinity(f)) throw new FormatException("Not a number.");
                    if (Math.Abs(f) >= 1e21) throw new FormatException("Number out of range.");
                    int dot = origRaw.IndexOf('.');
                    int dec = 6;
                    if (dot >= 0) { dec = 0; for (int i = dot + 1; i < origRaw.Length && char.IsDigit(origRaw[i]); i++) dec++; }
                    return f.ToString("F" + dec, inv);
                }
                BigInteger v;
                if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && s.Length > 2 && s.Substring(2).All(Uri.IsHexDigit))
                    v = BigInteger.Parse("0" + s.Substring(2), NumberStyles.HexNumber, inv);
                else if (!BigInteger.TryParse(s, NumberStyles.AllowLeadingSign, inv, out v)) throw new FormatException("This field holds a whole number.");
                if (v < I64Min || v >= U64End) throw new FormatException("Number is outside the 64-bit range.");
                BigInteger ov = BigInteger.Parse(origRaw, inv);
                if (ov >= I32Min && ov < U32End && (v < I32Min || v >= U32End)) warn = "The new value does not fit in 32 bits, but the original did.";
                else if (ov > (BigInteger)int.MaxValue && v < 0) warn = "This field looks unsigned (a hash or ID), so a negative value may be invalid.";
                return v.ToString(inv);
            }
            if (t == NT.Str)
            {
                if (IsHashString(origRaw))
                {
                    string o = Json.DecodeString(origRaw);
                    string v = s;
                    if (!(v.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && v.Length > 2 && v.Substring(2).All(Uri.IsHexDigit)))
                    {
                        if (v.Length == 0) throw new FormatException("Enter 0x… or a name.");
                        v = Hash.Hex8(Hash.Joaat(v));   // a typed name is stored as its hash
                    }
                    int digits = o.Length - 2;
                    string body = v.Substring(2).TrimStart('0');
                    if (body.Length == 0) body = "0";
                    if (body.Length > digits) throw new FormatException("Too many hex digits (max " + digits + ").");
                    string od = o.Substring(2);
                    bool upper = od == od.ToUpperInvariant() && od.Any(c => c >= 'A' && c <= 'F');
                    body = body.PadLeft(digits, '0');
                    return Json.EncodeString("0x" + (upper ? body.ToUpperInvariant() : body.ToLowerInvariant()));
                }
                return Json.EncodeString(s);
            }
            if (t == NT.Bool)
            {
                string l = s.ToLowerInvariant();
                if (l == "true" || l == "1" || l == "yes") return "true";
                if (l == "false" || l == "0" || l == "no") return "false";
                throw new FormatException("Enter true or false.");
            }
            throw new FormatException("This value cannot be edited.");
        }
    }
}
