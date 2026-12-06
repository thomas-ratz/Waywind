using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Data.Files;
using Lumina.Excel.Sheets;

namespace Gratis.Classes;

/// <summary>
/// Which zone's land is under a point of a region map. The game draws each zone as its highlight icon (the
/// region-icon range, 1024 px for most zones) centred on the zone's map-link marker at native size; a point is on
/// the zone where that icon is opaque. Checked against the game files for La Noscea, Thanalan and Yok Tural.
/// World maps link regions with ordinary small icons, which are clickable markers already.
/// </summary>
internal static unsafe class ZoneClick {
    private static readonly Dictionary<uint, (int Width, int Height, byte[] Alpha)?> Icons = [];

    public static (uint MapId, string Name)? At(Vector2 texture) {
        var agent = AgentMap.Instance();
        if (agent == null)
            return null;
        var maps = Service.DataManager.GetExcelSheet<Map>();
        if (maps.GetRowOrDefault(agent->SelectedMapId) is not { MapType.RowId: 3 or 4 or 5 })
            return null;

        for (var index = 0; index < agent->MapMarkerCount; index++) {
            ref var marker = ref agent->MapMarkers[index];
            var icon = marker.MapMarker.IconId;
            if (marker.DataType != 1 || marker.DataKey == 0 || !DrawHelpers.IsRegionIcon(icon)
                || Alpha(icon) is not { } shape)
                continue;
            // Native marker coordinates use 1/16-pixel units around the map centre.
            var centre = new Vector2(marker.MapMarker.X, marker.MapMarker.Y) / 16f + DrawHelpers.GetMapCenterOffsetVector();
            var local = texture - centre + new Vector2(shape.Width, shape.Height) / 2;
            var (x, y) = ((int)local.X, (int)local.Y);
            if (local.X < 0 || local.Y < 0 || x >= shape.Width || y >= shape.Height || shape.Alpha[y * shape.Width + x] <= 64)
                continue;
            var name = maps.GetRowOrDefault(marker.DataKey)?.PlaceName.ValueNullable?.Name.ExtractText();
            return (marker.DataKey, string.IsNullOrEmpty(name) ? "Zone" : name);
        }
        return null;
    }

    /// <summary>The icon's native size in map pixels (the low-resolution file; the hi-res one is twice as big).</summary>
    public static Vector2? Size(uint icon) => Alpha(icon) is { } shape ? new Vector2(shape.Width, shape.Height) : null;

    // ponytail: read on the draw thread the first time a region map shows the icon (a 1024 px icon, a few ms, once per
    // icon); move to a background task if opening a region map hitches.
    private static (int Width, int Height, byte[] Alpha)? Alpha(uint icon) {
        if (Icons.TryGetValue(icon, out var cached))
            return cached;
        var file = Service.DataManager.GetFile<TexFile>($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}.tex");
        if (file is null)
            return Icons[icon] = null;
        var rgba = file.ImageData; // B8G8R8A8
        var alpha = new byte[file.Header.Width * file.Header.Height];
        for (var i = 0; i < alpha.Length; i++)
            alpha[i] = rgba[i * 4 + 3];
        return Icons[icon] = (file.Header.Width, file.Header.Height, alpha);
    }
}
