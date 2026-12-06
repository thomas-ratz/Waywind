namespace Gratis.Rendering;

/// <summary>Which mouse button takes the map up one level (zone -> region -> world), WoW-style.</summary>
public enum MapUpButton {
    Off, RightClick, MiddleClick, BackButton,
}

public partial class MapDrawingConfig {
    public bool GratisContextMenu = true;

    // Middle click by default so right click keeps the context menu; with RightClick the menus move to Ctrl+right-click.
    // (Renamed from MapUpButton so configs saved with the old right-click default pick up the new one.)
    public MapUpButton MapUp = MapUpButton.MiddleClick;

    // On a region or world map, clicking a zone's land (or a region) opens its map.
    public bool ClickZoneToOpen = true;
}
