using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using ModernAutoClicker;
using ModernAutoClicker.Advanced;

// Records a click, a right click, a drag, a scroll and some typing on a window, then plays the recording with the real mouse and in Free Mouse Mode:
// the window must receive the same things in the same order. Moves the real mouse. Args: folder with PaintTarget.exe
class RecordReplayTest
{
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

    static string log;
    static int pass = 0, fail = 0;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) pass++; else fail++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " :: " + detail : ""));
        Console.Out.Flush();
    }

    // The recorder's hooks need this thread to keep pumping messages
    static void Pump(int ms)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); }
    }

    // From another thread: input sent by the thread that owns the hooks can pass them by, and no real mouse does that
    static void Send(NativeMethods.INPUT[] input)
    {
        ThreadPool.QueueUserWorkItem(o => NativeMethods.SendInput((uint)input.Length, input, Marshal.SizeOf(typeof(NativeMethods.INPUT))));
    }

    static void Mouse(uint flags, int data = 0)
    {
        NativeMethods.INPUT[] i = new NativeMethods.INPUT[1];
        i[0].type = NativeMethods.INPUT_MOUSE;
        i[0].u.mi.dwFlags = flags;
        i[0].u.mi.mouseData = unchecked((uint)data);
        Send(i);
        Pump(60);
    }

    // SetCursorPos alone never reaches the recorder's hook, a sent move does
    static void MoveTo(int x, int y)
    {
        Rectangle screen = Screen.PrimaryScreen.Bounds;
        NativeMethods.INPUT[] i = new NativeMethods.INPUT[1];
        i[0].type = NativeMethods.INPUT_MOUSE;
        i[0].u.mi.dx = (x * 65536 + screen.Width - 1) / screen.Width;
        i[0].u.mi.dy = (y * 65536 + screen.Height - 1) / screen.Height;
        i[0].u.mi.dwFlags = 0x8001; // Move, absolute
        Send(i);
        Pump(30);
    }

    static bool IsTargetAt(IntPtr target, int x, int y)
    {
        return NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = x, Y = y }), NativeMethods.GA_ROOT) == target;
    }

    static void Key(ushort vk)
    {
        foreach (uint flags in new uint[] { 0, NativeMethods.KEYEVENTF_KEYUP })
        {
            NativeMethods.INPUT[] i = new NativeMethods.INPUT[1];
            i[0].type = NativeMethods.INPUT_KEYBOARD;
            i[0].u.ki.wVk = vk;
            i[0].u.ki.dwFlags = flags;
            Send(i);
            Pump(50);
        }
    }

    // What the window received: presses, releases, wheel notches and letters. Moves with a button held count once,
    // and only when there are several: Windows sends a single one of its own when a click brings the window to the front.
    static string Received()
    {
        List<string> events = new List<string>();
        int moves = 0;
        foreach (string line in File.ReadAllLines(log))
        {
            string e = line.Substring(line.IndexOf(' ') + 1);
            if (e.StartsWith("key")) continue;
            if (e == "move") { moves++; continue; }
            if (moves >= 3) events.Add("move");
            moves = 0;
            events.Add(e);
        }
        File.WriteAllText(log, "");
        return string.Join(" ", events.ToArray());
    }

    static void Replay(string name, List<MacroStep> steps, bool freeMouse, string want)
    {
        MacroProfile p = new MacroProfile { Name = "Recorded", LoopCount = 1, Steps = steps };
        MacroRunner runner = new MacroRunner();
        runner.Start(p, new List<MacroProfile> { p }, freeMouse);
        Stopwatch sw = Stopwatch.StartNew();
        while (runner.IsRunning && sw.ElapsedMilliseconds < 20000) Pump(50);
        runner.Stop();
        Pump(200);
        string got = Received();
        Check(name, got.Length > 0 && got == want, got);
    }

    [STAThread]
    static int Main(string[] a)
    {
        log = Path.Combine(a[0], "record.log");
        File.WriteAllText(log, "");
        Rectangle work = Screen.PrimaryScreen.WorkingArea;
        int left = work.Right - 460, top = work.Top + 160;
        Process target = Process.Start(new ProcessStartInfo(Path.Combine(a[0], "PaintTarget.exe"), string.Format("paint \"{0}\" {1} {2} 420 300 Sizable \"Record target\"", log, left, top)) { UseShellExecute = false });
        for (int i = 0; i < 100 && target.MainWindowHandle == IntPtr.Zero; i++) { Thread.Sleep(30); target.Refresh(); }
        NativeMethods.SetWindowPos(target.MainWindowHandle, new IntPtr(-1), 0, 0, 0, 0, 0x0013); // On top, not activated
        Pump(300);

        ActionRecorder recorder = ActionRecorder.Instance;
        List<MacroStep> steps = new List<MacroStep>();
        recorder.OnActionCaptured += steps.Add;
        try
        {
            // Nothing is clicked or typed unless it lands on the window of this test
            if (!IsTargetAt(target.MainWindowHandle, left + 100, top + 100) || !IsTargetAt(target.MainWindowHandle, left + 270, top + 180))
            {
                Check("the target window is in reach", false);
                return fail;
            }
            Check("recording starts", recorder.StartRecording());
            Pump(300);
            MoveTo(left + 100, top + 100); Pump(100);
            Mouse(0x0002); Mouse(0x0004); Pump(700); // Left click; the pause keeps it apart from a double click
            MoveTo(left + 150, top + 100); Pump(100);
            Mouse(0x0008); Mouse(0x0010); Pump(300); // Right click
            Mouse(0x0002);
            for (int i = 1; i <= 10; i++) MoveTo(left + 150 + i * 12, top + 100 + i * 8);
            Mouse(0x0004); Pump(700); // Drag
            Mouse(0x0800, 120); Mouse(0x0800, 120); // Two notches up
            Mouse(0x0800, 40); Mouse(0x0800, 40); Mouse(0x0800, 40); Pump(600); // One more in small parts, as a touchpad sends it
            Check("the window has the keyboard", NativeMethods.GetForegroundWindow() == target.MainWindowHandle);
            if (fail == 0) { Key(0x41); Key(0x42); Key(0x43); } // abc
            Pump(1200);
            recorder.StopRecording();
            Pump(300);

            string done = Received();
            Check("the window received what was done", done == "down up down up down move up wheel wheel wheel wheel wheel char char char", done);
            Check("every action was recorded", steps.Count(s => s.ActionType == MacroActionType.MiddleClick && s.ScrollStep == 1) == 3 && steps.Count(s => s.ActionType == MacroActionType.TypeText && s.KeyData == "abc") == 1 && steps.Count(s => s.ActionType == MacroActionType.LeftClick) == 1 && steps.Count(s => s.ActionType == MacroActionType.RightClick) == 1 && steps.Count(s => s.ActionType == MacroActionType.DragDrop) == 1,
                string.Join(", ", steps.Select(s => s.ActionType + "(" + s.HoldMs + ")").ToArray()));

            // A replay sends whole notches, so the three small parts come back as one
            done = done.Replace("wheel wheel wheel wheel wheel", "wheel wheel wheel");

            // Saved and loaded in between, as a user would
            steps = MacroStorage.FromJson(MacroStorage.ToJson(new MacroProfile { Name = "R", Steps = steps })).Steps;
            Replay("replay with the real mouse", steps, false, done);
            SetCursorPos(work.Left + 30, work.Top + 200);
            Pump(200);
            Point before = Cursor.Position;
            Replay("replay in Free Mouse Mode", steps, true, done);
            Check("Free Mouse Mode left the pointer alone", Cursor.Position == before, Cursor.Position + " " + before);
        }
        finally
        {
            recorder.StopRecording();
            target.Kill();
        }
        Console.WriteLine("pass=" + pass + " fail=" + fail);
        return fail;
    }
}
