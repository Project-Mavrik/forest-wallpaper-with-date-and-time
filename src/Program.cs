// Live wallpaper library: draws month, date, time and (optionally) weather over a
// photo and sets the result as the wallpaper of each monitor, once a minute.
// Written in C# 5 so the compiler that ships with Windows can build it (build.ps1).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Wallpapers")]

static class Paths
{
    public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Library = Path.Combine(Root, "library");
    public static readonly string State = Path.Combine(Root, "state");
    public static readonly string Config = Path.Combine(Root, "config.json");
    public static readonly string Previous = Path.Combine(State, "previous.json");

    public static void Log(string message)
    {
        try
        {
            string file = Path.Combine(State, "log.txt");
            if (File.Exists(file) && new FileInfo(file).Length > 200000) File.Delete(file);
            File.AppendAllText(file, DateTime.Now.ToString("s") + "  " + message + Environment.NewLine);
        }
        catch (IOException) { }
    }
}

class Config
{
    public string wallpaper = "forest";
    public string timeFormat = "";              // empty = the Windows short time format
    public string dateFormat = "dddd dd.yyyy";
    public string city = "";                    // empty = no weather, nothing is sent online
    public bool fahrenheit = false;
    public string animation = Effects.Auto;     // auto (by month), snow, rain or off
    public int[] winterMonths = { 12, 1, 2 };
    public int[] rainyMonths = { 6, 7, 8, 9 };

    public static Config Load()
    {
        try { return Json.Read<Config>(Paths.Config) ?? new Config(); }
        catch (Exception e)
        {
            if (File.Exists(Paths.Config)) Paths.Log("config.json ignored: " + e.Message);
            return new Config();
        }
    }

    public void Save() { Json.Write(Paths.Config, this); }
}

class Theme
{
    public string name = "";
    public string credit = "";
    public double focusX = 0.5, focusY = 0.5;   // part of the photo kept when cropping
    public double brightness = 1.0, saturation = 1.0;
    public string fadeColor = "#1a1b1b";
    public double fadeStart = 0.3, fadeEnd = 0.85; // fractions of screen height
    public double fadeStrength = 1.0;
    public double textX = 0.12, textY = 0.16;   // top left of the text, fraction of screen
    public double textSize = 0.136;             // month size, fraction of the shorter side
    public string textColor = "#c8ccca";
    public string[] dots = { };             // optional coloured dot before each line
}

static class Json
{
    public static T Read<T>(string file)
    {
        return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(file, Encoding.UTF8));
    }

    public static void Write(string file, object value)
    {
        string s = new JavaScriptSerializer().Serialize(value);
        s = s.Replace("\",\"", "\",\r\n  \"").Replace("{\"", "{\r\n  \"");
        File.WriteAllText(file, s, new UTF8Encoding(false));
    }
}

class Renderer : IDisposable
{
    static readonly string[] ImageTypes = { ".jpg", ".jpeg", ".png", ".bmp" };
    readonly PrivateFontCollection fonts = new PrivateFontCollection();
    readonly Dictionary<string, Bitmap> backgrounds = new Dictionary<string, Bitmap>();
    Theme theme = new Theme();
    string folder;

    public Renderer()
    {
        fonts.AddFontFile(Path.Combine(Paths.Root, "fonts", "Quicksand-Bold.ttf"));
    }

    public static string FindImage(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        return Directory.GetFiles(dir).OrderBy(f => f)
            .FirstOrDefault(f => ImageTypes.Contains(Path.GetExtension(f).ToLowerInvariant()));
    }

    public static IEnumerable<string> List()
    {
        return Directory.GetDirectories(Paths.Library).Where(d => FindImage(d) != null)
            .Select(Path.GetFileName).OrderBy(n => n);
    }

    public static Theme LoadTheme(string dir)
    {
        string file = Path.Combine(dir, "theme.json");
        try { if (File.Exists(file)) return Json.Read<Theme>(file) ?? new Theme(); }
        catch (Exception e) { Paths.Log(file + " ignored: " + e.Message); }
        return new Theme();
    }

    public void Use(string wallpaper)
    {
        string dir = Path.Combine(Paths.Library, wallpaper);
        if (FindImage(dir) == null)
        {
            string first = List().FirstOrDefault();
            if (first == null) throw new InvalidOperationException("The library folder has no wallpapers.");
            dir = Path.Combine(Paths.Library, first);
        }
        ClearBackgrounds();
        folder = dir;
        theme = LoadTheme(dir);
    }

    public void ClearBackgrounds()
    {
        foreach (Bitmap b in backgrounds.Values) b.Dispose();
        backgrounds.Clear();
    }

    // The finished photo without text. Owned by the renderer: do not dispose.
    public Bitmap Background(int w, int h)
    {
        string key = w + "x" + h;
        Bitmap background;
        if (!backgrounds.TryGetValue(key, out background))
        {
            background = BuildBackground(w, h);
            backgrounds[key] = background;
        }
        return background;
    }

    // Only the text, on a transparent picture.
    public Bitmap TextLayer(int w, int h, DateTime now, string weather, Config config)
    {
        Bitmap result = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(result)) DrawText(g, w, h, now, weather, config);
        return result;
    }

    public Bitmap Render(int w, int h, DateTime now, string weather, Config config)
    {
        Bitmap result = (Bitmap)Background(w, h).Clone();
        using (Graphics g = Graphics.FromImage(result)) DrawText(g, w, h, now, weather, config);
        return result;
    }

    Bitmap BuildBackground(int w, int h)
    {
        Bitmap b = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (Image src = Image.FromFile(FindImage(folder)))
        using (Graphics g = Graphics.FromImage(b))
        {
            Orient(src);
            double scale = Math.Max((double)w / src.Width, (double)h / src.Height);
            double cw = w / scale, ch = h / scale;
            RectangleF crop = new RectangleF((float)((src.Width - cw) * theme.focusX),
                (float)((src.Height - ch) * theme.focusY), (float)cw, (float)ch);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(src, new RectangleF(0, 0, w, h), crop, GraphicsUnit.Pixel);
        }
        Grade(b);
        return b;
    }

    // Phone photos are often stored sideways with a rotation tag.
    static void Orient(Image img)
    {
        const int tag = 0x0112;
        if (!img.PropertyIdList.Contains(tag)) return;
        int v = BitConverter.ToUInt16(img.GetPropertyItem(tag).Value, 0);
        if (v == 3) img.RotateFlip(RotateFlipType.Rotate180FlipNone);
        else if (v == 6) img.RotateFlip(RotateFlipType.Rotate90FlipNone);
        else if (v == 8) img.RotateFlip(RotateFlipType.Rotate270FlipNone);
    }

    // Brightness, saturation and the fade to a solid colour, with a little noise
    // so the dark gradient does not show bands.
    void Grade(Bitmap b)
    {
        Color fade = ColorTranslator.FromHtml(theme.fadeColor);
        BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadWrite, b.PixelFormat);
        try
        {
            byte[] row = new byte[b.Width * 3];
            Random random = new Random(1);
            for (int y = 0; y < b.Height; y++)
            {
                double t = ((double)y / b.Height - theme.fadeStart) / Math.Max(0.001, theme.fadeEnd - theme.fadeStart);
                t = Math.Max(0, Math.Min(1, t));
                t = t * t * (3 - 2 * t) * theme.fadeStrength;
                IntPtr p = IntPtr.Add(d.Scan0, y * d.Stride);
                Marshal.Copy(p, row, 0, row.Length);
                for (int x = 0; x < row.Length; x += 3)
                {
                    double grey = row[x] * 0.114 + row[x + 1] * 0.587 + row[x + 2] * 0.299;
                    double noise = random.NextDouble();
                    row[x] = Mix(row[x], grey, fade.B, t, noise);
                    row[x + 1] = Mix(row[x + 1], grey, fade.G, t, noise);
                    row[x + 2] = Mix(row[x + 2], grey, fade.R, t, noise);
                }
                Marshal.Copy(row, 0, p, row.Length);
            }
        }
        finally { b.UnlockBits(d); }
    }

    byte Mix(byte c, double grey, byte fade, double t, double noise)
    {
        double v = Math.Min(255, (grey + (c - grey) * theme.saturation) * theme.brightness);
        return (byte)Math.Max(0, Math.Min(255, v * (1 - t) + fade * t + noise));
    }

    void DrawText(Graphics g, int w, int h, DateTime now, string weather, Config config)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        CultureInfo culture = CultureInfo.CurrentCulture;
        string timeFormat = string.IsNullOrEmpty(config.timeFormat) ? culture.DateTimeFormat.ShortTimePattern : config.timeFormat;

        List<string> lines = new List<string>();
        lines.Add(now.ToString(config.dateFormat, culture));
        lines.Add(now.ToString(timeFormat, culture));
        if (!string.IsNullOrEmpty(weather)) lines.Add(weather);

        float size = (float)(Math.Min(w, h) * theme.textSize);
        float small = size * 0.135f, x = (float)(w * theme.textX), y = (float)(h * theme.textY);
        using (Font big = new Font(fonts.Families[0], size, FontStyle.Bold, GraphicsUnit.Pixel))
        using (Font label = new Font(fonts.Families[0], small, FontStyle.Bold, GraphicsUnit.Pixel))
        using (Brush ink = new SolidBrush(ColorTranslator.FromHtml(theme.textColor)))
        {
            g.DrawString(now.ToString("MMM", culture).TrimEnd('.').ToLower(culture), big, ink, x, y, StringFormat.GenericTypographic);
            float ly = y + size * 1.17f, dot = small * 0.62f, left = x + size * 0.05f;
            for (int i = 0; i < lines.Count; i++)
            {
                float tx = left;
                if (theme.dots != null && theme.dots.Length > 0)
                {
                    using (Brush b = new SolidBrush(ColorTranslator.FromHtml(theme.dots[i % theme.dots.Length])))
                        g.FillEllipse(b, left, ly + small * 0.32f, dot, dot);
                    tx += small * 1.15f;
                }
                DrawSpaced(g, lines[i].ToUpper(culture), label, ink, tx, ly, small * 0.16f);
                ly += small * 1.6f;
            }
        }
    }

    static void DrawSpaced(Graphics g, string text, Font font, Brush brush, float x, float y, float spacing)
    {
        using (StringFormat f = new StringFormat(StringFormat.GenericTypographic))
        {
            f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            foreach (char c in text)
            {
                g.DrawString(c.ToString(), font, brush, x, y, f);
                x += g.MeasureString(c.ToString(), font, PointF.Empty, f).Width + spacing;
            }
        }
    }

    public void Dispose() { ClearBackgrounds(); fonts.Dispose(); }
}

// Weather from Open-Meteo (no account needed). Only used once a city is set.
class Weather
{
    volatile string text = "";
    int busy;
    DateTime next = DateTime.MinValue;
    string city = "";
    public string Text { get { return text; } }

    public void Refresh(Config config, Action done)
    {
        string wanted = (config.city ?? "").Trim();
        if (wanted != city) { city = wanted; text = ""; next = DateTime.MinValue; }
        if (wanted == "" || DateTime.UtcNow < next) return;
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        next = DateTime.UtcNow.AddMinutes(30);
        bool fahrenheit = config.fahrenheit;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string result = "";
            try { result = Fetch(wanted, fahrenheit); }
            catch (Exception e)
            {
                Paths.Log("Weather: " + e.Message);
                next = DateTime.UtcNow.AddMinutes(5);
            }
            if (wanted == city) text = result;
            Interlocked.Exchange(ref busy, 0);
            done();
        });
    }

    static string Fetch(string city, bool fahrenheit)
    {
        var place = Get("https://geocoding-api.open-meteo.com/v1/search?count=1&name=" + Uri.EscapeDataString(city));
        if (!place.ContainsKey("results")) throw new InvalidOperationException("city not found: " + city);
        var p = (Dictionary<string, object>)((System.Collections.ArrayList)place["results"])[0];
        string url = string.Format(CultureInfo.InvariantCulture,
            "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=weather_code&daily=temperature_2m_min,temperature_2m_max&forecast_days=1&timezone=auto{2}",
            p["latitude"], p["longitude"], fahrenheit ? "&temperature_unit=fahrenheit" : "");
        var r = Get(url);
        var daily = (Dictionary<string, object>)r["daily"];
        int code = Convert.ToInt32(((Dictionary<string, object>)r["current"])["weather_code"]);
        return Describe(code) + "  " + First(daily["temperature_2m_min"]) + "\u00b0/" + First(daily["temperature_2m_max"]) + "\u00b0";
    }

    static string First(object list)
    {
        return Math.Round(Convert.ToDouble(((System.Collections.ArrayList)list)[0])).ToString("0");
    }

    static Dictionary<string, object> Get(string url)
    {
        HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
        q.Timeout = 15000;
        using (WebResponse a = q.GetResponse())
        using (StreamReader s = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
            return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(s.ReadToEnd());
    }

    static string Describe(int c)
    {
        if (c == 0) return "clear sky";
        if (c == 1) return "mostly clear";
        if (c == 2) return "partly cloudy";
        if (c == 3) return "overcast clouds";
        if (c <= 48) return "fog";
        if (c <= 57) return "drizzle";
        if (c <= 67) return "rain";
        if (c <= 77) return "snow";
        if (c <= 82) return "rain showers";
        if (c <= 86) return "snow showers";
        return "thunderstorm";
    }
}

[StructLayout(LayoutKind.Sequential)]
struct NativeRect { public int Left, Top, Right, Bottom; }

[ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDesktopWallpaper
{
    void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string file);
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor);
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
    uint GetMonitorDevicePathCount();
    [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out NativeRect rect);
    void SetBackgroundColor(uint color);
    uint GetBackgroundColor();
    void SetPosition(int position);
    int GetPosition();
}

class Previous
{
    public int position = 4;
    public Dictionary<string, string> monitors = new Dictionary<string, string>();
}

static class Desktop
{
    const int Fill = 4;
    static int flip;

    static IDesktopWallpaper Open()
    {
        return (IDesktopWallpaper)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")));
    }

    static List<KeyValuePair<string, Size>> Monitors(IDesktopWallpaper d)
    {
        var list = new List<KeyValuePair<string, Size>>();
        uint n = d.GetMonitorDevicePathCount();
        for (uint i = 0; i < n; i++)
        {
            string id = d.GetMonitorDevicePathAt(i);
            NativeRect r;
            // Monitors that were unplugged are still listed, without a rectangle.
            if (string.IsNullOrEmpty(id) || d.GetMonitorRECT(id, out r) != 0 || r.Right <= r.Left) continue;
            list.Add(new KeyValuePair<string, Size>(id, new Size(r.Right - r.Left, r.Bottom - r.Top)));
        }
        return list;
    }

    // Keeps a copy of any wallpaper this app did not draw, so it can be put back.
    public static void Backup()
    {
        IDesktopWallpaper d = Open();
        try
        {
            Previous p = File.Exists(Paths.Previous) ? Json.Read<Previous>(Paths.Previous) : null;
            if (p == null) p = new Previous { position = d.GetPosition() };
            foreach (var m in Monitors(d))
            {
                string file = d.GetWallpaper(m.Key);
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) continue;
                if (file.StartsWith(Path.Combine(Paths.State, "screen"), StringComparison.OrdinalIgnoreCase)) continue;
                if (!file.StartsWith(Path.Combine(Paths.State, "previous-"), StringComparison.OrdinalIgnoreCase))
                {
                    string copy = Path.Combine(Paths.State, "previous-" + Guid.NewGuid().ToString("N") + Path.GetExtension(file));
                    File.Copy(file, copy);
                    file = copy;
                }
                p.monitors[m.Key] = file;
            }
            Json.Write(Paths.Previous, p);
        }
        finally { Marshal.ReleaseComObject(d); }
    }

    public static void Restore()
    {
        if (!File.Exists(Paths.Previous)) return;
        Previous p = Json.Read<Previous>(Paths.Previous);
        IDesktopWallpaper d = Open();
        try
        {
            d.SetPosition(p.position);
            foreach (var m in Monitors(d))
                if (p.monitors.ContainsKey(m.Key)) d.SetWallpaper(m.Key, p.monitors[m.Key]);
        }
        finally { Marshal.ReleaseComObject(d); }
        File.Delete(Paths.Previous); // the next start takes a fresh backup
    }

    public static void Apply(Renderer renderer, string weather, Config config)
    {
        IDesktopWallpaper d = Open();
        try
        {
            if (d.GetPosition() != Fill) d.SetPosition(Fill);
            // Windows ignores a file name it already shows, so two names alternate.
            flip = 1 - flip;
            int i = 0;
            foreach (var m in Monitors(d))
            {
                string file = Path.Combine(Paths.State, "screen" + (i++) + (flip == 0 ? "a" : "b") + ".jpg");
                using (Bitmap b = renderer.Render(m.Value.Width, m.Value.Height, DateTime.Now, weather, config))
                    SaveJpeg(b, file);
                d.SetWallpaper(m.Key, file);
            }
        }
        finally { Marshal.ReleaseComObject(d); }
    }

    public static void SaveJpeg(Bitmap b, string file)
    {
        ImageCodecInfo codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        using (EncoderParameters p = new EncoderParameters(1))
        {
            p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
            b.Save(file, codec, p);
        }
    }
}

class App : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Wallpapers";
    readonly Renderer renderer = new Renderer();
    readonly Weather weather = new Weather();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly Control ui = new Control();
    Config config = Config.Load();
    readonly LiveDesktop live = new LiveDesktop();
    readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer();
    string shown; // the effect on screen, null = has to be set up again
    bool locked, closing;

    public App()
    {
        ui.CreateControl();
        IntPtr handle = ui.Handle; // forces creation, so BeginInvoke works
        if (!File.Exists(Paths.Config)) config.Save(); // so there is a file to edit
        Desktop.Backup();
        tray.Icon = MakeIcon();
        tray.Text = "Wallpapers";
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { BuildMenu(); e.Cancel = false; };
        BuildMenu();
        tray.Visible = true;

        renderer.Use(config.wallpaper);
        timer.Tick += delegate { Tick(); };
        watch.Interval = 1000;
        watch.Tick += delegate { Watch(); };
        SystemEvents.TimeChanged += OnChange;
        SystemEvents.DisplaySettingsChanged += OnDisplay;
        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionSwitch += OnSession;
        Tick();
        watch.Start();
    }

    void OnChange(object s, EventArgs e) { CultureInfo.CurrentCulture.ClearCachedData(); Post(Tick); }
    void OnDisplay(object s, EventArgs e) { Post(delegate { renderer.ClearBackgrounds(); shown = null; Tick(); }); }
    void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) Post(Tick); }
    void OnSession(object s, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) locked = true;
        if (e.Reason == SessionSwitchReason.SessionUnlock) { locked = false; Post(Tick); }
    }

    void Post(Action a)
    {
        if (closing) return;
        try { ui.BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    void Tick()
    {
        timer.Stop();
        if (closing) return;
        if (!locked)
        {
            weather.Refresh(config, delegate { Post(Draw); });
            Draw();
        }
        DateTime now = DateTime.Now;
        timer.Interval = 60000 - (now.Second * 1000 + now.Millisecond) + 50; // just after the next minute
        timer.Start();
    }

    void Draw()
    {
        if (closing) return;
        try
        {
            string effect = Effects.Current(config, DateTime.Now);
            if (effect == Effects.None)
            {
                live.Stop();
                Desktop.Apply(renderer, weather.Text, config);
            }
            else
            {
                // The normal wallpaper is set once as well; it shows if the animation cannot.
                if (shown != effect) Desktop.Apply(renderer, weather.Text, config);
                if (shown != effect || !live.Healthy) live.Start(effect, renderer);
                live.SetText((w, h) => renderer.TextLayer(w, h, DateTime.Now, weather.Text, config));
            }
            shown = effect;
        }
        catch (Exception e)
        {
            Paths.Log("Draw: " + e.Message); // e.g. Explorer restarting; next minute retries
            shown = null;
        }
    }

    // Once a second: pause when covered or locked, come back after Explorer restarts.
    void Watch()
    {
        if (closing || !live.Active) return;
        live.Paused = locked;
        if (!live.Healthy) { if (!locked) Draw(); }
        else live.CheckCovered();
    }

    void SetAnimation(string value)
    {
        config.animation = value;
        config.Save();
        shown = null;
        Tick();
    }

    void BuildMenu()
    {
        ToolStripItemCollection m = tray.ContextMenuStrip.Items;
        m.Clear();
        foreach (string id in Renderer.List())
        {
            string pick = id;
            string title = Renderer.LoadTheme(Path.Combine(Paths.Library, id)).name;
            ToolStripMenuItem item = new ToolStripMenuItem(string.IsNullOrEmpty(title) ? id : title, null, delegate { Choose(pick); });
            item.Checked = id == config.wallpaper;
            m.Add(item);
        }
        m.Add(new ToolStripSeparator());
        ToolStripMenuItem animation = new ToolStripMenuItem("Animation");
        string[,] choices = { { Effects.Auto, "Automatic by season" }, { Effects.Snow, "Snow" }, { Effects.Rain, "Rain" }, { Effects.None, "Off" } };
        for (int i = 0; i < choices.GetLength(0); i++)
        {
            string value = choices[i, 0];
            ToolStripMenuItem item = new ToolStripMenuItem(choices[i, 1], null, delegate { SetAnimation(value); });
            item.Checked = config.animation == value;
            animation.DropDownItems.Add(item);
        }
        m.Add(animation);
        m.Add("Add a photo...", null, delegate { AddPhoto(); });
        m.Add("Open library folder", null, delegate { System.Diagnostics.Process.Start("explorer.exe", "\"" + Paths.Library + "\""); });
        m.Add("Reload settings", null, delegate { config = Config.Load(); Choose(config.wallpaper); });
        m.Add("Weather city...", null, delegate { AskCity(); });
        ToolStripMenuItem start = new ToolStripMenuItem("Start with Windows", null, delegate { SetStartup(!StartsWithWindows()); });
        start.Checked = StartsWithWindows();
        m.Add(start);
        m.Add(new ToolStripSeparator());
        m.Add("Restore my old wallpaper and exit", null, delegate { Quit(true); });
        m.Add("Exit", null, delegate { Quit(false); });
    }

    void Choose(string id)
    {
        try
        {
            renderer.Use(id);
            config.wallpaper = id;
            config.Save();
            shown = null;
            Tick();
        }
        catch (Exception e) { MessageBox.Show(e.Message, "Wallpapers"); }
    }

    void AddPhoto()
    {
        using (var f = new System.Windows.Forms.OpenFileDialog())
        {
            f.Filter = "Photos|*.jpg;*.jpeg;*.png;*.bmp";
            if (f.ShowDialog() != DialogResult.OK) return;
            string name = Path.GetFileNameWithoutExtension(f.FileName), id = name;
            for (int i = 2; Directory.Exists(Path.Combine(Paths.Library, id)); i++) id = name + " " + i;
            string dir = Path.Combine(Paths.Library, id);
            Directory.CreateDirectory(dir);
            File.Copy(f.FileName, Path.Combine(dir, "background" + Path.GetExtension(f.FileName)));
            Json.Write(Path.Combine(dir, "theme.json"), new Theme { name = id });
            Choose(id);
        }
    }

    void AskCity()
    {
        string s = Microsoft.VisualBasic.Interaction.InputBox(
            "City to show the weather for. It is sent to open-meteo.com to look up the forecast.\n\nType - to turn weather off.",
            "Wallpapers", config.city);
        if (s == "") return; // cancelled
        config.city = s.Trim() == "-" ? "" : s.Trim();
        config.Save();
        Tick();
    }

    static bool StartsWithWindows()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue(RunName) != null;
    }

    public static void SetStartup(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue(RunName, false);
        }
    }

    void Quit(bool restore)
    {
        closing = true;
        timer.Stop();
        watch.Stop();
        bool wasLive = live.Active;
        live.Dispose();
        SystemEvents.TimeChanged -= OnChange;
        SystemEvents.DisplaySettingsChanged -= OnDisplay;
        SystemEvents.PowerModeChanged -= OnPower;
        SystemEvents.SessionSwitch -= OnSession;
        if (restore)
        {
            try { Desktop.Restore(); }
            catch (Exception e) { MessageBox.Show("Could not restore: " + e.Message, "Wallpapers"); }
        }
        else if (wasLive)
        {
            try { Desktop.Apply(renderer, weather.Text, config); } // leave an up-to-date still picture
            catch (Exception e) { Paths.Log("Exit: " + e.Message); }
        }
        tray.Visible = false;
        tray.Dispose();
        renderer.Dispose();
        ExitThread();
    }

    static Icon MakeIcon()
    {
        using (Bitmap b = new Bitmap(32, 32))
        using (Graphics g = Graphics.FromImage(b))
        using (Brush green = new SolidBrush(Color.FromArgb(111, 183, 168)))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPolygon(green, new[] { new Point(16, 2), new Point(25, 15), new Point(7, 15) });
            g.FillPolygon(green, new[] { new Point(16, 10), new Point(29, 26), new Point(3, 26) });
            g.FillRectangle(green, 14, 26, 4, 5);
            return Icon.FromHandle(b.GetHicon());
        }
    }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [STAThread]
    static int Main(string[] args)
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        Directory.CreateDirectory(Paths.Library);
        Directory.CreateDirectory(Paths.State);

        // Preview without touching the desktop:
        // Wallpapers.exe --render out.jpg wallpaper width height [date and time] [weather text]
        if (args.Length >= 5 && args[0] == "--render")
        {
            try
            {
                using (Renderer r = new Renderer())
                {
                    r.Use(args[2]);
                    DateTime at = args.Length > 5 ? DateTime.Parse(args[5], CultureInfo.InvariantCulture) : DateTime.Now;
                    using (Bitmap b = r.Render(int.Parse(args[3]), int.Parse(args[4]), at, args.Length > 6 ? args[6] : "", Config.Load()))
                        Desktop.SaveJpeg(b, Path.GetFullPath(args[1]));
                }
                return 0;
            }
            catch (Exception e) { Paths.Log("Render: " + e); return 1; }
        }

        // Wallpapers.exe --preview out.png wallpaper snow|rain width height seconds
        if (args.Length == 7 && args[0] == "--preview")
        {
            try
            {
                using (Renderer r = new Renderer())
                {
                    r.Use(args[2]);
                    int w = int.Parse(args[4]), h = int.Parse(args[5]);
                    using (Bitmap t = r.TextLayer(w, h, DateTime.Now, "", Config.Load()))
                        LiveDesktop.Preview(Path.GetFullPath(args[1]), args[3], r, w, h, double.Parse(args[6], CultureInfo.InvariantCulture), t);
                }
                return 0;
            }
            catch (Exception e) { Paths.Log("Preview: " + e); return 1; }
        }

        bool first;
        using (Mutex one = new Mutex(true, "Wallpapers.LiveLibrary", out first))
        {
            if (!first) return 0;
            Application.EnableVisualStyles();
            try { Application.Run(new App()); return 0; }
            catch (Exception e)
            {
                Paths.Log("Fatal: " + e);
                MessageBox.Show(e.Message, "Wallpapers");
                return 1;
            }
        }
    }
}
