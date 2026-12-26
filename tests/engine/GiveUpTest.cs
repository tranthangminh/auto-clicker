using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using ModernAutoClicker;
using ModernAutoClicker.Advanced;

// "Give up after": when it ends the waiting, where it goes, and that 0 waits forever as before. Also what goes with it in a script:
// saving and loading, the speed box, and Ctrl+Z knowing every value a step has. Args: folder with PaintTarget.exe
class GiveUpTest
{
    static string log;
    static Process target;
    static int pass = 0, fail = 0;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) pass++; else fail++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " :: " + detail : ""));
        Console.Out.Flush();
    }

    static MacroStep Step(MacroActionType type)
    {
        return new MacroStep { ActionType = type, RelativeToWindow = true, WindowHwnd = target.MainWindowHandle, TargetPid = (uint)target.Id, ProcessName = "PaintTarget", WindowTitle = "Give up target", StartPoint = new Point(40, 40), HoldMs = 1, DelayMs = 10 };
    }

    static MacroStep Waiting(string kind)
    {
        if (kind == "wait") return Step(MacroActionType.WaitChange);
        MacroStep s = Step(kind == "color" ? MacroActionType.IfColor : MacroActionType.IfImage);
        s.TargetColor = Color.Magenta;
        s.Tolerance = 1;
        s.IfTrueStep = 0;
        s.IfFalseStep = -3;
        if (kind == "image")
        {
            s.EndPoint = new Point(200, 140);
            using (Bitmap b = new Bitmap(16, 16))
            {
                using (Graphics g = Graphics.FromImage(b)) g.Clear(Color.Magenta);
                s.SetTemplateBitmap(b);
            }
        }
        return s;
    }

    // Step 1 waits, step 2 is a left click ("down" once), step 3 a double click ("down" twice). Returns when the run ended or the time is over.
    static void Run(string name, MacroStep first, int watchMs, bool wantRunning, int minMs, int maxMs, int wantDowns)
    {
        File.WriteAllText(log, "");
        MacroProfile p = new MacroProfile { Name = "Give up", LoopCount = 1, Steps = new List<MacroStep> { first, Step(MacroActionType.LeftClick), Step(MacroActionType.DoubleClick) } };
        MacroRunner runner = new MacroRunner();
        Stopwatch sw = Stopwatch.StartNew();
        runner.Start(p, new List<MacroProfile> { p }, true);
        while (runner.IsRunning && sw.ElapsedMilliseconds < watchMs) Thread.Sleep(10);
        long took = sw.ElapsedMilliseconds;
        bool running = runner.IsRunning;
        runner.Stop();
        Thread.Sleep(120);
        int downs = File.ReadAllLines(log).Count(l => l.EndsWith(" down"));
        bool timeOk = wantRunning || (took >= minMs && took <= maxMs);
        Check(name, running == wantRunning && timeOk && downs == wantDowns, "running=" + running + " " + took + " ms, " + downs + " presses");
    }

    static void Engine()
    {
        foreach (string kind in new[] { "wait", "color", "image" })
        {
            MacroStep s = Waiting(kind);
            s.GiveUpSec = 1;
            Run(kind + ": gives up, next step", s, 4000, false, 1000, 1900, 3);
            s = Waiting(kind); s.GiveUpSec = 1; s.GiveUpStep = 3;
            Run(kind + ": gives up, step 3", s, 4000, false, 1000, 1900, 2);
            s = Waiting(kind); s.GiveUpSec = 1; s.GiveUpStep = -1;
            Run(kind + ": gives up, stop", s, 4000, false, 1000, 1700, 0);
            s = Waiting(kind); s.GiveUpSec = 1; s.GiveUpStep = 99;
            Run(kind + ": gives up, step that is gone", s, 4000, false, 1000, 1700, 0);
            Run(kind + ": no time set waits on", Waiting(kind), 1800, true, 0, 0, 0);
        }

        MacroStep slow = Waiting("color");
        slow.GiveUpSec = 1; slow.DelayMs = 8000;
        Run("a long delay does not push the end back", slow, 4000, false, 1000, 1900, 3);

        // Repeats while the color is there: gives up as well
        MacroStep whileFound = Waiting("color");
        whileFound.Tolerance = 255; whileFound.IfTrueStep = -3; whileFound.IfFalseStep = 0; whileFound.GiveUpSec = 1;
        Run("repeat while found: gives up", whileFound, 4000, false, 1000, 1900, 3);

        // The time belongs to a step that repeats itself, not to one the script passes again and again
        MacroStep passing = Waiting("color");
        passing.IfFalseStep = 2; passing.GiveUpSec = 1; passing.GiveUpStep = -1;
        MacroProfile loop = new MacroProfile { Name = "Loop", LoopCount = 0, Steps = new List<MacroStep> { passing, Step(MacroActionType.LeftClick) } };
        MacroRunner runner = new MacroRunner();
        runner.Start(loop, new List<MacroProfile> { loop }, true);
        Thread.Sleep(1800);
        Check("a step that jumps elsewhere never gives up", runner.IsRunning);
        runner.Stop();

        // Every pass of the loop waits its full time again
        MacroStep again = Waiting("color");
        again.GiveUpSec = 1;
        MacroProfile twice = new MacroProfile { Name = "Twice", LoopCount = 2, Steps = new List<MacroStep> { again } };
        Stopwatch sw = Stopwatch.StartNew();
        runner = new MacroRunner();
        runner.Start(twice, new List<MacroProfile> { twice }, true);
        while (runner.IsRunning && sw.ElapsedMilliseconds < 5000) Thread.Sleep(10);
        Check("the time starts again in the next loop", !runner.IsRunning && sw.ElapsedMilliseconds >= 2000 && sw.ElapsedMilliseconds < 3000, sw.ElapsedMilliseconds + " ms");
        runner.Stop();
    }

    static void Data()
    {
        MacroStep s = new MacroStep { GiveUpSec = 45, GiveUpStep = -1 };
        MacroProfile p = MacroStorage.FromJson(MacroStorage.ToJson(new MacroProfile { Name = "P", Steps = new List<MacroStep> { s } }));
        Check("saved and loaded", p.Steps[0].GiveUpSec == 45 && p.Steps[0].GiveUpStep == -1);
        string json = MacroStorage.ToJson(new MacroProfile { Name = "P", Steps = new List<MacroStep> { new MacroStep { GiveUpSec = 5, GiveUpStep = 7 } } });
        p = MacroStorage.FromJson(string.Join("\n", json.Split('\n').Where(l => !l.Contains("GiveUp")).ToArray()));
        Check("a file of an older version waits forever", p.Steps.Count == 1 && p.Steps[0].GiveUpSec == 0 && p.Steps[0].GiveUpStep == 0);
        p = MacroStorage.FromJson(json.Replace("\"GiveUpSec\": 5", "\"GiveUpSec\": -9").Replace("\"GiveUpStep\": 7", "\"GiveUpStep\": -5"));
        Check("values out of range are corrected", p.Steps[0].GiveUpSec == 0 && p.Steps[0].GiveUpStep == -1);

        // Every value of a step must survive Clone and be noticed by Ctrl+Z, also the ones added later
        HashSet<string> ownRules = new HashSet<string> { "Id", "BaseHoldMs", "BaseDelayMs", "ColorHex", "WindowHwnd", "TargetPid" };
        string missedByClone = "", missedByUndo = "";
        foreach (PropertyInfo prop in typeof(MacroStep).GetProperties().Where(x => x.CanWrite))
        {
            MacroStep before = new MacroStep(), after = before.Clone();
            object value = prop.GetValue(after, null);
            Type t = prop.PropertyType;
            object other = t == typeof(string) ? value + "x" : t == typeof(bool) ? !(bool)value : t == typeof(int) ? (int)value + 1 : t == typeof(uint) ? (uint)value + 1 :
                           t == typeof(Point) ? new Point(7, 8) : t == typeof(Color) ? Color.FromArgb(1, 2, 3) : t == typeof(IntPtr) ? new IntPtr(5) : t.IsEnum ? Enum.ToObject(t, 1) : null;
            if (other == null) { missedByClone += prop.Name + "(type) "; continue; }
            prop.SetValue(after, other, null);
            if (prop.Name != "Id" && !Equals(prop.GetValue(after.Clone(), null), other)) missedByClone += prop.Name + " ";
            if (ownRules.Contains(prop.Name)) continue;
            StepHistory h = new StepHistory();
            h.Accept(new List<MacroStep> { before }, 100);
            h.Record(new List<MacroStep> { after }, 100);
            StepHistory.Version back = h.Undo();
            if (back == null || !Equals(prop.GetValue(back.Steps[0], null), value)) missedByUndo += prop.Name + " ";
        }
        Check("a copied step has every value", missedByClone == "", missedByClone);
        Check("Ctrl+Z notices every value", missedByUndo == "", missedByUndo);

        // The speed box: times that came without their 100% value keep their length
        MacroStep drag = new MacroStep { HoldMs = 500, DelayMs = 1000 }; // Still has the base times of a new step, 10 and 240
        drag.ScaleTiming(100, 200);
        Check("speed 200%: half the time", drag.HoldMs == 250 && drag.DelayMs == 500, drag.HoldMs + " " + drag.DelayMs);
        drag.ScaleTiming(200, 100);
        Check("back to 100%: the old time", drag.HoldMs == 500 && drag.DelayMs == 1000, drag.HoldMs + " " + drag.DelayMs);
        MacroStep small = new MacroStep { HoldMs = 7, DelayMs = 33 };
        foreach (int[] move in new[] { new[] { 100, 2000 }, new[] { 2000, 30 }, new[] { 30, 1999 }, new[] { 1999, 100 } }) small.ScaleTiming(move[0], move[1]);
        Check("through other speeds and back: nothing lost", small.HoldMs == 7 && small.DelayMs == 33, small.HoldMs + " " + small.DelayMs);
    }

    static int Main(string[] a)
    {
        log = Path.Combine(a[0], "giveup.log");
        Data();
        File.WriteAllText(log, "");
        Rectangle work = Screen.PrimaryScreen.WorkingArea;
        target = Process.Start(new ProcessStartInfo(Path.Combine(a[0], "PaintTarget.exe"), string.Format("paint \"{0}\" {1} {2} 320 200 Sizable \"Give up target\"", log, work.Right - 700, work.Bottom - 230)) { UseShellExecute = false });
        for (int i = 0; i < 100 && target.MainWindowHandle == IntPtr.Zero; i++) { Thread.Sleep(30); target.Refresh(); }
        Thread.Sleep(250);
        try { Engine(); }
        finally { target.Kill(); }
        Console.WriteLine("pass=" + pass + " fail=" + fail);
        return fail;
    }
}