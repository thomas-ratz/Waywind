using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Gratis.Controllers;
using Lumina.Excel.Sheets;

namespace Gratis.Rendering;

/// <summary>
/// The Unlocks panel: a toolbar-corner button left of the quest log's, opening a quest-log-style list of everything
/// quests unlock (jobs, duties, features, actions, emotes). Clicking an unlock expands it into the route of quests
/// still to do, starting with the one to pick up now; clicking a quest there opens it in the quest log, right-click
/// shows its giver on the map.
/// </summary>
public sealed class UnlocksPanel {
    private const float PanelWidth = 340;
    private const float MinimumWidth = 240;
    private static readonly string[] TabLabels = ["To unlock", "Unlocked", "All"];
    private static readonly FieldProfile SearchField = new() { Hint = "Search unlocks...", Capacity = 128 };

    private readonly Vector4[] tabBounds = new Vector4[3];
    private readonly string[] tabIds = ["##unlock-tab-0", "##unlock-tab-1", "##unlock-tab-2"];
    private readonly HashSet<string> collapsed = [];
    private readonly Dictionary<string, SectionHeaderCache> headers = [];
    private (string Kind, UnlockCatalog.Entry[] Entries)[] groups = [];
    private (string Query, int Tab) groupsKey = ("", -1);
    private double groupsTime;
    private UnlockCatalog.Entry? expanded;
    private List<uint>? route;
    private string query = "";
    private bool swallowEscape, gesture, suspended, initialized, questWasOpen, fateWasOpen, sharedWasOpen, typing;
    private int motionEpoch, escapeFrame = -1;
    private float minimumX, rightX;
    private QuestLogLayout corner;
    private bool cornerValid;
    private Vector4 toggle, panel;

    public bool IsOpen { get; private set; }
    public bool PointerOver { get; private set; }
    public bool InputActive { get; private set; }
    public float Opacity { get; private set; }
    public int Tab { get; private set; }
    public Vector4 Bounds => suspended ? Vector4.Zero : panel;
    public bool CapturesKeyboard => MapDrawContext.Current.Config.IsGratis && (swallowEscape || typing);
    // How much of the window's right side the open panel takes; the map viewport stops there.
    public float Covered => IsOpen && !suspended && !MapDrawContext.Current.Config.MapCircle && panel.Z > panel.X
        ? MathF.Max(0, rightX - panel.X + GratisTheme.Gap * GratisTheme.ChromeScale) : 0;

    public void Toggle() {
        if (IsOpen)
            Close();
        else
            Open();
    }

    private void Open() {
        var context = MapDrawContext.Current;
        // The corner panels share one slot: the one opened last replaces the others, except a pinned quest log.
        if (context.QuestLog.IsOpen && !context.Config.QuestLogPinned)
            context.QuestLog.Toggle();
        context.Fates.Close();
        context.SharedFates.Close();
        IsOpen = true;
        questWasOpen = context.QuestLog.IsOpen;
        fateWasOpen = sharedWasOpen = false;
    }

    public void Close() => IsOpen = typing = false;

    public void OnOpen() {
        initialized = true;
        swallowEscape = gesture = false;
    }

    public void OnClose() {
        if (IsOpen || Opacity > .001f)
            motionEpoch++;
        IsOpen = swallowEscape = gesture = InputActive = PointerOver = typing = false;
        Opacity = 0;
        cornerValid = false;
        toggle = panel = Vector4.Zero;
        Array.Clear(tabBounds);
    }

    private static bool Over(Vector4 b) => b.Z > b.X && b.W > b.Y
        && ImGui.IsMouseHoveringRect(new(b.X, b.Y), new(b.Z, b.W), false);

    public void Prepare(IMapWindowHost host, Vector2 position, Vector2 size) {
        var context = MapDrawContext.Current;
        if (!initialized)
            OnOpen();
        if (!ChromeLayout.QuestButtonsShown(context)) {
            OnClose();
            return;
        }
        suspended = host.Palette?.IsOpen == true;
        var (min, max) = ChromeLayout.RawSafeBounds(position, size);
        minimumX = min.X;
        rightX = max.X;
        var s = GratisTheme.ChromeScale;
        var top = min.Y;
        if (host.Config.MoveHandle) {
            var (shapeMin, shapeMax) = Gratis.Classes.MapShape.Bounds(position, size);
            var handle = MoveHandleMath.Geometry(shapeMin, shapeMax, host.Config.MapCircle, context.GlobalScale);
            top = MathF.Max(top, MathF.Ceiling(handle.HitMax.Y + GratisTheme.Gap * s));
        }
        corner = QuestLogLayout.Resolve(min, max, top, PanelWidth, s);
        cornerValid = true;
        var button = GratisTheme.ToolbarHeight * s;
        // Second in the row: just left of the quest log's book.
        var x = MathF.Max(min.X, corner.Toggle.X - (button + GratisTheme.Gap * s));
        toggle = new(x, corner.Toggle.Y, x + button, corner.Toggle.W);
        panel = Place(corner, context, host.Config, s, out var room);
        if (!room)
            Close();
        // Another corner panel was opened after this one: it takes the corner.
        var questOpen = context.QuestLog.IsOpen;
        var fateOpen = context.Fates.IsOpen;
        var sharedOpen = context.SharedFates.IsOpen;
        if (IsOpen && (questOpen && !questWasOpen && !host.Config.QuestLogPinned || fateOpen && !fateWasOpen
            || sharedOpen && !sharedWasOpen))
            Close();
        questWasOpen = questOpen;
        fateWasOpen = fateOpen;
        sharedWasOpen = sharedOpen;
        swallowEscape &= ImGui.IsKeyDown(ImGuiKey.Escape);
        var popup = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        if (!suspended && !popup && IsOpen && (host.MapFocused || PointerOver || typing)
            && escapeFrame != ImGui.GetFrameCount() && ImGui.IsKeyPressed(ImGuiKey.Escape, false)) {
            escapeFrame = ImGui.GetFrameCount();
            if (expanded != null)
                expanded = null;
            else
                Close();
            swallowEscape = true;
        }
        PointerOver = !suspended && !popup && (Over(toggle) || IsOpen && Over(panel));
        gesture = ImGui.IsAnyMouseDown() && (gesture || PointerOver);
        InputActive = PointerOver || gesture || typing;
        if (PointerOver || IsOpen && !suspended)
            context.Chrome.Reveal(host.Now);
        if (CapturesKeyboard)
            ImGui.SetNextFrameWantCaptureKeyboard(true);
    }

    // As the Shared FATE panel: in the quest log's slot, or left of a pinned quest log and its open detail.
    private Vector4 Place(in QuestLogLayout layout, MapDrawContext context, MapDrawingConfig config, float scale,
        out bool room) {
        var result = layout.Panel;
        room = true;
        if (!config.QuestLogPinned)
            return result;
        var gap = GratisTheme.Gap * scale;
        var right = result.Z;
        var quest = context.QuestLog.Bounds;
        if (quest.Z > quest.X)
            right = MathF.Min(right, quest.X - gap);
        var detail = context.QuestLog.DetailBounds;
        if (detail.Z > detail.X)
            right = MathF.Min(right, detail.X - gap);
        if (right >= result.Z)
            return result;
        var width = MathF.Min(result.Z - result.X, right - minimumX);
        room = width >= MinimumWidth * scale;
        return result with { X = right - MathF.Max(0, width), Z = right };
    }

    public void Draw(IMapWindowHost host) {
        var context = MapDrawContext.Current;
        Array.Clear(tabBounds);
        if (!ChromeLayout.QuestButtonsShown(context) || !cornerValid || suspended)
            return;
        var s = GratisTheme.ChromeScale;
        var parent = ImGui.GetWindowDrawList();
        var alpha = context.Chrome.ControlsAlpha(host.Config);
        if (alpha * ImGui.GetStyle().Alpha >= .05f)
            DrawToggle(parent, alpha, s);
        Opacity = UiMotion.Visibility(ImGui.GetID("##unlocks-panel-visibility-" + motionEpoch), IsOpen);
        var avoided = corner.AvoidChrome(MapToolbarDrawing.LastBounds, MapWindowDrawing.TitleBounds,
            MapWindowDrawing.CoordinateBounds, s);
        panel = panel with { Y = avoided.Panel.Y, W = avoided.Panel.W };
        var bounds = panel;
        if (Opacity <= .001f || bounds.W - bounds.Y < 40 * s)
            return;
        var origin = new Vector2(bounds.X, bounds.Y);
        var extent = new Vector2(bounds.Z - bounds.X, bounds.W - bounds.Y);
        using var font = context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push();
        var slide = UiMotion.Full ? new Vector2((1 - Opacity) * 18 * s, 0) : Vector2.Zero;
        using (var surface = new UiMotion.VisualScope(parent, origin, Opacity, slide))
            MapWindowDrawing.DrawSurface(parent, origin, origin + extent, GratisTheme.Radius.Popup * s, surfaceOpacity: 1);
        ImGui.SetCursorScreenPos(origin);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 6) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, GratisTheme.Radius.Control * s);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 8) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 4 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, GratisTheme.Radius.Pill(new Vector2(4 * s)));
        ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Primary);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, GratisTheme.Secondary);
        var visible = ImGui.BeginChild("##unlocks-panel", extent, false, ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.AlwaysUseWindowPadding
            | (!IsOpen ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None));
        try {
            if (!visible)
                return;
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), origin, Opacity, slide);
            ImGui.BeginDisabled(!IsOpen);
            try {
                DrawContent(s);
            }
            finally { ImGui.EndDisabled(); }
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(6); ImGui.PopStyleColor(3); }
    }

    private void DrawToggle(ImDrawListPtr parent, float alpha, float s) {
        using var fade = FrameScopes.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * alpha, true);
        var min = new Vector2(toggle.X, toggle.Y);
        var size = new Vector2(toggle.Z - toggle.X, toggle.W - toggle.Y);
        MapWindowDrawing.DrawSurface(parent, min, min + size, GratisTheme.Radius.Card * s);
        ImGui.SetCursorScreenPos(min);
        if (ChromeControls.Button("##unlocks-toggle", size))
            Toggle();
        ChromeControls.Feedback(parent, min, min + size, IsOpen, radius: GratisTheme.Radius.Card * s);
        GratisIcons.Draw(parent, min + size / 2, GratisIcons.Unlock,
            IsOpen ? GratisTheme.WarmAccent : GratisTheme.Secondary, GratisTheme.IconSize * s);
        ChromeControls.Tooltip("Unlocks");
    }

    private void DrawContent(float s) {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        DrawTabs(start, MathF.Max(1, width - 38 * s), s);
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, width - 30 * s), 0));
        if (ChromeControls.IconButton("##unlocks-close", GratisIcons.X, "", new(30 * s))) {
            Close();
            gesture = ImGui.IsAnyMouseDown();
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, 38 * s));
        TextField.Draw("##unlocks-search", ref query, new(SearchField));
        typing = ImGui.IsItemActive();
        ImGui.Dummy(new(0, 2 * s));
        DrawTracked(width, s);
        if (ImGui.GetContentRegionAvail().Y < 56 * s) {
            EmptyState.Draw("Enlarge the map to read unlocks.", EmptyFaces.QuestHelper);
            return;
        }
        var remaining = ImGui.GetContentRegionAvail();
        remaining.X = MathF.Max(1, remaining.X - 4 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        UiMotion.Child("##unlocks-rows", remaining, ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse
            | (!IsOpen ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None));
        try {
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), ImGui.GetWindowPos(), Opacity,
                UiMotion.Full ? new Vector2((1 - Opacity) * 18 * s, 0) : Vector2.Zero);
            UiMotion.Scroll();
            if (UnlockCatalog.Entries is null) {
                EmptyState.Draw(UnlockCatalog.Failed ? "Quest data is unavailable." : "Reading quests...", EmptyFaces.Quest);
                return;
            }
            RefreshGroups();
            if (groups.Length == 0) {
                EmptyState.Draw(query.Trim().Length > 0 ? "No unlocks match your search."
                    : Tab == 0 ? "Nothing left to unlock." : "Nothing unlocked yet.", EmptyFaces.Quest);
                return;
            }
            var top = ImGui.GetCursorScreenPos().Y + ImGui.GetScrollY();
            foreach (var (kind, entries) in groups)
                DrawSection(kind, entries, top, s);
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(2); }
    }

    private void DrawTabs(Vector2 start, float width, float s) {
        using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
        var gap = TabFaces.QuestLog.Gap * s;
        var size = new Vector2(MathF.Max(1, (width - 2 * gap) / 3), TabFaces.QuestLog.Height * s);
        for (var index = 0; index < 3; index++) {
            ImGui.SetCursorScreenPos(start + new Vector2(index * (size.X + gap), 0));
            var tab = new TabStrip(tabIds[index], TabFaces.QuestLog, size, s);
            if (tab.Clicked)
                Tab = index;
            tabBounds[index] = new(tab.Min.X, tab.Min.Y, tab.Min.X + size.X, tab.Min.Y + size.Y);
            tab.Draw(TabLabels[index], Tab == index);
        }
    }

    // Completion only changes when a quest is turned in, so the filtered lists are rebuilt on input or every 2 s.
    private void RefreshGroups() {
        var key = (query.Trim(), Tab);
        if (key == groupsKey && ImGui.GetTime() - groupsTime < 2)
            return;
        groupsKey = key;
        groupsTime = ImGui.GetTime();
        var words = key.Item1;
        groups = UnlockCatalog.Entries!
            .Where(e => words.Length == 0 || e.Unlock.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase)
                || e.FirstQuest.Contains(words, StringComparison.CurrentCultureIgnoreCase))
            .Where(e => Tab == 2 || e.Quests.Any(UnlockCatalog.Done) == (Tab == 1))
            .GroupBy(e => e.Section)
            .OrderBy(g => UnlockCatalog.Order(g.Key)).ThenBy(g => g.Key)
            .Select(g => (g.Key, g.ToArray())).ToArray();
    }

    private static float RowHeight(float s) => 52 * s;
    private static float StepHeight(float s) => 46 * s;
    private static float RouteHeader(float s) => 24 * s;
    private static float StepIndent(float s) => 30 * s;

    private void DrawSection(string kind, UnlockCatalog.Entry[] entries, float top, float s) {
        var start = ImGui.GetCursorScreenPos();
        var width = MathF.Max(1, ImGui.GetContentRegionAvail().X - 6 * s);
        var headerHeight = 32 * s;
        var gap = GratisTheme.Gap * s;
        var isOpen = query.Trim().Length > 0 || !collapsed.Contains(kind);
        var routeHeight = isOpen && expanded != null && entries.Contains(expanded) ? RouteHeight(s) : 0;
        var height = headerHeight + gap + (isOpen ? entries.Length * (RowHeight(s) + gap) + routeHeight : 0);
        var headerY = MathF.Max(start.Y, MathF.Min(top, start.Y + height - headerHeight - gap));
        ImGui.PushID(kind);
        if (!headers.TryGetValue(kind, out var cache))
            headers.Add(kind, cache = new());
        if (SectionHeader.Sticky("##section", kind, cache.Count(entries.Length), new(start.X, headerY), width, s, isOpen)
            && query.Trim().Length == 0 && !collapsed.Add(kind))
            collapsed.Remove(kind);
        var list = ImGui.GetWindowDrawList();
        ImGui.SetCursorScreenPos(start + new Vector2(0, headerHeight));
        ImGui.Dummy(new(0, gap));
        if (isOpen) {
            var clipTop = headerY + headerHeight + gap;
            list.PushClipRect(new(start.X, MathF.Max(top, clipTop)), ImGui.GetWindowPos() + ImGui.GetWindowSize(), true);
            foreach (var entry in entries) {
                DrawRow(entry, width, clipTop, s);
                if (ReferenceEquals(entry, expanded))
                    DrawRoute(width, clipTop, s);
            }
            list.PopClipRect();
        }
        ImGui.PopID();
    }

    // Height of the expanded route's card: a header line, then one row per quest (or one message row), then a gap.
    private float RouteHeight(float s) =>
        RouteHeader(s) + (route is { Count: > 0 } ? route.Count : 1) * (StepHeight(s) + GratisTheme.Gap * s)
        + GratisTheme.Gap * s;

    private void DrawRow(UnlockCatalog.Entry entry, float width, float clipTop, float s) {
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, RowHeight(s));
        if (!ImGui.IsRectVisible(start, start + size)) {
            ImGui.Dummy(size);
            ImGui.Dummy(new(0, GratisTheme.Gap * s));
            return;
        }
        ImGui.PushID(entry.Unlock.Name);
        var clicked = ChromeControls.Button("##unlock", size) && ImGui.GetMousePos().Y >= clipTop;
        var hovered = ImGui.IsItemHovered() && ImGui.GetMousePos().Y >= clipTop;
        var open = ReferenceEquals(entry, expanded);
        if (clicked) {
            expanded = open ? null : entry;
            route = open ? null : UnlockCatalog.ClosestRoute(entry);
            open = !open;
        }
        var context = MapDrawContext.Current;
        var list = ImGui.GetWindowDrawList();
        PaletteRowDrawing.Background(list, start, size, context.Config.AccentColor, open, hovered, s);
        ChromeControls.Feedback(list, start, start + size, open, fill: false);
        DrawIcon(list, entry.Icon, start, s);
        var owned = entry.Quests.Any(UnlockCatalog.Done);
        var muted = Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .22f);
        var text = start + new Vector2(38, 8) * s;
        var textWidth = MathF.Max(1, width - 46 * s);
        float pillWidth;
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
            var label = owned ? "Unlocked" : $"Lv. {entry.Level}";
            pillWidth = TextDrawing.Measure(label).X + 12 * s;
            PaletteRowDrawing.Pill(list, start + new Vector2(width - pillWidth - 8 * s, 8 * s), label,
                owned ? GratisTheme.WarmAccent : muted, s);
        }
        // The section headers' arrow, so it reads as something that opens.
        var face = SectionFaces.QuestSticky;
        var arrow = start + new Vector2(width - 10 * s, size.Y - 13 * s);
        list.AddTriangleFilled(arrow + (open ? face.ArrowA : face.ClosedA) * s, arrow + (open ? face.ArrowB : face.ClosedB) * s,
            arrow + (open ? face.ArrowC : face.ClosedC) * s,
            ImGui.GetColorU32(open || hovered ? GratisTheme.WarmAccent : muted));
        var tracked = context.Config.TrackedUnlock == UnlockCatalog.Key(entry);
        if (tracked) {
            GratisIcons.Draw(list, start + new Vector2(width - pillWidth - 20 * s, 18 * s), GratisIcons.Pin,
                GratisTheme.WarmAccent, 13 * s);
            pillWidth += 18 * s;
        }
        var name = ChromeControls.FitLabel(entry.Unlock.Name, MathF.Max(1, textWidth - pillWidth - 8 * s));
        TextDrawing.Draw(list, text, ImGui.GetColorU32(GratisTheme.Primary), name);
        var from = entry.Quests.Length == 1 ? entry.FirstQuest : $"{entry.FirstQuest} (+{entry.Quests.Length - 1} more)";
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push()) {
            var shown = ChromeControls.FitLabel(from, MathF.Max(1, textWidth - 14 * s));
            TextDrawing.Draw(list, text + new Vector2(0, 20 * s), ImGui.GetColorU32(muted), shown);
            if (hovered && (shown != from || name != entry.Unlock.Name))
                ChromeControls.Tooltip(entry.Unlock.Name + "\n" + from);
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
        ImGui.Dummy(new(0, GratisTheme.Gap * s));
        ImGui.PopID();
    }

    // The route sits in its own tinted card under the unlock: a header line, then numbered quest rows joined by a
    // line, the first one to pick up highlighted.
    private void DrawRoute(float width, float clipTop, float s) {
        var context = MapDrawContext.Current;
        var list = ImGui.GetWindowDrawList();
        var gap = GratisTheme.Gap * s;
        var start = ImGui.GetCursorScreenPos();
        var card = new Vector2(width, RouteHeight(s) - gap);
        var muted = Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .22f);
        list.AddRectFilled(start, start + card, ImGui.GetColorU32(GratisTheme.WarmAccent with { W = .07f }),
            GratisTheme.Radius.Control * s);
        list.AddRectFilled(start, start + new Vector2(3 * s, card.Y), ImGui.GetColorU32(GratisTheme.WarmAccent with { W = .7f }),
            GratisTheme.Radius.Control * s, ImDrawFlags.RoundCornersLeft);
        var steps = route;
        var header = steps is { Count: > 0 } ? steps.Count == 1 ? "1 quest to go" : $"{steps.Count} quests to go"
            : steps == null ? "No route: a quest on the way is locked or missing." : "Already unlocked.";
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
            TextDrawing.Draw(list, start + new Vector2(12 * s, 6 * s), ImGui.GetColorU32(GratisTheme.WarmAccent), header);
            if (steps is { Count: > 0 } && expanded != null) {
                var key = UnlockCatalog.Key(expanded);
                var tracking = context.Config.TrackedUnlock == key;
                var label = tracking ? "Tracking" : "Track";
                var pill = new Vector2(TextDrawing.Measure(label).X + 30 * s, 20 * s);
                var at = start + new Vector2(width - pill.X - 6 * s, 3 * s);
                ImGui.SetCursorScreenPos(at);
                if (ChromeControls.Button("##track", pill) && ImGui.GetMousePos().Y >= clipTop) {
                    context.Config.TrackedUnlock = tracking ? "" : key;
                    context.SaveConfig();
                }
                var hovered = ImGui.IsItemHovered();
                list.AddRectFilled(at, at + pill, ImGui.GetColorU32(GratisTheme.WarmAccent with {
                    W = tracking ? .18f : hovered ? .1f : .04f }), pill.Y / 2);
                list.AddRect(at, at + pill, ImGui.GetColorU32((tracking || hovered ? GratisTheme.WarmAccent : muted) with { W = .6f }),
                    pill.Y / 2, ImDrawFlags.None, s);
                GratisIcons.Draw(list, at + new Vector2(11 * s, pill.Y / 2), GratisIcons.Pin,
                    tracking ? GratisTheme.WarmAccent : GratisTheme.Secondary, 11 * s);
                TextDrawing.Draw(list, at + new Vector2(20 * s, (pill.Y - TextDrawing.Measure(label).Y) / 2),
                    ImGui.GetColorU32(tracking ? GratisTheme.WarmAccent : GratisTheme.Primary), label);
                if (hovered)
                    ChromeControls.Tooltip(tracking ? "Stop tracking" : "Mark the next quest giver on the map");
            }
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, RouteHeader(s)));
        if (steps is not { Count: > 0 }) {
            ImGui.Dummy(new(width, StepHeight(s) + 2 * gap));
            return;
        }
        var indent = StepIndent(s);
        var sheet = Service.DataManager.GetExcelSheet<Quest>();
        for (var index = 0; index < steps.Count; index++) {
            var id = steps[index];
            var at = ImGui.GetCursorScreenPos();
            var size = new Vector2(width - indent - 6 * s, StepHeight(s));
            if (!ImGui.IsRectVisible(at, at + new Vector2(width, size.Y + gap)) || sheet.GetRowOrDefault(id) is not { } quest) {
                ImGui.Dummy(new(width, size.Y + gap));
                continue;
            }
            ImGui.PushID((int)id);
            var min = at + new Vector2(indent, 0);
            ImGui.SetCursorScreenPos(min);
            var clicked = ChromeControls.Button("##step", size) && ImGui.GetMousePos().Y >= clipTop;
            var hovered = ImGui.IsItemHovered() && ImGui.GetMousePos().Y >= clipTop;
            if (clicked)
                context.QuestLog.OpenQuest(id);
            else if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right)
                && context.QuestLogSource?.Lookup(id) is { } found)
                context.QuestLogSource.Show(found);
            var first = index == 0;
            PaletteRowDrawing.Background(list, min, size, context.Config.AccentColor, first, hovered, s);
            // Numbered badge, joined to the next one.
            var badge = at + new Vector2(16 * s, size.Y / 2);
            if (index < steps.Count - 1)
                list.AddLine(badge, badge + new Vector2(0, size.Y + gap), ImGui.GetColorU32(GratisTheme.WarmAccent with { W = .35f }),
                    2 * s);
            list.AddCircleFilled(badge, 9 * s, ImGui.GetColorU32(first ? GratisTheme.WarmAccent : GratisTheme.Surface with { W = 1 }));
            list.AddCircle(badge, 9 * s, ImGui.GetColorU32(GratisTheme.WarmAccent with { W = first ? 1 : .5f }), 0, 1.5f * s);
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                var number = (index + 1).ToString();
                TextDrawing.Draw(list, badge - TextDrawing.Measure(number) / 2,
                    ImGui.GetColorU32(first ? GratisTheme.Surface with { W = 1 } : GratisTheme.Primary), number);
            }
            DrawIcon(list, UnlockCatalog.RowIcon(quest), min + new Vector2(0, -2 * s), s);
            var label = first ? "Start here" : UnlockCatalog.Accepted(id) ? "In journal" : $"Lv. {quest.ClassJobLevel[0]}";
            float pillWidth;
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                pillWidth = TextDrawing.Measure(label).X + 12 * s;
                PaletteRowDrawing.Pill(list, min + new Vector2(size.X - pillWidth - 8 * s, 7 * s), label,
                    first ? GratisTheme.WarmAccent : muted, s);
            }
            var text = min + new Vector2(38, 6) * s;
            var textWidth = MathF.Max(1, size.X - 46 * s);
            var questName = quest.Name.ExtractText();
            TextDrawing.Draw(list, text, ImGui.GetColorU32(GratisTheme.Primary),
                ChromeControls.FitLabel(questName, MathF.Max(1, textWidth - pillWidth - 8 * s)));
            var place = quest.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push())
                TextDrawing.Draw(list, text + new Vector2(0, 19 * s), ImGui.GetColorU32(muted),
                    ChromeControls.FitLabel(place, textWidth));
            if (hovered)
                ChromeControls.Tooltip(questName + "\nClick: open in the quest log\nRight-click: show the quest giver on the map");
            ImGui.SetCursorScreenPos(at + new Vector2(0, size.Y));
            ImGui.Dummy(new(width, gap));
            ImGui.PopID();
        }
        ImGui.Dummy(new(width, gap));
    }

    // The tracked unlock, above the list: click opens its next quest, right-click shows the giver, X stops tracking.
    private void DrawTracked(float width, float s) {
        var context = MapDrawContext.Current;
        if (UnlockCatalog.Tracked(context.Config, ImGui.GetTime()) is not { } next)
            return;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, 40 * s);
        var list = ImGui.GetWindowDrawList();
        ImGui.PushID("##unlock-tracked");
        var clicked = ChromeControls.Button("##open", size with { X = size.X - 32 * s });
        var hovered = ImGui.IsItemHovered();
        if (clicked)
            context.QuestLog.OpenQuest(next.Quest);
        else if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right)
            && context.QuestLogSource?.Lookup(next.Quest) is { } found)
            context.QuestLogSource.Show(found);
        list.AddRectFilled(start, start + size, ImGui.GetColorU32(GratisTheme.WarmAccent with { W = hovered ? .14f : .09f }),
            GratisTheme.Radius.Control * s);
        list.AddRect(start, start + size, ImGui.GetColorU32(GratisTheme.WarmAccent with { W = .45f }),
            GratisTheme.Radius.Control * s, ImDrawFlags.None, s);
        GratisIcons.Draw(list, start + new Vector2(16 * s, size.Y / 2), GratisIcons.Pin, GratisTheme.WarmAccent, 14 * s);
        var textWidth = MathF.Max(1, size.X - 70 * s);
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push())
            TextDrawing.Draw(list, start + new Vector2(32, 4) * s, ImGui.GetColorU32(GratisTheme.WarmAccent),
                ChromeControls.FitLabel(next.Entry.Unlock.Name, textWidth));
        var detail = (next.Accepted ? "In journal: " : "Next: ") + next.QuestName
            + (next.Giver is { } giver && !next.Accepted && giver.MapId != 0
                ? " · " + (Service.DataManager.GetExcelSheet<Map>().GetRowOrDefault(giver.MapId)?.PlaceName.ValueNullable?.Name
                    .ExtractText() ?? "") : "");
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push())
            TextDrawing.Draw(list, start + new Vector2(32, 21) * s, ImGui.GetColorU32(GratisTheme.Primary),
                ChromeControls.FitLabel(detail, textWidth));
        if (hovered)
            ChromeControls.Tooltip(detail + "\nClick: open in the quest log\nRight-click: show the quest giver on the map");
        ImGui.SetCursorScreenPos(start + new Vector2(size.X - 30 * s, 5 * s));
        if (ChromeControls.IconButton("##stop", GratisIcons.X, "Stop tracking", new(26 * s))) {
            context.Config.TrackedUnlock = "";
            context.SaveConfig();
        }
        ImGui.PopID();
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
        ImGui.Dummy(new(0, 6 * s));
    }

    private static void DrawIcon(ImDrawListPtr list, uint iconId, Vector2 start, float s) {
        if (iconId == 0)
            return;
        var icon = MapDrawContext.Current.GetIcon(iconId);
        if (icon.Handle == default)
            return;
        var iconSize = icon.Size * (24 * s / MathF.Max(1, MathF.Max(icon.Size.X, icon.Size.Y)));
        var iconMin = start + new Vector2(18, 25) * s - iconSize / 2;
        list.AddImage(icon.Handle, iconMin, iconMin + iconSize);
    }
}
