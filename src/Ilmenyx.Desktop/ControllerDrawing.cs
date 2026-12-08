// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
// Live drawing of the Controles page: model silhouettes (ControllerArt.*) or the generic vector pad. Method: docs/controles.md.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Ilmenyx.Core;
using Path = Avalonia.Controls.Shapes.Path;

namespace Ilmenyx.Desktop;

/// <summary>Pad drawing. Parts light up from <see cref="GamepadState"/> through <see cref="GamepadView.Lit"/> (the single source); the model only changes the shapes.</summary>
public sealed class ControllerDrawing : Canvas
{
    private const double W = 360, H = 240, StickR = 26, KnobR = 12;
    private static readonly IBrush LetterIdle = new SolidColorBrush(Color.Parse("#c9cfdd")), LetterLit = new SolidColorBrush(Color.Parse("#141821")); // face-button letters, as on the Pro Controller art
    private readonly Dictionary<string, Action<bool>> paint = [];
    private readonly List<Action<GamepadState>> live = [];
    private Ellipse? leftKnob, rightKnob; private Rectangle? l2Fill, r2Fill;
    private readonly List<Path> leftCap = [], rightCap = [], lightbars = [];
    private Point leftC, rightC;
    private Rect leftCapRect, rightCapRect;
    private Point leftCapC, rightCapC; // art caps: center, for the pressed (scaled) look
    private Rect leftWell, rightWell; private Ellipse? leftKnobRing, rightKnobRing; private Path? leftRing, rightRing;
    /// <summary>Stick click (L3/R3): the cap shrinks to this, and a ring shows around the well.</summary>
    private const double ClickScale = 0.9;
    private static readonly IBrush RingBrush = Brushes.White;
    private double travel;
    private GamepadFamily family;
    private ArtModel model;
    private Color? light;
    private Border? touchPad; private readonly List<Ellipse> touchDots = [];

    public IReadOnlySet<string> Lit { get; private set; } = new HashSet<string>();
    public (double X, double Y) Left { get; private set; }
    public (double X, double Y) Right { get; private set; }
    public GamepadFamily Family => family;
    public ArtModel Model => model;
    public Color? LightColor => light;
    /// <summary>Fingers on the touchpad now (0..1 in the touchpad area) and whether it is clicked; empty on models without one.</summary>
    public IReadOnlyList<(double X, double Y)> Touches { get; private set; } = [];
    public bool TouchClick { get; private set; }
    public bool HasTouchpad => touchPad is not null;

    public ControllerDrawing(GamepadFamily f) { Name = "CtrlDrawing"; Build(f, ArtModel.Generic); }

    public void SetFamily(GamepadFamily f) { if (f != family || model != ArtModel.Generic) Build(f, ArtModel.Generic); }

    /// <summary>Picks the silhouette for this pad (vid/pid/family).</summary>
    public void SetPad(GamepadInfo g) { var m = GamepadView.ArtFor(g); if (g.Family != family || m != model) Build(g.Family, m); }

    /// <summary>Real light colour of the pad (null or black: unknown/off) on the lightbar of the DualShock 4 and DualSense silhouettes.</summary>
    public void SetLight(Color? c)
    {
        light = c;
        IBrush b = c is { } k && (k.R | k.G | k.B) != 0 ? new SolidColorBrush(k) : Palette.Hover;
        foreach (var p in lightbars) p.Fill = b;
    }

    private T Add<T>(T c, double x, double y) where T : Control { SetLeft(c, x); SetTop(c, y); Children.Add(c); return c; }

    private void OnPart(string name, Action<bool> a) => paint[name] = paint.TryGetValue(name, out var o) ? o + a : a;

    private void Part<T>(string name, T s, double x, double y, Action<T, bool>? extra = null) where T : Shape
    {
        s.StrokeThickness = 1.5; s.Stroke = Palette.Line; s.Fill = Palette.Hover; Add(s, x, y);
        OnPart(name, on => { s.Fill = on ? Palette.Fg : Palette.Hover; extra?.Invoke(s, on); });
    }

    private static Path Glyph(string data) => new() { Data = Geometry.Parse(data), Stroke = Palette.Muted, StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, IsHitTestVisible = false };
    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private void Reset(GamepadFamily f, ArtModel m)
    {
        family = f; model = m; Children.Clear(); paint.Clear(); live.Clear(); leftCap.Clear(); rightCap.Clear(); lightbars.Clear();
        leftKnob = rightKnob = null; leftRing = rightRing = null; leftWell = rightWell = leftCapRect = rightCapRect = default; l2Fill = r2Fill = null; touchPad = null; touchDots.Clear(); Touches = []; TouchClick = false;
    }

    private void Build(GamepadFamily f, ArtModel m)
    {
        Reset(f, m);
        if (ControllerArt.For(m) is { } art) BuildArt(art); else BuildGeneric(f);
        SetLight(light);
        Apply(GamepadState.Empty);
    }

    // ---- silhouettes ----------------------------------------------------------------------------------------------------------------------------

    private void BuildArt(ArtSpec art)
    {
        Width = art.Width; Height = art.Height; travel = art.Travel;
        foreach (var s in art.Shapes)
        {
            if (s.Group == "paddles" && !ControllerArt.ShowsPaddles(model)) continue;
            var m = s.Matrix is { Length: 6 } a ? new Matrix(a[0], a[1], a[2], a[3], a[4] - art.X0, a[5] - art.Y0) : Matrix.CreateTranslation(-art.X0, -art.Y0);
            var geo = Geometry.Parse(s.Data); geo.Transform = new MatrixTransform(m);
            var p = new Path { Data = geo, StrokeThickness = art.Stroke, StrokeJoin = PenLineJoin.Round, IsHitTestVisible = false };
            Children.Add(p);
            if (s.Part is GamepadButtons.L3 or GamepadButtons.R3 || s.Kind == ArtKind.Cap) Track(s, Geometry.Parse(s.Data).Bounds.TransformToAABB(m));
            if (s.Clip is { } clip) { var cg = Geometry.Parse(clip); cg.Transform = new MatrixTransform(m); p.Clip = cg; }
            if (s.Kind == ArtKind.Trigger && s.Style?.Lit is { } tl)
            {
                var rise = Color.Parse(tl); bool left = s.Part == GamepadButtons.L2; p.StrokeThickness = 0;
                live.Add(st => p.Fill = RisingBrush(rise, GamepadView.Trigger(st, left)));
                continue;
            }
            if (s.Style is { } st) { Styled(p, s, st); continue; }
            switch (s.Kind)
            {
                case ArtKind.Body: p.Fill = Palette.Panel; p.Stroke = Palette.Faint; p.StrokeThickness = art.Stroke * 1.3; break; // outer silhouette must read on the card
                case ArtKind.Plate: p.Fill = Palette.Card; p.Stroke = Palette.Line; break;
                case ArtKind.Detail: p.Stroke = Palette.Line; p.StrokeThickness = art.Stroke * 0.8; break;
                case ArtKind.Part: p.Stroke = Palette.Line; p.Fill = Palette.Hover; if (model is ArtModel.DualShock4 or ArtModel.DualSense && s.Part.StartsWith("DPad", StringComparison.Ordinal)) { p.Stroke = Palette.Muted; p.StrokeThickness = art.Stroke * 1.1; } OnPart(s.Part, on => p.Fill = on ? Palette.Fg : Palette.Hover); break;
                case ArtKind.Well: p.Stroke = Palette.Line; p.Fill = Palette.Bg; break; // L3/R3 shows as a ring (see BuildRings), not as a fill
                case ArtKind.Glyphline: p.Stroke = Palette.Muted; p.StrokeThickness = art.Stroke * 0.8; OnPart(s.Part, on => p.Stroke = on ? Palette.OnFg : Palette.Muted); break;
                case ArtKind.Glyphfill: p.Fill = Palette.Muted; p.StrokeThickness = 0; OnPart(s.Part, on => p.Fill = on ? Palette.OnFg : Palette.Muted); break;
                case ArtKind.Cap:
                    p.Fill = Palette.Muted; p.Stroke = Palette.Line; (s.Part == "LeftStick" ? leftCap : rightCap).Add(p);
                    OnPart(s.Part, on => p.Fill = on ? Palette.Fg : Palette.Muted); break;
                case ArtKind.Capdetail: p.Stroke = Palette.Faint; p.StrokeThickness = art.Stroke * 0.7; (s.Part == "LeftStick" ? leftCap : rightCap).Add(p); break;
                case ArtKind.Lightbar: p.Fill = Palette.Hover; p.StrokeThickness = 0; lightbars.Add(p); break;
                case ArtKind.Trigger:
                    p.Stroke = Palette.Line; p.Fill = Palette.Hover; bool left = s.Part == GamepadButtons.L2;
                    live.Add(st => p.Fill = TriggerBrush(GamepadView.Trigger(st, left)));
                    break;
            }
        }
        BuildRings();
        if (ControllerArt.TouchRect(model) is var (tx, ty, tw, th))
        {
            touchPad = new Border { Name = "CtrlTouchpad", Width = tw, Height = th, CornerRadius = new CornerRadius(th * 0.08), Background = Brushes.Transparent, BorderBrush = Palette.Faint, BorderThickness = new Thickness(art.Stroke), IsHitTestVisible = false };
            Add(touchPad, tx - art.X0, ty - art.Y0);
            double dot = Math.Max(14, th * 0.12);
            foreach (var brush in new[] { Palette.Accent, Palette.Success })
            {
                var d = new Ellipse { Width = dot, Height = dot, Fill = brush, Stroke = Palette.Bg, StrokeThickness = art.Stroke, IsVisible = false, IsHitTestVisible = false };
                Add(d, 0, 0); touchDots.Add(d);
            }
        }
        foreach (var l in art.Labels ?? [])
        {
            var t = new TextBlock { Name = "CtrlLetter_" + l.Part, Text = l.Text, Width = l.Size * 2, TextAlignment = TextAlignment.Center, FontSize = l.Size, FontWeight = FontWeight.Bold, Foreground = LetterIdle, IsHitTestVisible = false };
            Add(t, l.X - art.X0 - l.Size, l.Y - art.Y0 - l.Size * 0.68); OnPart(l.Part, on => t.Foreground = on ? LetterLit : LetterIdle);
        }
    }

    private void Track(ArtShape s, Rect r)
    {
        static Rect U(Rect a, Rect b) => a == default ? b : a.Union(b);
        if (s.Part == GamepadButtons.L3) leftWell = U(leftWell, r); else if (s.Part == GamepadButtons.R3) rightWell = U(rightWell, r);
        else if (s.Part == "LeftStick") leftCapRect = U(leftCapRect, r); else if (s.Part == "RightStick") rightCapRect = U(rightCapRect, r);
    }

    private Path? Ring(Rect well)
    {
        if (well == default) return null;
        double rad = Math.Max(well.Width, well.Height) / 2;
        var r = new Path { Data = new EllipseGeometry(new Rect(well.Center.X - rad - 3, well.Center.Y - rad - 3, 2 * rad + 6, 2 * rad + 6)), Stroke = RingBrush, StrokeThickness = Math.Max(2.5, rad * 0.09), IsVisible = false, IsHitTestVisible = false, Name = "CtrlRing" };
        Children.Add(r); return r;
    }

    /// <summary>White ring around each stick well while L3/R3 is clicked; separate from the cap, which only moves with the axes.</summary>
    private void BuildRings()
    {
        leftCapC = leftCapRect.Center; rightCapC = rightCapRect.Center;
        leftRing = Ring(leftWell); rightRing = Ring(rightWell);
        if (leftRing is { } l) OnPart(GamepadButtons.L3, on => l.IsVisible = on);
        if (rightRing is { } r) OnPart(GamepadButtons.R3, on => r.IsVisible = on);
    }

    /// <summary>Shape with its own colours (Pro Controller art): fixed fill/stroke, lit colour while its part is pressed, stick caps move with the axes.</summary>
    private void Styled(Path p, ArtShape s, ArtStyle st)
    {
        IBrush? idle = st.Fill is null ? null : new SolidColorBrush(Color.Parse(st.Fill));
        p.Fill = idle; p.Stroke = st.Stroke is null ? null : new SolidColorBrush(Color.Parse(st.Stroke)); p.StrokeThickness = st.StrokeWidth;
        if (s.Kind == ArtKind.Cap) (s.Part == "LeftStick" ? leftCap : rightCap).Add(p);
        if (st.StrokeWidth >= 3) p.StrokeJoin = PenLineJoin.Miter; else p.StrokeLineCap = PenLineCap.Round; // thick strokes are the letters (square ends, mitred); thin ones are glyphs
        if (st.Lit is { } lit && s.Part.Length > 0 && s.Part is not (GamepadButtons.L3 or GamepadButtons.R3)) { var on = new SolidColorBrush(Color.Parse(lit)); OnPart(s.Part, v => p.Fill = v ? on : idle); }
        if (st.LitStroke is { } ls && s.Part.Length > 0) { var onS = new SolidColorBrush(Color.Parse(ls)); var idleS = p.Stroke; OnPart(s.Part, v => p.Stroke = v ? onS : idleS); }
    }

    /// <summary>Colour that rises from the bottom of the shape with the analog value over a transparent top (the art draws the idle trigger underneath).</summary>
    private static IBrush RisingBrush(Color c, double v)
    {
        if (v <= 0.01) return Brushes.Transparent;
        if (v >= 0.99) return new SolidColorBrush(c);
        return new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops =
        {
            new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Transparent, 1 - v), new GradientStop(c, 1 - v), new GradientStop(c, 1),
        } };
    }

    /// <summary>Fill that rises from the bottom of the shape with the analog value (two hard gradient stops).</summary>
    private static IBrush TriggerBrush(double v)
    {
        if (v <= 0.01) return Palette.Hover;
        if (v >= 0.99) return Palette.Fg;
        return new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops =
        {
            new GradientStop(((ISolidColorBrush)Palette.Hover).Color, 0), new GradientStop(((ISolidColorBrush)Palette.Hover).Color, 1 - v),
            new GradientStop(((ISolidColorBrush)Palette.Fg).Color, 1 - v), new GradientStop(((ISolidColorBrush)Palette.Fg).Color, 1),
        } };
    }

    // ---- generic vector pad (Nintendo and unknown models) -----------------------------------------------------------------------------------------

    private void BuildGeneric(GamepadFamily f)
    {
        Width = W; Height = H; travel = 0;
        Add(new Path { Data = Geometry.Parse("M80,40 C45,40 22,95 12,160 C6,205 28,224 54,216 C80,208 90,172 118,163 L242,163 C270,172 280,208 306,216 C332,224 354,205 348,160 C338,95 315,40 280,40 Z"), Fill = Palette.Panel, Stroke = Palette.Line, StrokeThickness = 2 }, 0, 0);
        // Triggers (L2/R2): outline plus a fill that grows with the analog value; bumpers (L1/R1) in front of the body edge.
        foreach (bool left in new[] { true, false })
        {
            double x = left ? 66 : 240;
            Add(new Rectangle { Width = 54, Height = 24, RadiusX = 6, RadiusY = 6, Fill = Palette.Hover, Stroke = Palette.Line, StrokeThickness = 1.5 }, x, 2);
            var fill = Add(new Rectangle { Width = 54, Height = 0, RadiusX = 6, RadiusY = 6, Fill = Palette.Fg }, x, 26);
            if (left) l2Fill = fill; else r2Fill = fill;
            Part(left ? "L1" : "R1", new Rectangle { Width = 66, Height = 13, RadiusX = 6, RadiusY = 6 }, left ? 60 : 234, 31);
        }
        bool xbox = f != GamepadFamily.PlayStation;
        Point ls = xbox ? new(96, 100) : new(140, 158), rs = new(222, 158), dp = xbox ? new(138, 158) : new(96, 100), face = new(266, 100);
        leftC = ls; rightC = rs;
        // Center buttons.
        Part(GamepadButtons.Select, new Ellipse { Width = 16, Height = 10 }, 150, 80);
        Part(GamepadButtons.Start, new Ellipse { Width = 16, Height = 10 }, 194, 80);
        Part(GamepadButtons.Guide, new Ellipse { Width = 20, Height = 20 }, 170, 52);
        // D-pad.
        Add(new Rectangle { Width = 16, Height = 16, Fill = Palette.Hover }, dp.X - 8, dp.Y - 8);
        Part(GamepadButtons.DPadUp, new Rectangle { Width = 16, Height = 20, RadiusX = 3, RadiusY = 3 }, dp.X - 8, dp.Y - 26);
        Part(GamepadButtons.DPadDown, new Rectangle { Width = 16, Height = 20, RadiusX = 3, RadiusY = 3 }, dp.X - 8, dp.Y + 6);
        Part(GamepadButtons.DPadLeft, new Rectangle { Width = 20, Height = 16, RadiusX = 3, RadiusY = 3 }, dp.X - 26, dp.Y - 8);
        Part(GamepadButtons.DPadRight, new Rectangle { Width = 20, Height = 16, RadiusX = 3, RadiusY = 3 }, dp.X + 6, dp.Y - 8);
        // Face buttons: letters (Nintendo, generic), drawn shapes (PlayStation) or A/B/X/Y letters (Xbox, by position).
        foreach (var (name, dx, dy) in new[] { (GamepadButtons.South, 0, 24), (GamepadButtons.East, 24, 0), (GamepadButtons.West, -24, 0), (GamepadButtons.North, 0, -24) })
        {
            double cx = face.X + dx, cy = face.Y + dy;
            Part(name, new Ellipse { Width = 26, Height = 26 }, cx - 13, cy - 13);
            if (f == GamepadFamily.PlayStation)
            {
                Shape g = name switch
                {
                    GamepadButtons.South => Glyph($"M{F(cx - 5)},{F(cy - 5)} L{F(cx + 5)},{F(cy + 5)} M{F(cx + 5)},{F(cy - 5)} L{F(cx - 5)},{F(cy + 5)}"),
                    GamepadButtons.East => new Ellipse { Width = 12, Height = 12, Stroke = Palette.Muted, StrokeThickness = 2, IsHitTestVisible = false },
                    GamepadButtons.West => new Rectangle { Width = 11, Height = 11, Stroke = Palette.Muted, StrokeThickness = 2, IsHitTestVisible = false },
                    _ => Glyph($"M{F(cx)},{F(cy - 6)} L{F(cx + 6)},{F(cy + 4)} L{F(cx - 6)},{F(cy + 4)} Z"),
                };
                if (g is Ellipse or Rectangle) { SetLeft(g, cx - g.Width / 2); SetTop(g, cy - g.Height / 2); }
                Children.Add(g); OnPart(name, on => g.Stroke = on ? Palette.OnFg : Palette.Muted);
            }
            else
            {
                var t = new TextBlock { Text = GamepadView.FaceLabel(f, name), Width = 26, TextAlignment = TextAlignment.Center, FontSize = 13, FontWeight = FontWeight.Bold, Foreground = LetterIdle, IsHitTestVisible = false };
                Add(t, cx - 13, cy - 9); OnPart(name, on => t.Foreground = on ? LetterLit : LetterIdle);
            }
        }
        // Sticks: base lit by L3/R3 (click), knob follows the axes and lights when off center.
        foreach (bool left in new[] { true, false })
        {
            var c = left ? ls : rs;
            var well = new Ellipse { Width = StickR * 2, Height = StickR * 2, Stroke = Palette.Line, StrokeThickness = 1.5, Fill = Palette.Hover }; Add(well, c.X - StickR, c.Y - StickR); // L3/R3 shows as the ring below
            var knob = Add(new Ellipse { Width = KnobR * 2, Height = KnobR * 2, Fill = Palette.Muted, Stroke = Palette.Line, StrokeThickness = 1.5 }, c.X - KnobR, c.Y - KnobR);
            if (left) leftKnob = knob; else rightKnob = knob;
            OnPart(left ? "LeftStick" : "RightStick", on => knob.Fill = on ? Palette.Fg : Palette.Muted);
            var ring = Add(new Ellipse { Width = StickR * 2 + 6, Height = StickR * 2 + 6, Stroke = RingBrush, StrokeThickness = 2.5, IsVisible = false, IsHitTestVisible = false, Name = "CtrlRing" }, c.X - StickR - 3, c.Y - StickR - 3);
            if (left) leftKnobRing = ring; else rightKnobRing = ring;
            OnPart(left ? GamepadButtons.L3 : GamepadButtons.R3, on => { ring.IsVisible = on; knob.RenderTransform = on ? new ScaleTransform(ClickScale, ClickScale) : null; });
        }
    }

    // ---- state ---------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Shows the touch points (up to two dots) and lights the touchpad while it is clicked. Does nothing on models without a touchpad.</summary>
    public void SetTouch(TouchpadState? t)
    {
        Touches = t?.Touches ?? []; TouchClick = t?.Click == true;
        if (touchPad is null || ControllerArt.TouchRect(model) is not var (tx, ty, tw, th) || ControllerArt.For(model) is not { } art) return;
        touchPad.Background = TouchClick ? new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)) : Brushes.Transparent;
        for (int i = 0; i < touchDots.Count; i++)
        {
            var d = touchDots[i]; d.IsVisible = i < Touches.Count; if (i >= Touches.Count) continue;
            SetLeft(d, tx - art.X0 + Touches[i].X * tw - d.Width / 2); SetTop(d, ty - art.Y0 + Touches[i].Y * th - d.Height / 2);
        }
    }

    public void Apply(GamepadState s)
    {
        Lit = GamepadView.Lit(s);
        foreach (var (name, p) in paint) p(Lit.Contains(name));
        Left = Unit(s.LeftX, s.LeftY); Right = Unit(s.RightX, s.RightY);
        Move(leftKnob, leftC, Left); Move(rightKnob, rightC, Right);
        foreach (var (caps, v, center, click) in new[] { (leftCap, Left, leftCapC, Lit.Contains(GamepadButtons.L3)), (rightCap, Right, rightCapC, Lit.Contains(GamepadButtons.R3)) })
            foreach (var p in caps)
            {
                // moving = translate only; clicking = also a slight shrink about the cap center (pressed in)
                p.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute);
                {
                    double sc = ControllerArt.CapScale(model) * (click ? ClickScale : 1);
                    p.RenderTransform = new MatrixTransform(Matrix.CreateTranslation(-center.X, -center.Y) * Matrix.CreateScale(sc, sc) * Matrix.CreateTranslation(center.X, center.Y) * Matrix.CreateTranslation(v.X * travel, v.Y * travel));
                }
            }
        foreach (var a in live) a(s);
        foreach (var (fill, left) in new[] { (l2Fill, true), (r2Fill, false) })
        {
            if (fill is null) continue;
            double v = GamepadView.Trigger(s, left); fill.IsVisible = v > 0.01; fill.Height = 24 * v; SetTop(fill, 26 - 24 * v); // a zero-height rounded rect still draws slivers
        }
    }

    private static (double X, double Y) Unit(double? x, double? y) => (Math.Clamp(x ?? 0, -1, 1), Math.Clamp(y ?? 0, -1, 1));

    private static void Move(Ellipse? knob, Point c, (double X, double Y) v) { if (knob is null) return; SetLeft(knob, c.X - KnobR + v.X * (StickR - KnobR)); SetTop(knob, c.Y - KnobR + v.Y * (StickR - KnobR)); }
}
