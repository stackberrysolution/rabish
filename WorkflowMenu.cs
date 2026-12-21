using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace OMWeb.Models.Workflow
{
    public class WorkflowMenuNode
    {
        public int id { get; set; }
        public string name { get; set; }
        public string url { get; set; }
        public int lvl { get; set; }
        public bool group { get; set; }
    }

    public class WorkflowMenuModule
    {
        public string name { get; set; }
        public string header { get; set; }
        public List<WorkflowMenuNode> nodes { get; set; }
    }

    public static class WorkflowMenu
    {
        private class RawNode
        {
            public string NameExpr;
            public string HeaderExpr;
            public int FormID;
            public string Controller;
            public string ActionName;
            public bool IsGroup;
            public RawNode Parent;
            public List<RawNode> Children = new List<RawNode>();
        }

        private class UlCtx
        {
            public RawNode Group;
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, Tuple<DateTime, List<RawNode>>> Cache = new Dictionary<string, Tuple<DateTime, List<RawNode>>>(StringComparer.OrdinalIgnoreCase);

        private static readonly Regex Tokens = new Regex(
            "<li\\b[^>]*sidebar-header[^>]*>(?<hdr>.*?)</li>|<ul\\b(?<ul>[^>]*)>|</ul>|<a\\b(?<aattr>[^>]*)>(?<ainner>.*?)</a>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex AttrId = new Regex("\\bid\\s*=\\s*\"(?<v>[^\"]*)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex AttrHref = new Regex("\\bhref\\s*=\\s*\"(?<v>[^\"]*)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex UrlAction = new Regex("Url\\.Action\\(\\s*\"(?<a>\\w+)\"\\s*,\\s*\"(?<c>\\w+)\"", RegexOptions.Compiled);
        private static readonly Regex UrlLiteral = new Regex("^/?(?<c>[A-Za-z_]\\w*)/(?<a>[A-Za-z_]\\w*)", RegexOptions.Compiled);
        private static readonly Regex ResKey = new Regex("@OMWeb\\.Content\\.Texts\\.(?<cls>\\w+)\\.(?<key>\\w+)", RegexOptions.Compiled);

        private static List<RawNode> Parse(string file)
        {
            string text = File.ReadAllText(file);
            text = Regex.Replace(text, "@\\*.*?\\*@", "", RegexOptions.Singleline);
            text = Regex.Replace(text, "<!--.*?-->", "", RegexOptions.Singleline);
            int start = text.IndexOf("sidebar-nav", StringComparison.OrdinalIgnoreCase);
            if (start < 0) { return new List<RawNode>(); }
            start = text.LastIndexOf("<ul", start, StringComparison.OrdinalIgnoreCase);
            int end = text.IndexOf("</nav>", start, StringComparison.OrdinalIgnoreCase);
            if (start < 0) { return new List<RawNode>(); }
            if (end < 0) { end = text.Length; }
            text = text.Substring(start, end - start);

            List<RawNode> top = new List<RawNode>();
            Stack<UlCtx> stack = new Stack<UlCtx>();
            Dictionary<string, RawNode> pending = new Dictionary<string, RawNode>(StringComparer.OrdinalIgnoreCase);
            string header = "";

            foreach (Match m in Tokens.Matches(text))
            {
                if (m.Groups["hdr"].Success)
                {
                    header = m.Groups["hdr"].Value;
                    continue;
                }
                if (m.Groups["ul"].Success)
                {
                    string ulId = AttrId.Match(m.Groups["ul"].Value).Groups["v"].Value;
                    RawNode bound = null;
                    if (ulId.Length > 0 && pending.TryGetValue(ulId, out bound)) { pending.Remove(ulId); }
                    stack.Push(new UlCtx { Group = bound });
                    continue;
                }
                if (m.Value.StartsWith("</ul", StringComparison.OrdinalIgnoreCase))
                {
                    if (stack.Count > 0) { stack.Pop(); }
                    continue;
                }

                string attrs = m.Groups["aattr"].Value;
                string inner = m.Groups["ainner"].Value;
                string href = AttrHref.Match(attrs).Groups["v"].Value;
                RawNode parent = stack.Select(s => s.Group).FirstOrDefault(g => g != null);

                RawNode node = null;
                if (attrs.IndexOf("data-toggle=\"collapse\"", StringComparison.OrdinalIgnoreCase) >= 0 && href.StartsWith("#"))
                {
                    node = new RawNode { NameExpr = inner, HeaderExpr = header, IsGroup = true };
                    pending[href.Substring(1)] = node;
                }
                else
                {
                    Match idm = Regex.Match(AttrId.Match(attrs).Groups["v"].Value, "^Lout(\\d+)$");
                    if (!idm.Success) { continue; }
                    Match ua = UrlAction.Match(attrs);
                    string ctl = null, act = null;
                    if (ua.Success) { ctl = ua.Groups["c"].Value; act = ua.Groups["a"].Value; }
                    else
                    {
                        Match ul = UrlLiteral.Match(href);
                        if (ul.Success) { ctl = ul.Groups["c"].Value; act = ul.Groups["a"].Value; }
                    }
                    if (string.IsNullOrEmpty(ctl) || string.Equals(ctl, "Workflow", StringComparison.OrdinalIgnoreCase)) { continue; }
                    node = new RawNode { NameExpr = inner, HeaderExpr = header, FormID = int.Parse(idm.Groups[1].Value), Controller = ctl, ActionName = act };
                }
                node.Parent = parent;
                if (parent != null) { parent.Children.Add(node); } else { top.Add(node); }
            }
            return top;
        }

        private static List<RawNode> Load(string file)
        {
            if (!File.Exists(file)) { return new List<RawNode>(); }
            DateTime stamp = File.GetLastWriteTimeUtc(file);
            lock (Sync)
            {
                Tuple<DateTime, List<RawNode>> hit;
                if (Cache.TryGetValue(file, out hit) && hit.Item1 == stamp) { return hit.Item2; }
            }
            List<RawNode> parsed = Parse(file);
            lock (Sync) { Cache[file] = Tuple.Create(stamp, parsed); }
            return parsed;
        }

        private static string Resolve(string expr)
        {
            if (string.IsNullOrEmpty(expr)) { return ""; }
            Match r = ResKey.Match(expr);
            if (r.Success)
            {
                try
                {
                    Type t = typeof(WorkflowMenu).Assembly.GetType("OMWeb.Content.Texts." + r.Groups["cls"].Value);
                    var p = t == null ? null : t.GetProperty(r.Groups["key"].Value, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    string v = p == null ? null : p.GetValue(null, null) as string;
                    if (!string.IsNullOrWhiteSpace(v)) { return v.Trim(); }
                }
                catch { }
            }
            string s = Regex.Replace(expr, "<[^>]*>", " ");
            s = StripRazor(s);
            s = System.Net.WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, "\\s+", " ").Trim(' ', '-', '(', ')');
            if (s.IndexOfAny(new[] { '(', ')', '"', '=', '?', '@', '{', '}' }) >= 0) { return ""; }
            return s;
        }

        private static string StripRazor(string s)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int i = 0;
            while (i < s.Length)
            {
                if (s[i] == '@' && i + 1 < s.Length && s[i + 1] == '(')
                {
                    int depth = 0, j = i + 1;
                    for (; j < s.Length; j++)
                    {
                        if (s[j] == '(') { depth++; }
                        else if (s[j] == ')') { depth--; if (depth == 0) { break; } }
                    }
                    i = j + 1;
                    continue;
                }
                sb.Append(s[i]);
                i++;
            }
            return Regex.Replace(sb.ToString(), "@[\\w\\.]+(\\[[^\\]]*\\])*(\\([^)]*\\))*", " ");
        }

        private static void Flatten(RawNode n, int lvl, HashSet<int> allowed, HashSet<int> seen, List<WorkflowMenuNode> output)
        {
            if (n.IsGroup)
            {
                List<WorkflowMenuNode> inner = new List<WorkflowMenuNode>();
                foreach (RawNode c in n.Children) { Flatten(c, lvl + 1, allowed, seen, inner); }
                if (inner.Any(x => !x.group))
                {
                    output.Add(new WorkflowMenuNode { name = Resolve(n.NameExpr), lvl = lvl, group = true });
                    output.AddRange(inner);
                }
                return;
            }
            if (allowed != null && !allowed.Contains(n.FormID)) { return; }
            if (!seen.Add(n.FormID)) { return; }
            output.Add(new WorkflowMenuNode { id = n.FormID, name = Resolve(n.NameExpr), url = "/" + n.Controller + "/" + (n.ActionName ?? "Index"), lvl = lvl });
        }

        public static List<WorkflowMenuModule> Build(IEnumerable<string> layoutFiles, HashSet<int> allowed, Dictionary<int, string> moduleOf = null)
        {
            List<WorkflowMenuModule> mods = new List<WorkflowMenuModule>();
            foreach (string file in layoutFiles)
            {
                foreach (RawNode n in Load(file))
                {
                    HashSet<int> seen = new HashSet<int>();
                    string header = Resolve(n.HeaderExpr);
                    List<WorkflowMenuNode> nodes = new List<WorkflowMenuNode>();
                    string name;
                    if (n.IsGroup)
                    {
                        foreach (RawNode c in n.Children) { Flatten(c, 1, allowed, seen, nodes); }
                        name = Resolve(n.NameExpr);
                    }
                    else
                    {
                        Flatten(n, 1, allowed, seen, nodes);
                        name = header;
                    }
                    if (!nodes.Any(x => !x.group)) { continue; }
                    string own;
                    if (string.IsNullOrWhiteSpace(name) && moduleOf != null && nodes.Count == 1 && !nodes[0].group && moduleOf.TryGetValue(nodes[0].id, out own) && !string.IsNullOrWhiteSpace(own)) { name = own; }
                    if (string.IsNullOrWhiteSpace(name)) { name = OMWeb.Content.Texts.Maintenance2.WfOtherScreens; }
                    WorkflowMenuModule existing = mods.FirstOrDefault(x => string.Equals(x.name, name, StringComparison.CurrentCultureIgnoreCase));
                    if (existing != null)
                    {
                        HashSet<int> have = new HashSet<int>(existing.nodes.Where(x => !x.group).Select(x => x.id));
                        existing.nodes.AddRange(nodes.Where(x => x.group || have.Add(x.id)));
                    }
                    else { mods.Add(new WorkflowMenuModule { name = name, header = header, nodes = nodes }); }
                }
            }
            return mods;
        }

        // TBLForms module id -> name of the sidebar module that holds most of its screens
        public static Dictionary<int, string> ModuleNames(List<WorkflowMenuModule> menu, Dictionary<int, int> topOf)
        {
            return menu.SelectMany(m => m.nodes.Where(n => !n.group && topOf.ContainsKey(n.id)).Select(n => new { Top = topOf[n.id], m.name }))
                .GroupBy(x => x.Top)
                .ToDictionary(g => g.Key, g => g.GroupBy(x => x.name).OrderByDescending(x => x.Count()).First().Key);
        }
    }
}
