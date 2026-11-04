using System.Text;
using Arena.Contracts;

class RenderGrid
{
    public static string Render(GridSnapshot grid)
    {
        var sb = new StringBuilder();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                var entity = grid.GetEntityAt(x, y);
                if (entity is null)
                {
                    sb.Append('.');
                }
                else
                {
                    sb.Append("@");
                }
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }
}