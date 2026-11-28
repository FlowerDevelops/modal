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
/// "Signal Tower", the little game Discover shows while there's no internet. A block slides in from the side and you
/// drop it onto the tower (click, Space or Enter); whatever overhangs breaks off, so the tower narrows unless you're
/// neat, and three perfect drops in a row widen it again. Stack high enough and the signal bars fill up.
/// Drawn flat in code, in the theme's colours, and it only asks for frames while something moves.
/// <para>
/// What makes it satisfying follows what's known about reward: every drop answers at once, in sound and light; a
/// streak of perfect drops pays a little more each time and climbs in pitch; now and then, unpredictably, a gold boost
/// block comes along worth double (unexpected rewards are felt most; Schultz, 1997); a near miss says so (Clark et al.,
/// 2009); the next signal bar and the best score show how close they are, since effort rises as a goal nears (the goal
/// gradient; Kivetz et al., 2006), and beating the best is celebrated the moment it happens. Losing is soft and
/// starting again is one click.
/// </para>
/// </summary>
public sealed class SignalTower : Control
{
    public static readonly StyledProperty<int> BestProperty =
        AvaloniaProperty.Register<SignalTower, int>(nameof(Best), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsSoundOnProperty =
        AvaloniaProperty.Register<SignalTower, bool>(nameof(IsSoundOn), true);

    public static readonly DirectProperty<SignalTower, int> ScoreProperty =
        AvaloniaProperty.RegisterDirect<SignalTower, int>(nameof(Score), o => o.Score);

    public static readonly DirectProperty<SignalTower, bool> IsReadyProperty =
        AvaloniaProperty.RegisterDirect<SignalTower, bool>(nameof(IsReady), o => o.IsReady);

    public static readonly DirectProperty<SignalTower, bool> IsPlayingProperty =
        AvaloniaProperty.RegisterDirect<SignalTower, bool>(nameof(IsPlaying), o => o.IsPlaying);

    public static readonly DirectProperty<SignalTower, bool> IsOverProperty =
        AvaloniaProperty.RegisterDirect<SignalTower, bool>(nameof(IsOver), o => o.IsOver);

    public static readonly DirectProperty<SignalTower, bool> IsNewBestProperty =
        AvaloniaProperty.RegisterDirect<SignalTower, bool>(nameof(IsNewBest), o => o.IsNewBest);

    /// <summary>The highest score so far (kept by whoever binds it).</summary>
    public int Best { get => GetValue(BestProperty); set => SetValue(BestProperty, value); }

    /// <summary>Whether the game plays its sounds.</summary>
    public bool IsSoundOn { get => GetValue(IsSoundOnProperty); set => SetValue(IsSoundOnProperty, value); }

    /// <summary>Points this round: one a block, more for perfect drops in a row, double for a boost block.</summary>
    public int Score { get => _score; private set => SetAndRaise(ScoreProperty, ref _score, value); }

    /// <summary>Waiting for the first click.</summary>
    public bool IsReady { get => _isReady; private set => SetAndRaise(IsReadyProperty, ref _isReady, value); }

    public bool IsPlaying { get => _isPlaying; private set => SetAndRaise(IsPlayingProperty, ref _isPlaying, value); }

    /// <summary>The last block missed; the whole tower is shown until the next click.</summary>
    public bool IsOver { get => _isOver; private set => SetAndRaise(IsOverProperty, ref _isOver, value); }

    public bool IsNewBest { get => _isNewBest; private set => SetAndRaise(IsNewBestProperty, ref _isNewBest, value); }

    // ------------------------------------------------------------ rules

    private const double BlockHeight = 26;
    private const double GroundHeight = 48;
    private const double PerfectTolerance = 5;

    /// <summary>Off by no more than this (but not perfect): "So close".</summary>
    private const double CloseTolerance = 12;

    /// <summary>Seconds a broken-off piece takes to fade as it falls.</summary>
    private const double PieceLife = 0.8;

    /// <summary>Heights that each light another signal bar.</summary>
    private static readonly int[] SignalSteps = { 8, 20, 35, 55 };

    /// <summary>
    /// How often a boost block comes, once the tower is a few blocks tall: about one in seven, never two close together.
    /// Rare and unannounced, so each one is a small surprise.
    /// </summary>
    private const double BoostChance = 0.15;

    private sealed record Block(double X, double Width, int Level, bool Boost);

    private sealed class Piece
    {
        public double X, Y, Width, Vx, Vy, Angle, Spin, Age;
        public bool Boost;
    }

    private sealed class Pop
    {
        public string Text = "";
        public double X, Y, Age, Size = 13;
        public bool Accent;
    }

    /// <summary>A speck flying off a perfect drop, a boost or a new best.</summary>
    private sealed class Spark
    {
        public double X, Y, Vx, Vy, Age, Life, Size, Angle, Spin;
        public bool Gold;
    }

    private readonly List<Block> _tower = new();
    private readonly List<Piece> _pieces = new();
    private readonly List<Pop> _pops = new();
    private readonly List<Spark> _sparks = new();
    private readonly Random _random = new();
    private int _score;
    private bool _isReady = true, _isPlaying, _isOver, _isNewBest;
    private double _baseWidth;
    private double _moverCenter, _moverWidth;
    private int _moverDirection = 1;
    private bool _moverBoost;
    private int _sinceBoost;
    private int _combo;
    private int _bars;
    private int _bestAtStart;
    private bool _passedBest;
    private double _cam, _zoom = 1, _zoomTarget = 1;
    private double _flash;
    private bool _flashPerfect;
    private double _shake;
    private double _punch;
    private double _time;
    private double _overAt;
    private bool _keyDown;

    /// <summary>Seconds after a block is placed (or a round starts) in which another tap doesn't count.</summary>
    private const double DoubleTapWindow = 0.15;

    private double _lastDrop = double.MinValue;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastFrame;
    private bool _frameRequested;

    public SignalTower()
    {
        Focusable = true;
        ClipToBounds = true;
        LostFocus += (_, _) => _keyDown = false; // its key-up went elsewhere
    }

    private int TowerHeight => _tower.Count - 1;

    private void Reset()
    {
        var width = Bounds.Width > 0 ? Bounds.Width : 800;
        _baseWidth = Math.Clamp(width * 0.34, 150, 280);
        _tower.Clear();
        _pieces.Clear();
        _pops.Clear();
        _sparks.Clear();
        _tower.Add(new Block(-_baseWidth / 2, _baseWidth, 0, false)); // the foundation: a Modal block on the grass
        _combo = 0;
        _bars = 0;
        _flash = 0;
        _shake = 0;
        _sinceBoost = 0;
        _zoomTarget = 1;
        _bestAtStart = Best;
        _passedBest = false;
        Score = 0;
        IsNewBest = false;
        NextBlock();
    }

    private double Range(double width) => Math.Max(40, Math.Min(_baseWidth * 1.05, Bounds.Width / 2 - width / 2 - 14));

    private double Speed => Math.Min(160 + _tower.Count * 6, 440);

    private void NextBlock()
    {
        _moverWidth = _tower[^1].Width;
        _moverDirection = _tower.Count % 2 == 0 ? 1 : -1;
        _moverCenter = -_moverDirection * Range(_moverWidth); // in from alternate sides
        _moverBoost = TowerHeight >= 4 && _sinceBoost >= 3 && _random.NextDouble() < BoostChance;
        _sinceBoost = _moverBoost ? 0 : _sinceBoost + 1;
    }

    private void Act()
    {
        if (_tower.Count == 0) Reset();
        if (IsReady)
        {
            IsReady = false;
            IsPlaying = true;
            _lastDrop = Now;
            Sound(SignalTowerSounds.Start);
        }
        else if (IsPlaying)
        {
            // A double tap (or a bouncing mouse button) drops one block, not two.
            if (Now - _lastDrop < DoubleTapWindow) return;
            _lastDrop = Now;
            Drop();
        }
        else if (IsOver && Now - _overAt > 0.6) // not the frantic click that missed
        {
            Reset();
            IsOver = false;
            IsPlaying = true;
            _lastDrop = Now;
            Sound(SignalTowerSounds.Start);
        }
        Animate();
    }

    private void Drop()
    {
        var top = _tower[^1];
        var level = _tower.Count;
        var left = _moverCenter - _moverWidth / 2;
        var right = left + _moverWidth;
        var overlapLeft = Math.Max(left, top.X);
        var overlapRight = Math.Min(right, top.X + top.Width);

        if (overlapRight - overlapLeft < 1)
        {
            Break(left, _moverWidth, level, _moverDirection, _moverBoost);
            GameOver();
            return;
        }

        var off = Math.Abs(left - top.X);
        if (off <= PerfectTolerance)
        {
            _combo++;
            var x = top.X;
            var width = top.Width;
            // Neat stacking pays off: from the third perfect drop in a row the tower grows back a little.
            var grows = _combo >= 3 && width < _baseWidth;
            if (grows)
            {
                var grow = Math.Min(10, _baseWidth - width);
                x -= grow / 2;
                width += grow;
            }
            var gained = Place(x, width, perfect: true);
            Say(_combo >= 2 ? $"Perfect ×{_combo}" : "Perfect", accent: false, lift: 22);
            Say($"+{gained}", accent: true, size: 16 + Math.Min(_combo, 5) * 2);
            Sound(() => SignalTowerSounds.Perfect(_combo));
            if (grows) Sound(SignalTowerSounds.Grow);
            Burst(x + width / 2, (level + 1) * BlockHeight, width, 6 + Math.Min(_combo, 6) * 3, gold: false);
            if (_combo >= 3) Shake(0.12);
        }
        else
        {
            _combo = 0;
            if (left < overlapLeft) Break(left, overlapLeft - left, level, -1, _moverBoost);
            if (right > overlapRight) Break(overlapRight, right - overlapRight, level, 1, _moverBoost);
            var cut = _moverWidth - (overlapRight - overlapLeft);
            var gained = Place(overlapLeft, overlapRight - overlapLeft, perfect: false);
            Say($"+{gained}", accent: true, size: 15);
            if (off <= CloseTolerance)
            {
                Say("So close", accent: false, lift: 22);
                Sound(SignalTowerSounds.Close);
            }
            Sound(() =>
            {
                SignalTowerSounds.Place(TowerHeight);
                SignalTowerSounds.Chop(cut);
            });
        }
    }

    /// <summary>Puts the block on the tower and adds its points; says when that lights a bar or beats the best.</summary>
    private int Place(double x, double width, bool perfect)
    {
        var boost = _moverBoost;
        _tower.Add(new Block(x, width, _tower.Count, boost));
        var gained = 1 + (perfect ? Math.Min(_combo, 5) : 0);
        if (boost) gained *= 2;
        Score += gained;
        _punch = 1;
        _flash = 1;
        _flashPerfect = perfect;
        if (boost)
        {
            Say("Boost ×2", accent: true, lift: 44);
            Sound(SignalTowerSounds.Boost);
            Burst(x + width / 2, TowerHeight * BlockHeight + BlockHeight / 2, width, 22, gold: true);
            Shake(0.16);
        }
        var bars = SignalSteps.Count(step => TowerHeight >= step);
        if (bars > _bars)
        {
            _bars = bars;
            Say(bars == SignalSteps.Length ? "Full signal!" : bars == 1 ? "1 bar of signal" : $"{bars} bars of signal", accent: true, lift: 44);
            Sound(() => SignalTowerSounds.SignalBar(bars));
        }
        if (!_passedBest && _bestAtStart > 0 && Score > _bestAtStart)
        {
            _passedBest = true;
            Say("New best!", accent: true, lift: 66, size: 18);
            Sound(SignalTowerSounds.NewBest);
            Burst(x + width / 2, TowerHeight * BlockHeight, Math.Max(width, 160), 36, gold: true);
            Shake(0.2);
        }
        NextBlock();
        return gained;
    }

    private void Break(double x, double width, int level, int side, bool boost) => _pieces.Add(new Piece
    {
        X = x,
        Y = level * BlockHeight,
        Width = width,
        Vx = side * 45,
        Vy = 60,
        Spin = side * (70 + width % 40),
        Boost = boost,
    });

    private void Say(string text, bool accent, double lift = 0, double size = 13)
    {
        var top = _tower[^1];
        _pops.Add(new Pop { Text = text, X = top.X + top.Width / 2, Y = (top.Level + 1) * BlockHeight + lift, Accent = accent, Size = size });
    }

    /// <summary>Specks flying up and out from the top of a block, in the accent (or gold).</summary>
    private void Burst(double centerX, double y, double width, int count, bool gold)
    {
        if (!Motion.IsEnabled) count /= 3; // fewer, and nothing shakes
        for (var i = 0; i < count; i++)
        {
            var side = _random.NextDouble() * 2 - 1;
            _sparks.Add(new Spark
            {
                X = centerX + side * width / 2,
                Y = y + _random.NextDouble() * 6,
                Vx = side * (60 + _random.NextDouble() * 120),
                Vy = 180 + _random.NextDouble() * 260,
                Life = 0.5 + _random.NextDouble() * 0.45,
                Size = 3 + _random.NextDouble() * 3.5,
                Spin = (_random.NextDouble() * 2 - 1) * 540,
                Gold = gold,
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

    private void GameOver()
    {
        IsPlaying = false;
        IsOver = true;
        _overAt = Now;
        _combo = 0;
        if (Score > Best)
        {
            IsNewBest = true;
            Best = Score;
        }
        Sound(SignalTowerSounds.Miss);
        // Step back so the whole tower shows.
        var available = Bounds.Height - GroundHeight - 230; // under the card that says how it went
        _zoomTarget = Math.Clamp(available / (_tower.Count * BlockHeight + 30), 0.12, 1);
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
        if (e.Key is not (Key.Space or Key.Enter)) return;
        e.Handled = true;
        if (_keyDown) return; // a held key repeats; one drop per press
        _keyDown = true;
        Act();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.Space or Key.Enter) _keyDown = false;
    }

    // ------------------------------------------------------------ time

    private double Now => _clock.Elapsed.TotalSeconds;

    private void Animate() => InvalidateVisual();

    private void Step(double dt)
    {
        _time += dt;
        var range = Range(_moverWidth); // the window may have been resized since
        if (IsPlaying) _moverCenter += _moverDirection * Speed * dt;
        if (_moverCenter > range) { _moverCenter = range; _moverDirection = -1; }
        if (_moverCenter < -range) { _moverCenter = -range; _moverDirection = 1; }

        var ease = 1 - Math.Exp(-dt * 6);
        _cam += (CamTarget - _cam) * ease;
        if (Math.Abs(CamTarget - _cam) < 0.3) _cam = CamTarget;
        _zoom += (ZoomTarget - _zoom) * ease;
        if (Math.Abs(_zoom - ZoomTarget) < 0.001) _zoom = ZoomTarget;

        foreach (var p in _pieces)
        {
            p.Vy -= 1500 * dt;
            p.Y += p.Vy * dt;
            p.X += p.Vx * dt;
            p.Angle += p.Spin * dt;
            p.Age += dt;
        }
        _pieces.RemoveAll(p => p.Age > PieceLife);
        foreach (var s in _sparks)
        {
            s.Vy -= 900 * dt;
            s.Vx *= 1 - dt * 1.5;
            s.Y += s.Vy * dt;
            s.X += s.Vx * dt;
            s.Angle += s.Spin * dt;
            s.Age += dt;
        }
        _sparks.RemoveAll(s => s.Age > s.Life);
        foreach (var pop in _pops) pop.Age += dt;
        _pops.RemoveAll(p => p.Age > 1.1);
        _flash = Math.Max(0, _flash - dt * 3.2);
        _shake = Math.Max(0, _shake - dt);
        _punch = Math.Max(0, _punch - dt * 5);
    }

    /// <summary>The camera keeps the sliding block a little above the middle, or settles on the ground when it's over.</summary>
    private double CamTarget => IsOver ? 0 : Math.Max(0, (_tower.Count + 1) * BlockHeight - (Bounds.Height * 0.58 - GroundHeight));

    private double ZoomTarget => IsOver ? _zoomTarget : 1;

    private bool IsMoving => IsPlaying || _pieces.Count > 0 || _pops.Count > 0 || _sparks.Count > 0 || _flash > 0 || _shake > 0
                             || _punch > 0 || _cam != CamTarget || _zoom != ZoomTarget;

    private void RequestNextFrame()
    {
        if (_frameRequested || !IsEffectivelyVisible || !AnimationPause.MayContinue(this)) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        _frameRequested = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameRequested = false;
            if (IsEffectivelyVisible) InvalidateVisual();
        });
    }

    // ------------------------------------------------------------ drawing

    // The theme's colours, from the page: the game is drawn flat on the panel's own background.
    public static readonly StyledProperty<IBrush?> BlockBrushProperty =
        AvaloniaProperty.Register<SignalTower, IBrush?>(nameof(BlockBrush));

    public static readonly StyledProperty<IBrush?> TextBrushProperty =
        AvaloniaProperty.Register<SignalTower, IBrush?>(nameof(TextBrush));

    public static readonly StyledProperty<IBrush?> MutedBrushProperty =
        AvaloniaProperty.Register<SignalTower, IBrush?>(nameof(MutedBrush));

    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<SignalTower, IBrush?>(nameof(LineBrush));

    static SignalTower()
    {
        AffectsRender<SignalTower>(BlockBrushProperty, TextBrushProperty, MutedBrushProperty, LineBrushProperty, BestProperty);
    }

    public IBrush? BlockBrush { get => GetValue(BlockBrushProperty); set => SetValue(BlockBrushProperty, value); }
    public IBrush? TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public IBrush? MutedBrush { get => GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }
    public IBrush? LineBrush { get => GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    private IBrush Blocks => BlockBrush ?? Fallback;
    private static readonly IBrush Fallback = new ImmutableSolidColorBrush(Color.Parse("#5CC8FF"));

    /// <summary>A boost block's gold: warm and bright in either theme.</summary>
    private static readonly IBrush Gold = new ImmutableSolidColorBrush(Color.Parse("#F5B93D"));

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        if (_tower.Count == 0) Reset();

        var now = Now;
        var dt = Math.Clamp(now - _lastFrame, 0, 0.05); // after a pause, carry on rather than jump
        _lastFrame = now;
        Step(dt);

        // The panel's background shows through: hit testing needs something under the whole area, though.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        // A short shake for big moments: the world moves, the score stays put.
        var shake = _shake > 0 ? _shake / 0.2 * 3.5 : 0;
        using (context.PushTransform(Matrix.CreateTranslation(Math.Sin(_time * 95) * shake, Math.Cos(_time * 83) * shake * 0.6)))
        {
            var ground = ScreenY(0);
            if (LineBrush is { } line && ground < h) context.DrawRectangle(line, null, new Rect(-10, ground, w + 20, 1));

            foreach (var block in _tower) DrawBlock(context, BlockRect(block.X, block.Width, block.Level), block.Level == 0, block.Boost);
            DrawFlash(context);
            if (!IsOver) DrawBlock(context, BlockRect(_moverCenter - _moverWidth / 2, _moverWidth, _tower.Count), false, _moverBoost, live: true);
            foreach (var p in _pieces)
            {
                var r = BlockRect(p.X, p.Width, 0, p.Y);
                using (context.PushOpacity(Math.Clamp(1 - p.Age / PieceLife, 0, 1)))
                using (context.PushTransform(Matrix.CreateTranslation(-r.Center.X, -r.Center.Y)
                                             * Matrix.CreateRotation(p.Angle * Math.PI / 180)
                                             * Matrix.CreateTranslation(r.Center.X, r.Center.Y)))
                    DrawBlock(context, r, false, p.Boost);
            }
            DrawSparks(context);
            DrawPops(context);
        }
        DrawHud(context, w);

        if (IsMoving) RequestNextFrame();
    }

    private double ScreenX(double x) => Bounds.Width / 2 + x * _zoom;

    private double ScreenY(double y) => Bounds.Height - GroundHeight - (y - _cam) * _zoom;

    private Rect BlockRect(double x, double width, int level, double? bottom = null)
    {
        var y = bottom ?? level * BlockHeight;
        return new Rect(ScreenX(x), ScreenY(y + BlockHeight), width * _zoom, BlockHeight * _zoom);
    }

    /// <summary>
    /// A flat rounded block, with a sliver of space above it so the layers read; the foundation wears Modal's mark. A boost
    /// block is gold, and while it's still sliding a gleam runs across it so it can't be missed.
    /// </summary>
    private void DrawBlock(DrawingContext context, Rect r, bool foundation, bool boost, bool live = false)
    {
        if (r.Bottom < 0 || r.Top > Bounds.Height || r.Width < 0.5) return;
        var gap = Math.Min(2, r.Height * 0.1);
        var face = new Rect(r.X, r.Y + gap, r.Width, r.Height - gap);
        context.DrawRectangle(boost ? Gold : Blocks, null, face, 4 * _zoom, 4 * _zoom);
        if (foundation && face.Width > face.Height + 6) DrawCube(context, face.Center, face.Height * 0.62);
        if (boost && live)
        {
            var sweep = (_time * 0.9 % 1.4) - 0.2; // across, then a pause
            var x = face.X + sweep * face.Width;
            using (context.PushClip(new RoundedRect(face, 4 * _zoom)))
            using (context.PushOpacity(0.45))
                context.DrawGeometry(Light, null, Slant(x, face.Y, face.Height));
        }
    }

    /// <summary>A slanted band of light (the boost block's gleam).</summary>
    private static Geometry Slant(double x, double top, double height)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(x, top), true);
            g.LineTo(new Point(x + 14, top));
            g.LineTo(new Point(x + 14 - height * 0.6, top + height));
            g.LineTo(new Point(x - height * 0.6, top + height));
            g.EndFigure(true);
        }
        return geometry;
    }

    // Modal's mark, the isometric block, as on the logo's tile.
    private static readonly IBrush CubeTop = new ImmutableSolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush CubeLeft = new ImmutableSolidColorBrush(Color.Parse("#D2EFFF"));
    private static readonly IBrush CubeRight = new ImmutableSolidColorBrush(Color.Parse("#0C3550"));
    private static readonly Geometry CubeTopFace = Face((0, -1), (0.866, -0.5), (0, 0), (-0.866, -0.5));
    private static readonly Geometry CubeLeftFace = Face((-0.866, -0.5), (0, 0), (0, 1), (-0.866, 0.5));
    private static readonly Geometry CubeRightFace = Face((0, 0), (0.866, -0.5), (0.866, 0.5), (0, 1));

    private static Geometry Face(params (double X, double Y)[] points)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(points[0].X, points[0].Y), true);
            foreach (var (x, y) in points.Skip(1)) g.LineTo(new Point(x, y));
            g.EndFigure(true);
        }
        return geometry;
    }

    private static void DrawCube(DrawingContext context, Point center, double size)
    {
        using var _ = context.PushTransform(Matrix.CreateScale(size / 2, size / 2) * Matrix.CreateTranslation(center.X, center.Y));
        context.DrawGeometry(CubeTop, null, CubeTopFace);
        context.DrawGeometry(CubeLeft, null, CubeLeftFace);
        context.DrawGeometry(CubeRight, null, CubeRightFace);
    }

    private static readonly IBrush Light = new ImmutableSolidColorBrush(Colors.White);

    /// <summary>The block just placed lights up for a moment (more for a perfect drop).</summary>
    private void DrawFlash(DrawingContext context)
    {
        if (_flash <= 0 || _tower.Count < 2) return;
        var top = _tower[^1];
        var r = BlockRect(top.X, top.Width, top.Level);
        var gap = Math.Min(2, r.Height * 0.1);
        using (context.PushOpacity(_flash * (_flashPerfect ? 0.6 : 0.3)))
            context.DrawRectangle(Light, null, new Rect(r.X, r.Y + gap, r.Width, r.Height - gap), 4 * _zoom, 4 * _zoom);
    }

    private void DrawSparks(DrawingContext context)
    {
        foreach (var s in _sparks)
        {
            var center = new Point(ScreenX(s.X), ScreenY(s.Y));
            var size = s.Size * _zoom * (1 - s.Age / s.Life * 0.5);
            using (context.PushOpacity(Math.Clamp(1 - s.Age / s.Life, 0, 1)))
            using (context.PushTransform(Matrix.CreateRotation(s.Angle * Math.PI / 180) * Matrix.CreateTranslation(center.X, center.Y)))
                context.DrawRectangle(s.Gold ? Gold : Blocks, null, new Rect(-size / 2, -size / 2, size, size), 1.2, 1.2);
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
            var brush = pop.Accent ? (pop.Text.StartsWith("Boost") ? Gold : Blocks) : MutedBrush;
            var text = Text(pop.Text, pop.Size, brush, pop.Size > 14 ? Bold : SemiBold);
            // Numbers pop in a touch larger, then settle as they float up.
            var grow = 1 + 0.35 * Math.Max(0, 1 - pop.Age / 0.12);
            var at = new Point(ScreenX(pop.X), ScreenY(pop.Y) - 26 - pop.Age * 30);
            using (context.PushOpacity(Math.Clamp(1 - pop.Age / 1.1, 0, 1)))
            using (context.PushTransform(Matrix.CreateScale(grow, grow) * Matrix.CreateTranslation(at.X, at.Y)))
                context.DrawText(text, new Point(-text.Width / 2, -text.Height / 2));
        }
    }

    private void DrawHud(DrawingContext context, double w)
    {
        if (IsPlaying) // over, the page says how it went
        {
            // The score, bumped up a little each time it grows.
            var score = Text(Score.ToString(CultureInfo.CurrentCulture), 36, TextBrush, Bold);
            var scale = 1 + 0.22 * _punch * _punch;
            using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(w / 2, 16 + score.Height / 2)))
                context.DrawText(score, new Point(-score.Width / 2, -score.Height / 2));

            // Under it, the nearest goal: beating the best once it's within reach, otherwise the next signal bar.
            var y = 16 + score.Height + 6;
            var toBest = _bestAtStart - Score + 1;
            if (!_passedBest && _bestAtStart > 0 && toBest <= 5)
            {
                var label = Text(toBest == 1 ? "1 more to beat your best" : $"{toBest} more to beat your best", 12.5, Blocks, SemiBold);
                context.DrawText(label, new Point((w - label.Width) / 2, y));
            }
            else if (_bars < SignalSteps.Length)
            {
                var from = _bars == 0 ? 0 : SignalSteps[_bars - 1];
                var to = SignalSteps[_bars];
                var progress = Math.Clamp((double)(TowerHeight - from) / (to - from), 0, 1);
                var track = new Rect((w - 120) / 2, y + 4, 120, 4);
                if (LineBrush is { } line) context.DrawRectangle(line, null, track, 2, 2);
                if (progress > 0) context.DrawRectangle(Blocks, null, track.WithWidth(Math.Max(4, track.Width * progress)), 2, 2);
            }
        }

        // Signal bars, top right, with the best score beside them.
        var right = w - 20;
        for (var i = 0; i < 4; i++)
        {
            var barHeight = 6 + i * 4;
            var x = right - (4 - i) * 7 + 2;
            context.DrawRectangle(i < _bars ? Blocks : LineBrush, null, new Rect(x, 34 - barHeight, 4, barHeight), 1, 1);
        }
        if (Best > 0)
        {
            var best = Text($"Best {Best}", 12, MutedBrush, SemiBold);
            context.DrawText(best, new Point(right - 30 - best.Width, 34 - best.Height + 2));
        }
    }
}
