using System.Linq;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Dalamud.Utility;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Gratis.Classes;
using Gratis.Extensions;

namespace Gratis.MapRenderer;

public partial class MapRenderer {
    private unsafe void DrawStaticMapMarkers() {
        DrawTripleTriadMarkers();
        var agent = AgentMap.Instance();
        var count = agent->MapMarkerCount;
        for (var index = 0; index < count; index++) {
            ref var marker = ref agent->MapMarkers[index];

            // Zone land pieces are part of the map picture, drawn by DrawRegionLand, not markers.
            if (marker.MapMarker.IconId is 0 || DrawHelpers.IsRegionIcon(marker.MapMarker.IconId))
                continue;

            marker.Draw(DrawPosition, Scale);
        }
    }

    /// <summary>
    /// A region map's texture is only sea and background; the game draws each zone's land on top as its highlight
    /// icon, centred on the zone's link marker at the icon's native size in map pixels. Drawn here at map scale with
    /// the map texture, so the land zooms with the map and stays put while panning. The zone under the cursor is
    /// brightened, as in the game.
    /// </summary>
    private unsafe void DrawRegionLand() {
        if (!frame.ViewportReady)
            return;
        var agent = AgentMap.Instance();
        var origin = ImGui.GetWindowPos() + DrawPosition;
        uint hovered = 0;
        if (ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)
            && ZoneClick.At((ImGui.GetMousePos() - origin) / Scale) is { } zone)
            hovered = zone.MapId;
        for (var index = 0; index < agent->MapMarkerCount; index++) {
            ref var marker = ref agent->MapMarkers[index];
            var icon = marker.MapMarker.IconId;
            if (!DrawHelpers.IsRegionIcon(icon) || ZoneClick.Size(icon) is not { } size)
                continue;
            var texture = Rendering.MapDrawContext.Current.GetIcon(icon);
            if (texture.Handle == default)
                continue;
            var centre = (new Vector2(marker.MapMarker.X, marker.MapMarker.Y) / 16f + DrawHelpers.GetMapCenterOffsetVector())
                * Scale;
            var shade = hovered != 0 && marker.DataKey == hovered ? 1f : .86f;
            Rendering.MapTextureDrawing.DrawLayer(texture, origin + centre - size * Scale / 2, size * Scale,
                new Vector4(shade, shade, shade, 1));
        }
    }

    private unsafe void DrawStaticTextMarkers() {
        var gratis = Rendering.MapDrawContext.Current.Config.IsGratis;
        var agent = AgentMap.Instance();
        var count = agent->MapMarkerCount;
        for (var pass = gratis ? 0 : 1; pass < 2; pass++) {
            for (var index = 0; index < count; index++) {
                ref var marker = ref agent->MapMarkers[index];

                if (marker.MapMarker.IconId is not 0)
                    continue;
                if (marker.MapMarker.Index is 0)
                    continue;
                if (marker.MapMarker.SubtextOrientation is 0)
                    continue;
                if (gratis && (marker.MapMarker.SubtextStyle is 1) != (pass == 0))
                    continue;

                marker.Draw(DrawPosition, Scale);
            }
        }
    }

    // Link markers (door, map and instance links) with the ids the game stores, to see what ties a door to its interior.
    public unsafe string LinkDiagnostics() {
        var agent = AgentMap.Instance();
        var rows = new global::System.Collections.Generic.List<string>();
        for (var index = 0; index < agent->MapMarkerCount && rows.Count < 12; index++) {
            ref var marker = ref agent->MapMarkers[index];
            if (marker.MapMarker.IconId is 0 || marker.DataType is not (1 or 2))
                continue;
            rows.Add($"#{index} type={marker.DataType} key={marker.DataKey} icon={marker.MapMarker.IconId} "
                + $"\"{marker.MapMarker.Subtext.AsDalamudSeString().TextValue}\" at {marker.MapMarker.X / 16f:0},{marker.MapMarker.Y / 16f:0}");
        }
        return $"links map={agent->SelectedMapId} markers={agent->MapMarkerCount} " + string.Join(" | ", rows);
    }
}
