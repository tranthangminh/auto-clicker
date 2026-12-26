using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ModernAutoClicker;
using ModernAutoClicker.Advanced;

// The real main window for many minutes: two scripts run at once on covered windows in Free Mouse Mode (every kind of action, color and image search,
// a wait that gives up), while a third script is edited, undone and switched to. Memory and handles must level off.
// Args: folder with SoakPaint.exe (PaintTarget under a name the other suites do not close), minutes
class SoakTest
{
    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int kind);
    static readonly BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    static object Call(object o, string name, params object[] a) { return o.GetType().GetMethod(name, All).Invoke(o, a); }

    static Process Open(string dir, string args)
    {
        Process p = Process.Start(new ProcessStartInfo(Path.Combine(dir, "SoakPaint.exe"), args) { UseShellExecute = false });
        for (int i = 0; i < 100 && p.MainWindowHandle == IntPtr.Zero; i++) { System.Threading.Thread.Sleep(30); p.Refresh(); }
        return p;
    }

    static MacroStep Step(Process target, string title, MacroActionType type)
    {
        return new MacroStep { ActionType = type, RelativeToWindow = true, WindowHwnd = target.MainWindowHandle, TargetPid = (uint)target.Id, ProcessName = "SoakPaint", WindowTitle = title, StartPoint = new Point(30, 30), HoldMs = 5, DelayMs = 20 };
    }

    [STAThread]
    static void Main(string[] a)
    {
        string dir = a[0];
        double minutes = double.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture);
        Rectangle work = Screen.PrimaryScreen.WorkingArea;
        Process one = Open(dir, string.Format("paint nul {0} {1} 300 220 Sizable \"Soak one\"", work.Right - 640, work.Bottom - 240));
        Process two = Open(dir, string.Format("paint nul {0} {1} 300 220 Sizable \"Soak two\"", work.Right - 320, work.Bottom - 240));
        Process cover = Open(dir, string.Format("solid 14C81E {0} {1} 640 240", work.Right - 645, work.Bottom - 245));

        MacroProfile first = new MacroProfile { Name = "One" }, second = new MacroProfile { Name = "Two" }, third = new MacroProfile { Name = "Three" };
        foreach (MacroActionType type in new[] { MacroActionType.LeftClick, MacroActionType.RightClick, MacroActionType.DoubleClick, MacroActionType.MiddleClick, MacroActionType.DragDrop, MacroActionType.PressAndClick, MacroActionType.KeyPress, MacroActionType.TypeText, MacroActionType.IfColor, MacroActionType.WaitChange })
        {
            MacroStep s = Step(one, "Soak one", type);
            if (type == MacroActionType.DragDrop) { s.EndPoint = new Point(120, 90); s.HoldMs = 60; }
            if (type == MacroActionType.PressAndClick) s.KeyData = "Ctrl";
            if (type == MacroActionType.KeyPress) s.KeyData = "F9";
            if (type == MacroActionType.TypeText) s.KeyData = "Tr\u00f9ng kh\u1edbp";
            if (type == MacroActionType.MiddleClick) s.ScrollStep = 2;
            if (type == MacroActionType.IfColor) s.IfFalseStep = 0;
            if (type == MacroActionType.WaitChange) s.GiveUpSec = 1;
            first.Steps.Add(s);
        }
        MacroStep image = Step(two, "Soak two", MacroActionType.IfImage), missing = Step(two, "Soak two", MacroActionType.IfImage);
        using (Bitmap b = new Bitmap(40, 30))
        {
            for (int y = 0; y < 30; y++) for (int x = 0; x < 40; x++) b.SetPixel(x, y, Color.FromArgb(100 + x, 60 + y, 0));
            image.SetTemplateBitmap(b);
            for (int y = 0; y < 30; y++) for (int x = 0; x < 40; x++) b.SetPixel(x, y, (x + y) % 2 == 0 ? Color.Magenta : Color.Cyan);
            missing.SetTemplateBitmap(b);
        }
        missing.IfFalseStep = 0;
        second.Steps.Add(image);
        second.Steps.Add(missing);
        for (int i = 0; i < 12; i++) third.Steps.Add(new MacroStep());

        int errors = 0, edits = 0, wrong = 0;
        Application.ThreadException += (s, e) => { errors++; Console.WriteLine("FAIL exception :: " + e.Exception); };
        MainForm f = new MainForm();
        AdvancedTabPanel panel = null;
        List<long[]> samples = new List<long[]>();
        Stopwatch sw = Stopwatch.StartNew();
        Random r = new Random(1);
        System.Windows.Forms.Timer edit = new System.Windows.Forms.Timer { Interval = 400 }, sample = new System.Windows.Forms.Timer { Interval = 5000 };
        edit.Tick += (s, e) =>
        {
            edits++;
            int tab = edits % 4 == 0 ? r.Next(3) : 2;
            if (panel.GetAllProfiles().IndexOf(panel.GetCurrentProfile()) != tab) { panel.SwitchActiveProfile(tab); return; }
            if (tab != 2) return;
            int before = panel.Table.GetSteps().Count;
            if (r.Next(2) == 0) panel.Table.AddStep(new MacroStep { ActionType = r.Next(2) == 0 ? MacroActionType.IfColor : MacroActionType.LeftClick });
            else panel.Table.ClearAll();
            panel.Table.Undo();
            if (panel.Table.GetSteps().Count != before) wrong++;
        };
        sample.Tick += (s, e) =>
        {
            Process me = Process.GetCurrentProcess();
            samples.Add(new[] { (long)sw.Elapsed.TotalSeconds, me.PrivateMemorySize64 >> 20, me.HandleCount, GetGuiResources(me.Handle, 0), GetGuiResources(me.Handle, 1), me.Threads.Count });
            if (sw.Elapsed.TotalMinutes < minutes) return;
            sample.Stop();
            edit.Stop();
            Console.WriteLine((f.IsAnyRunning ? "PASS" : "FAIL") + " scripts still run at the end");
            f.Close();
        };
        f.Shown += (s, e) => f.BeginInvoke((Action)(() =>
        {
            f.Location = new Point(40, 40);
            Call(f, "SwitchTab", 2);
            panel = (AdvancedTabPanel)typeof(MainForm).GetField("pnlTabAdvanced", All).GetValue(f);
            panel.SetAllProfiles(new List<MacroProfile> { first, second, third }, 0);
            Call(f, "StartAsianScript", true);
            panel.SwitchActiveProfile(1);
            Call(f, "StartAsianScript", true);
            panel.SwitchActiveProfile(2);
            edit.Start();
            sample.Start();
        }));
        try { Application.Run(f); }
        finally { foreach (Process p in new[] { one, two, cover }) if (!p.HasExited) p.Kill(); }

        Console.WriteLine("seconds, private MB, handles, GDI, USER, threads");
        for (int i = 0; i < samples.Count; i += Math.Max(1, samples.Count / 12)) Console.WriteLine(string.Join(" ", samples[i].Select(v => v.ToString()).ToArray()));

        // The highest value of the last third against the highest of the middle third: a leak keeps climbing, everything else has settled by then
        string[] names = { "", "private memory (MB)", "handles", "GDI objects", "USER objects", "threads" };
        long[] room = { 0, 15, 40, 40, 40, 6 };
        for (int k = 1; k < names.Length; k++)
        {
            long middle = samples.Skip(samples.Count / 3).Take(samples.Count / 3).Max(v => v[k]), last = samples.Skip(samples.Count * 2 / 3).Max(v => v[k]);
            Console.WriteLine((last <= middle + room[k] ? "PASS " : "FAIL ") + names[k] + " levels off :: " + middle + " then " + last);
        }
        Console.WriteLine((wrong == 0 ? "PASS " : "FAIL ") + "undo while two scripts run :: " + edits + " rounds, " + wrong + " wrong");
        Console.WriteLine((errors == 0 ? "PASS " : "FAIL ") + "no exceptions");
    }
}
