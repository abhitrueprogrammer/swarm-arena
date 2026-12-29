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
    public partial class ArenaGridCanvas : FrameworkElement
    {
        private readonly ToolTip _hoverTip = new() { Placement = PlacementMode.Relative };
        private (int Col, int Row) _hoverTile = (-1, -1);   // last tile the mouse was over; (-1, -1) = none
        private const double BarHeight = 5;    // includes a 1px dark border around the fill
        private readonly record struct BoardLayout(double Left, double Top, double Tile, int Columns, int Rows);
        private BoardLayout _layout = new BoardLayout(0, 0, 0, 0, 0);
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


        public static readonly DependencyProperty LocalPlayerIdProperty =
    DependencyProperty.Register(
        nameof(LocalPlayerId),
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

        public int LocalPlayerId
        {
            get => (int)GetValue(LocalPlayerIdProperty);
            set => SetValue(LocalPlayerIdProperty, value);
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
            double inset = Math.Min(TileInset, tile / 5); //inset for all items, but not more than 1/5 of tile size
            // draw powerups
            foreach (var powerup in snapshot.PowerUps.Where(p => p.ArmingTicksRemaining <= 0))
            {
                DrawPowerUp(dc, TileRect(powerup.X, powerup.Y), powerup);
            }
            //draw entities
            int? selectedEntityId = SelectedEntityId;
            foreach (var entity in snapshot.Entities)
            {
                var rect = TileRect(entity.X, entity.Y, inset);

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
                if (entity.PlayerId == LocalPlayerId && rect.Width > 2 * _ownerPen.Thickness)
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

            foreach (var powerup in snapshot.PowerUps.Where(p => p.ArmingTicksRemaining > 0))
            {
                if (powerup.Type == PowerUpType.ShockwaveCore)
                {
                    DrawShockwaveDangerZone(dc, powerup);
                    DrawPowerUp(dc, TileRect(powerup.X, powerup.Y), powerup);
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
        private Rect TileRect(int col, int row, double inset = 0) => new(
            _layout.Left + col * _layout.Tile + inset,
            _layout.Top + row * _layout.Tile + inset,
            _layout.Tile - 2 * inset,
            _layout.Tile - 2 * inset);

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

            double fraction = Math.Clamp((double)health / GameRules.MaxHealth, 0, 1);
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


    }


}
