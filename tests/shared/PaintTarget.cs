using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

// A window for the reading and stopping tests. It never takes the focus.
//   paint   every client pixel has its own colour (see ColorAt), so a read that is off by a single pixel shows.
//           Input it receives is appended to <log> as "<tick> <event>": down, up, move, wheel, char, keydown, keyup,
//           with +ctrl / +shift when the message carries those flags
//   solid   one flat colour, always on top: covers another window
// Args: paint log x y w h style title   |   solid RRGGBB x y w h
class PaintTarget : Form
{
    readonly string log;
    readonly Bitmap picture;

    // The same formula is in EngineTestKit.cs
    static Color ColorAt(int x, int y) { return Color.FromArgb(x & 255, y & 255, ((x >> 8) * 16 + (y >> 8)) & 255); }

    PaintTarget(string log, Rectangle bounds, FormBorderStyle style, string title)
    {
        this.log = log;
        Text = title;
        FormBorderStyle = style;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
        picture = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        for (int y = 0; y < picture.Height; y++) for (int x = 0; x < picture.Width; x++) picture.SetPixel(x, y, ColorAt(x, y));
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnPaint(PaintEventArgs e) { e.Graphics.DrawImageUnscaled(picture, 0, 0); }

    void Log(string text)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            try { File.AppendAllText(log, Environment.TickCount + " " + text + "\n"); return; }
            catch (IOException) { System.Threading.Thread.Sleep(2); }
        }
    }

    static string Flags(Message m)
    {
        int w = (int)((long)m.WParam & 0xFFFF);
        return ((w & 8) != 0 ? "+ctrl" : "") + ((w & 4) != 0 ? "+shift" : "");
    }

    protected override void WndProc(ref Message m)
    {
        if (log != null)
        {
            switch (m.Msg)
            {
                case 0x0201: case 0x0203: case 0x0204: case 0x0207: Log("down" + Flags(m)); break;
                case 0x0202: case 0x0205: case 0x0208: Log("up" + Flags(m)); break;
                case 0x0200: if (((int)(long)m.WParam & 0x13) != 0) Log("move"); break;
                case 0x020A: Log("wheel"); break;
                case 0x0100: case 0x0104: Log("keydown"); break;
                case 0x0101: case 0x0105: Log("keyup"); break;
                case 0x0102: Log("char"); break;
            }
        }
        base.WndProc(ref m);
    }

    class Cover : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
    }

    [STAThread]
    static void Main(string[] a)
    {
        Rectangle bounds = new Rectangle(int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]), int.Parse(a[5]));
        if (a[0] == "solid")
        {
            Application.Run(new Cover
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = bounds, TopMost = true, ShowInTaskbar = false,
                BackColor = ColorTranslator.FromHtml("#" + a[1]), Text = "Cover"
            });
            return;
        }
        Application.Run(new PaintTarget(a[1], bounds, (FormBorderStyle)Enum.Parse(typeof(FormBorderStyle), a[6]), a[7]));
    }
}