using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using AstralStation.Monitoring;

namespace AstralStation;

internal sealed partial class SteamLaunch
{
    internal sealed class Kv
    {
        internal sealed class Node(string key, string? value, int start, int valueStart, int end, int close, List<Node>? children)
        {
            public string Key = key; public string? Value = value; public int Start = start, ValueStart = valueStart, End = end, Close = close;
            public List<Node>? Children = children;
            public string? Get(string key) => Children?.SingleOrDefault(n => n.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value;
        }
        private readonly string text;
        private int position;
        private readonly List<Node> nodes;
        public Kv(string text) { this.text = text; nodes = Parse(false, 0); }
        private void White() { while (position < text.Length) { if (char.IsWhiteSpace(text[position]) || text[position] == '\uFEFF') { position++; continue; } if (text.AsSpan(position).StartsWith("//")) { while (position < text.Length && text[position] != '\n') position++; continue; } break; } }
        private string Token()
        {
            White(); if (position >= text.Length) throw new FormatException("VDF 内容不完整。");
            var value = new StringBuilder();
            if (text[position] != '"') { while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] is not '{' and not '}') value.Append(text[position++]); if (value.Length == 0) throw new FormatException("VDF 缺少字段。"); return value.ToString(); }
            position++;
            while (position < text.Length)
            {
                char c = text[position++]; if (c == '"') return value.ToString();
                if (c == '\\' && position < text.Length && text[position] is '\\' or '"') c = text[position++];
                value.Append(c);
            }
            throw new FormatException("VDF 引号未闭合。");
        }
        private List<Node> Parse(bool nested, int depth)
        {
            if (depth > 64) throw new FormatException("VDF 嵌套过深。");
            var list = new List<Node>();
            while (true)
            {
                White(); if (position == text.Length) { if (nested) throw new FormatException("VDF 括号未闭合。"); return list; }
                if (text[position] == '}') { if (!nested) throw new FormatException("VDF 多余括号。"); return list; }
                int start = position; string key = Token(); White(); int valueStart = position; string? value = null; List<Node>? children = null; int close = -1;
                if (position < text.Length && text[position] == '{') { position++; children = Parse(true, depth + 1); close = position++; }
                else value = Token();
                list.Add(new(key, value, start, valueStart, position, close, children));
            }
        }
        public Node? Find(params string[] keys)
        {
            List<Node>? current = nodes; Node? result = null;
            foreach (string key in keys) { result = current?.SingleOrDefault(n => n.Key.Equals(key, StringComparison.OrdinalIgnoreCase)); if (result is null) return null; current = result.Children; }
            return result;
        }
        private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        public string Set(string[] keys, string value) => SetRaw(keys, Quote(value));
        public string SetRaw(string[] keys, string raw)
        {
            var found = Find(keys);
            if (found is not null) return text[..found.ValueStart] + raw + text[found.End..];
            for (int depth = keys.Length - 1; depth >= 0; depth--)
            {
                var parent = depth == 0 ? null : Find(keys[..depth]);
                if (depth != 0 && parent is null) continue;
                if (parent is not null && parent.Children is null) throw new FormatException("VDF 父字段不是区块。");
                string addition = Quote(keys[^1]) + " " + raw;
                for (int i = keys.Length - 2; i >= depth; i--) addition = Quote(keys[i]) + "\n{\n" + addition + "\n}";
                int insert = parent?.Close ?? text.Length;
                return text.Insert(insert, "\n" + addition + "\n");
            }
            throw new FormatException("无法写入 VDF。");
        }
    }


}
