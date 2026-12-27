using UnityEngine;

namespace Fenghuo.Game.Core
{
    // A centred frame has identical left and bottom/top margins in camera
    // and IMGUI coordinates. Never change the native window to fit the feed.
    public readonly struct BroadcastViewport
    {
        public const int Width = 612, Height = 816;
        public const float Aspect = (float)Width / Height;
        public readonly float Scale;
        public readonly Rect Pixels, Normalized;

        public BroadcastViewport(int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                this = default;
                return;
            }
            Scale = Mathf.Min((float)width / Width, (float)height / Height);
            float w = Mathf.Min(width, Width * Scale), h = Mathf.Min(height, Height * Scale);
            Pixels = new Rect((width - w) * .5f, (height - h) * .5f, w, h);
            Normalized = new Rect(Pixels.x / width, Pixels.y / height, w / width, h / height);
        }
    }
}
