using System.Windows.Media;
using Arena.Contracts;

namespace Arena.Desktop.Controls
{

    //public static fields are used by others too
    public partial class ArenaGridCanvas
    {
        // Health & UI brushes
        private static readonly Brush _barBackBrush = MakeBrush(Color.FromRgb(0x0F, 0x17, 0x2A));    // #0F172A dark navy
        private static readonly Brush _healthHighBrush = MakeBrush(Color.FromRgb(0x22, 0xC5, 0x5E)); // #22C55E green
        private static readonly Brush _healthMidBrush = MakeBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));  // #F59E0B amber
        private static readonly Brush _healthLowBrush = MakeBrush(Color.FromRgb(0xEF, 0x44, 0x44));  // #EF4444 red

        // Power-up brushes
        private static readonly Brush _repairKitBrush = _healthHighBrush;                                   // #22C55E green
        public static readonly Brush WhirlwindBrush = MakeBrush(Color.FromRgb(0xF9, 0x73, 0x16));         // #F97316 amber
        public static readonly Brush PiercingLanceBrush = MakeBrush(Color.FromRgb(0xA8, 0x55, 0xF7));     // #A855F7 violet
        public static readonly Brush ReflectShieldBrush = MakeBrush(Color.FromRgb(0x06, 0xB6, 0xD4));     // #06B6D4 cyan
        private static readonly Brush _shockwaveBrush = _healthLowBrush;                                    // #EF4444 red
        private static readonly Brush _shockwaveDangerFillBrush = MakeBrush(Color.FromArgb(0x1A, 0xEF, 0x44, 0x44)); // ~10% alpha red
        private static readonly Brush _shockwaveArmedDangerFillBrush = MakeBrush(Color.FromArgb(0x0D, 0xEF, 0x44, 0x44)); // ~5% alpha red

        // Power-up & UI pens
        private static readonly Pen _whirlwindPen = MakePen(WhirlwindBrush, 2.0);
        private static readonly Pen _piercingLancePen = MakePen(PiercingLanceBrush, 2.0);
        private static readonly Pen _reflectShieldPen = MakePen(ReflectShieldBrush, 2.0);
        private static readonly Pen _whirlwindRingPen = MakePen(WhirlwindBrush, 3.0);
        private static readonly Pen _piercingLanceRingPen = MakePen(PiercingLanceBrush, 3.0);
        private static readonly Pen _reflectShieldRingPen = MakePen(ReflectShieldBrush, 3.0);
        private static readonly Pen _shockwavePen = MakePen(_shockwaveBrush, 1.5);
        private static readonly Pen _shockwaveDangerPen = MakePen(Color.FromArgb(0x88, 0xEF, 0x44, 0x44), 1.5, DashStyles.Dash);
        private static readonly Pen _shockwaveArmedDangerPen = MakePen(Color.FromArgb(0x44, 0xEF, 0x44, 0x44), 1.5, DashStyles.Dash);
        private static readonly Pen _ownerPen = MakePen(Color.FromRgb(0xF8, 0xFA, 0xFC), 2.0);     // #F8FAFC off-white, 2 thick
        private static readonly Pen _selectionPen = MakePen(Color.FromRgb(0xFF, 0xFF, 0x00), 3.0); // #FFFF00 bright yellow, 3 thick

        // Transient visual effect brushes & pens (pre-frozen opacity buckets to avoid PushOpacity layers)
        private const int FxOpacityBuckets = 16;
        private static readonly Brush[] _fxHitFillBrushes = MakeOpacityBrushes(Color.FromArgb(0x73, 0xEF, 0x44, 0x44));   // ~45% alpha red
        private static readonly Brush[] _fxSweepFillBrushes = MakeOpacityBrushes(Color.FromArgb(0x33, 0xF9, 0x73, 0x16)); // ~20% alpha amber
        private static readonly Brush[] _fxBlastFillBrushes = MakeOpacityBrushes(Color.FromArgb(0x33, 0xEF, 0x44, 0x44)); // ~20% alpha red
        private static readonly Pen[] _fxStrikePens = MakeOpacityPens(Color.FromRgb(0xEF, 0x44, 0x44), 2.0);              // reused for StrikeLine and DeathBurst
        private static readonly Pen[] _fxJoinPens = MakeOpacityPens(Color.FromRgb(0x22, 0xC5, 0x5E), 2.0);
        private static readonly Pen[] _fxRespawnPens = MakeOpacityPens(Color.FromRgb(0x06, 0xB6, 0xD4), 2.0);
        private static readonly Pen[] _fxWhirlwindRingPens = MakeOpacityPens(Color.FromRgb(0xF9, 0x73, 0x16), 3.0);
        private static readonly Pen[] _fxLanceGlowPens = MakeOpacityPens(Color.FromArgb(0x66, 0xA8, 0x55, 0xF7), 8.0);    // ~40% alpha violet
        private static readonly Pen[] _fxLanceCorePens = MakeOpacityPens(Color.FromRgb(0xE9, 0xD5, 0xFF), 2.5);           // #E9D5FF pale violet
        private static readonly Pen[] _fxBlastPens = MakeOpacityPens(Color.FromRgb(0xEF, 0x44, 0x44), 2.5);
        private static readonly Pen[] _fxReflectPens = MakeOpacityPens(Color.FromRgb(0x06, 0xB6, 0xD4), 2.5);

        // Board background & grid
        private protected readonly SolidColorBrush _backgroundBrush = MakeBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)); // #1E1E1E dark charcoal gray
        private protected readonly Pen _gridPen = MakePen(Color.FromRgb(0x66, 0x66, 0x66), 1.0);                  // #666666 medium gray, 1 thick

        private static readonly Brush[] _playerBrushes =
        {
            MakeBrush(Color.FromRgb(0xF8, 0x71, 0x71)), // #F87171 red
            MakeBrush(Color.FromRgb(0x22, 0xD3, 0xEE)), // #22D3EE cyan
            MakeBrush(Color.FromRgb(0xFA, 0xCC, 0x15)), // #FACC15 yellow
            MakeBrush(Color.FromRgb(0xC0, 0x84, 0xFC)), // #C084FC purple
            MakeBrush(Color.FromRgb(0xA3, 0xE6, 0x35)), // #A3E635 lime
            MakeBrush(Color.FromRgb(0xF4, 0x72, 0xB6)), // #F472B6 pink
            MakeBrush(Color.FromRgb(0x60, 0xA5, 0xFA)), // #60A5FA blue
            MakeBrush(Color.FromRgb(0xFB, 0x92, 0x3C)), // #FB923C orange
            MakeBrush(Color.FromRgb(0x34, 0xD3, 0x99)), // #34D399 emerald
            MakeBrush(Color.FromRgb(0x81, 0x8C, 0xF8)), // #818CF8 indigo
            MakeBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)), // #E2E8F0 light gray
            MakeBrush(Color.FromRgb(0xD6, 0xA7, 0x7A)), // #D6A77A tan
        };

        private static SolidColorBrush MakeBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Pen MakePen(Color color, double thickness, DashStyle? dashStyle = null)
            => MakePen(MakeBrush(color), thickness, dashStyle);

        private static Pen MakePen(Brush brush, double thickness, DashStyle? dashStyle = null)
        {
            var pen = new Pen(brush, thickness);
            if (dashStyle is not null) pen.DashStyle = dashStyle;
            pen.Freeze();
            return pen;
        }

        private static Brush[] MakeOpacityBrushes(Color baseColor)
        {
            var brushes = new Brush[FxOpacityBuckets];
            for (int i = 0; i < FxOpacityBuckets; i++)
            {
                double opacity = (i + 1) / (double)FxOpacityBuckets;
                brushes[i] = MakeBrush(ScaleAlpha(baseColor, opacity));
            }
            return brushes;
        }

        private static Pen[] MakeOpacityPens(Color baseColor, double thickness)
        {
            var pens = new Pen[FxOpacityBuckets];
            for (int i = 0; i < FxOpacityBuckets; i++)
            {
                double opacity = (i + 1) / (double)FxOpacityBuckets;
                pens[i] = MakePen(ScaleAlpha(baseColor, opacity), thickness);
            }
            return pens;
        }

        private static Color ScaleAlpha(Color color, double opacity) =>
            Color.FromArgb((byte)Math.Round(color.A * opacity), color.R, color.G, color.B);

        private static int OpacityBucket(double progress)
        {
            double opacity = Math.Clamp(1.0 - progress, 0.0, 1.0);
            return Math.Clamp((int)Math.Ceiling(opacity * FxOpacityBuckets) - 1, 0, FxOpacityBuckets - 1);
        }

        private static Brush BrushForPlayer(int playerId)
        {
            int n = _playerBrushes.Length;
            return _playerBrushes[((playerId % n) + n) % n];
        }

        private static Pen? RingPenForBuff(PowerUpType type) => type switch
        {
            PowerUpType.WhirlwindBlade => _whirlwindRingPen,
            PowerUpType.PiercingLance => _piercingLanceRingPen,
            PowerUpType.ReflectShield => _reflectShieldRingPen,
            _ => null
        };
    }
}
