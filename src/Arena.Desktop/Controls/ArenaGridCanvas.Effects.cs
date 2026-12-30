using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Arena.Contracts;
using Arena.Desktop.Models;
namespace Arena.Desktop.Controls;

public partial class ArenaGridCanvas
{
    public const int MaxActiveEffects = 300;

    private readonly List<TransientVisualEffect> _activeEffects = new();
    private readonly DispatcherTimer _fxTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(33)
    };

    private void InitializeEffects()
    {
        _fxTimer.Tick += OnFxTimerTick;
        Unloaded += (_, _) => _fxTimer.Stop();
        Loaded += (_, _) =>
        {
            if (_activeEffects.Count > 0)
                _fxTimer.Start();
        };
    }

    private void OnFxTimerTick(object? sender, EventArgs e)
    {
        PruneExpiredAndCap(_activeEffects, DateTime.UtcNow);
        if (_activeEffects.Count == 0)
            _fxTimer.Stop();

        InvalidateVisual();
    }
    internal static void PruneExpiredAndCap(
    List<TransientVisualEffect> effects,
    DateTime nowUtc,
    int maxCount = MaxActiveEffects)
    {
        effects.RemoveAll(fx => (nowUtc - fx.CreatedUtc).TotalMilliseconds >= fx.DurationMs);

        var overflow = effects.Count - maxCount;
        if (overflow > 0)
            effects.RemoveRange(0, overflow);
    }

    public void AddEffects(IReadOnlyList<Event> events)
    {
        if (events.Count == 0)
            return;

        var nowUtc = DateTime.UtcNow;
        var effects = BuildEffects(events, nowUtc);
        if (effects.Count == 0)
            return;

        if (_activeEffects.Count + effects.Count > MaxActiveEffects)
            PruneExpiredAndCap(_activeEffects, nowUtc, Math.Max(0, MaxActiveEffects - effects.Count));

        _activeEffects.AddRange(effects);
        if (_activeEffects.Count > MaxActiveEffects)
            _activeEffects.RemoveRange(0, _activeEffects.Count - MaxActiveEffects);

        if (!_fxTimer.IsEnabled && IsLoaded)
            _fxTimer.Start();

        InvalidateVisual();
    }

    internal static IReadOnlyList<TransientVisualEffect> BuildEffects(IReadOnlyList<Event> events, DateTime nowUtc)
    {
        if (events.Count == 0)
            return [];
        var effects = new List<TransientVisualEffect>(events.Count);
        foreach (var e in events)
        {
            switch (e)
            {
                case PiercingLanceFired lance:
                    effects.Add(new TransientVisualEffect(
                        VisualEffectKind.LanceBeam,
                        lance.OriginX,
                        lance.OriginY,
                        nowUtc,
                        350,
                        TargetX: lance.EndX,
                        TargetY: lance.EndY));
                    break;

                case WhirlwindSwung sweep:
                    effects.Add(new TransientVisualEffect(
                        VisualEffectKind.Sweep,
                        sweep.X,
                        sweep.Y,
                        nowUtc,
                        300,
                        Radius: 1));
                    break;

                case ShockwaveDetonated blast:
                    effects.Add(new TransientVisualEffect(
                        VisualEffectKind.Blast,
                        blast.X,
                        blast.Y,
                        nowUtc,
                        450,
                        Radius: blast.Radius));
                    break;

                case EntityHitEvent hit:
                    switch (hit.Source)
                    {
                        case DamageSource.Melee:
                            effects.Add(new TransientVisualEffect(
                                VisualEffectKind.HitFlash,
                                hit.VictimX,
                                hit.VictimY,
                                nowUtc,
                                250));
                            effects.Add(new TransientVisualEffect(
                                VisualEffectKind.StrikeLine,
                                hit.VictimX,
                                hit.VictimY,
                                nowUtc,
                                250,
                                TargetX: hit.AttackerX,
                                TargetY: hit.AttackerY));
                            break;

                        case DamageSource.Reflect:
                            effects.Add(new TransientVisualEffect(
                                VisualEffectKind.ShieldReflect,
                                hit.AttackerX,
                                hit.AttackerY,
                                nowUtc,
                                300,
                                TargetX: hit.VictimX,
                                TargetY: hit.VictimY));
                            break;

                        case DamageSource.Whirlwind:
                        case DamageSource.PiercingLance:
                        case DamageSource.Shockwave:
                            effects.Add(new TransientVisualEffect(
                                VisualEffectKind.HitFlash,
                                hit.VictimX,
                                hit.VictimY,
                                nowUtc,
                                250));
                            break;
                    }
                    break;

                case EntityDeathEvent death:
                    effects.Add(new TransientVisualEffect(
                        VisualEffectKind.DeathBurst,
                        death.VictimX,
                        death.VictimY,
                        nowUtc,
                        1200));
                    break;

                case EntityJoined joined:
                    effects.Add(new TransientVisualEffect(
                        VisualEffectKind.SpawnPulse,
                        joined.X,
                        joined.Y,
                        nowUtc,
                        400));
                    break;

                case EntityRespawned respawned:
                    effects.Add(new TransientVisualEffect(
                        VisualEffectKind.RespawnPulse,
                        respawned.X,
                        respawned.Y,
                        nowUtc,
                        400));
                    break;
            }
        }
        return effects;
    }
    public void ClearEffects()
    {
        _activeEffects.Clear();
        _fxTimer.Stop();
        InvalidateVisual();
    }

    internal static double ComputeProgress(TransientVisualEffect fx, DateTime nowUtc)
    {
        var elapsedMs = (nowUtc - fx.CreatedUtc).TotalMilliseconds;
        return Math.Clamp(elapsedMs / fx.DurationMs, 0.0, 1.0);
    }

    private void DrawEffects(DrawingContext dc, DateTime nowUtc)
    {
        if (_activeEffects.Count == 0)
            return;

        PruneExpiredAndCap(_activeEffects, nowUtc);

        // 1. Area pass
        foreach (var fx in _activeEffects)
        {
            if (fx.Kind is VisualEffectKind.LanceBeam or VisualEffectKind.ShieldReflect or VisualEffectKind.StrikeLine)
                continue;

            var progress = ComputeProgress(fx, nowUtc);
            if (progress >= 1.0)
                continue;

            var bucket = OpacityBucket(progress);
            switch (fx.Kind)
            {
                case VisualEffectKind.SpawnPulse:
                    DrawPulse(dc, fx.X, fx.Y, progress, _fxJoinPens[bucket]);
                    break;
                case VisualEffectKind.RespawnPulse:
                    DrawPulse(dc, fx.X, fx.Y, progress, _fxRespawnPens[bucket]);
                    break;
                case VisualEffectKind.Sweep:
                    DrawSweep(dc, fx.X, fx.Y, progress, bucket);
                    break;
                case VisualEffectKind.Blast:
                    DrawBlast(dc, fx.X, fx.Y, fx.Radius, progress, bucket);
                    break;
                case VisualEffectKind.HitFlash:
                    DrawHitFlash(dc, fx.X, fx.Y, bucket);
                    break;
                case VisualEffectKind.DeathBurst:
                    DrawDeathBurst(dc, fx.X, fx.Y, progress, bucket);
                    break;
            }
        }

        // 2. Line/beam pass
        foreach (var fx in _activeEffects)
        {
            if (fx.Kind is not (VisualEffectKind.LanceBeam or VisualEffectKind.ShieldReflect or VisualEffectKind.StrikeLine))
                continue;

            var progress = ComputeProgress(fx, nowUtc);
            if (progress >= 1.0)
                continue;

            var bucket = OpacityBucket(progress);
            switch (fx.Kind)
            {
                case VisualEffectKind.LanceBeam:
                    DrawLanceBeam(dc, fx.X, fx.Y, fx.TargetX, fx.TargetY, bucket);
                    break;
                case VisualEffectKind.ShieldReflect:
                    DrawShieldReflect(dc, fx.X, fx.Y, fx.TargetX, fx.TargetY, bucket);
                    break;
                case VisualEffectKind.StrikeLine:
                    DrawStrikeLine(dc, fx.X, fx.Y, fx.TargetX, fx.TargetY, bucket);
                    break;
            }
        }
    }
    private Rect AreaRect(int col, int row, int radius)
    {
        double size = (2 * radius + 1) * _layout.Tile;
        var origin = TileRect(col - radius, row - radius);
        return new Rect(origin.X, origin.Y, size, size);
    }

    private void DrawPulse(DrawingContext dc, int col, int row, double progress, Pen pen)
    {
        double r = (0.25 + 0.70 * progress) * _layout.Tile;
        dc.DrawEllipse(null, pen, RectCenter(TileRect(col, row)), r, r);
    }

    private void DrawSweep(DrawingContext dc, int col, int row, double progress, int bucket)
    {
        dc.DrawRectangle(_fxSweepFillBrushes[bucket], null, AreaRect(col, row, radius: 1));
        double r = (0.5 + 1.1 * progress) * _layout.Tile;
        dc.DrawEllipse(null, _fxWhirlwindRingPens[bucket], RectCenter(TileRect(col, row)), r, r);
    }

    private void DrawBlast(DrawingContext dc, int col, int row, int radius, double progress, int bucket)
    {
        var pen = _fxBlastPens[bucket];
        dc.DrawRectangle(_fxBlastFillBrushes[bucket], pen, AreaRect(col, row, radius));
        double r = (0.3 + (radius + 0.3) * progress) * _layout.Tile;
        dc.DrawEllipse(null, pen, RectCenter(TileRect(col, row)), r, r);
    }

    private void DrawHitFlash(DrawingContext dc, int col, int row, int bucket)
    {
        double inset = Math.Min(TileInset, _layout.Tile / 5);
        dc.DrawRectangle(_fxHitFillBrushes[bucket], null, TileRect(col, row, inset));
    }

    private void DrawDeathBurst(DrawingContext dc, int col, int row, double progress, int bucket)
    {
        var rect = TileRect(col, row);
        var pen = _fxStrikePens[bucket];
        double r = (0.2 + 0.9 * progress) * _layout.Tile; // starting r+endingr*progress
        dc.DrawEllipse(null, pen, RectCenter(rect), r, r);
        DrawX(dc, pen, rect);
    }

    private void DrawLanceBeam(DrawingContext dc, int col, int row, int targetCol, int targetRow, int bucket)
    {
        var p1 = RectCenter(TileRect(col, row));
        var p2 = RectCenter(TileRect(targetCol, targetRow));
        dc.DrawLine(_fxLanceGlowPens[bucket], p1, p2);
        dc.DrawLine(_fxLanceCorePens[bucket], p1, p2);
    }

    private void DrawShieldReflect(DrawingContext dc, int col, int row, int targetCol, int targetRow, int bucket)
    {
        var center = RectCenter(TileRect(col, row));
        var pen = _fxReflectPens[bucket];
        double r = _layout.Tile * 0.48;
        dc.DrawEllipse(null, pen, center, r, r);

        if (col != targetCol || row != targetRow)
            dc.DrawLine(pen, center, RectCenter(TileRect(targetCol, targetRow)));
    }

    private void DrawStrikeLine(DrawingContext dc, int col, int row, int targetCol, int targetRow, int bucket)
    {
        dc.DrawLine(_fxStrikePens[bucket], RectCenter(TileRect(targetCol, targetRow)), RectCenter(TileRect(col, row)));
    }


}