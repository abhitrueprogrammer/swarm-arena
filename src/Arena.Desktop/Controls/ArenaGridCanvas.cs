using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Arena.Contracts;

namespace Arena.Desktop.Controls
{
    public class ArenaGridCanvas : FrameworkElement
    {
        private const int Cells = 32;

        // <summary>
        // Dependency property for the grid snapshot to be rendered. Provide grid snapshot
        // </summary>
        public static readonly DependencyProperty SnapshotProperty =
    DependencyProperty.Register(
        nameof(Snapshot),
        typeof(GridSnapshot),
        typeof(ArenaGridCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public GridSnapshot? Snapshot
        {
            get => (GridSnapshot?)GetValue(SnapshotProperty);
            set => SetValue(SnapshotProperty, value);
        }
        private static readonly Brush _entityBrush = MakeBrush(Color.FromRgb(0x38, 0xBD, 0xF8)); // #38BDF8 bright sky blue        
        private protected readonly SolidColorBrush _backgroundBrush = MakeBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)); // #1E1E1E dark charcoal gray
        private protected readonly Pen _gridPen = MakePen(Color.FromRgb(0x66, 0x66, 0x66), 1.0); // #666666 medium gray, 1 thick
        public ArenaGridCanvas()
        {
            SizeChanged += (_, _) => InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            double tile = Math.Min(w, h) / Cells;
            double board = tile * Cells;
            double left = (w - board) / 2;
            double top = (h - board) / 2;
            // draw background 
            dc.DrawRectangle(_backgroundBrush, null, new Rect(left, top, board, board));
            // draw grid lines
            for (int i = 0; i <= Cells; i++)
            {
                double x = left + i * tile;
                double y = top + i * tile;
                dc.DrawLine(_gridPen, new Point(x, top), new Point(x, top + board));
                dc.DrawLine(_gridPen, new Point(left, y), new Point(left + board, y));
            }
            //draw entities

            var snapshot = Snapshot;
            if (snapshot is null) return;
            foreach (var entity in snapshot.Entities)
            {
                var rect = new Rect(left + entity.X * tile, top + entity.Y * tile, tile, tile);
                dc.DrawRectangle(_entityBrush, null, rect);
            }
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
    }

}
