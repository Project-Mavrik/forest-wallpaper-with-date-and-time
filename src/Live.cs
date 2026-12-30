// Snow and rain. Each monitor gets a borderless window that sits behind the desktop
// icons and is drawn by the GPU through WPF. It shows the photo, the effect and the text.
using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using GdiBitmap = System.Drawing.Bitmap;
using GdiGraphics = System.Drawing.Graphics;
using GdiRect = System.Drawing.Rectangle;
using GdiColor = System.Drawing.Color;

static class Effects
{
    public const string None = "off", Snow = "snow", Rain = "rain", Auto = "auto";

    public static string Current(Config c, DateTime now)
    {
        if (c.animation == Snow || c.animation == Rain) return c.animation;
        if (c.animation != Auto) return None;
        if (c.winterMonths != null && c.winterMonths.Contains(now.Month)) return Snow;
        if (c.rainyMonths != null && c.rainyMonths.Contains(now.Month)) return Rain;
        return None;
    }
}

static class Pixels
{
    public static BitmapSource ToWpf(GdiBitmap b)
    {
        bool alpha = System.Drawing.Image.IsAlphaPixelFormat(b.PixelFormat);
        BitmapData d = b.LockBits(new GdiRect(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly,
            alpha ? System.Drawing.Imaging.PixelFormat.Format32bppPArgb : System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        try
        {
            BitmapSource s = BitmapSource.Create(b.Width, b.Height, 96, 96, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr24,
                null, d.Scan0, d.Stride * b.Height, d.Stride);
            s.Freeze();
            return s;
        }
        finally { b.UnlockBits(d); }
    }

    public static BitmapSource FromArgb(byte[] premultiplied, int w, int h)
    {
        BitmapSource s = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, premultiplied, w * 4);
        s.Freeze();
        return s;
    }

    public static void Put(byte[] p, int i, double r, double g, double b, double a)
    {
        a = Math.Max(0, Math.Min(1, a));
        p[i] = Channel(b * a);
        p[i + 1] = Channel(g * a);
        p[i + 2] = Channel(r * a);
        p[i + 3] = Channel(255 * a);
        // Premultiplied colour may never exceed alpha.
        for (int k = 0; k < 3; k++) if (p[i + k] > p[i + 3]) p[i + k] = p[i + 3];
    }

    static byte Channel(double v) { return (byte)Math.Max(0, Math.Min(255, v + 0.5)); }
}

abstract class Scene
{
    public readonly ContainerVisual Root = new ContainerVisual();
    protected readonly ContainerVisual Layer = new ContainerVisual();
    protected readonly Random Rnd = new Random();
    protected readonly int W, H;
    readonly DrawingVisual text = new DrawingVisual();

    protected Scene(int w, int h) { W = w; H = h; }

    protected void Compose(BitmapSource background)
    {
        DrawingVisual back = new DrawingVisual();
        using (DrawingContext c = back.RenderOpen()) c.DrawImage(background, new Rect(0, 0, W, H));
        Root.Children.Add(back);
        Root.Children.Add(Layer);
        Root.Children.Add(text); // above the effect, so it stays readable
    }

    public void SetText(BitmapSource s)
    {
        using (DrawingContext c = text.RenderOpen()) c.DrawImage(s, new Rect(0, 0, W, H));
    }

    public abstract void Step(double dt);

    protected double Range(double a, double b) { return a + (b - a) * Rnd.NextDouble(); }

    protected static DrawingVisual Sprite(BitmapSource s, double w, double h)
    {
        DrawingVisual v = new DrawingVisual();
        Fill(v, s, w, h);
        return v;
    }

    protected static void Fill(DrawingVisual v, BitmapSource s, double w, double h)
    {
        using (DrawingContext c = v.RenderOpen()) c.DrawImage(s, new Rect(-w / 2, -h / 2, w, h));
    }

    public static Scene Create(string effect, GdiBitmap background)
    {
        if (effect == Effects.Snow) return new SnowScene(background);
        return new RainScene(background);
    }
}

// Soft flakes at different depths. They leave at the bottom edge; nothing piles up.
class SnowScene : Scene
{
    class Flake { public double X, Y, R, Speed, Phase, Rate, Sway; }
    readonly List<Flake> flakes = new List<Flake>();
    readonly MeshGeometry3D mesh = new MeshGeometry3D(); // all flakes in one object: a single draw call
    const int Looks = 5;
    double time;

    public SnowScene(GdiBitmap background) : base(background.Width, background.Height)
    {
        Compose(Pixels.ToWpf(background));
        PointCollection corners = new PointCollection();
        Int32Collection order = new Int32Collection();
        int count = Math.Min(2500, W * H / 1790);
        for (int i = 0; i < count; i++)
        {
            double depth = Math.Pow(Rnd.NextDouble(), 1.8); // most flakes are far away: small, slow, faint
            Flake f = new Flake();
            f.R = 0.9 + depth * 1.9;
            f.Speed = 20 + depth * 42 + Range(-4, 4);
            f.Sway = 6 + depth * 16;
            f.Rate = Range(0.25, 0.7);
            f.Phase = Range(0, Math.PI * 2);
            f.X = Range(0, W);
            f.Y = Range(-10, H + 10);
            flakes.Add(f);
            double u = (int)(depth * (Looks - 0.01)) / (double)Looks, u2 = u + 1.0 / Looks;
            corners.Add(new Point(u, 0)); corners.Add(new Point(u2, 0)); corners.Add(new Point(u2, 1)); corners.Add(new Point(u, 1));
            foreach (int k in new[] { 0, 3, 2, 0, 2, 1 }) order.Add(i * 4 + k);
        }
        corners.Freeze();
        order.Freeze();
        mesh.TextureCoordinates = corners;
        mesh.TriangleIndices = order;

        ImageBrush brush = new ImageBrush(Dots());
        brush.ViewportUnits = BrushMappingMode.Absolute; // use the texture coordinates as they are
        brush.Freeze();
        Model3DGroup group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Colors.White));
        group.Children.Add(new GeometryModel3D(mesh, new DiffuseMaterial(brush)));
        Viewport3DVisual view = new Viewport3DVisual { Viewport = new Rect(0, 0, W, H) };
        view.Camera = new OrthographicCamera(new Point3D(W / 2.0, -H / 2.0, 10), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), W);
        view.Children.Add(new ModelVisual3D { Content = group });
        RenderOptions.SetEdgeMode(view, EdgeMode.Aliased); // the dots are soft already
        Layer.Children.Add(view);
        Step(0);
    }

    // Soft dots of increasing strength, side by side in one picture.
    static BitmapSource Dots()
    {
        const int n = 24, w = n * Looks;
        byte[] p = new byte[w * n * 4];
        for (int i = 0; i < Looks; i++)
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double u = (x + 0.5) / n * 2 - 1, v = (y + 0.5) / n * 2 - 1;
                    double t = Math.Max(0, Math.Min(1, (1 - Math.Sqrt(u * u + v * v)) / 0.65));
                    Pixels.Put(p, (y * w + i * n + x) * 4, 240, 246, 250, t * t * (3 - 2 * t) * (0.40 + i * 0.11));
                }
        return Pixels.FromArgb(p, w, n);
    }
    public override void Step(double dt)
    {
        time += dt;
        double wind = Math.Sin(time * 0.07) * 7;
        Point3DCollection points = new Point3DCollection(flakes.Count * 4);
        foreach (Flake f in flakes)
        {
            f.Y += f.Speed * dt;
            f.X += wind * dt * f.Speed / 40;
            if (f.Y > H + 10) { f.Y = -10; f.X = Range(0, W); }
            if (f.X < -30) f.X += W + 60;
            if (f.X > W + 30) f.X -= W + 60;
            double x = f.X + Math.Sin(time * f.Rate + f.Phase) * f.Sway;
            points.Add(new Point3D(x - f.R, -f.Y + f.R, 0));
            points.Add(new Point3D(x + f.R, -f.Y + f.R, 0));
            points.Add(new Point3D(x + f.R, -f.Y - f.R, 0));
            points.Add(new Point3D(x - f.R, -f.Y - f.R, 0));
        }
        points.Freeze();
        mesh.Positions = points;
    }
}

// A slightly misted window: small drops that come and go, a few that slowly run down.
class RainScene : Scene
{
    // Resting drops are painted into the picture itself, also while they fade: hundreds of
    // separate see-through images would keep the processor busy. Only runners are visuals.
    class Drop { public double X, Y, R, Age, Life, Out; public byte[] Look; public Int32Rect Box; public int Level; }
    const int Levels = 10; // steps between invisible and fully there
    class Runner { public DrawingVisual V; public double X, Y, R, Speed, Target, Wait, NextTrail, DrawnY, Phase; }
    readonly List<Drop> drops = new List<Drop>(), trail = new List<Drop>();
    readonly List<Runner> runners = new List<Runner>();
    readonly DrawingVisual fog;
    readonly byte[] source, picture; // without and with the settled drops
    readonly WriteableBitmap screen;
    readonly int stride;
    double time, nextFog;

    public RainScene(GdiBitmap background) : base(background.Width, background.Height)
    {
        using (GdiBitmap misted = Mist(background))
        {
            // 32 bits a pixel is what the GPU uses; other formats are converted on every change.
            screen = new WriteableBitmap(W, H, 96, 96, PixelFormats.Bgr32, null);
            Compose(screen);
            BitmapData d = misted.LockBits(new GdiRect(0, 0, W, H), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            stride = d.Stride;
            source = new byte[stride * H];
            Marshal.Copy(d.Scan0, source, 0, source.Length);
            misted.UnlockBits(d);
        }
        picture = new byte[W * H * 4];
        for (int y = 0; y < H; y++) Restore(y, 0, W);
        fog = Sprite(Fog(), W * 1.5, H * 1.2);
        Layer.Children.Add(fog);

        int count = Math.Min(3000, W * H / 1340);
        for (int i = 0; i < count; i++)
        {
            Drop d = new Drop();
            Respawn(d);
            d.Age = Range(2, d.Life); // start with a settled window
            d.Level = Levels;
            Blend(d, d.Box);
            drops.Add(d);
        }
        screen.WritePixels(new Int32Rect(0, 0, W, H), picture, W * 4, 0);
        for (int i = 0; i < Math.Max(3, W * H / 140000); i++)
        {
            Runner r = new Runner { V = new DrawingVisual() };
            Restart(r);
            r.Y = Range(0, H);
            r.DrawnY = double.MinValue;
            runners.Add(r);
            Layer.Children.Add(r.V);
        }
        Step(0);
    }

    // The photo, partly blurred, under a thin cool veil.
    static GdiBitmap Mist(GdiBitmap b)
    {
        int w = b.Width, h = b.Height, sw = Math.Max(2, w / 14), sh = Math.Max(2, h / 14);
        GdiBitmap result = b.Clone(new GdiRect(0, 0, w, h), System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (GdiBitmap small = new GdiBitmap(sw, sh, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
        using (ImageAttributes edge = new ImageAttributes())
        {
            edge.SetWrapMode(WrapMode.TileFlipXY);
            using (GdiGraphics g = GdiGraphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(b, new GdiRect(0, 0, sw, sh), 0, 0, w, h, System.Drawing.GraphicsUnit.Pixel, edge);
            }
            using (GdiGraphics g = GdiGraphics.FromImage(result))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                edge.SetColorMatrix(new ColorMatrix { Matrix33 = 0.62f });
                g.DrawImage(small, new GdiRect(0, 0, w, h), 0, 0, sw, sh, System.Drawing.GraphicsUnit.Pixel, edge);
                using (var veil = new System.Drawing.Drawing2D.LinearGradientBrush(new GdiRect(0, -1, w, h + 2),
                    GdiColor.FromArgb(34, 170, 188, 196), GdiColor.FromArgb(10, 170, 188, 196), 90f))
                    g.FillRectangle(veil, 0, 0, w, h);
            }
        }
        // A little noise hides the steps in the smooth dark areas.
        BitmapData d = result.LockBits(new GdiRect(0, 0, w, h), ImageLockMode.ReadWrite, result.PixelFormat);
        byte[] p = new byte[d.Stride * h];
        Marshal.Copy(d.Scan0, p, 0, p.Length);
        Random random = new Random(1);
        for (int y = 0; y < h; y++)
            for (int i = y * d.Stride, end = i + w * 3; i < end; i += 3)
            {
                int n = random.Next(-2, 3);
                for (int k = 0; k < 3; k++) p[i + k] = (byte)Math.Max(0, Math.Min(255, p[i + k] + n));
            }
        Marshal.Copy(p, 0, d.Scan0, p.Length);
        result.UnlockBits(d);
        return result;
    }

    BitmapSource Fog()
    {
        const int w = 160, h = 90;
        double[] a = new double[w * h];
        for (int i = 0; i < 26; i++)
        {
            double cx = Range(0, w), cy = Range(0, h), rx = Range(18, 45), ry = Range(8, 20), k = Range(0.3, 1);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double u = (x - cx) / rx, v = (y - cy) / ry;
                    a[y * w + x] += k * Math.Exp(-(u * u + v * v));
                }
        }
        double max = a.Max();
        byte[] p = new byte[w * h * 4];
        for (int i = 0; i < a.Length; i++) Pixels.Put(p, i * 4, 178, 196, 202, a[i] / max * 0.13);
        return Pixels.FromArgb(p, w, h);
    }

    // A drop acts as a lens: it shows the scene behind it upside down, darker at the
    // top and lighter at the bottom.
    byte[] Paint(double cx, double cy, double r, double tall, double strength)
    {
        int w = (int)Math.Ceiling(r * 2) + 2, h = (int)Math.Ceiling(r * 2 * tall) + 2;
        byte[] p = new byte[w * h * 4];
        double bend = Range(0, 6);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double u = (x + 0.5 - w / 2.0) / r, v = (y + 0.5 - h / 2.0) / (r * tall);
                double d = Math.Sqrt(u * u + v * v) / (1 + 0.07 * Math.Sin(3 * Math.Atan2(v, u) + bend));
                double a = Math.Max(0, Math.Min(1, (1 - d) * r + 0.3));
                if (a <= 0) continue;
                int sx = (int)Math.Max(0, Math.Min(W - 1, cx - u * r * 7)), sy = (int)Math.Max(0, Math.Min(H - 1, cy - v * r * 10));
                int s = sy * stride + sx * 3;
                double shade = v < 0 ? 1 + 0.35 * v : 1.05 + 0.4 * v;
                double lift = 88 * Math.Max(0, v) * Math.Max(0, v) + 95 * Math.Exp(-((u + 0.3) * (u + 0.3) + (v + 0.4) * (v + 0.4)) * 14);
                Pixels.Put(p, (y * w + x) * 4, source[s + 2] * shade + lift, source[s + 1] * shade + lift, source[s] * shade + lift, a * strength);
            }
        return p;
    }

    void Place(Drop d, double tall, double strength)
    {
        int w = (int)Math.Ceiling(d.R * 2) + 2, h = (int)Math.Ceiling(d.R * 2 * tall) + 2;
        int x = (int)(d.X - w / 2.0), y = (int)(d.Y - h / 2.0);
        d.Look = Paint(d.X, d.Y, d.R, tall, strength);
        d.Box = new Int32Rect(x, y, w, h);
    }

    // Puts the photo without drops back in part of a row.
    void Restore(int y, int x0, int x1)
    {
        for (int x = x0, s = y * stride + x0 * 3, t = (y * W + x0) * 4; x < x1; x++, s += 3, t += 4)
        {
            picture[t] = source[s];
            picture[t + 1] = source[s + 1];
            picture[t + 2] = source[s + 2];
        }
    }

    // Paints the part of a drop that lies inside the area into the picture.
    void Blend(Drop d, Int32Rect area)
    {
        int x0 = Math.Max(0, Math.Max(area.X, d.Box.X)), x1 = Math.Min(W, Math.Min(area.X + area.Width, d.Box.X + d.Box.Width));
        int y0 = Math.Max(0, Math.Max(area.Y, d.Box.Y)), y1 = Math.Min(H, Math.Min(area.Y + area.Height, d.Box.Y + d.Box.Height));
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int s = ((y - d.Box.Y) * d.Box.Width + x - d.Box.X) * 4, t = (y * W + x) * 4, rest = 255 - d.Look[s + 3] * d.Level / Levels;
                for (int k = 0; k < 3; k++) picture[t + k] = (byte)Math.Min(255, d.Look[s + k] * d.Level / Levels + picture[t + k] * rest / 255);
            }
    }

    // Repaints the spot of a drop whose visibility changed, with all drops that overlap it.
    void SetLevel(Drop d, int level)
    {
        if (d.Level == level) return;
        d.Level = level;
        int x0 = Math.Max(0, d.Box.X), y0 = Math.Max(0, d.Box.Y), x1 = Math.Min(W, d.Box.X + d.Box.Width), y1 = Math.Min(H, d.Box.Y + d.Box.Height);
        if (x1 <= x0 || y1 <= y0) return;
        Int32Rect area = new Int32Rect(x0, y0, x1 - x0, y1 - y0);
        for (int y = y0; y < y1; y++) Restore(y, x0, x1);
        foreach (Drop o in drops) if (o.Level > 0 && Touch(o, area)) Blend(o, area);
        foreach (Drop o in trail) if (o.Level > 0 && Touch(o, area)) Blend(o, area);
        screen.WritePixels(area, picture, W * 4, x0, y0);
    }
    static bool Touch(Drop d, Int32Rect a)
    {
        return d.Box.X < a.X + a.Width && a.X < d.Box.X + d.Box.Width && d.Box.Y < a.Y + a.Height && a.Y < d.Box.Y + d.Box.Height;
    }

    void Respawn(Drop d)
    {
        d.X = Range(0, W);
        d.Y = Range(0, H);
        double size = Rnd.NextDouble(); // mostly fine droplets, some medium, a few large
        d.R = size < 0.68 ? Range(1.0, 2.8) : size < 0.93 ? Range(2.8, 5.8) : Range(5.8, 10.5);
        d.Age = 0;
        d.Life = Range(25, 80);
        d.Out = 4;
        Place(d, Range(1.0, 1.25), 0.85);
    }

    void Restart(Runner r)
    {
        r.X = Range(0, W);
        r.Y = -12;
        r.R = Range(3.6, 8);
        r.Speed = 0;
        r.Target = Range(10, 40);
        r.Wait = Range(0.5, 6);
        r.Phase = Range(0, 6);
        r.NextTrail = r.Y + 20;
        r.DrawnY = double.MinValue;
    }

    public override void Step(double dt)
    {
        time += dt;
        if (time >= nextFog) // moves so slowly that five steps a second look smooth
        {
            nextFog = time + 0.2;
            fog.Offset = new Vector(W / 2.0 + Math.Sin(time * 0.035) * W * 0.22, H / 2.0 + Math.Sin(time * 0.05 + 1) * H * 0.06);
        }

        foreach (Drop d in drops)
        {
            d.Age += dt;
            if (d.Age > d.Life + d.Out) { SetLevel(d, 0); Respawn(d); }
            Fade(d);
        }
        for (int i = trail.Count - 1; i >= 0; i--)
        {
            Drop d = trail[i];
            d.Age += dt;
            if (d.Age > d.Life + d.Out) { SetLevel(d, 0); trail.RemoveAt(i); }
            else Fade(d);
        }
        foreach (Runner r in runners)
        {
            r.Wait -= dt;
            if (r.Wait <= 0) // drops hesitate, then slip a little further
            {
                r.Target = Rnd.NextDouble() < 0.4 ? 0 : Range(12, 62);
                r.Wait = Range(0.6, 3.5);
            }
            r.Speed += (r.Target - r.Speed) * Math.Min(1, dt * 2);
            r.Y += r.Speed * dt;
            double x = r.X + Math.Sin(r.Y * 0.018 + r.Phase) * 5;
            if (r.Y > H + 15) { Restart(r); continue; }
            if (Math.Abs(r.Y - r.DrawnY) > 40) 
            {
                int rw = (int)Math.Ceiling(r.R * 2) + 2, rh = (int)Math.Ceiling(r.R * 2 * 1.35) + 2;
                Fill(r.V, Pixels.FromArgb(Paint(x, r.Y, r.R, 1.35, 0.8), rw, rh), rw, rh);
                r.DrawnY = r.Y;
            }
            r.V.Offset = new Vector(x, r.Y);
            if (r.Y > r.NextTrail)
            {
                r.NextTrail = r.Y + Range(9, 26);
                Drop t = new Drop { X = x + Range(-1, 1), Y = r.Y - r.R * 1.6, R = Range(0.9, 1.9), Life = Range(3, 7), Out = 4 };
                Place(t, 1.1, 0.6);
                trail.Add(t);
            }
        }
    }

    void Fade(Drop d)
    {
        double o = d.Age < 1.5 ? d.Age / 1.5 : d.Age > d.Life ? Math.Max(0, 1 - (d.Age - d.Life) / d.Out) : 1;
        SetLevel(d, (int)(o * Levels + 0.5));
    }
}

// Puts one scene on each monitor and keeps it running.
class LiveDesktop : IDisposable
{
    class Pane { public HwndSource Source; public Scene Scene; public GdiRect Area; public bool Covered; }

    // Holds one scene. Windows 11 24H2 draws the desktop without window surfaces, so only a
    // layered window, which has its own, is visible there. WPF removes that style from its
    // own windows, hence this one around it. It goes right below the icons.
    class Frame : System.Windows.Forms.NativeWindow
    {
        public Frame(IntPtr parent, IntPtr icons, GdiRect r)
        {
            CreateHandle(new System.Windows.Forms.CreateParams
            {
                Parent = parent, X = r.X, Y = r.Y, Width = r.Width, Height = r.Height,
                Style = unchecked((int)0x4E000000),                    // child, disabled, clipped; shown below
                ExStyle = 0x08000020 | (icons != IntPtr.Zero ? 0x80000 : 0)
            });
            if (icons != IntPtr.Zero) SetLayeredWindowAttributes(Handle, 0, 255, 2);
            SetWindowPos(Handle, icons, 0, 0, 0, 0, 0x53);             // show, keep size and position
        }
    }

    readonly List<Frame> frames = new List<Frame>();
    const double FrameTime = 1 / 31.0; // about 30 frames a second is smooth for slow movement
    readonly List<Pane> panes = new List<Pane>();
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    double last;
    bool running;
    IntPtr host;
    public bool Paused;

    public bool Active { get { return panes.Count > 0; } }

    // False once Explorer restarted or rebuilt its desktop windows.
    public bool Healthy
    {
        get { return Active && IsWindow(host) && panes.All(p => !p.Source.IsDisposed && IsWindow(p.Source.Handle)); }
    }

    public void Start(string effect, Renderer renderer)
    {
        Stop();
        var scenes = System.Windows.Forms.Screen.AllScreens
            .Select(s => new { Area = s.Bounds, Scene = Scene.Create(effect, renderer.Background(s.Bounds.Width, s.Bounds.Height)) }).ToList();
        IntPtr icons;
        host = FindHost(out icons);
        if (host == IntPtr.Zero) throw new InvalidOperationException("The desktop window was not found.");
        NativeRect origin;
        GetWindowRect(host, out origin);
        try
        {
            foreach (var s in scenes)
            {
                Frame frame = new Frame(host, icons, new GdiRect(s.Area.X - origin.Left, s.Area.Y - origin.Top, s.Area.Width, s.Area.Height));
                frames.Add(frame);
                HwndSourceParameters p = new HwndSourceParameters("Wallpapers live");
                p.ParentWindow = frame.Handle;
                p.WindowStyle = unchecked((int)0x5C000000); // child, visible, disabled, clip siblings
                p.ExtendedWindowStyle = 0x08000020;         // no activation, clicks pass through
                p.PositionX = 0;
                p.PositionY = 0;
                p.Width = s.Area.Width;
                p.Height = s.Area.Height;
                HwndSource source = new HwndSource(p);
                panes.Add(new Pane { Source = source, Scene = s.Scene, Area = s.Area });
                System.Windows.Media.Matrix m = source.CompositionTarget.TransformFromDevice; // draw in real pixels at any scaling
                s.Scene.Root.Transform = new MatrixTransform(m.M11, 0, 0, m.M22, 0, 0);
                source.CompositionTarget.BackgroundColor = Colors.Black;
                source.RootVisual = s.Scene.Root;
            }
        }
        catch { Stop(); throw; }
        last = clock.Elapsed.TotalSeconds;
        CheckCovered();
    }

    public void SetText(Func<int, int, GdiBitmap> draw)
    {
        foreach (Pane p in panes)
            using (GdiBitmap b = draw(p.Area.Width, p.Area.Height)) p.Scene.SetText(Pixels.ToWpf(b));
    }

    // Called every second: no drawing for monitors that are hidden behind a window.
    public void CheckCovered()
    {
        List<GdiRect> windows = Paused ? null : BigWindows();
        foreach (Pane p in panes)
        {
            GdiRect work = System.Windows.Forms.Screen.FromRectangle(p.Area).WorkingArea;
            p.Covered = Paused || windows.Any(w => w.Contains(work));
        }
        bool run = panes.Any(p => !p.Covered);
        if (run == running) return;
        running = run;
        if (run) { last = clock.Elapsed.TotalSeconds; CompositionTarget.Rendering += OnFrame; }
        else CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object sender, EventArgs e)
    {
        double now = clock.Elapsed.TotalSeconds, dt = now - last;
        if (dt < FrameTime) return;
        last = now;
        try { foreach (Pane p in panes) if (!p.Covered) p.Scene.Step(Math.Min(dt, 0.1)); }
        catch (Exception ex) { Paths.Log("Animation: " + ex); Stop(); }
    }

    public void Stop()
    {
        if (running) CompositionTarget.Rendering -= OnFrame;
        running = false;
        foreach (Pane p in panes) if (!p.Source.IsDisposed) p.Source.Dispose();
        panes.Clear();
        foreach (Frame f in frames) f.DestroyHandle();
        frames.Clear();
    }

    public void Dispose() { Stop(); }

    // Ask Explorer to split the wallpaper from the icons, then find the window in between.
    // On Windows 11 24H2 and later the icons are returned too: the scene is placed below them.
    static IntPtr FindHost(out IntPtr icons)
    {
        icons = IntPtr.Zero;
        IntPtr progman = FindWindow("Progman", null), ignored;
        if (progman == IntPtr.Zero) return IntPtr.Zero;
        SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(1), 0, 1000, out ignored);
        for (int i = 0; i < 20; i++)
        {
            if (FindWindowEx(progman, IntPtr.Zero, "WorkerW", null) != IntPtr.Zero)
            {
                icons = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (icons != IntPtr.Zero) return progman;
            }
            IntPtr found = IntPtr.Zero; // earlier versions: the WorkerW after the one holding the icons
            EnumWindows(delegate(IntPtr w, IntPtr l)
            {
                if (FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                    found = FindWindowEx(IntPtr.Zero, w, "WorkerW", null);
                return true;
            }, IntPtr.Zero);
            if (found != IntPtr.Zero) return found;
            System.Threading.Thread.Sleep(50);
        }
        return IntPtr.Zero;
    }

    static List<GdiRect> BigWindows()
    {
        List<GdiRect> list = new List<GdiRect>();
        EnumWindows(delegate(IntPtr w, IntPtr l)
        {
            if (!IsWindowVisible(w) || IsIconic(w)) return true;
            const int transparent = 0x20, tool = 0x80, layered = 0x80000, noActivate = 0x08000000;
            if ((GetWindowLong(w, -20) & (transparent | tool | layered | noActivate)) != 0) return true; // overlays
            int cloaked;
            if (DwmGetWindowAttribute(w, 14, out cloaked, 4) == 0 && cloaked != 0) return true; // other virtual desktops
            StringBuilder name = new StringBuilder(64);
            GetClassName(w, name, 64);
            if (name.ToString() == "Progman" || name.ToString() == "WorkerW") return true;
            NativeRect r;
            if (GetWindowRect(w, out r)) list.Add(GdiRect.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    delegate bool EnumProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr w, uint msg, IntPtr wp, IntPtr lp, uint flags, uint ms, out IntPtr result);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr w, int index);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr w, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out NativeRect r);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr w, int attribute, out int value, int size);

    // Draws a scene to a file, for checking the look: see --preview in Program.cs.
    public static void Preview(string file, string effect, Renderer renderer, int w, int h, double seconds, GdiBitmap text)
    {
        Scene s = Scene.Create(effect, renderer.Background(w, h));
        s.SetText(Pixels.ToWpf(text));
        for (double t = 0; t < seconds; t += FrameTime) s.Step(FrameTime);
        RenderTargetBitmap target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        target.Render(s.Root);
        PngBitmapEncoder png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using (var f = System.IO.File.Create(file)) png.Save(f);
    }
}
