using System;
using System.Numerics;

namespace Gratis.Rendering;

public static class ViewportMath {
    public const float NativeMaximum = 4;
    public static float SymbolScale(float scale) => Math.Clamp(float.IsFinite(scale) ? scale : 1, .6f, 1.5f);
    public readonly record struct ZoomLimits(float Minimum, float Maximum, float Fit, bool Small);
    public static Vector2 FitPadding(Vector2 frame, float dpi = 1) =>
        Vector2.Min(new Vector2(24, 48) * Math.Clamp(float.IsFinite(dpi) ? dpi : 1, .5f, 4),
            frame * new Vector2(.05f, .08f));
    private const float MaxFitGrowth = 1.25f;

    public static float WidenedFit(MapDrawingConfig config, Vector2 frame, Vector2 bounds, float fit, float dpi) {
        if (config.MapCircle || !(fit > 0))
            return fit;
        var available = Vector2.Max(Vector2.One, frame - FitPadding(frame, dpi) * 2);
        var filling = MathF.Max(available.X / MathF.Max(1, bounds.X), available.Y / MathF.Max(1, bounds.Y));
        return fit * MathF.Min(MaxFitGrowth, MathF.Sqrt(MathF.Max(1, filling / fit)));
    }

    public static ZoomLimits Limits(MapDrawingConfig config, Vector2 frame, Vector2 texture,
        MapContentBounds? content = null, float dpi = 1) {
        texture = Vector2.Max(Vector2.One, texture);
        var small = config.IsGratis
            && (config.ViewportSmallMap || MathF.Max(texture.X, texture.Y) <= 1024
                || content?.IsSmall(texture) == true);
        frame = Vector2.Max(Vector2.One, HalfFrame(frame, small && config.MapCircle) * 2);
        var cover = MinimumScale(frame, texture, false);
        var contain = MathF.Max(.001f,
            MathF.Min(MathF.Max(1, frame.X - 32) / texture.X, MathF.Max(1, frame.Y - 32) / texture.Y));
        var min = config.ClampToMap ? (small ? contain : cover) : .05f;
        var max = config.IsGratis ? NativeMaximum : float.MaxValue;
        if (!small)
            max = MathF.Max(max, min);
        min = MathF.Min(min, max);
        var bounds = small && config.FitSmallRoomsToContent && content.HasValue ? content.Value.Size : texture;
        var available = Vector2.Max(Vector2.One, frame - FitPadding(frame, dpi) * 2);
        var fit = MathF.Min(available.X / MathF.Max(1, bounds.X), available.Y / MathF.Max(1, bounds.Y));
        return new(min, max, Math.Clamp(fit, min, max), small);
    }

    public static (float Scale, Vector2 Offset) Constrain(MapDrawingConfig config, Vector2 frame, Vector2 texture,
        float scale, Vector2 offset) {
        if (!config.ClampToMap && !config.IsGratis)
            return (scale, offset);
        var limits = Limits(config, frame, texture);
        var circle = config.MapCircle && limits.Small;
        scale = Math.Clamp(float.IsFinite(scale) ? scale : limits.Fit, limits.Minimum, limits.Maximum);
        if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y))
            offset = Vector2.Zero;
        return (scale, config.ClampToMap ? ClampOffset(offset, frame, texture, scale, circle) : offset);
    }

    public static Vector2 ClampOffset(Vector2 offset, Vector2 frame, Vector2 texture, float scale, bool circle) {
        var half = ClampHalf(frame, texture, scale, circle);
        return Vector2.Clamp(offset, new Vector2(1024) - texture + half, new Vector2(1024) - half);
    }

    // How far (as a share of half the view) the map's edge may come into the view when the map is bigger than the
    // view, so the map can breathe instead of stopping flush with the frame. A map smaller than the view stays centred.
    public const float EdgeRoom = .3f;

    private static Vector2 ClampHalf(Vector2 frame, Vector2 texture, float scale, bool circle) {
        var view = HalfFrame(frame, circle) / scale;
        return new Vector2(view.X < texture.X / 2 ? view.X * (1 - EdgeRoom) : texture.X / 2,
            view.Y < texture.Y / 2 ? view.Y * (1 - EdgeRoom) : texture.Y / 2);
    }

    public readonly record struct BoundsFit(float Scale, Vector2 Offset, bool ContainsBoth);

    public static BoundsFit FitBounds(Vector2 a, Vector2 b, Vector2 frame, Vector2 texture, bool circle, bool clamp,
        float maximum, Vector4 insets, float? minimumOverride = null) {
        var minimum = minimumOverride ?? (clamp ? MinimumScale(frame, texture, circle) : .05f);
        maximum = MathF.Max(minimum, maximum);
        var half = HalfFrame(frame, circle);
        var safeHalf = Vector2.Max(new Vector2(1),
            half - new Vector2(MathF.Max(insets.X, insets.Z), MathF.Max(insets.Y, insets.W)));
        var midpoint = (a + b) / 2;
        Vector2 Center(float scale) => clamp ? ClampCenter(midpoint, frame, texture, scale, circle) : midpoint;
        float Score(float scale) {
            var center = Center(scale);
            var x = Vector2.Abs(a - center) * scale / safeHalf;
            var y = Vector2.Abs(b - center) * scale / safeHalf;
            return circle ? MathF.Max(x.LengthSquared(), y.LengthSquared())
                : MathF.Max(MathF.Max(x.X, x.Y), MathF.Max(y.X, y.Y));
        }
        if (Score(maximum) <= 1)
            return new BoundsFit(maximum, new Vector2(1024) - Center(maximum), true);
        var low = minimum;
        var high = maximum;
        if (Score(low) > 1) {
            for (var i = 0; i < 32; i++) {
                var left = low + (high - low) / 3;
                var right = high - (high - low) / 3;
                if (Score(left) < Score(right))
                    high = right;
                else
                    low = left;
            }
            low = (low + high) / 2;
            if (Score(low) > 1)
                return new BoundsFit(minimum, new Vector2(1024) - Center(minimum), false);
        }
        high = maximum;
        for (var i = 0; i < 32; i++) {
            var mid = (low + high) / 2;
            if (Score(mid) <= 1)
                low = mid;
            else
                high = mid;
        }
        return new BoundsFit(low, new Vector2(1024) - Center(low), true);
    }

    public static Vector2 DrawPosition(Vector2 frame, Vector2 offset, float scale) => frame / 2 - new Vector2(1024)
        * scale + offset * scale;

    public static float FrameExtent(Vector2 frame) => MathF.Max(1, MathF.Min(frame.X, frame.Y));

    public static Vector2 HalfFrame(Vector2 frame, bool circle) => (circle ? new Vector2(FrameExtent(frame)) : frame)
        / 2;

    public static float MinimumScale(Vector2 frame, Vector2 texture, bool circle) {
        var extent = HalfFrame(frame, circle) * 2;
        return MathF.Max(extent.X / texture.X, extent.Y / texture.Y);
    }

    public static Vector2 ClampCenter(Vector2 center, Vector2 frame, Vector2 texture, float scale, bool circle) {
        var half = ClampHalf(frame, texture, scale, circle);
        return Vector2.Clamp(center, half, texture - half);
    }

    public static Vector2 ZoomOffset(MapDrawingConfig config, Vector2 frame, Vector2 texture, Vector2 offset,
        Vector2 cursorFromCenter, float oldScale, float newScale) {
        var center = ZoomAtCursor(new Vector2(1024) - offset, cursorFromCenter, oldScale, newScale);
        if (config.ClampToMap)
            center = ClampCenter(center, frame, texture, newScale, config.MapCircle && config.IsGratis);
        return new Vector2(1024) - center;
    }

    public static Vector2 ZoomAtCursor(Vector2 center, Vector2 cursorFromCenter, float oldScale, float newScale) =>
        center
        + cursorFromCenter / oldScale - cursorFromCenter / newScale;
}

public sealed class ViewportZoom {
    public void Reset() => lastExtent = 0;
    private double zoomPerPixel;
    private double minimumZoomPerPixel;
    private double maximumZoomPerPixel;
    private float lastExtent;
    private float lastScale;
    private bool scaling;

    public float Resolve(Vector2 frame, float requestedScale, bool scaleWithFrame, float minimumScale = .05f) {
        var extent = ViewportMath.FrameExtent(frame);
        requestedScale = float.IsFinite(requestedScale) ? requestedScale : 1;
        if (lastExtent == 0 || scaling != scaleWithFrame) {
            var initial = requestedScale > 0 ? requestedScale : .05f;
            zoomPerPixel = initial / (double)extent;
            minimumZoomPerPixel = MathF.Min(.05f, initial) / (double)extent;
            maximumZoomPerPixel = MathF.Max(20, requestedScale) / (double)extent;
        }
        else if (requestedScale != lastScale) {
            zoomPerPixel = Math.Clamp(requestedScale / (double)lastExtent, minimumZoomPerPixel, maximumZoomPerPixel);
        }

        var scale = scaleWithFrame ? (float)(zoomPerPixel * extent) : requestedScale;
        lastScale = MathF.Max(minimumScale, scaleWithFrame ? scale : Math.Clamp(scale, .05f, 20));
        lastExtent = extent;
        scaling = scaleWithFrame;
        return lastScale;
    }
}
