using System;
using System.Drawing;

namespace LofiFireplaceTray;

// Coordinates belong to the strip, never to the scroll viewport or screen.
internal sealed class DockGeometry
{
    public Rectangle Favorites,
        Queue,
        Player;
    public int Width => Player.Right;

    public static DockGeometry Plan(
        int playerWidth,
        int favoriteWidth,
        int queueWidth,
        int height,
        int gap
    )
    {
        var result = new DockGeometry();
        int x = 0;
        if (favoriteWidth > 0)
        {
            result.Favorites = new Rectangle(x, 0, favoriteWidth, height);
            x += favoriteWidth + gap;
        }
        if (queueWidth > 0)
        {
            result.Queue = new Rectangle(x, 0, queueWidth, height);
            x += queueWidth + gap;
        }
        result.Player = new Rectangle(x, 0, playerWidth, height);
        return result;
    }

    public static Rectangle Window(Rectangle area, Point anchor, int width, int height)
    {
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        return new Rectangle(
            Math.Max(area.Left, Math.Min(area.Right, anchor.X) - width),
            Math.Max(area.Top, Math.Min(area.Bottom, anchor.Y) - height),
            width,
            height
        );
    }
}
