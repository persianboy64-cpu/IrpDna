using System;
using System.Collections.Generic;

namespace VbaArgTip
{
    public class Hit { public string Name; public int Index; }

    public static class FormulaParser
    {
        class Frame { public string Name; public int Idx; }

        /// داخلی‌ترین تابعِ شناخته‌شده (VBA) که کِرِت در پرانتز آن است + شمارهٔ آرگومان جاری (از صفر)
        public static Hit Find(string text, int caret, IDictionary<string, VbaFunc> known)
        {
            if (caret > text.Length) caret = text.Length;
            var stack = new List<Frame>();
            bool inStr = false, inSheet = false;
            int brace = 0;

            for (int i = 0; i < caret; i++)
            {
                char c = text[i];
                if (inStr) { if (c == '"') inStr = false; continue; }
                if (inSheet) { if (c == '\'') inSheet = false; continue; }
                switch (c)
                {
                    case '"': inStr = true; break;
                    case '\'': inSheet = true; break;
                    case '{': brace++; break;
                    case '}': if (brace > 0) brace--; break;
                    case '(':
                        int e = i; int s = e;
                        while (s > 0 && (char.IsLetterOrDigit(text[s - 1]) || text[s - 1] == '_' || text[s - 1] == '.')) s--;
                        stack.Add(new Frame { Name = text.Substring(s, e - s), Idx = 0 });
                        break;
                    case ')': if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); break;
                    case ',': case ';': case '،':
                        if (brace == 0 && stack.Count > 0) stack[stack.Count - 1].Idx++;
                        break;
                }
            }
            for (int k = stack.Count - 1; k >= 0; k--)
                if (stack[k].Name.Length > 0 && known.ContainsKey(stack[k].Name))
                    return new Hit { Name = stack[k].Name, Index = stack[k].Idx };
            return null;
        }
    }
}
