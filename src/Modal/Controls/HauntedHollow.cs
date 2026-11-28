using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Modal.UI.Controls;

namespace Modal.Controls;

/// <summary>
/// "Haunted Hollow", the game Discover shows on Halloween while there's no internet, in place of Signal Tower. A little
/// ghost drifts through a graveyard by moonlight: click (or Space, or Enter) and it floats up, let go and it sinks.
/// Slip between the gravestones and the dead trees hanging from above; each one passed is a point. Candy corn in the
/// gaps scores more for every one caught in a row, a rare golden pumpkin is worth five, and the pumpkin lanterns in the
/// corner light up as the score climbs.
/// <para>
/// Built like Signal Tower (same score, best and states, so the page around it is the same): every catch answers at
/// once in sound and light, a streak climbs in pitch, the rare pumpkin is a surprise, a near miss says so, and the next
/// lantern or the best score shows how close it is. Losing is soft, and another round is one click. It only asks for
/// frames while something moves: waiting to start, nothing is drawn again.
/// </para>
/// </summary>
public sealed class HauntedHollow : Control
{
    public static readonly StyledProperty<int> BestProperty =
        AvaloniaProperty.Register<HauntedHollow, int>(nameof(Best), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsSoundOnProperty =
        AvaloniaProperty.Register<HauntedHollow, bool>(nameof(IsSoundOn), true);

    public static readonly DirectProperty<HauntedHollow, int> ScoreProperty =
        AvaloniaProperty.RegisterDirect<HauntedHollow, int>(nameof(Score), o => o.Score);

    public static readonly DirectProperty<HauntedHollow, bool> IsReadyProperty =
        AvaloniaProperty.RegisterDirect<HauntedHollow, bool>(nameof(IsReady), o => o.IsReady);

    public static readonly DirectProperty<HauntedHollow, bool> IsPlayingProperty =
        AvaloniaProperty.RegisterDirect<HauntedHollow, bool>(nameof(IsPlaying), o => o.IsPlaying);

    public static readonly DirectProperty<HauntedHollow, bool> IsOverProperty =
        AvaloniaProperty.RegisterDirect<HauntedHollow, bool>(nameof(IsOver), o => o.IsOver);

    public static readonly DirectProperty<HauntedHollow, bool> IsNewBestProperty =
        AvaloniaProperty.RegisterDirect<HauntedHollow, bool>(nameof(IsNewBest), o => o.IsNewBest);

    public int Best { get => GetValue(BestProperty); set => SetValue(BestProperty, value); }
    public bool IsSoundOn { get => GetValue(IsSoundOnProperty); set => SetValue(IsSoundOnProperty, value); }
    public int Score { get => _score; private set => SetAndRaise(ScoreProperty, ref _score, value); }
    public bool IsReady { get => _isReady; private set => SetAndRaise(IsReadyProperty, ref _isReady, value); }
    public bool IsPlaying { get => _isPlaying; private set => SetAndRaise(IsPlayingProperty, ref _isPlaying, value); }
    public bool IsOver { get => _isOver; private set => SetAndRaise(IsOverProperty, ref _isOver, value); }
    public bool IsNewBest { get => _isNewBest; private set => SetAndRaise(IsNewBestProperty, ref _isNewBest, value); }

    // ------------------------------------------------------------ rules

    private const double GroundHeight = 44;
    private const double GhostRadius = 13;
    private const double Gravity = 1350;
    private const double FloatUp = -400;
    private const double ObstacleWidth = 56;
    private const double CandyRadius = 11;

    /// <summary>Clearing an obstacle by no more than this: "So close".</summary>
    private const double CloseClearance = 7;

    /// <summary>Scores that each light another pumpkin lantern.</summary>
    private static readonly int[] LanternSteps = { 10, 25, 45, 70 };

    /// <summary>How often a gap holds a golden pumpkin instead of candy (never two close together).</summary>
    private const double GoldenChance = 0.12;

    private sealed class Obstacle
    {
        public double X, GapCenter, Gap;
        public bool Passed, HasCandy, Golden, CandyTaken;
        public double Clearance = double.MaxValue;
        public int Seed;
    }

    private sealed class Pop
    {
        public string Text = "";
        public double X, Y, Age, Size = 13;
        public bool Accent;
    }

    private sealed class Spark
    {
        public double X, Y, Vx, Vy, Age, Life, Size;
        public IBrush Brush = Brushes.White;
    }

    private readonly List<Obstacle> _obstacles = new();
    private readonly List<Pop> _pops = new();
    private readonly List<Spark> _sparks = new();
    private readonly Random _random = new();
    private int _score;
    private bool _isReady = true, _isPlaying, _isOver, _isNewBest;
    private double _ghostY = double.NaN, _ghostVy;
    private double _travelled;
    private int _combo, _lanterns, _sinceGolden, _bestAtStart;
    private bool _passedBest;
    private double _punch, _shake, _time, _overAt, _flapAge = 1;
    private bool _keyDown;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastFrame;
    private bool _frameRequested;

    public HauntedHollow()
    {
        Focusable = true;
        ClipToBounds = true;
        LostFocus += (_, _) => _keyDown = false;
    }

    private double Now => _clock.Elapsed.TotalSeconds;
    private double GroundY => Bounds.Height - GroundHeight;
    private double GhostX => Math.Max(90, Bounds.Width * 0.28);
    private double Speed => Math.Min(170 + Score * 3.5, 340);
    private double Spacing => Math.Clamp(Bounds.Width * 0.42, 230, 300);

    private void Reset()
    {
        _obstacles.Clear();
        _pops.Clear();
        _sparks.Clear();
        _ghostY = Bounds.Height > 0 ? GroundY * 0.45 : 200;
        _ghostVy = 0;
        _travelled = 0;
        _combo = 0;
        _lanterns = 0;
        _sinceGolden = 0;
        _shake = 0;
        _bestAtStart = Best;
        _passedBest = false;
        Score = 0;
        IsNewBest = false;
    }

    private void Act()
    {
        if (double.IsNaN(_ghostY)) Reset();
        if (!_frameRequested) _lastFrame = Now; // from still: the first step is a short one, not the time spent waiting
        if (IsReady)
        {
            IsReady = false;
            IsPlaying = true;
            Sound(SignalTowerSounds.Haunt);
            Flap();
        }
        else if (IsPlaying) Flap();
        else if (IsOver && Now - _overAt > 0.6) // not the frantic click that crashed
        {
            Reset();
            IsOver = false;
            IsPlaying = true;
            Sound(SignalTowerSounds.Haunt);
            Flap();
        }
        InvalidateVisual();
    }

    private void Flap()
    {
        _ghostVy = FloatUp;
        _flapAge = 0;
        Sound(SignalTowerSounds.Flap);
    }

    private void Spawn()
    {
        var gap = Math.Max(128, 196 - Score * 1.6);
        var top = 70 + gap / 2;
        var bottom = GroundY - 24 - gap / 2;
        var previous = _obstacles.Count > 0 ? _obstacles[^1].GapCenter : (top + bottom) / 2;
        // Never further from the last gap than a few floats can reach.
        var center = Math.Clamp(previous + (_random.NextDouble() * 2 - 1) * 150, top, Math.Max(top, bottom));
        var golden = Score >= 4 && _sinceGolden >= 4 && _random.NextDouble() < GoldenChance;
        _sinceGolden = golden ? 0 : _sinceGolden + 1;
        _obstacles.Add(new Obstacle
        {
            X = Bounds.Width + 24, GapCenter = center, Gap = gap, Golden = golden,
            HasCandy = golden || _random.NextDouble() < 0.7, Seed = _random.Next(1000),
        });
    }

    private void Step(double dt)
    {
        _time += dt;
        _flapAge += dt;
        if (IsPlaying)
        {
            var move = Speed * dt;
            _travelled += move;
            _ghostVy = Math.Min(_ghostVy + Gravity * dt, 620);
            _ghostY += _ghostVy * dt;
            foreach (var o in _obstacles) o.X -= move;
            _obstacles.RemoveAll(o => o.X < -ObstacleWidth - 40);
            if (_obstacles.Count == 0 ? _travelled > 160 : _obstacles[^1].X < Bounds.Width + 24 - Spacing) Spawn();
            Check();
        }
        else if (IsOver)
        {
            // The ghost sinks away after it's caught.
            _ghostVy = Math.Min(_ghostVy + Gravity * 0.4 * dt, 260);
            _ghostY = Math.Min(_ghostY + _ghostVy * dt, GroundY - GhostRadius);
        }

        foreach (var s in _sparks)
        {
            s.Vy += 700 * dt;
            s.Vx *= 1 - dt * 1.5;
            s.X += s.Vx * dt;
            s.Y += s.Vy * dt;
            s.Age += dt;
        }
        _sparks.RemoveAll(s => s.Age > s.Life);
        foreach (var p in _pops) p.Age += dt;
        _pops.RemoveAll(p => p.Age > 1.1);
        _punch = Math.Max(0, _punch - dt * 5);
        _shake = Math.Max(0, _shake - dt);
    }

    /// <summary>Hits, passes and catches, for where the ghost is now.</summary>
    private void Check()
    {
        var gx = GhostX;
        if (_ghostY - GhostRadius < 0) { _ghostY = GhostRadius; _ghostVy = Math.Max(0, _ghostVy); }
        if (_ghostY + GhostRadius > GroundY) { Caught(); return; }

        foreach (var o in _obstacles)
        {
            var gapTop = o.GapCenter - o.Gap / 2;
            var gapBottom = o.GapCenter + o.Gap / 2;
            var overlapsX = gx + GhostRadius > o.X + 6 && gx - GhostRadius < o.X + ObstacleWidth - 6;
            if (overlapsX)
            {
                var clearance = Math.Min(_ghostY - GhostRadius - gapTop, gapBottom - (_ghostY + GhostRadius));
                if (clearance < 0) { Caught(); return; }
                o.Clearance = Math.Min(o.Clearance, clearance);
            }

            if (o.HasCandy && !o.CandyTaken)
            {
                var cx = o.X + ObstacleWidth / 2;
                var dx = cx - gx;
                var dy = o.GapCenter - _ghostY;
                if (dx * dx + dy * dy < Math.Pow(GhostRadius + CandyRadius, 2)) Catch(o, cx);
            }

            if (!o.Passed && o.X + ObstacleWidth < gx - GhostRadius)
            {
                o.Passed = true;
                if (o.HasCandy && !o.CandyTaken) _combo = 0; // a streak is only for candy caught one after another
                Gain(1, gx, _ghostY);
                if (o.Clearance < CloseClearance)
                {
                    Say("So close", false, gx, _ghostY - 26);
                    Sound(SignalTowerSounds.Close);
                }
            }
        }
    }

    private void Catch(Obstacle o, double x)
    {
        o.CandyTaken = true;
        if (o.Golden)
        {
            Gain(5, x, o.GapCenter);
            Say("Treat ×5", true, x, o.GapCenter - 34, 16);
            Sound(SignalTowerSounds.Boost);
            Burst(x, o.GapCenter, 26, Gold, Pumpkin);
            Shake(0.16);
            return;
        }
        _combo++;
        var points = 1 + Math.Min(_combo, 4);
        Gain(points, x, o.GapCenter);
        Say(_combo >= 2 ? $"Candy ×{_combo}" : "Candy", false, x, o.GapCenter - 30);
        Sound(() => SignalTowerSounds.Perfect(_combo));
        Burst(x, o.GapCenter, 6 + Math.Min(_combo, 5) * 2, CandyYellow, Pumpkin);
    }

    /// <summary>Adds points (and says so), and marks a new lantern or passing the best.</summary>
    private void Gain(int points, double x, double y)
    {
        Score += points;
        _punch = 1;
        Say($"+{points}", true, x, y - 14, 14 + Math.Min(points, 5));
        var lanterns = LanternSteps.Count(step => Score >= step);
        if (lanterns > _lanterns)
        {
            _lanterns = lanterns;
            Say(lanterns == LanternSteps.Length ? "Every lantern lit!" : lanterns == 1 ? "A lantern lit" : $"{lanterns} lanterns lit", true, x, y - 58);
            Sound(() => SignalTowerSounds.SignalBar(lanterns));
        }
        if (!_passedBest && _bestAtStart > 0 && Score > _bestAtStart)
        {
            _passedBest = true;
            Say("New best!", true, x, y - 80, 18);
            Sound(SignalTowerSounds.NewBest);
            Burst(x, y, 34, Gold, Pumpkin);
            Shake(0.2);
        }
    }

    private void Caught()
    {
        IsPlaying = false;
        IsOver = true;
        _overAt = Now;
        _combo = 0;
        _ghostVy = 40;
        if (Score > Best)
        {
            IsNewBest = true;
            Best = Score;
        }
        Sound(SignalTowerSounds.Miss);
        Burst(GhostX, _ghostY, 18, GhostFill, Mist);
        Shake(0.18);
    }

    private void Say(string text, bool accent, double x, double y, double size = 13) =>
        _pops.Add(new Pop { Text = text, X = x, Y = y, Accent = accent, Size = size });

    private void Burst(double x, double y, int count, IBrush first, IBrush second)
    {
        if (!Motion.IsEnabled) count /= 3;
        for (var i = 0; i < count; i++)
        {
            var angle = _random.NextDouble() * Math.PI * 2;
            var speed = 80 + _random.NextDouble() * 200;
            _sparks.Add(new Spark
            {
                X = x, Y = y, Vx = Math.Cos(angle) * speed, Vy = Math.Sin(angle) * speed - 120,
                Life = 0.45 + _random.NextDouble() * 0.4, Size = 2.5 + _random.NextDouble() * 3,
                Brush = i % 2 == 0 ? first : second,
            });
        }
    }

    private void Shake(double seconds)
    {
        if (Motion.IsEnabled) _shake = Math.Max(_shake, seconds);
    }

    private void Sound(Action play)
    {
        if (!IsSoundOn) return;
        try
        {
            play();
        }
        catch
        {
            // sound is extra: the game goes on without it
        }
    }

    // ------------------------------------------------------------ input

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        Act();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Space or Key.Enter or Key.Up)) return;
        e.Handled = true;
        if (_keyDown) return; // a held key repeats; one float per press
        _keyDown = true;
        Act();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.Space or Key.Enter or Key.Up) _keyDown = false;
    }

    private bool IsMoving => IsPlaying || _sparks.Count > 0 || _pops.Count > 0 || _punch > 0 || _shake > 0
                             || IsOver && _ghostY < GroundY - GhostRadius - 0.5;

    /// <summary>
    /// The next frame: the world moves on in the frame's callback, then it's drawn. Never while drawing: a round ending
    /// changes properties the page is bound to, which mustn't happen in a render pass.
    /// </summary>
    private void RequestNextFrame()
    {
        if (_frameRequested || !IsEffectivelyVisible || !AnimationPause.MayContinue(this)) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        _frameRequested = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameRequested = false;
            if (!IsEffectivelyVisible) return;
            Advance();
            InvalidateVisual();
        });
    }

    private void Advance()
    {
        var now = Now;
        var dt = Math.Clamp(now - _lastFrame, 0, 0.05); // after a pause, carry on rather than jump
        _lastFrame = now;
        Step(dt);
    }

    // ------------------------------------------------------------ drawing

    // The theme's colours, from the page (the night itself is the panel's own background).
    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<HauntedHollow, IBrush?>(nameof(AccentBrush));

    public static readonly StyledProperty<IBrush?> TextBrushProperty =
        AvaloniaProperty.Register<HauntedHollow, IBrush?>(nameof(TextBrush));

    public static readonly StyledProperty<IBrush?> MutedBrushProperty =
        AvaloniaProperty.Register<HauntedHollow, IBrush?>(nameof(MutedBrush));

    /// <summary>Silhouettes: the hills, the trees and the ground line.</summary>
    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<HauntedHollow, IBrush?>(nameof(LineBrush));

    static HauntedHollow()
    {
        AffectsRender<HauntedHollow>(AccentBrushProperty, TextBrushProperty, MutedBrushProperty, LineBrushProperty, BestProperty);
    }

    public IBrush? AccentBrush { get => GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public IBrush? TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public IBrush? MutedBrush { get => GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }
    public IBrush? LineBrush { get => GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    private IBrush Accent => AccentBrush ?? Pumpkin;
    private IBrush Silhouette => LineBrush ?? Brushes.Gray;
    private IBrush Stone => MutedBrush ?? Brushes.Gray;

    private static readonly IBrush Pumpkin = new ImmutableSolidColorBrush(Color.Parse("#FF8A2B"));
    private static readonly IBrush Gold = new ImmutableSolidColorBrush(Color.Parse("#F5B93D"));
    private static readonly IBrush CandyYellow = new ImmutableSolidColorBrush(Color.Parse("#FFD23F"));
    private static readonly IBrush CandyWhite = new ImmutableSolidColorBrush(Color.Parse("#FFF8EC"));
    private static readonly IBrush Moon = new ImmutableSolidColorBrush(Color.Parse("#FFE3A8"));
    private static readonly IBrush GhostFill = new ImmutableSolidColorBrush(Color.Parse("#F6F2FB"));
    private static readonly IBrush GhostEyes = new ImmutableSolidColorBrush(Color.Parse("#241B30"));
    private static readonly IBrush Mist = new ImmutableSolidColorBrush(Color.Parse("#B9A9D6"));
    private static readonly IBrush Stem = new ImmutableSolidColorBrush(Color.Parse("#5E7A2E"));
    private static readonly IPen GhostEdge = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#40241B30")), 1.5);

    private static readonly Geometry GhostBody = Geometry.Parse(
        "M-16 2 A16 16 0 0 1 16 2 L16 17 Q12 13 8 17 Q4 21 0 17 Q-4 13 -8 17 Q-12 21 -16 17 Z");

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        if (double.IsNaN(_ghostY)) Reset();

        context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // something to click everywhere
        DrawSky(context, w);

        var shake = _shake > 0 ? _shake / 0.2 * 3.5 : 0;
        using (context.PushTransform(Matrix.CreateTranslation(Math.Sin(_time * 95) * shake, Math.Cos(_time * 83) * shake * 0.6)))
        {
            DrawHills(context, w);
            using (context.PushClip(new Rect(-20, 0, w + 40, GroundY)))
                foreach (var o in _obstacles) DrawObstacle(context, o);
            context.DrawRectangle(Silhouette, null, new Rect(-20, GroundY, w + 40, 1.5));
            foreach (var o in _obstacles)
                if (o.HasCandy && !o.CandyTaken) DrawTreat(context, new Point(o.X + ObstacleWidth / 2, o.GapCenter), o.Golden);
            DrawGhost(context);
            DrawSparks(context);
            DrawPops(context);
        }
        DrawHud(context, w);

        if (IsMoving) RequestNextFrame();
    }

    /// <summary>A moon and a few stars, still (nothing is redrawn just for them).</summary>
    private void DrawSky(DrawingContext context, double w)
    {
        var moon = new Point(w - 110, 92);
        using (context.PushOpacity(0.12)) context.DrawEllipse(Moon, null, moon, 58, 58);
        using (context.PushOpacity(0.85)) context.DrawEllipse(Moon, null, moon, 34, 34);
        var stars = new Random(31);
        using (context.PushOpacity(0.55))
            for (var i = 0; i < 26; i++)
            {
                var p = new Point(stars.NextDouble() * w, 50 + stars.NextDouble() * GroundY * 0.45);
                var r = 0.8 + stars.NextDouble() * 1.1;
                context.DrawEllipse(Stone, null, p, r, r);
            }
    }

    /// <summary>Two rows of hills behind the graveyard, drifting slower than it (the far row slowest).</summary>
    private void DrawHills(DrawingContext context, double w)
    {
        foreach (var (speed, height, opacity, phase) in new[] { (0.15, 70.0, 0.45, 0.0), (0.35, 42.0, 0.8, 2.1) })
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(-20, GroundY), true);
                for (var x = -20.0; x <= w + 20; x += 12)
                {
                    var u = x + _travelled * speed;
                    var y = GroundY - height * (0.55 + 0.3 * Math.Sin(u * 0.009 + phase) + 0.15 * Math.Sin(u * 0.023 + phase * 2));
                    g.LineTo(new Point(x, y));
                }
                g.LineTo(new Point(w + 20, GroundY));
                g.EndFigure(true);
            }
            using (context.PushOpacity(opacity)) context.DrawGeometry(Silhouette, null, geometry);
        }
    }

    /// <summary>A dead tree hanging from above the gap and a gravestone under it.</summary>
    private void DrawObstacle(DrawingContext context, Obstacle o)
    {
        var gapTop = o.GapCenter - o.Gap / 2;
        var gapBottom = o.GapCenter + o.Gap / 2;
        var x = o.X;

        // The tree: a trunk narrowing to a snapped point, with two crooked branches.
        var trunk = new StreamGeometry();
        using (var g = trunk.Open())
        {
            g.BeginFigure(new Point(x + 6, -4), true);
            g.LineTo(new Point(x + ObstacleWidth - 6, -4));
            g.LineTo(new Point(x + ObstacleWidth * 0.66, gapTop - 10));
            g.LineTo(new Point(x + ObstacleWidth * 0.56, gapTop));
            g.LineTo(new Point(x + ObstacleWidth * 0.46, gapTop - 6));
            g.LineTo(new Point(x + ObstacleWidth * 0.36, gapTop));
            g.LineTo(new Point(x + ObstacleWidth * 0.32, gapTop - 12));
            g.EndFigure(true);
        }
        context.DrawGeometry(Silhouette, null, trunk);
        var branch = new Pen(Silhouette, 4, lineCap: PenLineCap.Round);
        var b1 = gapTop * 0.45;
        var b2 = gapTop * 0.7;
        var side = o.Seed % 2 == 0 ? 1 : -1;
        context.DrawLine(branch, new Point(x + ObstacleWidth / 2, b1), new Point(x + ObstacleWidth / 2 + side * 34, b1 + 16));
        context.DrawLine(branch, new Point(x + ObstacleWidth / 2 + side * 26, b1 + 12), new Point(x + ObstacleWidth / 2 + side * 30, b1 + 28));
        context.DrawLine(branch, new Point(x + ObstacleWidth / 2, b2), new Point(x + ObstacleWidth / 2 - side * 28, b2 + 12));
        if (o.Seed % 3 == 0 && gapTop > 60)
        {
            // A spider on its thread, hanging off the lower branch.
            var spider = new Point(x + ObstacleWidth / 2 - side * 26, b2 + 32);
            context.DrawLine(new Pen(Stone, 1), new Point(spider.X, b2 + 10), spider);
            context.DrawEllipse(Silhouette, null, spider, 5, 5);
        }

        // The gravestone: rounded on top (its foot is under the ground), a cross cut into it.
        var stone = new Rect(x, gapBottom, ObstacleWidth, GroundY - gapBottom + ObstacleWidth / 2);
        context.DrawRectangle(Stone, null, stone, ObstacleWidth / 2, ObstacleWidth / 2);
        var cx = x + ObstacleWidth / 2;
        var cy = gapBottom + 22;
        if (GroundY - gapBottom > 48)
        {
            context.DrawRectangle(Silhouette, null, new Rect(cx - 2, cy - 2, 4, 22), 1, 1);
            context.DrawRectangle(Silhouette, null, new Rect(cx - 8, cy + 4, 16, 4), 1, 1);
        }
    }

    /// <summary>Candy corn (yellow, orange, a white tip), or the golden pumpkin.</summary>
    private void DrawTreat(DrawingContext context, Point center, bool golden)
    {
        var bob = Math.Sin(_time * 4 + center.X * 0.05) * 2.5;
        center = new Point(center.X, center.Y + bob);
        if (golden)
        {
            using (context.PushOpacity(0.22)) context.DrawEllipse(Gold, null, center, 22, 22);
            context.DrawRectangle(Stem, null, new Rect(center.X - 1.5, center.Y - 15, 3, 6), 1, 1);
            context.DrawEllipse(Gold, null, new Point(center.X - 5, center.Y), 8, 10);
            context.DrawEllipse(Gold, null, new Point(center.X + 5, center.Y), 8, 10);
            context.DrawEllipse(Gold, null, center, 9, 11);
            return;
        }
        var triangle = new StreamGeometry();
        using (var g = triangle.Open())
        {
            g.BeginFigure(new Point(center.X, center.Y - 12), true);
            g.LineTo(new Point(center.X + 9, center.Y + 9));
            g.LineTo(new Point(center.X - 9, center.Y + 9));
            g.EndFigure(true);
        }
        using (context.PushGeometryClip(triangle))
        {
            context.DrawRectangle(CandyYellow, null, new Rect(center.X - 10, center.Y + 2, 20, 8));
            context.DrawRectangle(Pumpkin, null, new Rect(center.X - 10, center.Y - 5, 20, 7));
            context.DrawRectangle(CandyWhite, null, new Rect(center.X - 10, center.Y - 13, 20, 8));
        }
    }

    /// <summary>The ghost: tilting with how it moves, its tail waving, a little "o" of a mouth just after it floats up.</summary>
    private void DrawGhost(DrawingContext context)
    {
        var y = IsReady ? GroundY * 0.45 : _ghostY;
        var tilt = Math.Clamp(_ghostVy * 0.035, -18, 22) * Math.PI / 180;
        var squash = 1 + 0.12 * Math.Max(0, 1 - _flapAge / 0.15);
        using (context.PushTransform(Matrix.CreateScale(1 / squash, squash) * Matrix.CreateRotation(tilt) * Matrix.CreateTranslation(GhostX, y)))
        {
            using (context.PushOpacity(0.2)) context.DrawEllipse(Accent, null, new Point(0, 4), 26, 26);
            using (context.PushOpacity(IsOver ? 0.6 : 0.95)) context.DrawGeometry(GhostFill, GhostEdge, GhostBody);
            context.DrawEllipse(GhostEyes, null, new Point(-5.5, 0), 2.4, 3.4);
            context.DrawEllipse(GhostEyes, null, new Point(5.5, 0), 2.4, 3.4);
            if (_flapAge < 0.25 || IsOver) context.DrawEllipse(GhostEyes, null, new Point(0, 7), 2.2, 2.6);
        }
    }

    private void DrawSparks(DrawingContext context)
    {
        foreach (var s in _sparks)
        {
            var size = s.Size * (1 - s.Age / s.Life * 0.5);
            using (context.PushOpacity(Math.Clamp(1 - s.Age / s.Life, 0, 1)))
                context.DrawEllipse(s.Brush, null, new Point(s.X, s.Y), size, size);
        }
    }

    private static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
    private static readonly Typeface SemiBold = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

    private static FormattedText Text(string text, double size, IBrush? brush, Typeface typeface) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush);

    private void DrawPops(DrawingContext context)
    {
        foreach (var pop in _pops)
        {
            var brush = pop.Accent ? (pop.Text.StartsWith("Treat") ? Gold : Accent) : MutedBrush;
            var text = Text(pop.Text, pop.Size, brush, pop.Size > 14 ? Bold : SemiBold);
            var grow = 1 + 0.35 * Math.Max(0, 1 - pop.Age / 0.12);
            var at = new Point(pop.X, pop.Y - pop.Age * 30);
            using (context.PushOpacity(Math.Clamp(1 - pop.Age / 1.1, 0, 1)))
            using (context.PushTransform(Matrix.CreateScale(grow, grow) * Matrix.CreateTranslation(at.X, at.Y)))
                context.DrawText(text, new Point(-text.Width / 2, -text.Height / 2));
        }
    }

    private void DrawHud(DrawingContext context, double w)
    {
        if (IsPlaying)
        {
            var score = Text(Score.ToString(CultureInfo.CurrentCulture), 36, TextBrush, Bold);
            var scale = 1 + 0.22 * _punch * _punch;
            using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(w / 2, 16 + score.Height / 2)))
                context.DrawText(score, new Point(-score.Width / 2, -score.Height / 2));

            // The nearest goal: the best once it's within reach, otherwise the next lantern.
            var y = 16 + score.Height + 6;
            var toBest = _bestAtStart - Score + 1;
            if (!_passedBest && _bestAtStart > 0 && toBest <= 5)
            {
                var label = Text(toBest == 1 ? "1 more to beat your best" : $"{toBest} more to beat your best", 12.5, Accent, SemiBold);
                context.DrawText(label, new Point((w - label.Width) / 2, y));
            }
            else if (_lanterns < LanternSteps.Length)
            {
                var from = _lanterns == 0 ? 0 : LanternSteps[_lanterns - 1];
                var to = LanternSteps[_lanterns];
                var progress = Math.Clamp((double)(Score - from) / (to - from), 0, 1);
                var track = new Rect((w - 120) / 2, y + 4, 120, 4);
                context.DrawRectangle(Silhouette, null, track, 2, 2);
                if (progress > 0) context.DrawRectangle(Accent, null, track.WithWidth(Math.Max(4, track.Width * progress)), 2, 2);
            }
        }

        // Pumpkin lanterns, top right, lit one by one, with the best score beside them.
        var right = w - 20;
        for (var i = 0; i < 4; i++)
        {
            var center = new Point(right - (3 - i) * 15 - 6, 26);
            var lit = i < _lanterns;
            context.DrawEllipse(lit ? Pumpkin : Silhouette, null, center, 6, 5.2);
            context.DrawRectangle(lit ? Stem : Silhouette, null, new Rect(center.X - 1, center.Y - 8, 2, 3.5), 0.5, 0.5);
            if (lit) context.DrawEllipse(CandyYellow, null, new Point(center.X, center.Y + 0.5), 1.8, 1.2);
        }
        if (Best > 0)
        {
            var best = Text($"Best {Best}", 12, MutedBrush, SemiBold);
            context.DrawText(best, new Point(right - 66 - best.Width, 32 - best.Height + 2));
        }
    }
}
