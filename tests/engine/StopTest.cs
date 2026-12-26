using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using ModernAutoClicker;
using ModernAutoClicker.Advanced;

// Stop must end a long action at once and leave nothing held; a run that ends must not touch what another run or the user holds.
// Everything is posted to a PaintTarget window, which writes down when each message arrives. Args: folder with PaintTarget.exe
class StopTest
{
    static string kit;
    static int pass = 0, fail = 0;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) pass++; else fail++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " :: " + detail : ""));
        Console.Out.Flush();
    }

    static Process Open(string exe, string log, string title)
    {
        File.WriteAllText(log, "");
        Rectangle work = Screen.PrimaryScreen.WorkingArea;
        Process p = Process.Start(new ProcessStartInfo(exe, string.Format("paint \"{0}\" {1} {2} 320 200 Sizable \"{3}\"", log, work.Right - 360, work.Bottom - 230, title)) { UseShellExecute = false });
        for (int i = 0; i < 100 && p.MainWindowHandle == IntPtr.Zero; i++) { Thread.Sleep(30); p.Refresh(); }
        Thread.Sleep(250);
        return p;
    }

    static List<KeyValuePair<int, string>> Read(string log)
    {
        List<KeyValuePair<int, string>> events = new List<KeyValuePair<int, string>>();
        using (StreamReader r = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
        {
            string line;
            while ((line = r.ReadLine()) != null)
            {
                int space = line.IndexOf(' ');
                if (space > 0) events.Add(new KeyValuePair<int, string>(int.Parse(line.Substring(0, space)), line.Substring(space + 1)));
            }
        }
        return events;
    }

    static MacroStep For(Process target, MacroActionType type, int hold)
    {
        return new MacroStep
        {
            ActionType = type, HoldMs = hold, DelayMs = 10, StartPoint = new Point(20, 20), EndPoint = type == MacroActionType.DragDrop ? new Point(200, 100) : Point.Empty,
            RelativeToWindow = true, WindowHwnd = target.MainWindowHandle, TargetPid = (uint)target.Id, ProcessName = target.ProcessName, WindowTitle = target.MainWindowTitle
        };
    }

    static MacroRunner Start(MacroStep step, bool freeMouse, Action<int> onStep = null)
    {
        MacroProfile profile = new MacroProfile { Name = "Stop", LoopCount = 0, Steps = new List<MacroStep> { step } };
        MacroRunner runner = new MacroRunner();
        if (onStep != null) runner.OnStepExecuting += (i, name) => onStep(i);
        runner.Start(profile, new List<MacroProfile> { profile }, freeMouse);
        return runner;
    }

    static void StopsAtOnce(string name, Process target, string log, MacroStep step, string pressed, string released)
    {
        File.WriteAllText(log, "");
        MacroRunner runner = Start(step, true);
        Thread.Sleep(600);
        int stopTick = Environment.TickCount;
        runner.Stop();
        int took = Environment.TickCount - stopTick;
        Thread.Sleep(900);

        List<KeyValuePair<int, string>> events = Read(log);
        int downs = 0, ups = 0, late = 0;
        foreach (KeyValuePair<int, string> e in events)
        {
            if (e.Value.StartsWith(pressed)) downs++;
            if (released != null && e.Value.StartsWith(released)) ups++;
            if (e.Key - stopTick > 150) late = Math.Max(late, e.Key - stopTick);
        }
        Check(name + ": started", downs > 0, events.Count + " events");
        Check(name + ": Stop returns quickly", took < 150, took + " ms");
        Check(name + ": nothing arrives after Stop", late == 0, late + " ms");
        if (released != null) Check(name + ": released", ups == downs, downs + " down, " + ups + " up");
    }

    static void LongActions()
    {
        string log = Path.Combine(kit, "stop.log");
        Process t = Open(Path.Combine(kit, "PaintTarget.exe"), log, "Stop target");
        try
        {
            StopsAtOnce("long click", t, log, For(t, MacroActionType.LeftClick, 4000), "down", "up");
            StopsAtOnce("long drag", t, log, For(t, MacroActionType.DragDrop, 6000), "down", "up");
            MacroStep s = For(t, MacroActionType.TypeText, 8000); s.KeyData = new string('a', 200);
            StopsAtOnce("slow typing", t, log, s, "char", null);
            s = For(t, MacroActionType.KeyPress, 4000); s.KeyData = "F9";
            StopsAtOnce("long key press", t, log, s, "keydown", "keyup");
            s = For(t, MacroActionType.PressAndClick, 4000); s.KeyData = "Ctrl";
            StopsAtOnce("Press & Click", t, log, s, "down", "up");
            s = For(t, MacroActionType.PressAndClick, 4000); s.KeyData = "F9"; s.PressClickOrder = 1;
            StopsAtOnce("click first, then key", t, log, s, "keydown", "keyup");
            s = For(t, MacroActionType.MiddleClick, 8000); s.ScrollStep = 20;
            StopsAtOnce("slow scroll", t, log, s, "wheel", null);

            MacroRunner runner = Start(new MacroStep { ActionType = MacroActionType.Delay, HoldMs = 5000 }, true);
            Thread.Sleep(300);
            Stopwatch sw = Stopwatch.StartNew();
            runner.Stop();
            Check("delay: Stop returns quickly", sw.ElapsedMilliseconds < 150, sw.ElapsedMilliseconds + " ms");

            sw.Restart();
            ActionExecutor.Execute(new MacroStep { ActionType = MacroActionType.Delay, HoldMs = 1000 }, true);
            Check("delay: lasts as long as it says", sw.ElapsedMilliseconds >= 990 && sw.ElapsedMilliseconds < 1100, sw.ElapsedMilliseconds + " ms");
        }
        finally { t.Kill(); }
    }

    // Ctrl / Shift of Press & Click must ride on the click in the apps that get their clicks in a special way too
    static void ModifiersReach(string name, string exeName, string title)
    {
        string exe = Path.Combine(kit, exeName);
        if (exeName != "PaintTarget.exe") File.Copy(Path.Combine(kit, "PaintTarget.exe"), exe, true);
        string log = Path.Combine(kit, "stop.log");
        Process t = Open(exe, log, title);
        try
        {
            foreach (string combo in new[] { "Ctrl", "Shift", "Ctrl+Shift" })
            {
                File.WriteAllText(log, "");
                MacroStep s = For(t, MacroActionType.PressAndClick, 20);
                s.KeyData = combo;
                ActionExecutor.Execute(s, true);
                Thread.Sleep(200);
                string want = "down" + (combo.Contains("Ctrl") ? "+ctrl" : "") + (combo.Contains("Shift") ? "+shift" : "");
                Check(name + ": " + combo + " rides on the click", Read(log).Exists(e => e.Value == want), want);
            }
            File.WriteAllText(log, "");
            ActionExecutor.Execute(For(t, MacroActionType.LeftClick, 20), true);
            Thread.Sleep(200);
            Check(name + ": a plain click carries none", Read(log).Exists(e => e.Value == "down") && Read(log).Exists(e => e.Value == "up"));
        }
        finally { t.Kill(); }
    }

    static void PressShift(bool down)
    {
        NativeMethods.INPUT[] key = new NativeMethods.INPUT[1];
        key[0].type = NativeMethods.INPUT_KEYBOARD;
        key[0].u.ki.wVk = 0x10;
        key[0].u.ki.dwFlags = down ? 0 : NativeMethods.KEYEVENTF_KEYUP;
        NativeMethods.SendInput(1, key, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        Thread.Sleep(30);
    }

    static void HeldBySomeoneElse()
    {
        // The worker is stuck for a moment, so Stop gives up waiting for it and its end comes after the next run has begun
        bool stuckOnce = false;
        MacroRunner old = Start(new MacroStep { ActionType = MacroActionType.Delay, HoldMs = 10 }, false, i => { if (!stuckOnce) { stuckOnce = true; Thread.Sleep(700); } });
        Thread.Sleep(200);
        old.Stop();
        try
        {
            PressShift(true);
            Check("a new run holds Shift", NativeMethods.IsKeyDown(0x10));
            Thread.Sleep(900);
            Check("the old run ending late leaves it held", NativeMethods.IsKeyDown(0x10));

            MacroRunner free = Start(new MacroStep { ActionType = MacroActionType.Delay, HoldMs = 10 }, true);
            Thread.Sleep(200);
            free.Stop();
            Thread.Sleep(100);
            Check("a Free Mouse run ending leaves the user's Shift held", NativeMethods.IsKeyDown(0x10));

            MacroRunner real = Start(new MacroStep { ActionType = MacroActionType.Delay, HoldMs = 10 }, false);
            Thread.Sleep(200);
            real.Stop();
            Check("a run with the real mouse still lets go of held keys", !NativeMethods.IsKeyDown(0x10));
        }
        finally { PressShift(false); }
    }

    static void Jitter()
    {
        int minX = int.MaxValue, maxX = int.MinValue, minNear = int.MaxValue;
        bool empty = false;
        for (int i = 0; i < 4000; i++)
        {
            Point p = ActionExecutor.ApplyJitter(new Point(-500, 300), 3);
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
            Point near = ActionExecutor.ApplyJitter(new Point(1, 1), 3);
            minNear = Math.Min(minNear, Math.Min(near.X, near.Y));
            if (near == Point.Empty) empty = true;
        }
        Check("jitter: a point left of the main screen stays there", minX == -503 && maxX == -497, minX + ".." + maxX);
        Check("jitter: a point near the edge stays inside", minNear == 0 && !empty, minNear.ToString());
    }

    static int Main(string[] a)
    {
        kit = a[0];
        Jitter();
        LongActions();
        ModifiersReach("normal app", "PaintTarget.exe", "Plain target");
        ModifiersReach("BlueStacks", "PaintTarget.exe", "BlueStacks test");
        ModifiersReach("browser", "paint-browser.exe", "Browser test");
        HeldBySomeoneElse();
        Console.WriteLine("pass=" + pass + " fail=" + fail);
        return fail;
    }
}