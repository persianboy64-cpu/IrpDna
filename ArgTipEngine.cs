using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Forms;
using ExcelDna.Integration;

namespace VbaArgTip
{
    public class ArgTipAddIn : IExcelAddIn
    {
        public void AutoOpen() { ArgTipEngine.Start(); }
        public void AutoClose() { ArgTipEngine.Stop(); }
    }

    public static class ArgTipCommands
    {
        /// ماکرو: به‌روزرسانی دستی کش. از VBA: Application.Run "ArgTipRefresh"   |   میانبر: Ctrl+Shift+R
        [ExcelCommand(Name = "ArgTipRefresh", ShortCut = "^+R")]
        public static void Refresh() { ArgTipEngine.Refresh(true); }
    }

    internal static class ArgTipEngine
    {
        // فاصلهٔ پنجرهٔ ما از لبهٔ پایین سلول/فرمول‌بار (تا روی تول‌تیپ بومی اکسل نیفتد)
        const int YOffset = 30;

        static volatile Dictionary<string, VbaFunc> _funcs = new Dictionary<string, VbaFunc>(StringComparer.OrdinalIgnoreCase);
        static Control _ui;
        static TipForm _form;
        static Thread _thread;
        static volatile bool _stop;
        static Microsoft.Office.Interop.Excel.Application _app;
        static bool _queued;
        static bool _warned;
        static string _lastKey;
        static readonly int _pid = System.Diagnostics.Process.GetCurrentProcess().Id;

        public static void Start()
        {
            _ui = new Control(); _ui.CreateControl(); var h1 = _ui.Handle;
            _form = new TipForm(); var h2 = _form.Handle;

            Refresh(false);   // کش اولیه هنگام بالا آمدن افزونه

            try
            {
                // فقط هنگام باز شدن فایل، کش به‌روز می‌شود (نه به‌صورت زمان‌بندی‌شده)
                _app = (Microsoft.Office.Interop.Excel.Application)ExcelDnaUtil.Application;
                _app.WorkbookOpen += wb => QueueRefresh();
            }
            catch { }

            _thread = new Thread(Loop) { IsBackground = true, Name = "VbaArgTip" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        public static void Stop()
        {
            _stop = true;
            try { _form.Hide(); } catch { }
        }

        static void QueueRefresh()
        {
            if (_queued) return;          // چند فایل پشت‌سرهم → فقط یک اسکن
            _queued = true;
            ExcelAsyncUtil.QueueAsMacro(() => { _queued = false; Refresh(false); });
        }

        /// manual=true: از ماکرو/میانبر؛ نتیجه در نوار وضعیت و خطاها با پیام نشان داده می‌شود
        public static void Refresh(bool manual)
        {
            try
            {
                dynamic app = ExcelDnaUtil.Application;
                var d = VbaScanner.Scan(app);
                if (d != null)
                {
                    _funcs = d;
                    if (manual)
                        try { app.StatusBar = "VBA ArgTip: " + d.Count + " function(s) cached"; } catch { }
                    return;
                }
                if (manual || !_warned)
                {
                    _warned = true;
                    MessageBox.Show(
                        "VBA ArgTip نمی‌تواند به کد VBA دسترسی پیدا کند.\n\n" +
                        "File → Options → Trust Center → Trust Center Settings → Macro Settings\n" +
                        "گزینهٔ «Trust access to the VBA project object model» را فعال کنید و اکسل را دوباره باز کنید.",
                        "VBA ArgTip", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch
            {
                if (manual)
                    MessageBox.Show("اکسل مشغول است (مثلاً در حال ویرایش سلول). یک بار Enter بزنید و دوباره امتحان کنید.",
                        "VBA ArgTip");
            }
        }

        // ---------- ترد پایش (UI Automation) ----------
        static void Loop()
        {
            while (!_stop)
            {
                try { Tick(); } catch { }
                Thread.Sleep(120);
            }
        }

        static void Tick()
        {
            var fe = AutomationElement.FocusedElement;
            if (fe == null) { HideTip(); return; }
            var cur = fe.Current;
            string cls = cur.ClassName ?? "";
            if (cur.ProcessId != _pid || !cls.StartsWith("EXCEL") || cls == "EXCEL7") { HideTip(); return; }

            string text; int caret;
            if (!ReadText(fe, out text, out caret) || string.IsNullOrEmpty(text) || text[0] != '=') { HideTip(); return; }

            var funcs = _funcs;
            var hit = FormulaParser.Find(text, caret, funcs);
            if (hit == null) { HideTip(); return; }

            var r = cur.BoundingRectangle;
            string key = hit.Name + "|" + hit.Index + "|" + (int)r.Left + "," + (int)r.Bottom;
            if (key == _lastKey) return;
            _lastKey = key;

            var lines = Build(funcs[hit.Name], hit.Index);
            var pt = new Point((int)r.Left, (int)r.Bottom + YOffset);
            _ui.BeginInvoke(new Action(() => _form.ShowTip(lines, pt)));
        }

        static void HideTip()
        {
            if (_lastKey == null) return;
            _lastKey = null;
            _ui.BeginInvoke(new Action(() => _form.Hide()));
        }

        static bool ReadText(AutomationElement fe, out string text, out int caret)
        {
            text = null; caret = 0;
            object p;
            if (fe.TryGetCurrentPattern(TextPattern.Pattern, out p))
            {
                var tp = (TextPattern)p;
                var doc = tp.DocumentRange;
                text = doc.GetText(-1);
                var sel = tp.GetSelection();
                if (sel != null && sel.Length > 0)
                {
                    var r = doc.Clone();
                    r.MoveEndpointByRange(TextPatternRangeEndpoint.End, sel[0], TextPatternRangeEndpoint.Start);
                    caret = r.GetText(-1).Length;
                }
                else caret = text.Length;
                return true;
            }
            if (fe.TryGetCurrentPattern(ValuePattern.Pattern, out p))
            {
                text = ((ValuePattern)p).Current.Value;
                caret = text == null ? 0 : text.Length;   // بدون اطلاع از Caret: فرض می‌کنیم انتهای متن است
                return true;
            }
            return false;
        }

        // ---------- ساخت متن تول‌تیپ ----------
        static List<Line> Build(VbaFunc f, int idx)
        {
            var l1 = new Line();
            l1.Add(f.Name + "(", false);
            for (int i = 0; i < f.Args.Count; i++)
            {
                var a = f.Args[i];
                bool cur = i == idx || (a.IsParamArray && idx >= i);
                string t = a.Name;
                if (a.IsParamArray) t = "ParamArray " + t + "()";
                if (a.Type != null) t += " As " + a.Type;
                if (a.Default != null) t += " = " + a.Default;
                if (a.IsOptional) t = "[" + t + "]";
                l1.Add(t, cur);
                if (i < f.Args.Count - 1) l1.Add(", ", false);
            }
            l1.Add(")" + (f.ReturnType != null ? " As " + f.ReturnType : ""), false);

            var res = new List<Line> { l1 };
            string d = null;
            if (idx < f.Args.Count) d = f.Args[idx].Description;
            else if (f.Args.Count > 0 && f.Args[f.Args.Count - 1].IsParamArray) d = f.Args[f.Args.Count - 1].Description;
            if (string.IsNullOrEmpty(d)) d = f.Description;
            if (!string.IsNullOrEmpty(d))
            {
                var l2 = new Line(); l2.Add(d, false); res.Add(l2);
            }
            return res;
        }
    }
}
