using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Arena.Contracts;

namespace Arena.Desktop.Controls
{
    public class ArenaGridCanvas : FrameworkElement
    {
        private readonly ToolTip _hoverTip = new() { Placement = PlacementMode.Relative };
        private (int Col, int Row) _hoverTile = (-1, -1);   // last tile the mouse was over; (-1, -1) = none
        private const int MaxHealth = 100;     // the snapshot has no max health, so this is an assumption
        private const double BarHeight = 5;    // includes a 1px dark border around the fill
        private readonly record struct BoardLayout(double Left, double Top, double Tile, int Columns, int Rows);
        private BoardLayout _layout = new BoardLayout(0, 0, 0, 0, 0);
        private static readonly Brush _barBackBrush = MakeBrush(Color.FromRgb(0x0F, 0x17, 0x2A));    // #0F172A dark navy
        private static readonly Brush _healthHighBrush = MakeBrush(Color.FromRgb(0x22, 0xC5, 0x5E)); // #22C55E green
        private static readonly Brush _healthMidBrush = MakeBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));  // #F59E0B amber
        private static readonly Brush _healthLowBrush = MakeBrush(Color.FromRgb(0xEF, 0x44, 0x44));  // #EF4444 red

        private static readonly Pen _ownerPen = MakePen(Color.FromRgb(0xF8, 0xFA, 0xFC), 2.0);  // #F8FAFC off-white, 2 thick
        private static readonly Pen _selectionPen = MakePen(Color.FromRgb(0xFF, 0xFF, 0x00), 3.0); // #FFFF00 bright yellow, 3 thick
        private const double TileInset = 1.5;
        // <summary>
        // Dependency property for the grid snapshot to be rendered. Provide grid snapshot
        // </summary>
        public static readonly DependencyProperty SnapshotProperty =
    DependencyProperty.Register(
        nameof(Snapshot),
        typeof(GridSnapshot),
        typeof(ArenaGridCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));


        public static readonly DependencyProperty LocalPlayerIDProperty =
    DependencyProperty.Register(
        nameof(LocalPlayerID),
        typeof(int),
        typeof(ArenaGridCanvas),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty SelectedEntityIdProperty =
    DependencyProperty.Register(
        nameof(SelectedEntityId),
        typeof(int?),
        typeof(ArenaGridCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions
.BindsTwoWayByDefault));

        public int LocalPlayerID
        {
            get => (int)GetValue(LocalPlayerIDProperty);
            set => SetValue(LocalPlayerIDProperty, value);
        }
        public GridSnapshot? Snapshot
        {
            get => (GridSnapshot?)GetValue(SnapshotProperty);
            set => SetValue(SnapshotProperty, value);
        }


        public int? SelectedEntityId
        {
            get => (int?)GetValue(SelectedEntityIdProperty);
            set => SetValue(SelectedEntityIdProperty, value);
        }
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
        private protected readonly SolidColorBrush _backgroundBrush = MakeBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)); // #1E1E1E dark charcoal gray
        private protected readonly Pen _gridPen = MakePen(Color.FromRgb(0x66, 0x66, 0x66), 1.0); // #666666 medium gray, 1 thick
        public ArenaGridCanvas()
        {
            SizeChanged += (_, _) => InvalidateVisual();
            _hoverTip.PlacementTarget = this;

        }
        protected override void OnRender(DrawingContext dc)
        {
            var snapshot = Snapshot;
            if (snapshot is null || snapshot.Width <= 0 || snapshot.Height <= 0)
            {
                _layout = default;
                return;
            }
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0)
            {
                _layout = default;
                return;
            }
            int cols = snapshot.Width;
            int rows = snapshot.Height;
            double tile = Math.Min(w / cols, h / rows); // tile size is the smaller of the two dimensions for 1 tile (tiles always square)
            double boardW = cols * tile;
            double boardH = rows * tile;
            double left = (w - boardW) / 2;
            double top = (h - boardH) / 2;

            _layout = new BoardLayout(left, top, tile, cols, rows);
            // draw background 
            dc.DrawRectangle(_backgroundBrush, null, new Rect(left, top, boardW, boardH));
            // draw grid lines
            for (int i = 0; i <= cols; i++)
            {
                double x = left + i * tile;
                dc.DrawLine(_gridPen, new Point(x, top), new Point(x, top + boardH));
            }
            for (int i = 0; i <= rows; i++)
            {
                double y = top + i * tile;
                dc.DrawLine(_gridPen, new Point(left, y), new Point(left + boardW, y));
            }
            //draw entities
            double inset = Math.Min(TileInset, tile / 5); //inset for all entities, but not more than 1/5 of tile size
            int? selectedEntityId = SelectedEntityId;
            foreach (var entity in snapshot.Entities)
            {
                var rect = new Rect(
                    left + entity.X * tile + inset,
                    top + entity.Y * tile + inset,
                    tile - 2 * inset,
                    tile - 2 * inset);

                if (entity.IsAlive)
                {
                    dc.DrawRectangle(BrushForPlayer(entity.PlayerId), null, rect);
                    DrawHealthBar(dc, rect, entity.Health);

                }
                else
                {
                    dc.PushOpacity(0.5);
                    dc.DrawRectangle(BrushForPlayer(entity.PlayerId), null, rect);
                    dc.Pop();
                }
                if (entity.PlayerId == LocalPlayerID && rect.Width > 2 * _ownerPen.Thickness)
                {
                    double half = _ownerPen.Thickness / 2;
                    dc.DrawRectangle(null, _ownerPen,
                        new Rect(rect.X + half, rect.Y + half, rect.Width - 2 * half, rect.Height - 2 * half));
                }
                if (entity.Id == selectedEntityId && rect.Width > _selectionPen.Thickness && rect.Height > _selectionPen.Thickness)
                {
                    double half = _selectionPen.Thickness / 2;
                    dc.DrawRectangle(null, _selectionPen,
                        new Rect(rect.X + half, rect.Y + half, rect.Width - 2 * half, rect.Height - 2 * half));
                }
            }

        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point p = e.GetPosition(this);

            TryGetTile(p, out int col, out int row);          // (-1, -1) when off the board
            if ((col, row) == _hoverTile) return;             // same tile as last time: do nothing
            _hoverTile = (col, row);

            var entity = col >= 0 ? Snapshot?.GetEntityAt(col, row) : null;
            if (entity is null) { _hoverTip.IsOpen = false; return; }

            _hoverTip.Content =
                $"#{entity.Id}  Player {entity.PlayerId}\nHP {entity.Health}  ATK {entity.AttackPower}\nK/D {entity.Kills}/{entity.Deaths}";
            _hoverTip.HorizontalOffset = p.X + 14;            // just right of and below the cursor
            _hoverTip.VerticalOffset = p.Y + 14;
            _hoverTip.IsOpen = true;
        }
        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverTile = (-1, -1);
            _hoverTip.IsOpen = false;
        }
        private bool TryGetTile(Point p, out int col, out int row)
        {
            col = row = -1;
            if (_layout.Tile <= 0) return false;

            double x = p.X - _layout.Left, y = p.Y - _layout.Top;
            if (x < 0 || y < 0) return false;                       // left of or above the board

            col = (int)(x / _layout.Tile);
            row = (int)(y / _layout.Tile);
            return col < _layout.Columns && row < _layout.Rows;     // false if past the right or bottom edge
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (!TryGetTile(e.GetPosition(this), out int col, out int row)) return;

            SelectedEntityId = Snapshot?.GetEntityAt(col, row)?.Id;
        }
        private static void DrawHealthBar(DrawingContext dc, Rect tileRect, int health)
        {
            if (tileRect.Height < BarHeight * 3) return;   // tile too small, skip the bar

            double fraction = Math.Clamp((double)health / MaxHealth, 0, 1);
            double y = tileRect.Bottom - BarHeight;

            // dark strip first, so the bar is readable on any tile color
            dc.DrawRectangle(_barBackBrush, null, new Rect(tileRect.X, y, tileRect.Width, BarHeight));
            if (fraction <= 0) return;

            Brush fill = health > 60 ? _healthHighBrush
                       : health >= 25 ? _healthMidBrush
                       : _healthLowBrush;

            // fill sits 1px inside the strip, leaving a dark border all around
            dc.DrawRectangle(fill, null, new Rect(
                tileRect.X + 1, y + 1, (tileRect.Width - 2) * fraction, BarHeight - 2));
        }
        private static SolidColorBrush MakeBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Pen MakePen(Color color, double thickness)
        {
            var pen = new Pen(MakeBrush(color), thickness);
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
