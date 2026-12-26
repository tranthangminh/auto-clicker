using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ModernAutoClicker.Advanced;

namespace ModernAutoClicker
{
    /// <summary>
    /// Universal Multi-Tier Pixel & Screen Sampler.
    /// Supports reading pixels and capturing areas both on the visible screen
    /// and from background windows occluded/covered by other windows (BlueStacks, Chrome, Games, etc.)
    /// via DWM DirectComposition (PW_RENDERFULLCONTENT) and GDI PrintWindow.
    /// </summary>
    public static class PixelSampler
    {
        private static IntPtr GetWindowUnderOurOverlay(NativeMethods.POINT pt)
        {
            uint myPid = NativeMethods.CurrentProcessId;
            IntPtr wnd = NativeMethods.GetTopLevelWindow(NativeMethods.WindowFromPoint(pt));
            while (wnd != IntPtr.Zero)
            {
                uint pid;
                NativeMethods.GetWindowThreadProcessId(wnd, out pid);
                if (pid != myPid && pid != 0 && NativeMethods.IsShownAt(wnd, pt)) return wnd;
                wnd = NativeMethods.GetWindow(wnd, 2 /* GW_HWNDNEXT */);
            }
            return IntPtr.Zero;
        }

        /// <summary>
        /// Gets the pixel color for a macro step. If the target window is specified and currently
        /// occluded by another window or Map Overlay, samples directly from the target window's background surface.
        /// False when the target is covered there and cannot be read: the screen would only show the window on top of it.
        /// </summary>
        public static bool TryGetPixelColor(MacroStep step, Point sampleScreenPt, out Color color)
        {
            color = Color.Black;
            if (sampleScreenPt == Point.Empty) return true;

            IntPtr hWnd = IntPtr.Zero;
            if (step != null && step.RelativeToWindow && (step.WindowHwnd != IntPtr.Zero || !string.IsNullOrEmpty(step.ProcessName)))
            {
                hWnd = step.WindowHwnd;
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
            }

            NativeMethods.POINT sPt = new NativeMethods.POINT { X = sampleScreenPt.X, Y = sampleScreenPt.Y };
            IntPtr topAtPt = NativeMethods.WindowFromPoint(sPt);
            uint topPid = 0;
            if (topAtPt != IntPtr.Zero) NativeMethods.GetWindowThreadProcessId(topAtPt, out topPid);
            uint myPid = NativeMethods.CurrentProcessId;
            bool isOurOverlay = (topPid == myPid);

            if (hWnd != IntPtr.Zero)
            {
                bool isDirectlyVisible = !isOurOverlay &&
                                         (topAtPt == hWnd ||
                                          NativeMethods.IsChild(hWnd, topAtPt) ||
                                          (topAtPt != IntPtr.Zero && NativeMethods.GetTopLevelWindow(topAtPt) == NativeMethods.GetTopLevelWindow(hWnd)));

                // Fast Path: Point is directly visible on screen (not covered by an unrelated window or our overlay)
                if (isDirectlyVisible)
                {
                    color = NativeMethods.GetPixelColor(sampleScreenPt.X, sampleScreenPt.Y);
                    return true;
                }

                // Background Path: Point is occluded by another window or our Map Overlay -> Sample from target's backing surface
                return TrySampleWindowPixel(hWnd, sampleScreenPt, out color);
            }
            else if (isOurOverlay)
            {
                // RelativeToWindow is off, but Map Overlay is covering the sampled pixel -> Bypass overlay
                IntPtr underWnd = GetWindowUnderOurOverlay(sPt);
                if (underWnd != IntPtr.Zero && TrySampleWindowPixel(underWnd, sampleScreenPt, out color)) return true;
            }

            // Default Fallback: Sample composited screen DC
            color = NativeMethods.GetPixelColor(sampleScreenPt.X, sampleScreenPt.Y);
            return true;
        }

        /// <summary>
        /// Attempts to sample a pixel from the specified window using multi-tier fallback:
        /// Tier 1: DWM DirectComposition (PW_RENDERFULLCONTENT = 2) for modern GPU/accelerated apps
        /// Tier 2: Classic GDI PrintWindow (PW_CLIENTONLY = 1)
        /// Tier 3: Direct Client DC (GetDC)
        /// </summary>
        private static bool TrySampleWindowPixel(IntPtr targetHwnd, Point screenPt, out Color color)
        {
            color = Color.Black;
            if (targetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(targetHwnd)) return false;

            IntPtr topHwnd = NativeMethods.GetTopLevelWindow(targetHwnd);
            if (topHwnd == IntPtr.Zero) topHwnd = targetHwnd;

            NativeMethods.POINT clientPt = new NativeMethods.POINT { X = screenPt.X, Y = screenPt.Y };
            if (!NativeMethods.ScreenToClient(topHwnd, ref clientPt)) return false;

            NativeMethods.RECT rc;
            if (!NativeMethods.GetClientRect(topHwnd, out rc)) return false;

            int w = rc.Right - rc.Left;
            int h = rc.Bottom - rc.Top;
            if (w <= 0 || h <= 0) return false;
            if (clientPt.X < 0 || clientPt.X >= w || clientPt.Y < 0 || clientPt.Y >= h) return false;

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;

            IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
            IntPtr hBmp = NativeMethods.CreateCompatibleBitmap(screenDc, w, h);
            IntPtr oldBmp = NativeMethods.SelectObject(memDc, hBmp);

            try
            {
                bool pwSuccess = PrintClientArea(topHwnd, memDc);

                // Tier 3: If target is a specific child, attempt direct capture on child window
                if (!pwSuccess && targetHwnd != topHwnd)
                {
                    NativeMethods.POINT childPt = new NativeMethods.POINT { X = screenPt.X, Y = screenPt.Y };
                    if (NativeMethods.ScreenToClient(targetHwnd, ref childPt))
                    {
                        pwSuccess = NativeMethods.PrintWindow(targetHwnd, memDc, NativeMethods.PW_CLIENTONLY);
                        if (pwSuccess)
                        {
                            clientPt = childPt;
                        }
                    }
                }

                if (pwSuccess)
                {
                    uint pixel = NativeMethods.GetPixel(memDc, clientPt.X, clientPt.Y);
                    if (pixel != 0xFFFFFFFF)
                    {
                        byte r = (byte)(pixel & 0x000000FF);
                        byte g = (byte)((pixel & 0x0000FF00) >> 8);
                        byte b = (byte)((pixel & 0x00FF0000) >> 16);
                        color = Color.FromArgb(r, g, b);
                        return true;
                    }
                }

                // Tier 4: Direct Client DC
                IntPtr winDc = NativeMethods.GetDC(targetHwnd);
                if (winDc != IntPtr.Zero)
                {
                    try
                    {
                        NativeMethods.POINT cPt = new NativeMethods.POINT { X = screenPt.X, Y = screenPt.Y };
                        NativeMethods.ScreenToClient(targetHwnd, ref cPt);
                        uint pixel = NativeMethods.GetPixel(winDc, cPt.X, cPt.Y);
                        if (pixel != 0xFFFFFFFF)
                        {
                            byte r = (byte)(pixel & 0x000000FF);
                            byte g = (byte)((pixel & 0x0000FF00) >> 8);
                            byte b = (byte)((pixel & 0x00FF0000) >> 16);
                            color = Color.FromArgb(r, g, b);
                            return true;
                        }
                    }
                    finally
                    {
                        NativeMethods.ReleaseDC(targetHwnd, winDc);
                    }
                }
            }
            catch (Exception caught) { MaxApp.Common.AppLog.Caught(caught); }
            finally
            {
                NativeMethods.SelectObject(memDc, oldBmp);
                NativeMethods.DeleteObject(hBmp);
                NativeMethods.DeleteDC(memDc);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }

            return false;
        }

        // The client area only: without PW_CLIENTONLY the title bar and border are drawn too and shift every pixel.
        // The first try covers BlueStacks, Chrome, Discord and DirectX windows, the second one is classic GDI.
        private static bool PrintClientArea(IntPtr hWnd, IntPtr memDc)
        {
            return NativeMethods.PrintWindow(hWnd, memDc, NativeMethods.PW_CLIENTONLY | NativeMethods.PW_RENDERFULLCONTENT) ||
                   NativeMethods.PrintWindow(hWnd, memDc, NativeMethods.PW_CLIENTONLY);
        }

        /// <summary>
        /// Captures an area bitmap for image or color search. Automatically resolves
        /// background surfaces if the target window is occluded.
        /// Caller is responsible for disposing the returned Bitmap!
        /// </summary>
        /// <param name="origin">Screen position of the bitmap's top left corner: only the part of the area that lies on the screen, or inside a covered window, is captured.</param>
        /// <returns>Null when there is nothing to read, also when the target window is covered and cannot be read.</returns>
        public static Bitmap CaptureAreaBitmap(MacroStep step, Rectangle scanRect, out Point origin)
        {
            origin = scanRect.Location;
            if (scanRect.Width <= 0 || scanRect.Height <= 0) return null;

            int minX = SystemInformation.VirtualScreen.Left;
            int minY = SystemInformation.VirtualScreen.Top;
            int maxX = SystemInformation.VirtualScreen.Right;
            int maxY = SystemInformation.VirtualScreen.Bottom;

            int left = Math.Max(minX, scanRect.Left);
            int top = Math.Max(minY, scanRect.Top);
            int right = Math.Min(maxX, scanRect.Right);
            int bottom = Math.Min(maxY, scanRect.Bottom);

            int width = right - left;
            int height = bottom - top;
            if (width <= 0 || height <= 0) return null;
            origin = new Point(left, top);

            Point centerPt = new Point(left + width / 2, top + height / 2);
            NativeMethods.POINT sCenterPt = new NativeMethods.POINT { X = centerPt.X, Y = centerPt.Y };
            IntPtr topAtPt = NativeMethods.WindowFromPoint(sCenterPt);
            uint topPid = 0;
            if (topAtPt != IntPtr.Zero) NativeMethods.GetWindowThreadProcessId(topAtPt, out topPid);
            uint myPid = NativeMethods.CurrentProcessId;
            bool isOurOverlay = (topPid == myPid);

            // Check if covered window background capture is required
            if (step != null && step.RelativeToWindow && (step.WindowHwnd != IntPtr.Zero || !string.IsNullOrEmpty(step.ProcessName)))
            {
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

                if (hWnd != IntPtr.Zero)
                {
                    bool isDirectlyVisible = !isOurOverlay &&
                                              (topAtPt == hWnd ||
                                               NativeMethods.IsChild(hWnd, topAtPt) ||
                                               (topAtPt != IntPtr.Zero && NativeMethods.GetTopLevelWindow(topAtPt) == NativeMethods.GetTopLevelWindow(hWnd)));

                    if (!isDirectlyVisible)
                    {
                        return TryCaptureWindowArea(hWnd, new Rectangle(left, top, width, height), ref origin);
                    }
                }
            }

            // Fast Path: Capture from visible screen
            try
            {
                Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(left, top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
                    if (isOurOverlay && (step == null || !step.RelativeToWindow)) DrawWindowUnderOurs(g, topAtPt, sCenterPt, new Rectangle(left, top, width, height));
                }
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        // Where one of our own windows lies in the middle of the area, shows what is behind it. The rest of the screen stays as it is.
        private static void DrawWindowUnderOurs(Graphics g, IntPtr ourWindow, NativeMethods.POINT at, Rectangle area)
        {
            IntPtr underWnd = GetWindowUnderOurOverlay(at);
            NativeMethods.RECT ours;
            if (underWnd == IntPtr.Zero || !NativeMethods.GetWindowRect(NativeMethods.GetTopLevelWindow(ourWindow), out ours)) return;

            Point origin = area.Location;
            using (Bitmap under = TryCaptureWindowArea(underWnd, area, ref origin))
            {
                if (under == null) return;
                g.SetClip(new Rectangle(ours.Left - area.Left, ours.Top - area.Top, ours.Right - ours.Left, ours.Bottom - ours.Top));
                g.DrawImageUnscaled(under, origin.X - area.Left, origin.Y - area.Top);
            }
        }

        private static Bitmap TryCaptureWindowArea(IntPtr targetHwnd, Rectangle screenRect, ref Point origin)
        {
            if (targetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(targetHwnd)) return null;

            IntPtr topHwnd = NativeMethods.GetTopLevelWindow(targetHwnd);
            if (topHwnd == IntPtr.Zero) topHwnd = targetHwnd;

            NativeMethods.RECT rc;
            if (!NativeMethods.GetClientRect(topHwnd, out rc)) return null;

            int winW = rc.Right - rc.Left;
            int winH = rc.Bottom - rc.Top;
            if (winW <= 0 || winH <= 0) return null;

            NativeMethods.POINT pTopLeft = new NativeMethods.POINT { X = screenRect.Left, Y = screenRect.Top };
            if (!NativeMethods.ScreenToClient(topHwnd, ref pTopLeft)) return null;

            Rectangle wanted = new Rectangle(pTopLeft.X, pTopLeft.Y, screenRect.Width, screenRect.Height);
            Rectangle cropRect = Rectangle.Intersect(wanted, new Rectangle(0, 0, winW, winH));
            if (cropRect.Width <= 0 || cropRect.Height <= 0) return null;

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return null;

            IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
            IntPtr hBmp = NativeMethods.CreateCompatibleBitmap(screenDc, winW, winH);
            IntPtr oldBmp = NativeMethods.SelectObject(memDc, hBmp);

            Bitmap result = null;
            try
            {
                if (PrintClientArea(topHwnd, memDc))
                {
                    using (Bitmap fullWindowBmp = Bitmap.FromHbitmap(hBmp))
                    {
                        result = fullWindowBmp.Clone(cropRect, PixelFormat.Format32bppArgb);
                    }
                    origin = new Point(screenRect.Left + cropRect.Left - wanted.Left, screenRect.Top + cropRect.Top - wanted.Top);
                }
            }
            catch (Exception caught) { MaxApp.Common.AppLog.Caught(caught); }
            finally
            {
                NativeMethods.SelectObject(memDc, oldBmp);
                NativeMethods.DeleteObject(hBmp);
                NativeMethods.DeleteDC(memDc);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }

            return result;
        }

        /// <summary>
        /// Finds matching pixel inside an area, supporting both direct screen and occluded windows.
        /// </summary>
        public static Point FindMatchingPixelInArea(MacroStep step, Rectangle area, Color target, int tolerance = 10)
        {
            if (area.Width <= 0 || area.Height <= 0) return Point.Empty;

            Point origin;
            using (Bitmap bmp = CaptureAreaBitmap(step, area, out origin))
            {
                if (bmp == null) return Point.Empty;

                int width = bmp.Width;
                int height = bmp.Height;

                BitmapData data = bmp.LockBits(
                    new Rectangle(0, 0, width, height),
                    ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);

                try
                {
                    int targetR = target.R;
                    int targetG = target.G;
                    int targetB = target.B;

                    int stride = data.Stride;
                    IntPtr scan0 = data.Scan0;
                    byte[] rowBuffer = new byte[width * 4];

                    for (int y = 0; y < height; y++)
                    {
                        IntPtr rowPtr = new IntPtr(scan0.ToInt64() + y * stride);
                        Marshal.Copy(rowPtr, rowBuffer, 0, rowBuffer.Length);

                        for (int x = 0; x < width; x++)
                        {
                            int idx = x * 4;
                            int b = rowBuffer[idx];
                            int g = rowBuffer[idx + 1];
                            int r = rowBuffer[idx + 2];

                            int dr = Math.Abs(r - targetR);
                            int dg = Math.Abs(g - targetG);
                            int db = Math.Abs(b - targetB);

                            if (dr <= tolerance && dg <= tolerance && db <= tolerance)
                            {
                                return new Point(origin.X + x, origin.Y + y);
                            }
                        }
                    }
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
            }

            return Point.Empty;
        }

        /// <summary>
        /// Finds template image inside an area, supporting both direct screen and occluded windows.
        /// </summary>
        public static bool FindTemplateInArea(MacroStep step, Rectangle scanArea, Bitmap templateBmp, int similarityPercent, Func<bool> keepSearching, out Point foundCenter, out double foundSimilarity)
        {
            foundCenter = Point.Empty;
            foundSimilarity = 0;
            if (scanArea.Width <= 0 || scanArea.Height <= 0 || templateBmp == null) return false;

            Point origin;
            using (Bitmap screenBmp = CaptureAreaBitmap(step, scanArea, out origin))
            {
                Point localCenter;
                if (!ImageSearch.Find(screenBmp, templateBmp, similarityPercent, keepSearching, out localCenter, out foundSimilarity)) return false;

                foundCenter = new Point(origin.X + localCenter.X, origin.Y + localCenter.Y);
                return true;
            }
        }
    }
}
