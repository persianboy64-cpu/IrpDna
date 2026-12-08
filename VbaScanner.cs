using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace VbaArgTip
{
    public class VbaArg
    {
        public string Name, Type, Default, Description;
        public bool IsOptional, IsParamArray, ByRef;
    }

    public class VbaFunc
    {
        public string Name, ReturnType, Description;
        public List<VbaArg> Args = new List<VbaArg>();
    }

    public static class VbaScanner
    {
        static readonly Regex Head = new Regex(
            @"^\s*(?:(Public|Private|Friend)\s+)?(?:Static\s+)?Function\s+(\w+)\s*\(",
            RegexOptions.IgnoreCase);

        static readonly Regex ArgRx = new Regex(
            @"^\s*(Optional\s+)?(?:(ByVal|ByRef)\s+)?(ParamArray\s+)?(\w+)\s*(\(\s*\))?\s*(?:As\s+([\w\.]+))?\s*(?:=\s*(.+?))?\s*$",
            RegexOptions.IgnoreCase);

        /// <summary>null = دسترسی به پروژهٔ VBA ممکن نیست (Trust access خاموش است)</summary>
        public static Dictionary<string, VbaFunc> Scan(dynamic app)
        {
            var result = new Dictionary<string, VbaFunc>(StringComparer.OrdinalIgnoreCase);
            dynamic projects;
            try
            {
                projects = app.VBE.VBProjects;
                int c = projects.Count;
            }
            catch { return null; }

            foreach (dynamic proj in projects)
            {
                try
                {
                    if ((int)proj.Protection != 0) continue;   // پروژهٔ قفل‌شده
                    foreach (dynamic comp in proj.VBComponents)
                    {
                        try
                        {
                            if ((int)comp.Type != 1) continue; // فقط ماژول استاندارد
                            dynamic cm = comp.CodeModule;
                            int n = (int)cm.CountOfLines;
                            if (n == 0) continue;
                            ParseModule((string)cm.Lines(1, n), result);
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return result;
        }

        static void ParseModule(string code, Dictionary<string, VbaFunc> result)
        {
            var lines = code.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var comments = new List<string>();

            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0) { comments.Clear(); continue; }
                if (t.StartsWith("'")) { comments.Add(t.TrimStart('\'').Trim()); continue; }

                var sb = new StringBuilder(lines[i].TrimEnd());
                while (sb.ToString().EndsWith(" _") && i + 1 < lines.Length)
                {
                    sb.Length -= 1;
                    sb.Append(lines[++i].Trim());
                }
                string s = sb.ToString();

                var m = Head.Match(s);
                if (m.Success && !m.Groups[1].Value.Equals("Private", StringComparison.OrdinalIgnoreCase))
                {
                    int start = m.Index + m.Length, j = start, depth = 1;
                    bool q = false;
                    for (; j < s.Length && depth > 0; j++)
                    {
                        char c = s[j];
                        if (c == '"') q = !q;
                        else if (!q) { if (c == '(') depth++; else if (c == ')') depth--; }
                    }
                    if (depth == 0)
                    {
                        string argText = s.Substring(start, j - 1 - start);
                        var rt = Regex.Match(s.Substring(j), @"^\s*As\s+([\w\.]+)", RegexOptions.IgnoreCase);
                        var fn = new VbaFunc
                        {
                            Name = m.Groups[2].Value,
                            ReturnType = rt.Success ? rt.Groups[1].Value : null
                        };

                        var desc = new List<string>();
                        var argDesc = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var c in comments)
                        {
                            var pm = Regex.Match(c, @"^@(?:param\s+)?(\w+)\s*[:\-]?\s*(.*)$");
                            if (pm.Success) argDesc[pm.Groups[1].Value] = pm.Groups[2].Value;
                            else if (c.Length > 0) desc.Add(c);
                        }
                        fn.Description = string.Join(" ", desc);

                        foreach (var part in SplitArgs(argText))
                        {
                            if (string.IsNullOrWhiteSpace(part)) continue;
                            var am = ArgRx.Match(part);
                            if (!am.Success) { fn.Args.Add(new VbaArg { Name = part.Trim() }); continue; }
                            var a = new VbaArg
                            {
                                IsOptional = am.Groups[1].Success,
                                ByRef = !am.Groups[2].Value.Equals("ByVal", StringComparison.OrdinalIgnoreCase),
                                IsParamArray = am.Groups[3].Success,
                                Name = am.Groups[4].Value,
                                Type = am.Groups[6].Success ? am.Groups[6].Value : null,
                                Default = am.Groups[7].Success ? am.Groups[7].Value : null
                            };
                            string d;
                            if (argDesc.TryGetValue(a.Name, out d)) a.Description = d;
                            fn.Args.Add(a);
                        }
                        result[fn.Name] = fn;
                    }
                }
                comments.Clear();
            }
        }

        static IEnumerable<string> SplitArgs(string s)
        {
            int depth = 0; bool q = false; var cur = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '"') q = !q;
                if (!q) { if (c == '(') depth++; else if (c == ')') depth--; }
                if (c == ',' && depth == 0 && !q) { yield return cur.ToString(); cur.Clear(); }
                else cur.Append(c);
            }
            yield return cur.ToString();
        }
    }
}
