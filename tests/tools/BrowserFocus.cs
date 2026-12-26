using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using ModernAutoClicker;
using ModernAutoClicker.Advanced;

// Free Mouse clicks on one window of a real browser while another window of it is in front.
// The browser brings the clicked window to the front on every posted click; the focus guard must put the other one back.
// Uses a throwaway profile in <dir>\profile, so the user's own browser and tabs are not touched. Args: dir
class BrowserFocus
{
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);

    static IntPtr FindTop(string titlePrefix)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            StringBuilder s = new StringBuilder(256);
            GetWindowText(h, s, 256);
            if (IsWindowVisible(h) && s.ToString().StartsWith(titlePrefix)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    static void Open(string browser, string profile, string title)
    {
        // What is typed into the text box shows up in the window title
        string page = "data:text/html,<title>" + title + "</title><body style='background:%23ddd'>" + title + "<br><input autofocus oninput=document.title='" + title + ":'+value></body>";
        Process.Start(browser, string.Format("--user-data-dir=\"{0}\" --no-first-run --no-default-browser-check --new-window \"{1}\"", profile, page));
    }

    // Free Mouse Type Text into the page's text box: accented letters must arrive whole
    static void TypeInto(IntPtr window, string browser)
    {
        const string text = "Trùng khớp giả";
        for (int k = 0; k < 5 && GetForegroundWindow() != window; k++) { NativeMethods.ForceSetForegroundWindow(window); Thread.Sleep(200); }
        uint pid;
        NativeMethods.GetWindowThreadProcessId(window, out pid);
        ActionExecutor.Execute(new MacroStep
        {
            ActionType = MacroActionType.TypeText, KeyData = text, HoldMs = 10,
            RelativeToWindow = true, WindowHwnd = window, TargetPid = pid, ProcessName = Path.GetFileNameWithoutExtension(browser)
        }, true);
        Thread.Sleep(700);
        StringBuilder t = new StringBuilder(256);
        GetWindowText(window, t, 256);
        Console.WriteLine((t.ToString().StartsWith("FOCUSPROBE1:" + text) ? "PASS" : "FAIL") + " Type Text arrives in the page as typed :: " + t);
    }

    // Every kind of Free Mouse action on a page that another window covers. The page writes what it received into its title:
    // d/u pressed and released (c, s with Ctrl, Shift), m moved while pressed, w wheel, x right button
    static void CoveredPage(string browser, string profile)
    {
        string page = "data:text/html,<title>FOCUSPROBE3:</title><body style='margin:0;height:4000px;background:%23123456' oncontextmenu='return false'><script>var l='';function a(t){l+=t;document.title='FOCUSPROBE3:'+l}" +
                      "onmousedown=function(e){a((e.button==2?'x':'d')%2B(e.ctrlKey?'c':'')%2B(e.shiftKey?'s':''))};onmouseup=function(){a('u')};onmousemove=function(e){if(e.buttons%26%26l.slice(-1)!='m')a('m')};onwheel=function(){a('w')}</script></body>";
        Process.Start(browser, string.Format("--user-data-dir=\"{0}\" --no-first-run --no-default-browser-check --new-window \"{1}\"", profile, page));
        Thread.Sleep(2500);
        IntPtr window = FindTop("FOCUSPROBE3"), cover = FindTop("FOCUSPROBE2");
        if (window == IntPtr.Zero || cover == IntPtr.Zero) { Console.WriteLine("FAIL the covered page did not open"); return; }
        MoveWindow(window, 520, 60, 480, 420, true);
        MoveWindow(cover, 500, 0, 560, 560, true);
        NativeMethods.SetWindowPos(cover, new IntPtr(-1), 0, 0, 0, 0, 0x0013); // Always on top, not activated
        Thread.Sleep(500);
        uint pid;
        NativeMethods.GetWindowThreadProcessId(window, out pid);

        Func<MacroActionType, MacroStep> step = type => new MacroStep
        {
            ActionType = type, StartPoint = new Point(200, 250), HoldMs = 40, RelativeToWindow = true, WindowHwnd = window, TargetPid = pid,
            ProcessName = Path.GetFileNameWithoutExtension(browser), WindowTitle = "FOCUSPROBE3"
        };
        MacroStep ctrl = step(MacroActionType.PressAndClick), shift = step(MacroActionType.PressAndClick), drag = step(MacroActionType.DragDrop), wheel = step(MacroActionType.MiddleClick);
        ctrl.KeyData = "Ctrl"; shift.KeyData = "Shift"; drag.EndPoint = new Point(320, 300); drag.HoldMs = 300; wheel.ScrollStep = -2;
        string before = "";
        foreach (var t in new[] { Tuple.Create("left click", step(MacroActionType.LeftClick), "du"), Tuple.Create("right click", step(MacroActionType.RightClick), "xu"), Tuple.Create("Ctrl+click", ctrl, "dcu"),
                                  Tuple.Create("Shift+click", shift, "dsu"), Tuple.Create("drag", drag, "dmu"), Tuple.Create("scroll, not covered", wheel, "ww") })
        {
            // Chromium hands a wheel message to whatever window is on top at that point, so scrolling a covered page is not possible this way
            if (t.Item2 == wheel) { MoveWindow(cover, 0, 0, 500, 560, true); Thread.Sleep(500); }
            ActionExecutor.Execute(t.Item2, true);
            Thread.Sleep(600);
            StringBuilder title = new StringBuilder(256);
            GetWindowText(window, title, 256);
            string log = title.ToString().Split(' ')[0].Replace("FOCUSPROBE3:", "");
            string got = log.StartsWith(before) ? log.Substring(before.Length) : log;
            before = log;
            Console.WriteLine((got == t.Item3 ? "PASS" : "FAIL") + " covered page: " + t.Item1 + " :: " + got + " want " + t.Item3);
        }
        NativeMethods.POINT p = new NativeMethods.POINT { X = 200, Y = 250 };
        NativeMethods.ClientToScreen(window, ref p);
        Color open, covered;
        PixelSampler.TryGetPixelColor(step(MacroActionType.IfColor), new Point(p.X, p.Y), out open);
        MoveWindow(cover, 500, 0, 560, 560, true);
        Thread.Sleep(700);
        bool read = PixelSampler.TryGetPixelColor(step(MacroActionType.IfColor), new Point(p.X, p.Y), out covered);
        Console.WriteLine((read && open == covered && open.B > open.R + 30 ? "PASS" : "FAIL") + " covered page: same color as when it is not covered :: " + covered + " " + open);
        using (Process other = Process.Start(new ProcessStartInfo(Path.Combine(Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd((char)92)), "shared\\PaintTarget.exe"), "solid 14C81E 500 0 560 560") { UseShellExecute = false }))
        {
            MoveWindow(cover, 0, 0, 500, 560, true);
            Thread.Sleep(800);
            ActionExecutor.Execute(wheel, true);
            Thread.Sleep(600);
            StringBuilder title = new StringBuilder(256);
            GetWindowText(window, title, 256);
            Console.WriteLine("INFO scroll under a window of another program: " + (title.ToString().Split(' ')[0].EndsWith("mu" + "wwww") ? "arrives" : "does not arrive"));
            other.Kill();
        }
        PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
    }

    static void Main(string[] a)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string dir = a[0];
        string[] browsers =
        {
            Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\Google\Chrome\Application\chrome.exe"),
            Environment.ExpandEnvironmentVariables(@"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe"),
            Environment.ExpandEnvironmentVariables(@"%LocalAppData%\Google\Chrome\Application\chrome.exe"),
            Environment.ExpandEnvironmentVariables(@"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe"),
            Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe")
        };
        string browser = Array.Find(browsers, File.Exists);
        if (browser == null) { Console.WriteLine("SKIP no Chrome or Edge found"); return; }
        string profile = Path.Combine(dir, "profile");
        Directory.CreateDirectory(profile);

        Open(browser, profile, "FOCUSPROBE1");
        Thread.Sleep(4000);
        IntPtr typed = FindTop("FOCUSPROBE1");
        if (typed != IntPtr.Zero) TypeInto(typed, browser);
        Open(browser, profile, "FOCUSPROBE2");
        Thread.Sleep(3000);
        IntPtr w1 = FindTop("FOCUSPROBE1"), w2 = FindTop("FOCUSPROBE2");
        try
        {
            if (w1 == IntPtr.Zero || w2 == IntPtr.Zero) { Console.WriteLine("FAIL the browser windows did not open"); return; }
            CoveredPage(browser, profile);
            NativeMethods.SetWindowPos(w2, new IntPtr(-2), 0, 0, 0, 0, 0x0013);
            MoveWindow(w1, 0, 0, 500, 400, true);
            MoveWindow(w2, 520, 0, 500, 400, true);
            for (int k = 0; k < 5 && GetForegroundWindow() != w2; k++) { NativeMethods.ForceSetForegroundWindow(w2); Thread.Sleep(200); }
            if (GetForegroundWindow() != w2) { Console.WriteLine("SKIP window 2 could not come to the front"); return; }

            uint pid;
            NativeMethods.GetWindowThreadProcessId(w1, out pid);
            StringBuilder t = new StringBuilder(256);
            GetWindowText(w1, t, 256);
            ClickEngine engine = new ClickEngine();
            engine.Start(new ClickConfig
            {
                IntervalMs = 300, Loops = 8, FreeMouseMode = true, RelativeToWindow = true, ClickMode = 0,
                TargetHwnd = w1, TargetPid = pid, TargetProcessName = Path.GetFileNameWithoutExtension(browser), TargetWindowTitle = t.ToString(),
                PointsList = new List<Point> { new Point(100, 100) }
            });

            int samples = 0, w1InFront = 0, steals = 0;
            IntPtr last = w2;
            Stopwatch sw = Stopwatch.StartNew();
            while ((engine.IsRunning || sw.ElapsedMilliseconds < 500) && sw.ElapsedMilliseconds < 8000)
            {
                IntPtr fg = GetForegroundWindow();
                samples++;
                if (fg == w1) { w1InFront++; if (last != w1) steals++; }
                last = fg;
                Thread.Sleep(5);
            }
            Thread.Sleep(500);

            Console.WriteLine(string.Format("{0}: {1} clicks, window 1 took the front {2} times, in front {3} of {4} samples", Path.GetFileName(browser), engine.TotalClicks, steals, w1InFront, samples));
            Console.WriteLine((GetForegroundWindow() == w2 ? "PASS" : "FAIL") + " window 2 is in front after the run");
            Console.WriteLine((w1InFront * 4 < samples ? "PASS" : "FAIL") + " window 1 was in front only briefly");
        }
        finally
        {
            if (w1 != IntPtr.Zero) PostMessage(w1, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
            if (w2 != IntPtr.Zero) PostMessage(w2, 0x0010, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
