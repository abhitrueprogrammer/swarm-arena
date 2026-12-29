using System.Windows.Media;

namespace Arena.Desktop.Controls
{
    public partial class ArenaGridCanvas
    {
        // Health & UI brushes
        private static readonly Brush _barBackBrush = MakeBrush(Color.FromRgb(0x0F, 0x17, 0x2A));    // #0F172A dark navy
        private static readonly Brush _healthHighBrush = MakeBrush(Color.FromRgb(0x22, 0xC5, 0x5E)); // #22C55E green
        private static readonly Brush _healthMidBrush = MakeBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));  // #F59E0B amber
        private static readonly Brush _healthLowBrush = MakeBrush(Color.FromRgb(0xEF, 0x44, 0x44));  // #EF4444 red

        // Power-up brushes
        private static readonly Brush _repairKitBrush = _healthHighBrush;                                   // #22C55E green
        private static readonly Brush _whirlwindBrush = MakeBrush(Color.FromRgb(0xF9, 0x73, 0x16));         // #F97316 amber
        private static readonly Brush _piercingLanceBrush = MakeBrush(Color.FromRgb(0xA8, 0x55, 0xF7));     // #A855F7 violet
        private static readonly Brush _reflectShieldBrush = MakeBrush(Color.FromRgb(0x06, 0xB6, 0xD4));     // #06B6D4 cyan
        private static readonly Brush _shockwaveBrush = _healthLowBrush;                                    // #EF4444 red
        private static readonly Brush _shockwaveDangerFillBrush = MakeBrush(Color.FromArgb(0x1A, 0xEF, 0x44, 0x44)); // ~10% alpha red
        private static readonly Brush _shockwaveArmedDangerFillBrush = MakeBrush(Color.FromArgb(0x0D, 0xEF, 0x44, 0x44)); // ~5% alpha red

        // Power-up & UI pens
        private static readonly Pen _whirlwindPen = MakePen(_whirlwindBrush, 2.0);
        private static readonly Pen _piercingLancePen = MakePen(_piercingLanceBrush, 2.0);
        private static readonly Pen _reflectShieldPen = MakePen(_reflectShieldBrush, 2.0);
        private static readonly Pen _shockwavePen = MakePen(_shockwaveBrush, 1.5);
        private static readonly Pen _shockwaveDangerPen = MakePen(Color.FromArgb(0x88, 0xEF, 0x44, 0x44), 1.5, DashStyles.Dash);
        private static readonly Pen _shockwaveArmedDangerPen = MakePen(Color.FromArgb(0x44, 0xEF, 0x44, 0x44), 1.5, DashStyles.Dash);
        private static readonly Pen _ownerPen = MakePen(Color.FromRgb(0xF8, 0xFA, 0xFC), 2.0);     // #F8FAFC off-white, 2 thick
        private static readonly Pen _selectionPen = MakePen(Color.FromRgb(0xFF, 0xFF, 0x00), 3.0); // #FFFF00 bright yellow, 3 thick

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

        private static Brush BrushForPlayer(int playerId)
        {
            int n = _playerBrushes.Length;
            return _playerBrushes[((playerId % n) + n) % n];
        }
    }
}
