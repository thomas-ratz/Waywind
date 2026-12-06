using System.Numerics;
using Gratis.Classes;
using Gratis.Data;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public interface IMapWindowHost {
    SystemConfig Config { get; }
    MapRendererFrame Renderer { get; }
    Vector2? PlayerPosition { get; }
    double Now { get; }
    bool SettingsOpen { get; }
    bool ShouldFade { get; }
    bool PlayerMoving => false;
    bool MapFocused => false;
    SubZoneLocation? SubZone => null;
    MapLocation? Location => null;
    string Title { get; }
    ImGuiWindowFlags Flags { get; set; }
    PaletteOverlay? Palette => null;
    void UpdateWindow();
    MoveWorkArea MoveWorkArea => MoveWorkAreaAt(ImGui.GetMousePos());
    MoveWorkArea MoveWorkAreaAt(Vector2 point) => MoveHandleScreen.At(point);
    Vector2 MinimumWindowSize => new Vector2(400, 250) * MapDrawContext.Current.GlobalScale;
    void SaveWindowPosition() {
    }
    void DrawToolbar();
    void DrawCoordinates(bool mapHovered, Vector2 offset);
    void DrawContextMenu(Vector2 offset);

    // WoW-style navigation: up one map level, and the zone (or region) under a texture point on a region/world map.
    void OpenParentMap() {
    }

    (uint MapId, string Name)? ZoneAt(Vector2 texture) => null;
    void OpenMap(uint mapId) {
    }
}

public sealed partial class MapWindowFrame {
    public Vector2 MapDrawOffset { get; private set; }
    public HoverFlags HoveredFlags { get; private set; }
    private bool isDragStarted;
    private Vector2 lastWindowSize;
    private Vector2? zonePress;
    public bool Dragging => isDragStarted;
    public MoveHandleInput MoveHandle { get; } = new();
    public void ResetWindowInput() {
        isDragStarted = false;
        MoveHandle.Cancel();
    }

    public SubZoneBanner ZoneBanner { get; } = new();
    public void PreDraw(IMapWindowHost host) {
        MapDrawContext.Current.WindowPresets.PrepareWindow(host, MoveHandle.Dragging || MoveHandle.Resizing || isDragStarted);
        MoveHandle.PrepareWindow(host);
        PrepareCorner(host, host.Config.WindowPosition, host.Config.WindowSize);
        PrepareGhost(host);
    }

    // The quest log, the FATE panel and the Shared FATE panel share the top-right corner, so both are laid out from the same window rectangle.
    private static void PrepareCorner(IMapWindowHost host, Vector2 position, Vector2 size) {
        MapDrawContext.Current.QuestLog.Prepare(host, position, size);
        MapDrawContext.Current.Fates.Prepare(host, position, size);
        MapDrawContext.Current.SharedFates.Prepare(host, position, size);
        MapDrawContext.Current.Unlocks.Prepare(host, position, size);
    }

    private static bool IsBoundedBy(Vector2 cursor, Vector2 min, Vector2 max) => cursor.X >= min.X && cursor.Y >= min.Y
        && cursor.X <= max.X && cursor.Y <= max.Y;

    public void Draw(IMapWindowHost host) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.Window);
        MapDrawContext.Current.Trace?.BeginFrame(ImGui.GetFrameCount());
        PrepareCorner(host, ImGui.GetWindowPos(), ImGui.GetWindowSize());
        host.UpdateWindow();
        if (host.Config.IsGratis)
            UiMotion.Begin();
        UiMotion.IncludeGhost(Ghost.AnimationActive, Ghost.AnimationKeys);
        ZoneBanner.Update(host.Config, host.SubZone, host.Now);
        MapDrawContext.Current.Measure.BeginFrame();
        MapDrawContext.Current.ContextMenu.Measure ??= MapDrawContext.Current.Measure;
        MapDrawContext.Current.Assistance?.Prepare(host.Config, host.PlayerMoving);
        host.Palette?.Prepare(host.Config, ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows));
        var paletteInput = host.Palette?.CapturesInput == true;
        MapDrawContext.Current.QuickSetup.Prepare(host);
        // The first-install panel takes pointer input exactly like the quest log panel does.
        var questInput = host.Config.IsGratis && (MapDrawContext.Current.QuestLog.InputActive
            || MapDrawContext.Current.Fates.InputActive || MapDrawContext.Current.SharedFates.InputActive
            || MapDrawContext.Current.Unlocks.InputActive)
            || MapDrawContext.Current.QuickSetup.InputActive;
        MapDrawContext.Current.ContextMenu.Prepare(host.Config);
        var assistanceInput = MapDrawContext.Current.Assistance?.InputActive == true
            || MapDrawContext.Current.ContextMenu.CapturesInput;
        var filterInput = host.Config.IsGratis && !MoveHandle.Dragging && FilterBarDrawing.PointerOver;
        var measureGesture = MapDrawContext.Current.Measure.WantsGesture(host.Config);
        if (paletteInput || assistanceInput || measureGesture || questInput)
            MoveHandle.Cancel();
        else if (!filterInput)
            MoveHandle.Update(host, isDragStarted, MapDrawContext.Current.EdgePointers.PointerOver);
        else
            MoveHandle.YieldEdges();
        var moveBlocked = !filterInput && MoveHandle.BlocksMapInput;
        MapDrawContext.Current.WindowMoveInputBlocked = moveBlocked || paletteInput || assistanceInput || questInput;
        if (moveBlocked || paletteInput || assistanceInput || questInput)
            isDragStarted = false;
        if (host.Config.FollowPlayer && host.PlayerPosition is { } player)
            host.Renderer.FollowPlayer(player);
        if (host.Config.LockCenterOnMap && !host.Renderer.Spotlight.OwnsViewport) {
            host.Config.FollowPlayer = false;
            host.Renderer.DrawOffset = Vector2.Zero;
        }

        HoveredFlags = HoverFlags.Nothing;

        if (IsBoundedBy(ImGui.GetMousePos(), ImGui.GetCursorScreenPos(),
            ImGui.GetCursorScreenPos() + DrawBinding.ContentRegionMax())) {
            HoveredFlags |= HoverFlags.Window;
        }

        if (!host.Config.IsGratis && host.Config.BlurBackground) {
            var blurMin = ImGui.GetCursorScreenPos();
            MapWindowDrawing.DrawWindowBackgroundBlur(ImGui.GetWindowDrawList(), blurMin,
                blurMin + ImGui.GetContentRegionAvail(), MapShape.Rounding(ImGui.GetContentRegionAvail()), true,
                host.Config.BlurStrength);
        }

        MapDrawOffset = ImGui.GetCursorScreenPos();
        var ghostEnabled = host.Config.IsGratis && host.Config.GhostMode;
        // Hover restoration belongs solely to GhostMode; the retired Full opacity switch is ignored.
        var opacity = ghostEnabled ? Ghost.Opacity : host.ShouldFade ? host.Config.FadePercent : 1;
        using var fade = FrameScopes.PushStyle(ImGuiStyleVar.Alpha, opacity, host.Config.IsGratis || host.ShouldFade);
        using (var renderChild = FrameScopes.Child("render_child", ImGui.GetContentRegionAvail(),
            ImGuiWindowFlags.NoScrollWithMouse
            | ImGuiWindowFlags.NoScrollbar
            |
            (Ghost.ClickThrough ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None))) {
            if (!renderChild.Visible)
                return;
            MapShape.Update(ImGui.GetWindowSize());
            PrepareCorner(host, ImGui.GetWindowPos(), ImGui.GetWindowSize());

            var mouseOverFrame = !paletteInput && !questInput && ChromeVisibility.IsMapFrameHovered();
            var activity = ChromeActivity.None;
            if (moveBlocked)
                activity |= ChromeActivity.WindowMove;
            else if (mouseOverFrame)
                activity |= ChromeActivity.Hover;
            if (isDragStarted)
                activity |= ChromeActivity.Drag;
            if (host.SettingsOpen)
                activity |= ChromeActivity.Settings;
            if (!paletteInput && !moveBlocked && ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows)
                && ImGui.IsAnyItemActive())
                activity |= ChromeActivity.FocusedActiveItem;
            MapDrawContext.Current.Chrome.Update(host.Config, host.Now, activity, parentAlpha: ImGui.GetStyle().Alpha);
            if (host.Config.IsGratis) {
                var (min, max) = MapShape.Bounds(ImGui.GetWindowPos(), ImGui.GetWindowSize());
                MapWindowDrawing.DrawWindowBackgroundBlur(ImGui.GetWindowDrawList(), min, max, MapShape.Current,
                    host.Config.BlurBackground, host.Config.BlurStrength);
            }
            var mapFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows);
            var mapInteracting = !paletteInput && !questInput && !MapDrawContext.Current.EdgePointers.PointerOver
                && MapDrawContext.Current.Assistance?.InputActive != true
                && (isDragStarted || (mouseOverFrame
                    && (ImGui.IsAnyMouseDown() || ImGui.IsAnyItemActive() || ImGui.GetIO().MouseWheel != 0)));
            host.Renderer.UpdateFollowInteraction(!moveBlocked && mapInteracting, !moveBlocked && mouseOverFrame,
                mapFocused, host.PlayerPosition);
            if (host.Config.IsGratis)
                MapDrawContext.Current.Visibility.BeginFrame(MapDrawContext.Current);
            using (var moveInput = new MoveHandleInput.InputScope(moveBlocked)) {
                using (var measureInput = new MoveHandleInput.InputScope(measureGesture || paletteInput || questInput))
                    DrawMapElements(host);

                ImGui.SetCursorPos(Vector2.Zero);
                ImGui.Dummy(Vector2.Zero);
                if (host.Config.IsGratis)
                    DrawFrameEffects();
                MapDrawContext.Current.Trace?.Chrome("toolbar-call");
                MapToolbarDrawing.LocationTitle = host.Title;
                if (host.Config.IsGratis)
                    BottomCardsDrawing.Prepare(host.Title, host.SubZone, host.Location);
                DrawToolbar(host);
                using (var paletteBlock = new MoveHandleInput.InputScope(paletteInput)) {
                    MapDrawContext.Current.Trace?.Chrome("coordinates-call");
                    DrawCoordinateBar(host);
                    if (!host.Config.IsGratis)
                        DrawFrameEffects();
                    MapDrawContext.Current.Trace?.Chrome("title-call");
                    MapWindowDrawing.DrawTitleOnMap(host.Title);
                    SubZoneBannerDrawing.Draw(ZoneBanner);
                    if (host.Config.IsGratis)
                        FilterBarDrawing.Draw();
                    if (host.Config.IsGratis)
                        FeedbackButtonDrawing.Draw();
                    if (host.Config.IsGratis)
                        UpdateNotice.Draw();
                    MapDrawContext.Current.Assistance?.Draw(host);
                    MoveHandle.Draw(host.Config);
                    MapDrawContext.Current.Measure.Draw(host, MoveHandle.Geometry);
                    MapDrawContext.Current.EdgePointers.Draw(host);
                }
            }
            MapDrawContext.Current.QuestLog.Draw(host);
            MapDrawContext.Current.Fates.Draw(host);
            MapDrawContext.Current.SharedFates.Draw(host);
            MapDrawContext.Current.Unlocks.Draw(host);
            if (!MapDrawContext.Current.Measure.InputActive && !questInput)
                MapDrawContext.Current.ContextMenu.Draw(host, MapDrawOffset);
            host.Palette?.Draw(host.Config);
            MapDrawContext.Current.QuickSetup.Draw(host);
            DrawGhostHint(host);
            HoverCardDrawing.DrawTail();
            UiMotion.DrawTooltipTail();
        }

        if (ImGui.IsItemHovered()) {
            HoveredFlags |= HoverFlags.WindowInnerFrame;
        }

        ProcessInputs(host, questInput);
    }

    private void DrawMapElements(IMapWindowHost host) {
        host.Renderer.DrawBaseTexture();
        MapDrawContext.Current.FlagArrival.Update(host);
        if (ImGui.IsItemHovered()) {
            HoveredFlags |= HoverFlags.MapTexture;
        }

        LensDrawing.DrawMapHint();
        host.Renderer.DrawDynamicElements();
        MapDrawContext.Current.Assistance?.PinLayer?.DrawMarkers(host);
    }

    private void DrawToolbar(IMapWindowHost host) {
        if (!ShouldShowToolbar(host))
            return;

        using (FrameScopes.Group()) {
            host.DrawToolbar();
        }

        if (ImGui.IsItemHovered()) {
            HoveredFlags |= HoverFlags.Toolbar;
        }
    }

    private void DrawCoordinateBar(IMapWindowHost host) {
        if (!host.Config.ShowCoordinateBar)
            return;

        using (FrameScopes.Group()) {
            host.DrawCoordinates(host.Config.IsGratis ? ChromeVisibility.IsMapFrameHovered()
                : HoveredFlags.HasFlag(HoverFlags.MapTexture),
                MapDrawOffset);
        }

        if (ImGui.IsItemHovered()) {
            HoveredFlags |= HoverFlags.CoordinateBar;
        }
    }

    private void DrawFrameEffects() => MapWindowDrawing.DrawFrameEffects();

    private bool ShouldShowToolbar(IMapWindowHost host) {
        if (host.Config.IsGratis && host.Palette?.IsOpen == true)
            return true;
        if (host.Config.IsGratis && (host.Config.AutoHideChrome || host.Config.PinChrome))
            return MapDrawContext.Current.Chrome.ControlsAlpha(host.Config) * ImGui.GetStyle().Alpha >= .05f;
        if (isDragStarted)
            return false;
        if (host.Config.ShowToolbarOnHover && HoveredFlags.Any())
            return true;
        if (host.Config.AlwaysShowToolbar)
            return true;

        return false;
    }

    private void ProcessInputs(IMapWindowHost host, bool panelInput) {
        // Keep capture even if a panel button closed it during this frame's draw.
        if (panelInput || MapDrawContext.Current.QuickSetup.InputActive
            || host.Config.IsGratis && (MapDrawContext.Current.QuestLog.InputActive
                || MapDrawContext.Current.Fates.InputActive || MapDrawContext.Current.SharedFates.InputActive
                || MapDrawContext.Current.Unlocks.InputActive)) {
            isDragStarted = false;
            host.Flags |= ImGuiWindowFlags.NoMove;
            return;
        }
        if (host.Config.IsGratis && MapDrawContext.Current.Measure.InputActive) {
            isDragStarted = false;
            host.Flags |= ImGuiWindowFlags.NoMove;
            return;
        }
        if (host.Config.IsGratis && MapDrawContext.Current.EdgePointers.InputActive) {
            isDragStarted = false;
            host.Flags |= ImGuiWindowFlags.NoMove;
            return;
        }
        if (host.Config.IsGratis
            && (MapDrawContext.Current.Assistance?.InputActive == true
                || MapDrawContext.Current.ContextMenu.CapturesInput || CoordinateCopy.InputActive)) {
            isDragStarted = false;
            return;
        }
        if (host.Config.IsGratis && (FilterBarDrawing.InputActive || LocationMenuDrawing.InputActive)) {
            isDragStarted = false;
            return;
        }
        if (MoveHandle.BlocksMapInput || host.Palette?.CapturesInput == true || host.Palette?.IsOpen == true) {
            isDragStarted = false;
            host.Flags |= ImGuiWindowFlags.NoMove;
            return;
        }
        if (ProcessMapNavigation(host))
            return;
        if (host.Config.IsGratis && host.Config.GratisContextMenu) {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Right)) {
                isDragStarted = false;
                return;
            }
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right) && MapUpInput.ContextAllowed(host.Config)) {
            ImGui.OpenPopup("Gratis_Context_Menu");
        }
        else {
            if (HoveredFlags.Any()) {
                if (!host.Config.LockWindow && host.Config.EnableShiftDragMove && ImGui.GetIO().KeyShift) {
                    host.Flags &= ~ImGuiWindowFlags.NoMove;
                }
                else {
                    ProcessMouseScroll(host);
                    ProcessMapDragStart(host);
                    host.Flags |= ImGuiWindowFlags.NoMove;
                }
            }

            ProcessMapDragDragging(host);
            ProcessMapDragEnd();
        }

        if (!host.Config.IsGratis || !host.Config.GratisContextMenu)
            host.DrawContextMenu(MapDrawOffset);
    }

    /// <summary>
    /// The up-a-level button, and a click (not a drag) on a zone's land on a region or world map, which opens it.
    /// Returns true when it handled the input this frame.
    /// </summary>
    private bool ProcessMapNavigation(IMapWindowHost host) {
        var overMap = HoveredFlags.HasFlag(HoverFlags.WindowInnerFrame) && !HoveredFlags.HasFlag(HoverFlags.Toolbar)
            && !(host.Config.IsGratis && FilterBarDrawing.PointerOver);
        if (overMap && MapUpInput.UpClicked(host.Config)) {
            isDragStarted = false;
            zonePress = null;
            host.OpenParentMap();
            return true;
        }

        if (!host.Config.ClickZoneToOpen || !overMap && zonePress is null)
            return false;
        var texture = (ImGui.GetMousePos() - MapDrawOffset - host.Renderer.DrawPosition) / host.Renderer.Scale;
        var overMarker = MapDrawContext.Current.MarkerTargets.Targets.Exists(t => t.Marker.IsHovered
            && !Classes.DrawHelpers.IsRegionIcon(t.Marker.IconId));
        var zone = overMarker ? null : host.ZoneAt(texture);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            zonePress = zone is null ? null : ImGui.GetMousePos();
        if (zone is { } hovered && !ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetTooltip($"{hovered.Name}: click to open");
        if (zonePress is { } pressed && ImGui.IsMouseReleased(ImGuiMouseButton.Left)) {
            zonePress = null;
            var moved = Vector2.Distance(pressed, ImGui.GetMousePos()) > ImGui.GetIO().MouseDragThreshold;
            if (!moved && zone is { } target) {
                isDragStarted = false;
                host.OpenMap(target.MapId);
                return true;
            }
        }
        return false;
    }

    private void ProcessMouseScroll(IMapWindowHost host) {
        if (host.Config.ZoomLocked)
            return;
        if (ImGui.GetIO().MouseWheel is 0)
            return;
        if (!HoveredFlags.HasFlag(HoverFlags.WindowInnerFrame))
            return;

        var scale = host.Config.MapScale;
        var wheel = host.Config.ZoomSpeed * ImGui.GetIO().MouseWheel;
        var requestedScale = host.Config.UseLinearZoom ? scale + wheel : scale * (1.0f + wheel);
        host.Renderer.ZoomViewport(requestedScale,
            ImGui.GetMousePos() - MapDrawOffset - host.Renderer.ViewportSize / 2);
    }

    private void ProcessMapDragDragging(IMapWindowHost host) {
        if (ImGui.IsMouseDragging(ImGuiMouseButton.Left) && isDragStarted) {
            host.Renderer.PanViewport(ImGui.GetMouseDragDelta() / host.Config.MapScale);
            ImGui.ResetMouseDragDelta();
        }
    }

    private void ProcessMapDragEnd() {
        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left)) {
            isDragStarted = false;
        }
    }

    private void ProcessMapDragStart(IMapWindowHost host) {
        if (ImGui.GetWindowSize() == lastWindowSize) {
            var pressed = host.Config.IsGratis
                ? ImGui.IsMouseClicked(ImGuiMouseButton.Left) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows
                    | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)
                        && (!HoveredFlags.HasFlag(HoverFlags.Toolbar)
                            || MapToolbarDrawing.SearchExitPointerOver) : ImGui.IsItemClicked(ImGuiMouseButton.Left);
            if (pressed && !isDragStarted) {
                isDragStarted = true;
                host.Renderer.InteractWithViewport(true);
            }
        }
        else {
            lastWindowSize = ImGui.GetWindowSize();
            isDragStarted = false;
        }
    }

}
