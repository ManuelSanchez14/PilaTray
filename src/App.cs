using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--dump")
        {
            foreach (var b in Devices.ReadAll())
                Console.WriteLine("{0} | {1}% | conectado={2} | cargando={3} | {4}", b.Name, b.Percent, b.Connected, b.Charging, b.Extra);
            return;
        }
        bool created;
        using (var m = new Mutex(true, "PilaTray_single", out created))
        {
            if (!created) return;
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 0 && args[0] == "--autostart") TrayContext.SetAutoStart(true);
            Application.Run(new TrayContext());
        }
    }
}

static class Theme
{
    public static readonly Color Bg = Color.FromArgb(32, 32, 32);
    public static readonly Color Card = Color.FromArgb(45, 45, 45);
    public static readonly Color Text = Color.FromArgb(240, 240, 240);
    public static readonly Color Sub = Color.FromArgb(160, 160, 160);
    public static readonly Color Track = Color.FromArgb(70, 70, 70);

    public static Color ForLevel(int p)
    {
        if (p < 0) return Sub;
        if (p <= 15) return Color.FromArgb(232, 72, 85);
        if (p <= 35) return Color.FromArgb(247, 185, 64);
        return Color.FromArgb(108, 203, 95);
    }
}

class TrayContext : ApplicationContext
{
    const int LowLevel = 15;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string AppName = "PilaTray";

    readonly NotifyIcon icon = new NotifyIcon();
    readonly Flyout flyout = new Flyout();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly SynchronizationContext ui;
    List<BatteryInfo> last = new List<BatteryInfo>();
    readonly HashSet<string> warned = new HashSet<string>();
    int busy;
    Icon currentIcon;
    ToolStripMenuItem autoStart;

    public TrayContext()
    {
        ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Actualizar ahora", null, delegate { Refresh(); });
        autoStart = new ToolStripMenuItem("Iniciar con Windows", null, delegate { ToggleAutoStart(); });
        menu.Items.Add(autoStart);
        menu.Opening += delegate { autoStart.Checked = IsAutoStart(); };
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, delegate { icon.Visible = false; icon.Dispose(); Application.Exit(); });

        icon.ContextMenuStrip = menu;
        icon.Text = "PilaTray";
        SetIcon(-1, false);
        icon.Visible = true;
        icon.MouseClick += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (flyout.Visible || (DateTime.UtcNow - flyout.HiddenAt).TotalMilliseconds < 300) { flyout.Hide(); return; }
            flyout.AutoStart = IsAutoStart();
            flyout.ShowNearTray(last);
            Refresh();
        };
        flyout.RefreshRequested += delegate { Refresh(); };
        flyout.AutoStartToggled += delegate { ToggleAutoStart(); };
        // Si cambias entre modo claro/oscuro, redibuja el icono al momento
        SystemEvents.UserPreferenceChanged += delegate { ui.Post(delegate { SetIcon(iconPct, iconCharging); }, null); };

        timer.Interval = 2 * 60 * 1000; // al abrir el panel se actualiza siempre
        timer.Tick += delegate { Refresh(); };
        timer.Start();
        Refresh();
    }

    void Refresh()
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            List<BatteryInfo> data;
            try { data = Devices.ReadAll(); } catch { data = new List<BatteryInfo>(); }
            ui.Post(delegate { Apply(data); Interlocked.Exchange(ref busy, 0); }, null);
        });
    }

    void Apply(List<BatteryInfo> data)
    {
        last = data;
        var live = data.Where(d => d.Connected && d.Percent >= 0).ToList();
        var lowest = live.OrderBy(d => d.Percent).FirstOrDefault();
        SetIcon(lowest == null ? -1 : lowest.Percent, lowest != null && lowest.Charging);

        // .NET Framework limita el tooltip a 63 caracteres: usamos nombres cortos
        var tip = string.Join("\n", data.Select(d => Short(d) + " " + (d.Connected && d.Percent >= 0 ? d.Percent + "%" + (d.Charging ? "⚡" : "") : "off")).ToArray());
        if (tip.Length == 0) tip = "Sin dispositivos con batería";
        icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;

        foreach (var d in live)
        {
            if (d.Percent <= LowLevel && !d.Charging)
            {
                if (warned.Add(d.Name))
                    icon.ShowBalloonTip(5000, "Batería baja", d.Name + " está al " + d.Percent + "%", ToolTipIcon.Warning);
            }
            else if (d.Percent > LowLevel + 5 || d.Charging) warned.Remove(d.Name);
        }
        if (flyout.Visible) flyout.SetData(data);
    }

    static string Short(BatteryInfo d)
    {
        if (d.Kind == DevKind.Headset) return "Auriculares";
        if (d.Kind == DevKind.Mouse) return "Ratón";
        if (d.Kind == DevKind.Controller) return "Mando";
        return d.Name.Length > 14 ? d.Name.Substring(0, 14) : d.Name;
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    void SetIcon(int pct, bool charging)
    {
        bool light = TaskbarIsLight();
        if (currentIcon != null && pct == iconPct && charging == iconCharging && light == iconLight) return; // nada que redibujar
        var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var c = Theme.ForLevel(pct);
            var fg = light ? Color.FromArgb(28, 28, 28) : Color.White;
            var fgB = new SolidBrush(fg);
            // cuerpo de la batería (vertical)
            var body = new Rectangle(7, 5, 18, 26);
            using (var pen = new Pen(fg, 2.5f)) g.DrawRectangle(pen, body);
            g.FillRectangle(fgB, 12, 1, 8, 4);
            if (pct >= 0)
            {
                int h = (int)Math.Round(21 * Math.Max(pct, 5) / 100.0);
                using (var b = new SolidBrush(c)) g.FillRectangle(b, 10, 28 - h, 12, h);
            }
            else
            {
                using (var f = new Font("Segoe UI", 12, FontStyle.Bold)) g.DrawString("?", f, fgB, 8, 6);
            }
            if (charging)
            {
                var bolt = new[] { new Point(18, 8), new Point(11, 19), new Point(16, 19), new Point(14, 28), new Point(21, 16), new Point(16, 16) };
                g.FillPolygon(fgB, bolt);
            }
            fgB.Dispose();
        }
        iconPct = pct; iconCharging = charging; iconLight = light;
        var hicon = bmp.GetHicon();
        var newIcon = Icon.FromHandle(hicon);
        icon.Icon = newIcon;
        if (currentIcon != null) DestroyIcon(currentIcon.Handle);
        currentIcon = newIcon;
        bmp.Dispose();
    }

    int iconPct = -1; bool iconCharging, iconLight;

    // Barra de tareas clara u oscura (Configuración > Personalización > Colores > modo de Windows)
    static bool TaskbarIsLight()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                return v is int && (int)v == 1;
            }
        }
        catch { return false; }
    }

    static string StartCommand { get { return "\"" + Application.ExecutablePath + "\""; } }

    static bool IsAutoStart()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
        {
            var v = k == null ? null : k.GetValue(AppName) as string;
            // Si se movió el .exe, la entrada antigua no cuenta como activada
            if (!string.Equals(v, StartCommand, StringComparison.OrdinalIgnoreCase)) return false;
        }
        // El Administrador de tareas desactiva el arranque aquí: primer byte impar = desactivado
        using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey))
        {
            var b = k == null ? null : k.GetValue(AppName) as byte[];
            return b == null || b.Length == 0 || (b[0] & 1) == 0;
        }
    }

    public static void SetAutoStart(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (on) k.SetValue(AppName, StartCommand);
            else k.DeleteValue(AppName, false);
        }
        using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey, true))
            if (k != null) k.DeleteValue(AppName, false);
    }

    void ToggleAutoStart()
    {
        try { SetAutoStart(!IsAutoStart()); }
        catch (Exception e) { MessageBox.Show("No se pudo cambiar el inicio con Windows:\n" + e.Message, AppName); }
        autoStart.Checked = flyout.AutoStart = IsAutoStart();
        flyout.Invalidate();
    }
}

class Flyout : Form
{
    public event EventHandler RefreshRequested, AutoStartToggled;
    public bool AutoStart;
    public DateTime HiddenAt = DateTime.MinValue;
    List<BatteryInfo> data = new List<BatteryInfo>();
    const int W = 340, RowH = 64, Pad = 14, HeaderH = 44, FooterH = 36;
    Rectangle refreshRect, autoRect;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

    public Flyout()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Bg;
        DoubleBuffered = true;
        Font = new Font("Segoe UI", 9.5f);
        KeyPreview = true;
        KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Hide(); };
        Deactivate += delegate { Hide(); };
        VisibleChanged += delegate { if (!Visible) HiddenAt = DateTime.UtcNow; };
        MouseClick += delegate(object s, MouseEventArgs e)
        {
            if (refreshRect.Contains(e.Location) && RefreshRequested != null) RefreshRequested(this, EventArgs.Empty);
            if (autoRect.Contains(e.Location) && AutoStartToggled != null) AutoStartToggled(this, EventArgs.Empty);
        };
        MouseMove += delegate(object s, MouseEventArgs e) { Cursor = refreshRect.Contains(e.Location) || autoRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default; };
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80; /* WS_EX_TOOLWINDOW */ cp.ClassStyle |= 0x20000; /* CS_DROPSHADOW */ return cp; }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { }
        try { int dark = 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4); } catch { }
    }

    public void ShowNearTray(List<BatteryInfo> d)
    {
        SetData(d);
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        int x = Math.Min(Cursor.Position.X - Width / 2, wa.Right - Width - 12);
        x = Math.Max(x, wa.Left + 12);
        int y = wa.Bottom - Height - 12;
        if (Cursor.Position.Y < wa.Top + 10) y = wa.Top + 12; // barra de tareas arriba
        Location = new Point(x, y);
        Show();
        Activate();
    }

    public void SetData(List<BatteryInfo> d)
    {
        data = d ?? new List<BatteryInfo>();
        int rows = Math.Max(1, data.Count);
        var size = new Size(Scale(W), Scale(HeaderH + rows * (RowH + 8) + FooterH + Pad));
        if (Visible && size.Height != Height) Top += Height - size.Height;
        Size = size;
        Invalidate();
    }

    int Scale(int v) { return (int)Math.Round(v * DeviceDpi / 96.0); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float s = DeviceDpi / 96f;

        using (var title = new Font("Segoe UI Semibold", 11f))
        using (var tb = new SolidBrush(Theme.Text))
            g.DrawString("Baterías", title, tb, Pad * s, 12 * s);

        int y = (int)(HeaderH * s);
        if (data.Count == 0)
        {
            using (var sb = new SolidBrush(Theme.Sub))
                g.DrawString("No se encontró ningún dispositivo con batería.", Font, sb, Pad * s, y + 18 * s);
        }

        using (var oneLine = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        using (var nameF = new Font("Segoe UI Semibold", 10f))
        using (var bigF = new Font("Segoe UI Semibold", 13f))
        using (var smallF = new Font("Segoe UI", 8.5f))
        using (var iconF = new Font("Segoe MDL2 Assets", 16f))
        using (var textB = new SolidBrush(Theme.Text))
        using (var subB = new SolidBrush(Theme.Sub))
        {
            foreach (var d in data)
            {
                var card = new RectangleF(Pad * s - 4 * s, y, Width - (Pad * 2 - 8) * s, RowH * s);
                using (var path = Rounded(card, 8 * s))
                using (var cb = new SolidBrush(Theme.Card)) g.FillPath(cb, path);

                bool ok = d.Connected && d.Percent >= 0;
                var col = ok ? Theme.ForLevel(d.Percent) : Theme.Sub;
                string glyph = d.Kind == DevKind.Headset ? "" : d.Kind == DevKind.Mouse ? "" : d.Kind == DevKind.Controller ? "" : "";
                g.DrawString(glyph, iconF, ok ? textB : subB, card.X + 10 * s, card.Y + 16 * s);

                float tx = card.X + 48 * s;
                g.DrawString(d.Name, nameF, ok ? textB : subB, new RectangleF(tx, card.Y + 8 * s, card.Width - 120 * s, 20 * s), oneLine);

                string right = ok ? d.Percent + "%" : "—";
                var rs = g.MeasureString(right, bigF);
                using (var cbb = new SolidBrush(col)) g.DrawString(right, bigF, cbb, card.Right - rs.Width - 10 * s, card.Y + 8 * s);

                string sub = !d.Connected ? "Desconectado / apagado" : d.Charging ? "Cargando" : (d.Extra ?? "");
                if (d.Connected && d.Charging && d.Extra != null) sub = "Cargando · " + d.Extra;
                g.DrawString(sub, smallF, subB, tx, card.Y + 28 * s);

                var track = new RectangleF(tx, card.Bottom - 14 * s, card.Right - tx - 12 * s, 5 * s);
                using (var tp = Rounded(track, 2.5f * s)) using (var trb = new SolidBrush(Theme.Track)) g.FillPath(trb, tp);
                if (ok && d.Percent > 0)
                {
                    var fill = new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * d.Percent / 100f), track.Height);
                    using (var fp = Rounded(fill, 2.5f * s)) using (var fb = new SolidBrush(col)) g.FillPath(fb, fp);
                }
                y += (int)((RowH + 8) * s);
            }

            using (var linkF = new Font("Segoe UI", 9f))
            {
                var sz = g.MeasureString("Actualizar", linkF);
                refreshRect = new Rectangle((int)(Width - Pad * s - sz.Width - 26 * s), (int)(Height - FooterH * s), (int)(sz.Width + 26 * s), (int)(24 * s));
                using (var mdl = new Font("Segoe MDL2 Assets", 9f))
                {
                    g.DrawString("", mdl, subB, refreshRect.X, refreshRect.Y + 3 * s);
                    g.DrawString("Actualizar", linkF, subB, refreshRect.X + 18 * s, refreshRect.Y);
                }
            }
            // Casilla "Iniciar con Windows"
            float by = Height - FooterH * s + 2 * s, bs = 13 * s;
            var box = new RectangleF(Pad * s, by + 1 * s, bs, bs);
            using (var bp = Rounded(box, 3 * s))
            {
                if (AutoStart)
                {
                    using (var on = new SolidBrush(Theme.ForLevel(100))) g.FillPath(on, bp);
                    using (var ck = new Pen(Theme.Bg, 1.8f * s))
                        g.DrawLines(ck, new[] { new PointF(box.X + 3 * s, box.Y + 6.5f * s), new PointF(box.X + 5.5f * s, box.Y + 9.5f * s), new PointF(box.X + 10 * s, box.Y + 3.5f * s) });
                }
                else using (var off = new Pen(Theme.Sub, 1.2f * s)) g.DrawPath(off, bp);
            }
            const string autoText = "Iniciar con Windows";
            g.DrawString(autoText, smallF, subB, box.Right + 5 * s, by - 1 * s);
            autoRect = new Rectangle((int)box.X, (int)(by - 3 * s), (int)(bs + 5 * s + g.MeasureString(autoText, smallF).Width), (int)(22 * s));
        }
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        if (d > r.Height) d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
