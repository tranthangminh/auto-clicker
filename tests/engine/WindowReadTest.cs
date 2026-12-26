using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using ModernAutoClicker;
using ModernAutoClicker.Advanced;

// Reading colours and images from a window that another window covers, and the image search itself.
// The target gives every pixel its own colour, so any shift is seen. Args: folder with PaintTarget.exe
class WindowReadTest
{
    static string kit;
    static int pass = 0, fail = 0;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) pass++; else fail++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? " :: " + detail : ""));
        Console.Out.Flush();
    }

    static Color ColorAt(int x, int y) { return Color.FromArgb(x & 255, y & 255, ((x >> 8) * 16 + (y >> 8)) & 255); } // As in PaintTarget.cs

    static Bitmap Piece(int left, int top, int w, int h)
    {
        Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) b.SetPixel(x, y, ColorAt(left + x, top + y));
        return b;
    }

    static Process Open(string args)
    {
        Process p = Process.Start(new ProcessStartInfo(Path.Combine(kit, "PaintTarget.exe"), args) { UseShellExecute = false });
        for (int i = 0; i < 100 && p.MainWindowHandle == IntPtr.Zero; i++) { Thread.Sleep(30); p.Refresh(); }
        Thread.Sleep(250);
        return p;
    }

    static void CoveredWindow(FormBorderStyle style)
    {
        Rectangle work = Screen.PrimaryScreen.WorkingArea;
        int left = work.Left + 60, top = work.Bottom - 420;
        using (Process target = Open(string.Format("paint nul {0} {1} 420 320 {2} \"Read target\"", left, top, style)))
        using (Process cover = Open(string.Format("solid 14C81E {0} {1} 480 380", left - 30, top - 30)))
        {
            try
            {
                MacroStep step = new MacroStep { RelativeToWindow = true, WindowHwnd = target.MainWindowHandle, TargetPid = (uint)target.Id, ProcessName = "PaintTarget", WindowTitle = "Read target" };
                NativeMethods.RECT rc;
                NativeMethods.GetClientRect(target.MainWindowHandle, out rc);
                NativeMethods.POINT o = new NativeMethods.POINT();
                NativeMethods.ClientToScreen(target.MainWindowHandle, ref o);

                foreach (Point c in new[] { new Point(100, 100), new Point(0, 0), new Point(rc.Right - 1, rc.Bottom - 1) })
                {
                    Color got;
                    bool read = PixelSampler.TryGetPixelColor(step, new Point(o.X + c.X, o.Y + c.Y), out got);
                    Check(style + ": colour at " + c.X + "," + c.Y, read && got.ToArgb() == ColorAt(c.X, c.Y).ToArgb(), got + " want " + ColorAt(c.X, c.Y));
                }

                // The spot is outside what can be read from the covered window: it must not come back as the cover's colour
                Color outside;
                Check(style + ": nothing to read means no colour", !PixelSampler.TryGetPixelColor(step, new Point(o.X + 50, o.Y + rc.Bottom + 12), out outside), outside.ToString());

                Point found, want = new Point(o.X + 150 + 20, o.Y + 80 + 12);
                double similarity;
                using (Bitmap piece = Piece(150, 80, 40, 24))
                {
                    Rectangle inside = new Rectangle(o.X + 90, o.Y + 40, 200, 120);
                    Check(style + ": image in an area", PixelSampler.FindTemplateInArea(step, inside, piece, 95, null, out found, out similarity) && found == want, found + " want " + want);
                    Check(style + ": image on the whole screen", PixelSampler.FindTemplateInArea(step, SystemInformation.VirtualScreen, piece, 95, null, out found, out similarity) && found == want, found + " want " + want);
                    Rectangle past = new Rectangle(o.X - 80, o.Y - 60, 300, 260);
                    Check(style + ": image in an area reaching past the window", PixelSampler.FindTemplateInArea(step, past, piece, 95, null, out found, out similarity) && found == want, found + " want " + want);
                }
                Point pixel = PixelSampler.FindMatchingPixelInArea(step, new Rectangle(o.X - 80, o.Y - 60, 300, 260), ColorAt(130, 90), 0);
                Check(style + ": colour in an area reaching past the window", pixel == new Point(o.X + 130, o.Y + 90), pixel.ToString());
                pixel = PixelSampler.FindMatchingPixelInArea(step, new Rectangle(o.X - 80, o.Y - 60, 300, 260), Color.FromArgb(0x14, 0xC8, 0x1E), 0);
                Check(style + ": the cover's colour is not found", pixel == Point.Empty || (pixel.X >= o.X && pixel.Y >= o.Y && ColorAt(pixel.X - o.X, pixel.Y - o.Y) == Color.FromArgb(0x14, 0xC8, 0x1E)), pixel.ToString());
            }
            finally
            {
                target.Kill();
                cover.Kill();
            }
        }
    }

    // The definition of the right answer, without any of the shortcuts: lowest total error within the limit, first from the top left
    static bool PlainSearch(Bitmap source, Bitmap template, int similarity, out Point center)
    {
        int tw = template.Width, th = template.Height;
        int[] ax = { tw / 4, tw * 3 / 4, tw / 2, tw / 4, tw * 3 / 4 }, ay = { th / 4, th / 4, th / 2, th * 3 / 4, th * 3 / 4 };
        double perPixel = (100 - similarity) / 100.0 * 765;
        int visible = 0;
        for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++) if (template.GetPixel(x, y).A >= 50) visible++;
        long best = (long)(perPixel * visible) + 1;
        center = Point.Empty;
        bool any = false;
        if (visible == 0) return false;
        for (int sy = 0; sy + th <= source.Height; sy++) for (int sx = 0; sx + tw <= source.Width; sx++)
        {
            bool ok = true;
            for (int a = 0; a < 5 && ok; a++)
            {
                Color t = template.GetPixel(ax[a], ay[a]);
                if (t.A >= 50 && Diff(t, source.GetPixel(sx + ax[a], sy + ay[a])) > (int)(perPixel * 1.5) + 35) ok = false;
            }
            if (!ok) continue;
            long error = 0;
            for (int y = 0; y < th && error < best; y++) for (int x = 0; x < tw; x++)
            {
                Color t = template.GetPixel(x, y);
                if (t.A >= 50) error += Diff(t, source.GetPixel(sx + x, sy + y));
            }
            if (error < best) { best = error; any = true; center = new Point(sx + tw / 2, sy + th / 2); }
        }
        return any;
    }

    static int Diff(Color a, Color b) { return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B); }

    static int Clamp(int v) { return v < 0 ? 0 : (v > 255 ? 255 : v); }

    static void SearchAgainstPlain()
    {
        Random r = new Random(7);
        int cases = 0, found = 0;
        string wrong = "";
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 6000)
        {
            cases++;
            int w = r.Next(20, 60), h = r.Next(16, 44), cell = r.Next(1, 7), period = r.Next(1, 23), noise = r.Next(2) == 0 ? 0 : r.Next(1, 40);
            Color[] colors = { Color.FromArgb(r.Next(256), r.Next(256), r.Next(256)), Color.FromArgb(r.Next(256), r.Next(256), r.Next(256)), Color.White };
            using (Bitmap source = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    Color c = colors[(x / cell * 7 + y / cell * 13) % period % 3];
                    int n = noise == 0 ? 0 : r.Next(-noise, noise + 1);
                    source.SetPixel(x, y, Color.FromArgb(Clamp(c.R + n), Clamp(c.G + n), Clamp(c.B + n)));
                }
                int tw = r.Next(1, 16), th = r.Next(1, 14);
                using (Bitmap template = source.Clone(new Rectangle(r.Next(w - tw + 1), r.Next(h - th + 1), tw, th), PixelFormat.Format32bppArgb))
                {
                    int changed = r.Next(4);
                    if (changed > 0)
                        for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++)
                        {
                            Color c = template.GetPixel(x, y);
                            if (changed == 1) template.SetPixel(x, y, Color.FromArgb(Clamp(c.R + r.Next(-30, 31)), Clamp(c.G + r.Next(-30, 31)), c.B));
                            else if (changed == 2 && r.Next(3) == 0) template.SetPixel(x, y, Color.FromArgb(r.Next(100), c));
                            else if (changed == 3 && r.Next(2) == 0) template.SetPixel(x, y, Color.FromArgb(c.G, c.B, c.R));
                        }
                    int similarity = r.Next(50, 101);
                    Point want, got;
                    double percent;
                    bool a = PlainSearch(source, template, similarity, out want), b = ImageSearch.Find(source, template, similarity, null, out got, out percent);
                    if (a) found++;
                    if (a != b || (a && want != got)) wrong += string.Format("#{0} want {1} {2} got {3} {4}; ", cases, a, want, b, got);
                }
            }
        }
        Check("search: same answers as the plain search", wrong.Length == 0 && cases > 100 && found > 50, cases + " cases, " + found + " with a match " + wrong);
    }

    static void SearchSpeed()
    {
        Random r = new Random(3);
        using (Bitmap page = new Bitmap(1920, 1080, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(page))
            using (Font f = new Font("Segoe UI", 9))
            {
                g.Clear(Color.White);
                for (int y = 0; y < 1060; y += 18)
                {
                    char[] line = new char[230];
                    for (int i = 0; i < line.Length; i++) line[i] = (char)('a' + r.Next(26));
                    g.DrawString(new string(line), f, Brushes.Black, 4, y);
                }
            }
            using (Bitmap piece = page.Clone(new Rectangle(1400, 803, 120, 60), PixelFormat.Format32bppArgb))
            {
                Point found;
                double percent;
                ImageSearch.Find(page, piece, 90, null, out found, out percent);
                Stopwatch sw = Stopwatch.StartNew();
                bool ok = ImageSearch.Find(page, piece, 90, null, out found, out percent);
                Check("search: exact image on a full page under 0.5 s", ok && found == new Point(1460, 833) && percent == 100 && sw.ElapsedMilliseconds < 500, sw.ElapsedMilliseconds + " ms " + found);

                for (int y = 0; y < piece.Height; y++) for (int x = 0; x < piece.Width; x++) { Color c = piece.GetPixel(x, y); piece.SetPixel(x, y, Color.FromArgb(Clamp(c.R - 6 + (x * 7 + y) % 5), Clamp(c.G - 4), c.B)); }
                sw.Restart();
                ok = ImageSearch.Find(page, piece, 90, null, out found, out percent);
                Check("search: slightly different image", ok && found == new Point(1460, 833) && percent > 97 && percent < 100, sw.ElapsedMilliseconds + " ms " + found + " " + percent.ToString("0.0") + "%");

                // Stop pressed in the middle
                using (Bitmap other = Piece(0, 0, 300, 200))
                {
                    sw.Restart();
                    ok = ImageSearch.Find(page, piece, 50, () => sw.ElapsedMilliseconds < 60, out found, out percent);
                    Check("search: ends when told to stop", !ok && sw.ElapsedMilliseconds < 200, sw.ElapsedMilliseconds + " ms");
                }
            }
        }
    }

    // The app's own window lies in the middle of the screen, as it does while a script is being set up
    static void UnderOurWindow()
    {
        Rectangle screen = SystemInformation.VirtualScreen, work = Screen.PrimaryScreen.WorkingArea;
        Point middle = new Point(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
        Form ours = null;
        Thread ui = new Thread(() =>
        {
            ours = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, TopMost = true, ShowInTaskbar = false, BackColor = Color.Navy, Bounds = new Rectangle(middle.X - 150, middle.Y - 120, 300, 240) };
            Application.Run(ours);
        });
        ui.SetApartmentState(ApartmentState.STA);

        using (Process behind = Open(string.Format("paint nul {0} {1} 420 320 None \"Behind\"", middle.X - 210, middle.Y - 160)))
        using (Process corner = Open(string.Format("paint nul {0} {1} 300 200 None \"Corner\"", work.Left + 10, work.Bottom - 210)))
        {
            try
            {
                foreach (Process p in new[] { behind, corner }) NativeMethods.SetWindowPos(p.MainWindowHandle, new IntPtr(-1), 0, 0, 0, 0, 0x0013); // On top, not activated
                ui.Start();
                Thread.Sleep(500);
                Point found;
                double percent;
                MacroStep anywhere = new MacroStep();
                using (Bitmap piece = Piece(200, 150, 24, 20)) // Hidden by our window; the other target shows the same picture in the corner
                {
                    NativeMethods.SetWindowPos(corner.MainWindowHandle, IntPtr.Zero, 0, 0, 150, 100, 0x0016); // Too small now to show it
                    Thread.Sleep(200);
                    Point want = new Point(middle.X - 210 + 212, middle.Y - 160 + 160);
                    Check("our own window: what is behind it is found", PixelSampler.FindTemplateInArea(anywhere, screen, piece, 95, null, out found, out percent) && found == want, found + " want " + want);
                    Color color;
                    Check("our own window: color behind it", PixelSampler.TryGetPixelColor(anywhere, want, out color) && color.ToArgb() == ColorAt(212, 160).ToArgb(), color.ToString());
                }
                behind.Kill();
                Thread.Sleep(300);
                using (Bitmap piece = Piece(60, 50, 24, 20))
                {
                    Point want = new Point(work.Left + 10 + 72, work.Bottom - 210 + 60);
                    Check("our own window: the rest of the screen is searched too", PixelSampler.FindTemplateInArea(anywhere, screen, piece, 95, null, out found, out percent) && found == want, found + " want " + want);
                }
            }
            finally
            {
                if (ours != null) ours.Invoke((Action)ours.Close);
                foreach (Process p in new[] { behind, corner }) if (!p.HasExited) p.Kill();
            }
        }
    }

    static int Main(string[] a)
    {
        kit = a[0];
        SearchAgainstPlain();
        SearchSpeed();
        CoveredWindow(FormBorderStyle.Sizable);
        CoveredWindow(FormBorderStyle.FixedDialog);
        CoveredWindow(FormBorderStyle.None);
        UnderOurWindow();
        Console.WriteLine("pass=" + pass + " fail=" + fail);
        return fail;
    }
}