using System;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Arena.Contracts;

namespace Arena.Desktop.Controls
{
    public partial class ArenaGridCanvas
    {
        private readonly ToolTip _hoverTip = new() { Placement = PlacementMode.Relative };
        private (int Col, int Row) _hoverTile = (-1, -1);   // last tile the mouse was over; (-1, -1) = none

        private static void OnSnapshotChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not ArenaGridCanvas canvas) return;

            var oldSnapshot = e.OldValue as GridSnapshot;
            var newSnapshot = e.NewValue as GridSnapshot;

            if (oldSnapshot is not null && (
                newSnapshot is null
                || newSnapshot.MatchId != oldSnapshot.MatchId
                || newSnapshot.Tick < oldSnapshot.Tick))
            {
                canvas._hoverTip.IsOpen = false;
                canvas._hoverTile = (-1, -1);
                return;
            }

            canvas.UpdateHoverTooltip();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point p = e.GetPosition(this);

            TryGetTile(p, out int col, out int row);          // (-1, -1) when off the board
            if ((col, row) == _hoverTile) return;             // same tile as last time: do nothing
            _hoverTile = (col, row);

            UpdateHoverTooltip();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverTile = (-1, -1);
            _hoverTip.IsOpen = false;
        }

        private void UpdateHoverTooltip()
        {
            var text = BuildHoverTooltipText(Snapshot, _hoverTile.Col, _hoverTile.Row);
            if (text is null)
            {
                _hoverTip.IsOpen = false;
                return;
            }

            if (!Equals(_hoverTip.Content, text))
            {
                _hoverTip.Content = text;
            }

            var rect = TileRect(_hoverTile.Col, _hoverTile.Row);
            _hoverTip.HorizontalOffset = rect.Right + 6;
            _hoverTip.VerticalOffset = rect.Top;
            _hoverTip.IsOpen = true;
        }

        internal static string? BuildHoverTooltipText(GridSnapshot? snapshot, int col, int row)
        {
            if (snapshot is null || col < 0 || row < 0 || col >= snapshot.Width || row >= snapshot.Height)
            {
                return null;
            }

            var entity = snapshot.GetEntityAt(col, row);
            var powerUp = snapshot.PowerUps.FirstOrDefault(p => p.X == col && p.Y == row);

            if (entity is null)
            {
                return powerUp is null ? null : FormatPowerUpTooltip(powerUp);
            }

            var text = new StringBuilder();
            text.Append($"#{entity.Id}  Player {entity.PlayerId}\nHP {entity.Health}  ATK {entity.AttackPower}\nK/D {entity.Kills}/{entity.Deaths}");

            if (entity.Buff is { } buff)
            {
                text.Append($"\nBuff: {buff.Type} ({FormatSeconds(buff.TicksRemaining)})");
            }

            if (powerUp is { Type: PowerUpType.ShockwaveCore, ArmingTicksRemaining: > 0 })
            {
                text.Append($"\n{FormatPowerUpTooltip(powerUp)}");
            }

            return text.ToString();
        }

        private static string FormatPowerUpTooltip(PowerUpSnapshot powerUp) =>
            powerUp.ArmingTicksRemaining > 0
                ? $"{powerUp.Type}\nArming: {FormatSeconds(powerUp.ArmingTicksRemaining)}"
                : $"{powerUp.Type}\nTTL: {FormatSeconds(powerUp.TicksRemaining)}";

        private static string FormatSeconds(int ticks) =>
            string.Create(CultureInfo.InvariantCulture,
                $"{Math.Max(0, ticks) / GameRules.TicksPerSecond:0.0}s");
    }
}
