#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

/// <summary>
/// WoW-style map navigation buttons. The "up a level" button is configurable; when it is the right button, the
/// right-click menus move to Ctrl+right-click so both stay reachable.
/// </summary>
public static class MapUpInput {
    public static bool UpClicked(MapDrawingConfig config) => config.MapUp switch {
        MapUpButton.RightClick => ImGui.IsMouseClicked(ImGuiMouseButton.Right) && !ImGui.GetIO().KeyCtrl,
        MapUpButton.MiddleClick => ImGui.IsMouseClicked(ImGuiMouseButton.Middle),
        MapUpButton.BackButton => ImGui.IsMouseClicked((ImGuiMouseButton)3), // X1, the "back" side button.
        _ => false,
    };

    /// <summary>Whether a right click may open a context menu (or a marker's right-click action) right now.</summary>
    public static bool ContextAllowed(MapDrawingConfig config) =>
        config.MapUp != MapUpButton.RightClick || ImGui.GetIO().KeyCtrl;
}
