using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ModernAutoClicker.Advanced
{
    public static class ActionExecutor
    {
        [ThreadStatic]
        private static Random _random;
        private static Random Rng
        {
            get
            {
                if (_random == null) _random = new Random(Environment.TickCount ^ Thread.CurrentThread.ManagedThreadId);
                return _random;
            }
        }

        public static Point ApplyJitter(Point pt, int jitterPx)
        {
            if (pt == Point.Empty || jitterPx <= 0) return pt;
            int dx = Rng.Next(-jitterPx, jitterPx + 1);
            int dy = Rng.Next(-jitterPx, jitterPx + 1);
            Point moved = new Point(JitterAxis(pt.X, dx), JitterAxis(pt.Y, dy));
            return moved == Point.Empty ? pt : moved; // Empty means "no point" everywhere else
        }

        // A point near the left or top edge must not slip out of its window. One that is already on the other side of zero (a screen left of or above the main one) stays free to move.
        private static int JitterAxis(int value, int delta)
        {
            return value >= 0 ? Math.Max(0, value + delta) : value + delta;
        }

        public static int ApplyHoldInterval(int baseHoldMs, int randIntervalMs)
        {
            if (randIntervalMs <= 0) return Math.Max(1, baseHoldMs);
            int delta = Rng.Next(-randIntervalMs, randIntervalMs + 1);
            return Math.Max(1, baseHoldMs + delta); // Never < 1ms
        }

        public static int ApplyDelayInterval(int baseDelayMs, int randIntervalMs)
        {
            if (randIntervalMs <= 0) return Math.Max(0, baseDelayMs);
            int delta = Rng.Next(-randIntervalMs, randIntervalMs + 1);
            return Math.Max(0, baseDelayMs + delta); // Never < 0ms
        }

        public static bool MatchesColor(Color actual, Color target, int tolerance = 10)
        {
            int dr = Math.Abs((int)actual.R - (int)target.R);
            int dg = Math.Abs((int)actual.G - (int)target.G);
            int db = Math.Abs((int)actual.B - (int)target.B);
            return (dr <= tolerance && dg <= tolerance && db <= tolerance);
        }

        // True when running this step needs its target window. Delay, RunScript and RepeatTimer never touch it, even if a default target is stored on them.
        public static bool UsesTargetWindow(MacroStep step)
        {
            if (step == null || !step.RelativeToWindow) return false;
            if (step.ActionType == MacroActionType.Delay || step.ActionType == MacroActionType.RunScript || step.ActionType == MacroActionType.RepeatTimer) return false;
            return step.WindowHwnd != IntPtr.Zero || !string.IsNullOrEmpty(step.ProcessName) || !string.IsNullOrEmpty(step.WindowTitle) || step.TargetPid > 0;
        }

        public static IntPtr EnsureTargetWindowHandle(MacroStep step)
        {
            if (step == null || !step.RelativeToWindow || (step.WindowHwnd == IntPtr.Zero && string.IsNullOrEmpty(step.ProcessName) && step.TargetPid == 0)) return IntPtr.Zero;

            IntPtr hWnd = step.WindowHwnd;
            if (!NativeMethods.IsValidWindowHandle(hWnd, step.TargetPid, step.ProcessName))
            {
                hWnd = NativeMethods.FindWindowByTarget(step.ProcessName, step.WindowTitle, step.WindowIndex, step.TargetPid);
                if (hWnd != IntPtr.Zero)
                {
                    step.WindowHwnd = hWnd;
                    uint p;
                    NativeMethods.GetWindowThreadProcessId(hWnd, out p);
                    if (p > 0) step.TargetPid = p;
                }
                else
                {
                    step.WindowHwnd = IntPtr.Zero;
                }
            }
            return hWnd;
        }

        public static Point ResolveActualScreenPoint(MacroStep step, Point localPt)
        {
            if (localPt == Point.Empty) return Point.Empty;
            IntPtr hWnd = EnsureTargetWindowHandle(step);
            if (hWnd != IntPtr.Zero)
            {
                NativeMethods.POINT origin = new NativeMethods.POINT { X = 0, Y = 0 };
                if (NativeMethods.ClientToScreen(hWnd, ref origin))
                {
                    return new Point(origin.X + localPt.X, origin.Y + localPt.Y);
                }
            }

            return localPt;
        }

        public static Point ResolveScreenPointToRelative(MacroStep step, Point screenPt)
        {
            if (screenPt == Point.Empty) return Point.Empty;
            IntPtr hWnd = EnsureTargetWindowHandle(step);
            if (hWnd != IntPtr.Zero)
            {
                NativeMethods.POINT np = new NativeMethods.POINT { X = screenPt.X, Y = screenPt.Y };
                if (NativeMethods.ScreenToClient(hWnd, ref np))
                {
                    return new Point(np.X, np.Y);
                }
            }

            return screenPt;
        }

        public static Point GetTargetClickPoint(MacroStep step, int randJitterPx, out Point rawClickPt)
        {
            if (step == null)
            {
                rawClickPt = Point.Empty;
                return Point.Empty;
            }

            // If Area Target is configured (EndPoint is defined and not equal to StartPoint)
            if (step.EndPoint != Point.Empty && step.EndPoint != step.StartPoint)
            {
                int minX = Math.Min(step.StartPoint.X, step.EndPoint.X);
                int maxX = Math.Max(step.StartPoint.X, step.EndPoint.X);
                int minY = Math.Min(step.StartPoint.Y, step.EndPoint.Y);
                int maxY = Math.Max(step.StartPoint.Y, step.EndPoint.Y);

                int randX = Rng.Next(minX, maxX + 1);
                int randY = Rng.Next(minY, maxY + 1);
                rawClickPt = ApplyJitter(new Point(randX, randY), randJitterPx);
            }
            else
            {
                rawClickPt = ApplyJitter(step.StartPoint, randJitterPx);
            }

            return ResolveActualScreenPoint(step, rawClickPt);
        }

        public static void Execute(MacroStep step, bool freeMouseMode, int randIntervalMs = 0, int randJitterPx = 0)
        {
            if (step == null) return;

            int hold = ApplyHoldInterval(step.HoldMs, randIntervalMs);
            Point rawStart = ApplyJitter(step.StartPoint, randJitterPx);
            Point rawEnd = ApplyJitter(step.EndPoint, randJitterPx);

            Point startPt = ResolveActualScreenPoint(step, rawStart);
            Point endPt = ResolveActualScreenPoint(step, rawEnd);

            Point rawClickPt;
            Point clickPt = GetTargetClickPoint(step, randJitterPx, out rawClickPt);

            IntPtr directHwnd = IntPtr.Zero;
            if (freeMouseMode && step.RelativeToWindow && (step.WindowHwnd != IntPtr.Zero || !string.IsNullOrEmpty(step.ProcessName) || step.TargetPid > 0))
            {
                directHwnd = step.WindowHwnd;
                if (!NativeMethods.IsValidWindowHandle(directHwnd, step.TargetPid, step.ProcessName))
                {
                    directHwnd = NativeMethods.FindWindowByTarget(step.ProcessName, step.WindowTitle, step.WindowIndex, step.TargetPid);
                    if (directHwnd != IntPtr.Zero)
                    {
                        step.WindowHwnd = directHwnd;
                        uint p;
                        NativeMethods.GetWindowThreadProcessId(directHwnd, out p);
                        if (p > 0) step.TargetPid = p;
                    }
                    else
                    {
                        step.WindowHwnd = IntPtr.Zero;
                    }
                }
            }
            else if (!freeMouseMode && step.RelativeToWindow && (step.WindowHwnd != IntPtr.Zero || !string.IsNullOrEmpty(step.ProcessName) || step.TargetPid > 0))
            {
                IntPtr targetWin = step.WindowHwnd;
                if (!NativeMethods.IsValidWindowHandle(targetWin, step.TargetPid, step.ProcessName))
                {
                    targetWin = NativeMethods.FindWindowByTarget(step.ProcessName, step.WindowTitle, step.WindowIndex, step.TargetPid);
                    if (targetWin != IntPtr.Zero)
                    {
                        step.WindowHwnd = targetWin;
                        uint p;
                        NativeMethods.GetWindowThreadProcessId(targetWin, out p);
                        if (p > 0) step.TargetPid = p;
                    }
                    else
                    {
                        step.WindowHwnd = IntPtr.Zero;
                    }
                }

                if (targetWin != IntPtr.Zero)
                {
                    NativeMethods.ForceSetForegroundWindow(targetWin);
                    Thread.Sleep(25); // Settle delay to let OS transition focus and avoid missed click
                }
            }

            switch (step.ActionType)
            {
                case MacroActionType.LeftClick:
                    if (directHwnd != IntPtr.Zero && rawClickPt != Point.Empty)
                        PerformClickDirectToWindow(directHwnd, rawClickPt, 0, hold);
                    else
                        PerformClick(clickPt, 0, hold, freeMouseMode);
                    break;

                case MacroActionType.RightClick:
                    if (directHwnd != IntPtr.Zero && rawClickPt != Point.Empty)
                        PerformClickDirectToWindow(directHwnd, rawClickPt, 1, hold);
                    else
                        PerformClick(clickPt, 1, hold, freeMouseMode);
                    break;

                case MacroActionType.MiddleClick:
                    PerformMiddleScroll(clickPt, rawClickPt, directHwnd, step.ScrollStep, hold, freeMouseMode);
                    break;

                case MacroActionType.DoubleClick:
                    if (freeMouseMode)
                    {
                        if (directHwnd != IntPtr.Zero && rawClickPt != Point.Empty)
                            PerformClickDirectToWindow(directHwnd, rawClickPt, 3, hold);
                        else
                            PerformClick(clickPt, 3, hold, true);
                    }
                    else
                    {
                        if (directHwnd != IntPtr.Zero && rawClickPt != Point.Empty)
                        {
                            PerformClickDirectToWindow(directHwnd, rawClickPt, 0, hold);
                            Thread.Sleep(Math.Max(20, System.Windows.Forms.SystemInformation.DoubleClickTime / 3));
                            if (!CancellableSleep.ThreadKeepsRunning) return;
                            PerformClickDirectToWindow(directHwnd, rawClickPt, 0, hold);
                        }
                        else
                        {
                            PerformClick(clickPt, 0, hold, false);
                            Thread.Sleep(Math.Max(20, System.Windows.Forms.SystemInformation.DoubleClickTime / 3));
                            if (!CancellableSleep.ThreadKeepsRunning) return;
                            PerformClick(clickPt, 0, hold, false);
                        }
                    }
                    break;

                case MacroActionType.DragDrop:
                    if (freeMouseMode)
                        NativeMethods.PostDrag(directHwnd, startPt, endPt, hold, step.DragButton, 0);
                    else
                        PerformDrag(startPt, endPt, hold, step.DragButton);
                    break;

                case MacroActionType.PressAndClick:
                    ExecutePressAndClick(step, clickPt, startPt, endPt, rawClickPt, directHwnd, hold, freeMouseMode);
                    break;

                // Keys reach a window in the background only when the step names one; with All Screens they go to the window in front
                case MacroActionType.KeyPress:
                    if (directHwnd != IntPtr.Zero)
                        KeyboardSimulator.PostKeyPress(KeyboardSimulator.KeyTarget(directHwnd), step.KeyData, hold);
                    else
                        KeyboardSimulator.ExecuteKeyPress(step.KeyData, hold);
                    break;

                case MacroActionType.TypeText:
                    if (directHwnd != IntPtr.Zero)
                        KeyboardSimulator.PostTypeText(KeyboardSimulator.KeyTarget(directHwnd), step.KeyData, hold);
                    else
                        KeyboardSimulator.ExecuteTypeText(step.KeyData, hold);
                    break;

                case MacroActionType.Delay:
                    CancellableSleep.Sleep(hold);
                    break;

                case MacroActionType.WaitColor:
                case MacroActionType.IfColor:
                case MacroActionType.WaitChange:
                    // Handled in MacroRunner
                    break;
            }
        }

        private static void ExecutePressAndClick(MacroStep step, Point clickPt, Point startPt, Point endPt, Point rawClickPt, IntPtr directHwnd, int hold, bool freeMouseMode)
        {
            if (step == null) return;
            string keyCombo = !string.IsNullOrEmpty(step.KeyData) ? step.KeyData : "Ctrl";
            int mode = step.PressClickMode; // 0: Left, 1: Right, 2: Middle, 3: DragDrop
            int order = step.PressClickOrder; // 0: PressFirst (Phím ➔ Click), 1: ClickFirst (Click ➔ Phím)

            if (freeMouseMode)
            {
                ExecutePressAndClickInBackground(keyCombo, mode, order, step.DragButton, clickPt, rawClickPt, startPt, endPt, directHwnd, hold);
                return;
            }

            if (order == 0) // Key First: Press Key -> Click/Drag -> Release Key
            {
                try
                {
                    KeyboardSimulator.KeyDown(keyCombo);
                    Thread.Sleep(10);

                    if (mode == 3) // DragDrop
                    {
                        PerformDrag(startPt, endPt, hold, step.DragButton);
                    }
                    else // Click
                    {
                        int mouseBtn = (mode == 1) ? 1 : (mode == 2 ? 2 : 0);
                        PerformClick(clickPt, mouseBtn, hold, false);
                    }
                }
                finally
                {
                    Thread.Sleep(10);
                    KeyboardSimulator.KeyUp(keyCombo);
                }
            }
            else // Click First: Mouse Down -> Press Key -> Mouse Up
            {
                if (mode == 3) // DragDrop: Mouse Down -> Key Down -> Drag -> Key Up -> Mouse Up
                {
                    if (startPt == Point.Empty && endPt == Point.Empty) return;
                    NativeMethods.SetCursorPos(startPt.X, startPt.Y);
                    Thread.Sleep(10);

                    uint downFlag = NativeMethods.MOUSEEVENTF_LEFTDOWN;
                    uint upFlag = NativeMethods.MOUSEEVENTF_LEFTUP;
                    if (step.DragButton == 1) { downFlag = NativeMethods.MOUSEEVENTF_RIGHTDOWN; upFlag = NativeMethods.MOUSEEVENTF_RIGHTUP; }
                    else if (step.DragButton == 2) { downFlag = NativeMethods.MOUSEEVENTF_MIDDLEDOWN; upFlag = NativeMethods.MOUSEEVENTF_MIDDLEUP; }

                    NativeMethods.INPUT[] inputs = new NativeMethods.INPUT[1];
                    inputs[0].type = NativeMethods.INPUT_MOUSE;
                    inputs[0].u.mi.dwFlags = downFlag;
                    NativeMethods.SendInput(1, inputs, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
                    Thread.Sleep(10);

                    try
                    {
                        KeyboardSimulator.KeyDown(keyCombo);
                        Thread.Sleep(10);
                        MouseMovementSimulator.MoveSmoothly(startPt, endPt, Math.Max(20, hold), () => CancellableSleep.ThreadKeepsRunning);
                        Thread.Sleep(10);
                    }
                    finally
                    {
                        KeyboardSimulator.KeyUp(keyCombo);
                        inputs[0].u.mi.dwFlags = upFlag;
                        NativeMethods.SendInput(1, inputs, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
                    }
                }
                else // Click: Move -> Mouse Down -> Key Press -> Mouse Up
                {
                    int mouseBtn = (mode == 1) ? 1 : (mode == 2 ? 2 : 0);
                    if (clickPt != Point.Empty)
                    {
                        NativeMethods.SetCursorPos(clickPt.X, clickPt.Y);
                        Thread.Sleep(15);
                    }

                    uint downFlag = (mouseBtn == 1) ? NativeMethods.MOUSEEVENTF_RIGHTDOWN :
                                    (mouseBtn == 2 ? NativeMethods.MOUSEEVENTF_MIDDLEDOWN : NativeMethods.MOUSEEVENTF_LEFTDOWN);
                    uint upFlag = (mouseBtn == 1) ? NativeMethods.MOUSEEVENTF_RIGHTUP :
                                  (mouseBtn == 2 ? NativeMethods.MOUSEEVENTF_MIDDLEUP : NativeMethods.MOUSEEVENTF_LEFTUP);

                    NativeMethods.INPUT[] downInp = new NativeMethods.INPUT[1];
                    downInp[0].type = NativeMethods.INPUT_MOUSE;
                    downInp[0].u.mi.dwFlags = downFlag;
                    NativeMethods.SendInput(1, downInp, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
                    Thread.Sleep(10);

                    try
                    {
                        KeyboardSimulator.ExecuteKeyPress(keyCombo, hold);
                    }
                    finally
                    {
                        Thread.Sleep(10);
                        NativeMethods.INPUT[] upInp = new NativeMethods.INPUT[1];
                        upInp[0].type = NativeMethods.INPUT_MOUSE;
                        upInp[0].u.mi.dwFlags = upFlag;
                        NativeMethods.SendInput(1, upInp, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
                    }
                }
            }
        }

        // Free Mouse: everything goes as messages to the target (or to the window under the point with All Screens).
        // Ctrl / Shift also ride on the mouse messages as MK_* flags, which is what most apps read for Ctrl+Click / Shift+Click.
        private static void ExecutePressAndClickInBackground(string keyCombo, int mode, int order, int dragButton, Point clickPt, Point rawClickPt, Point startPt, Point endPt, IntPtr directHwnd, int hold)
        {
            Point anchor = mode == 3 ? startPt : clickPt;
            if (anchor == Point.Empty) return;
            IntPtr window = directHwnd != IntPtr.Zero ? directHwnd : NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = anchor.X, Y = anchor.Y });
            IntPtr keyTarget = KeyboardSimulator.KeyTarget(window);
            int keyFlags = GetMouseKeyFlags(keyCombo);
            int mouseBtn = (mode == 1) ? 1 : (mode == 2 ? 2 : 0);

            if (order == 0 || mode == 3) // Key down, click or drag, key up
            {
                KeyboardSimulator.PostKeyDown(keyTarget, keyCombo);
                try
                {
                    if (mode == 3)
                        NativeMethods.PostDrag(directHwnd, startPt, endPt, hold, dragButton, keyFlags);
                    else if (directHwnd != IntPtr.Zero && rawClickPt != Point.Empty)
                        NativeMethods.PerformClickDirectToWindow(directHwnd, rawClickPt.X, rawClickPt.Y, mouseBtn, hold, keyFlags);
                    else
                        NativeMethods.SendBackgroundClick(clickPt.X, clickPt.Y, mouseBtn, hold, keyFlags);
                }
                finally
                {
                    KeyboardSimulator.PostKeyUp(keyTarget, keyCombo);
                }
                return;
            }

            // Click first: button down, key press, button up
            NativeMethods.PostButton(directHwnd, clickPt, mouseBtn, true, 0);
            try
            {
                Thread.Sleep(10);
                KeyboardSimulator.PostKeyPress(keyTarget, keyCombo, hold);
                Thread.Sleep(10);
            }
            finally
            {
                NativeMethods.PostButton(directHwnd, clickPt, mouseBtn, false, 0);
            }
        }

        // Ctrl / Shift of a Press & Click key combination, as MK_* flags for clicks posted to a window (Alt and other keys have no flag)
        private static int GetMouseKeyFlags(string keyCombo)
        {
            List<byte> modifiers;
            byte mainVk;
            KeyboardSimulator.ParseKeyCombo(keyCombo, out modifiers, out mainVk);
            int flags = 0;
            if (modifiers.Contains(0x11)) flags |= NativeMethods.MK_CONTROL;
            if (modifiers.Contains(0x10)) flags |= NativeMethods.MK_SHIFT;
            return flags;
        }

        private static void PerformClickDirectToWindow(IntPtr hWnd, Point clientPt, int button, int holdMs)
        {
            NativeMethods.PerformClickDirectToWindow(hWnd, clientPt.X, clientPt.Y, button, holdMs);
        }

        private static void PerformClick(Point pt, int button, int holdMs, bool freeMouseMode)
        {
            if (pt != Point.Empty)
            {
                if (freeMouseMode)
                {
                    NativeMethods.SendBackgroundClick(pt.X, pt.Y, button, holdMs);
                    return;
                }

                NativeMethods.SetCursorPos(pt.X, pt.Y);
                Thread.Sleep(25); // Settle delay to allow OS message queue & hover states to update
            }

            NativeMethods.SendPhysicalClick(button, holdMs);
        }

        private static void PerformMiddleScroll(Point pt, Point rawPt, IntPtr directHwnd, int scrollStep, int holdMs, bool freeMouseMode)
        {
            // 1. If scrollStep == 0 -> Perform Middle Click
            if (scrollStep == 0)
            {
                if (directHwnd != IntPtr.Zero && rawPt != Point.Empty)
                    PerformClickDirectToWindow(directHwnd, rawPt, 2, holdMs);
                else
                    PerformClick(pt, 2, holdMs, freeMouseMode);
                return;
            }

            // 2. If scrollStep != 0 -> Emulate physical mouse wheel notches paced by Hold (ms)
            int totalNotches = Math.Abs(scrollStep);
            int direction = Math.Sign(scrollStep); // +1: Up, -1: Down
            int singleDelta = direction * 120; // 1 notch = 120 in Windows API

            // Total hold duration divided evenly by total notches: e.g. Hold 300ms / 3 notches = 100ms per notch
            int delayPerNotch = (totalNotches > 0 && holdMs > 0) ? Math.Max(1, holdMs / totalNotches) : 10;

            if (pt != Point.Empty)
            {
                if (freeMouseMode)
                {
                    // To the step's window when it has one, so a window behind others still scrolls
                    NativeMethods.PostWheel(directHwnd, pt, totalNotches, singleDelta, delayPerNotch);
                    return;
                }

                NativeMethods.SetCursorPos(pt.X, pt.Y);
                Thread.Sleep(25);
            }

            // Physical multi-notch wheel dispatch (Identical to physical mouse hardware)
            NativeMethods.INPUT[] inputs = new NativeMethods.INPUT[1];
            inputs[0].type = NativeMethods.INPUT_MOUSE;
            inputs[0].u.mi.dwFlags = NativeMethods.MOUSEEVENTF_WHEEL;
            inputs[0].u.mi.mouseData = (uint)singleDelta;

            for (int i = 0; i < totalNotches && CancellableSleep.ThreadKeepsRunning; i++)
            {
                NativeMethods.SendInput(1, inputs, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
                CancellableSleep.Sleep(delayPerNotch);
            }
        }

        private static void PerformDrag(Point start, Point end, int durationMs, int dragButton = 0)
        {
            if (start == Point.Empty && end == Point.Empty) return;

            durationMs = Math.Max(20, durationMs);

            // Move to start point
            NativeMethods.SetCursorPos(start.X, start.Y);
            Thread.Sleep(10);

            uint downFlag = NativeMethods.MOUSEEVENTF_LEFTDOWN;
            uint upFlag = NativeMethods.MOUSEEVENTF_LEFTUP;

            if (dragButton == 1) // Right Mouse
            {
                downFlag = NativeMethods.MOUSEEVENTF_RIGHTDOWN;
                upFlag = NativeMethods.MOUSEEVENTF_RIGHTUP;
            }
            else if (dragButton == 2) // Middle Mouse
            {
                downFlag = NativeMethods.MOUSEEVENTF_MIDDLEDOWN;
                upFlag = NativeMethods.MOUSEEVENTF_MIDDLEUP;
            }

            // Button Down
            NativeMethods.INPUT[] inputs = new NativeMethods.INPUT[1];
            inputs[0].type = NativeMethods.INPUT_MOUSE;
            inputs[0].u.mi.dwFlags = downFlag;
            NativeMethods.SendInput(1, inputs, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            Thread.Sleep(10);

            // Smooth mouse move from start to end over durationMs
            MouseMovementSimulator.MoveSmoothly(start, end, durationMs, () => CancellableSleep.ThreadKeepsRunning);
            Thread.Sleep(10);

            // Button Up
            inputs[0].u.mi.dwFlags = upFlag;
            NativeMethods.SendInput(1, inputs, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }
    }
}
