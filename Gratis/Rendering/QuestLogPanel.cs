using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Gratis.Controllers;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class QuestLogPanel {
    private readonly HashSet<QuestBucket> collapsed = [];
    private readonly List<(uint Id, Vector4 Bounds)> rows = [];
    private readonly Dictionary<QuestBucket, Vector4> sections = [];
    private IQuestLogSource? source;
    private QuestLogSnapshot snapshot = QuestLogSnapshot.Loading;
    private QuestLogQuest[] filtered = [];
    private string query = "";
    private readonly QuestLogPresentation presentation = new();
    private bool focusSearch, keyboard, gesture, swallowEscape, suspended, initialized;
    private ulong character;
    private uint selected;
    private bool searchOpen, rowKeyboard;
    private float searchReveal;
    public bool SearchOpen => searchOpen;
    public Vector4 SearchToggleBounds { get; private set; }
    public Vector4 PinToggleBounds { get; private set; }
    private int motionEpoch;
    private int escapeFrame = -1;
    private bool requestedOpen;
    public QuestLogTab Tab { get; private set; }
    public Vector4[] TabBounds { get; } = new Vector4[3];
    public Vector4 CloseBounds { get; private set; }
    public event Action? Closed;
    public bool KeepMapOnClose { get; private set; }
    public void OpenFromJournal() {
        requestedOpen = true;
        IsOpen = true;
    }
    /// <summary>Opens the log on one quest's detail, from a map marker. False when the log does not know the quest.</summary>
    public bool OpenQuest(uint rowId) {
        if (Find(rowId) is not { } quest || !MapDrawContext.Current.Config.IsGratis || suspended)
            return false;
        OpenFromJournal();
        HideSearch();
        Tab = snapshot.Quests.Any(q => q.RowId == rowId) ? QuestLogTab.Accepted
            : quest.Completed ? QuestLogTab.Completed : QuestLogTab.Unaccepted;
        selected = rowId;
        source?.RequestDetail(rowId);
        detailQuest = quest;
        DetailOpen = true;
        return true;
    }
    // A quest the list hides (locked, or not listed at all) is looked up on its own, so links to it still open.
    private QuestLogQuest? Find(uint rowId) {
        var listed = presentation.Find(rowId);
        return listed is null or { ClientKnown: false } && !MapDrawContext.Current.Config.QuestLogShowLocked
            ? source?.Lookup(rowId) ?? listed : listed;
    }
    public void CloseFromJournal() {
        if (!MapDrawContext.Current.Config.QuestLogPinned) CloseLog(false);
    }
    private void CloseLog(bool notify = true) {
        var wasOpen = IsOpen;
        IsOpen = keyboard = rowKeyboard = focusSearch = false;
        requestedOpen = false;
        HideSearch();
        CloseDetail();
        if (wasOpen && notify) Closed?.Invoke();
    }
    public bool IsOpen { get; private set; }
    public bool PointerOver { get; private set; }
    public bool InputActive { get; private set; }
    // Row and detail focus latch until the next click elsewhere, so without the pointer test a quest clicked once
    // would keep WASD from reaching the game; the search field is typing, so it keeps the keyboard wherever the pointer is.
    public bool CapturesKeyboard => MapDrawContext.Current.Config.IsGratis
        && !MapDrawContext.Current.IsPvP && (keyboard && (PointerOver || searchOpen) || swallowEscape);
    public QuestLogLayout Layout { get; private set; }
    // How much of the window's right side the open log (and a side-by-side detail) takes; the map viewport stops there.
    public float Covered { get; private set; }
    public Vector4 Bounds => suspended ? Vector4.Zero : Layout.Panel;
    public bool ReservesSpace => !suspended && (IsOpen || Opacity > .001f);
    public Vector4 SearchBounds { get; private set; }
    public Vector4 ListBounds { get; private set; }
    public IReadOnlyList<(uint Id, Vector4 Bounds)> Rows => rows;
    public IReadOnlyDictionary<QuestBucket, Vector4> Sections => sections;
    public string Query => query;
    private string ActiveQuery => searchOpen ? query : "";
    public IReadOnlyList<QuestLogQuest> Results => filtered;
    public float Opacity { get; private set; }
    public uint HoveredQuestId { get; private set; }
    public Vector4 ProgressBounds { get; private set; }
    public uint ScenarioRimQuestId { get; private set; }
    public float ScenarioRimOpacity { get; private set; }
    public uint CurrentScenarioQuestId => presentation.ScenarioId;

    public void OnOpen(MapDrawingConfig config) {
        initialized = true;
        IsOpen = config.IsGratis && (requestedOpen || config.QuestLogPinned || config.QuestLogOpenWithMap);
        requestedOpen = false;
        keyboard = gesture = swallowEscape = focusSearch = false;
        searchOpen = false;
        if (!config.QuestLogRememberSearch)
            query = "";
        CloseDetail();
    }

    public void OnClose() {
        var wasOpen = IsOpen;
        requestedOpen = false;
        if (IsOpen || Opacity > .001f)
            motionEpoch++;
        IsOpen = keyboard = rowKeyboard = gesture = swallowEscape = focusSearch = InputActive = PointerOver = false;
        Opacity = 0;
        detailOpacity = 0;
        detailQuest = null;
        CloseDetail();
        HideSearch();
        HoveredQuestId = 0;
        Layout = default;
        Covered = 0;
        rows.Clear();
        sections.Clear();
        if (wasOpen) Closed?.Invoke();
    }

    public void Toggle() {
        if (MapDrawContext.Current.Config.QuestLogPinned)
            return;
        if (IsOpen) CloseLog();
        else IsOpen = true;
    }

    private static bool Over(Vector4 b) => b.Z > b.X && b.W > b.Y
        && ImGui.IsMouseHoveringRect(new(b.X, b.Y), new(b.Z, b.W), false);

    public void Prepare(IMapWindowHost host, Vector2 position, Vector2 size) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.QuestPrepare);
        var context = MapDrawContext.Current;
        if (!initialized)
            OnOpen(host.Config);
        if (!host.Config.IsGratis || context.IsPvP || context.QuestLogSource == null) {
            OnClose();
            return;
        }
        if (!ReferenceEquals(source, context.QuestLogSource)) {
            source = context.QuestLogSource;
        }
        snapshot = source.Snapshot;
        if (character != snapshot.Character) {
            if (character != 0)
                OnClose();
            character = snapshot.Character;
            query = "";
            collapsed.Clear();
            selected = 0;
        }
        presentation.Update(snapshot);
        if (host.Config.QuestLogPinned)
            IsOpen = true;
        if (detailQuest != null) {
            detailQuest = Find(detailQuest.RowId);
            if (detailQuest == null) CloseDetail();
        }
        suspended = host.Palette?.IsOpen == true;
        var (min, max) = ChromeLayout.RawSafeBounds(position, size);
        var s = GratisTheme.ChromeScale;
        var top = min.Y;
        if (host.Config.MoveHandle) {
            var (shapeMin, shapeMax) = Gratis.Classes.MapShape.Bounds(position, size);
            var handle = MoveHandleMath.Geometry(shapeMin, shapeMax, host.Config.MapCircle, context.GlobalScale);
            top = MathF.Max(top, MathF.Ceiling(handle.HitMax.Y + GratisTheme.Gap * s));
        }
        Layout = QuestLogLayout.Resolve(min, max, top, host.Config.EffectiveQuestLogWidth, s);
        var left = DetailOpen && !Layout.DetailOverlay ? Layout.Detail.X : Layout.Panel.X;
        Covered = IsOpen && !suspended && host.Config.IsGratis && !host.Config.MapCircle && !context.IsPvP
            ? MathF.Max(0, max.X - left + GratisTheme.Gap * s) : 0;
        swallowEscape &= ImGui.IsKeyDown(ImGuiKey.Escape);
        var popup = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        if (!suspended && !popup && IsOpen && (host.MapFocused || keyboard || PointerOver)
            && escapeFrame != ImGui.GetFrameCount() && ImGui.IsKeyPressed(ImGuiKey.Escape, false)) {
            escapeFrame = ImGui.GetFrameCount();
            if (searchOpen)
                HideSearch();
            else if (DetailOpen)
                CloseDetail();
            else if (!host.Config.QuestLogPinned)
                CloseLog();
            swallowEscape = true;
            keyboard = IsOpen;
        }
        if (!suspended && !popup && IsOpen && (host.MapFocused || keyboard) && ImGui.GetIO().KeyCtrl
            && ImGui.IsKeyPressed(ImGuiKey.F, false))
            ShowSearch();
        PointerOver = !suspended && !popup && (Over(Layout.Toggle)
            || IsOpen && (Over(Layout.Panel) || DetailOpen && Over(Layout.Detail)));
        gesture = ImGui.IsAnyMouseDown() && (gesture || PointerOver);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)
            && (!PointerOver || !rows.Any(r => Over(r.Bounds))))
            rowKeyboard = false;
        if (!host.MapFocused)
            rowKeyboard = false;
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !PointerOver)
            keyboard = false;
        if (suspended || popup)
            keyboard = rowKeyboard = false;
        InputActive = PointerOver || gesture || CapturesKeyboard;
        HoveredQuestId = IsOpen && !suspended && !popup
            ? rows.FirstOrDefault(r => Over(r.Bounds)).Id : 0;
        if (PointerOver || IsOpen && !suspended)
            context.Chrome.Reveal(host.Now);
        // Hovering alone must not take the keyboard, or the character stops moving while the pointer rests on the panel.
        if (CapturesKeyboard)
            ImGui.SetNextFrameWantCaptureKeyboard(true);
    }

    public void Draw(IMapWindowHost host) {
        var context = MapDrawContext.Current;
        rows.Clear();
        sections.Clear();
        SearchBounds = ListBounds = ProgressBounds = PinToggleBounds = Vector4.Zero;
        ScenarioRimQuestId = 0;
        ScenarioRimOpacity = 0;
        if (!host.Config.IsGratis || context.IsPvP || source == null || suspended)
            return;
        var s = GratisTheme.ChromeScale;
        Layout = Layout.AvoidChrome(MapToolbarDrawing.LastBounds, MapWindowDrawing.TitleBounds,
            MapWindowDrawing.CoordinateBounds, s);
        var toggle = Layout.Toggle;
        var parent = ImGui.GetWindowDrawList();
        var alpha = context.Chrome.ControlsAlpha(host.Config);
        if (alpha * ImGui.GetStyle().Alpha >= .05f) {
            using var fade = FrameScopes.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * alpha, true);
            var min = new Vector2(toggle.X, toggle.Y);
            var size = new Vector2(toggle.Z - toggle.X, toggle.W - toggle.Y);
            MapWindowDrawing.DrawSurface(parent, min, min + size, GratisTheme.Radius.Card * s);
            ImGui.SetCursorScreenPos(min);
            if (ChromeControls.Button("##quest-log-toggle", size))
                Toggle();
            ChromeControls.Feedback(parent, min, min + size, IsOpen, radius: GratisTheme.Radius.Card * s);
            GratisIcons.Draw(parent, min + size / 2, GratisIcons.BookOpen,
                IsOpen ? GratisTheme.WarmAccent : GratisTheme.Secondary, GratisTheme.IconSize * s);
            ChromeControls.Tooltip("Quest Log");
        }
        Opacity = UiMotion.Visibility(ImGui.GetID("##quest-log-visibility-" + motionEpoch), IsOpen);
        DrawDetail(host, s, parent);
        if (Layout.DetailOverlay && (DetailOpen || detailOpacity > .001f))
            return;
        var bounds = Layout.Panel;
        if (Opacity <= .001f || bounds.W - bounds.Y < 40 * s)
            return;
        var origin = new Vector2(bounds.X, bounds.Y);
        var extent = new Vector2(bounds.Z - bounds.X, bounds.W - bounds.Y);
        using var font = context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push();
        var slide = UiMotion.Full ? new Vector2((1 - Opacity) * 18 * s, 0) : Vector2.Zero;
        using (var surface = new UiMotion.VisualScope(parent, origin, Opacity, slide))
            MapWindowDrawing.DrawSurface(parent, origin, origin + extent, GratisTheme.Radius.Popup * s,
                surfaceOpacity: 1);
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
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(1, 1, 1, .055f));
        var visible = BeginPanel(extent, ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
            | (!IsOpen ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None));
        try {
            if (!visible)
                return;
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), origin, Opacity, slide);
            ImGui.BeginDisabled(!IsOpen);
            try {
                DrawContent(s);
                keyboard = IsOpen && searchOpen && ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows);
                if (PointerOver) context.Chrome.Reveal(host.Now);
                if (keyboard) ImGui.SetNextFrameWantCaptureKeyboard(true);
            }
            finally { ImGui.EndDisabled(); }
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(6); ImGui.PopStyleColor(4); }
    }

    private void DrawContent(float s) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.QuestList);
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var list = ImGui.GetWindowDrawList();
        DrawTabs(s, MathF.Max(0, width - 104 * s), start);
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, width - 98 * s), 0));
        var pinned = context.Config.QuestLogPinned;
        if (ChromeControls.IconButton("##quest-log-pin", GratisIcons.Pin, pinned ? "Unpin" : "Pin open", new(30 * s),
            selected: pinned, iconColor: pinned ? GratisTheme.WarmAccent : GratisTheme.Secondary)) {
            context.Config.QuestLogPinned = !pinned;
            if (context.Config.QuestLogPinned)
                IsOpen = true;
        }
        PinToggleBounds = ItemBounds();
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, width - 64 * s), 0));
        if (ChromeControls.IconButton("##quest-log-search-toggle", GratisIcons.Search,
            searchOpen ? "Hide search\nEsc" : "Search quests\nCtrl+F", new(30 * s), selected: searchOpen)) {
            if (searchOpen) HideSearch(); else ShowSearch();
        }
        SearchToggleBounds = ItemBounds();
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, width - 30 * s), 0));
        // A pinned log can only be closed by unpinning, so the X is not drawn rather than drawn dead.
        CloseBounds = Vector4.Zero;
        if (!context.Config.QuestLogPinned) {
            var close = ChromeControls.IconButton("##quest-log-close", GratisIcons.X, "", new(30 * s));
            CloseBounds = ItemBounds();
            if (close) {
                CloseLog();
                gesture = ImGui.IsAnyMouseDown();
            }
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, 38 * s));
        if (ImGui.GetContentRegionAvail().Y < 56 * s) {
            EmptyState.Draw("Enlarge the map to read quests.", EmptyFaces.QuestHelper);
            return;
        }
        var shortPanel = ImGui.GetContentRegionAvail().Y < 180 * s;
        if (!shortPanel && Tab == QuestLogTab.Accepted)
            DrawScenario(s, width);
        searchReveal = UiMotion.Visibility(ImGui.GetID("##quest-log-search-reveal"), searchOpen);
        if (searchOpen || searchReveal > .001f) {
            var searchStart = ImGui.GetCursorScreenPos();
            var searchHeight = ImGui.GetFrameHeight() + 6 * s;
            list.PushClipRect(searchStart, searchStart + new Vector2(width, searchHeight * searchReveal), true);
            using (var reveal = new UiMotion.VisualScope(list, searchStart, searchReveal, Vector2.Zero)) {
                if (focusSearch && searchOpen) {
                    ImGui.SetKeyboardFocusHere();
                    focusSearch = false;
                }
                ImGui.BeginDisabled(!searchOpen);
                var fieldQuery = query;
                TextField.Draw("##quest-log-search", ref fieldQuery, new(FieldFaces.Quest));
                if (searchOpen)
                    query = fieldQuery;
                ImGui.EndDisabled();
                SearchBounds = ItemBounds();
            }
            list.PopClipRect();
            ImGui.SetCursorScreenPos(searchStart + new Vector2(0, searchHeight * searchReveal));
        }
        presentation.Filter(ActiveQuery, Tab, context.Config.QuestLogShowLocked);
        filtered = presentation.Filtered;
        if (Tab == QuestLogTab.Completed && snapshot.HistoryLoading)
            EmptyState.Draw("Checking completion history...", EmptyFaces.QuestHelper);
        if (Tab == QuestLogTab.Completed && snapshot.HistoryCapped || Tab == QuestLogTab.Unaccepted && snapshot.UnacceptedCapped)
            EmptyState.Draw("Showing the first 500 quests by name.", EmptyFaces.QuestHelper);
        var remaining = ImGui.GetContentRegionAvail();
        if (remaining.Y < 8 * s)
            return;
        remaining.X = MathF.Max(1, remaining.X - 4 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        UiMotion.Child("##quest-log-rows", remaining, ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse
            | (!IsOpen ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None));
        try {
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), ImGui.GetWindowPos(), Opacity,
                UiMotion.Full ? new Vector2((1 - Opacity) * 18 * s, 0) : Vector2.Zero);
            var min = ImGui.GetWindowPos();
            var max = min + ImGui.GetWindowSize();
            ListBounds = new(min.X, min.Y, max.X, max.Y);
            UiMotion.Scroll();
            if (snapshot.Status != QuestLogStatus.Ready) {
                EmptyState.Draw(snapshot.Status == QuestLogStatus.Loading ? "Loading accepted quests..."
                    : "Quest data is unavailable. Try again when the character has loaded.", EmptyFaces.Quest);
                return;
            }
            if (filtered.Length == 0) {
                EmptyState.Draw(ActiveQuery.Length > 0 ? "No quests match your search." : QuestLogText.EmptyTab(Tab), EmptyFaces.Quest);
                return;
            }
            var top = ImGui.GetCursorScreenPos().Y + ImGui.GetScrollY();
            foreach (var group in presentation.Groups)
                DrawSection(group.Bucket, group.Quests, top, s);
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(2); }
    }

    private readonly string[] tabIds = ["##quest-tab-0", "##quest-tab-1", "##quest-tab-2"];

    private readonly float[] tabText = new float[3];

    // The tabs share the header row with the search and close buttons, so they size to their labels and squeeze
    // (padding first, then the labels themselves) rather than ever running under those buttons.
    private void DrawTabs(float s, float available, Vector2 start) {
        using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
        var gap = TabFaces.QuestLog.Gap * s;
        var minInset = 3 * s;
        var text = 0f;
        for (var i = 0; i < 3; i++)
            text += tabText[i] = TextDrawing.Measure(QuestLogText.TabLabel((QuestLogTab)i)).X;
        var room = MathF.Max(0, available - 2 * gap);
        var inset = Math.Clamp((room - text) / 6, minInset, 8 * s);
        var squeeze = MathF.Min(1, room / (text + 6 * inset));
        var height = TabFaces.QuestLog.Height * s;
        ImGui.SetCursorScreenPos(start);
        for (var i = 0; i < 3; i++) {
            if (i > 0) ImGui.SameLine(0, gap);
            var width = MathF.Max(1, (tabText[i] + 2 * inset) * squeeze);
            var tab = new TabStrip(tabIds[i], TabFaces.QuestLog, new Vector2(width, height), s);
            if (tab.Clicked) {
                Tab = (QuestLogTab)i;
                selected = 0;
                CloseDetail();
            }
            TabBounds[i] = ItemBounds();
            var label = QuestLogText.TabLabel((QuestLogTab)i);
            tab.Draw(squeeze < 1 ? ChromeControls.FitLabel(label, width - 2 * minInset) : label, Tab == (QuestLogTab)i);
        }
    }

    private void DrawScenario(float s, float width) {
        if (snapshot.Progress is not { Total: > 0 } progress)
            return;
        var context = MapDrawContext.Current;
        var list = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var accent = PaletteOverlay.ExpansionAccent(progress.Expansion);
        var crest = context.GetExpansionCrest(progress.Icon);
        if (crest.Handle != default) {
            var size = crest.Size * (24 * s / MathF.Max(1, MathF.Max(crest.Size.X, crest.Size.Y)));
            var iconStart = start + new Vector2(12 * s) - size / 2;
            list.AddImage(crest.Handle, iconStart, iconStart + size);
        }
        else
            GratisIcons.Draw(list, start + new Vector2(12 * s), GratisIcons.BookOpen, accent, 18 * s);
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
            var percent = $"{progress.Percentage}%";
            var textWidth = TextDrawing.Measure(percent).X;
            TextDrawing.Draw(list, start + new Vector2(32 * s, 4 * s), ImGui.GetColorU32(accent),
                ChromeControls.FitLabel(progress.Name, width - textWidth - 40 * s));
            TextDrawing.Draw(list, start + new Vector2(width - textWidth, 4 * s),
                ImGui.GetColorU32(GratisTheme.Primary), percent);
        }
        var bar = start + new Vector2(0, 30 * s);
        var barSize = new Vector2(width, 4 * s);
        list.AddRectFilled(bar, bar + barSize, ImGui.GetColorU32(accent with { W = .12f }),
            GratisTheme.Radius.Pill(barSize));
        var fill = barSize with { X = width * Math.Clamp((float)progress.Completed / progress.Total, 0, 1) };
        list.AddRectFilled(bar, bar + fill, ImGui.GetColorU32(accent), GratisTheme.Radius.Pill(fill));
        ImGui.Dummy(new(width, 42 * s));
        ProgressBounds = ItemBounds();
        if (ImGui.IsItemHovered())
            UiMotion.TooltipText($"{progress.Completed}/{progress.Total}. Includes patches; alternate starts count separately.");
    }

    private readonly Dictionary<QuestBucket, SectionHeaderCache> sectionHeaders = [];

    private void DrawSection(QuestBucket bucket, QuestLogQuest[] quests, float top, float s) {
        var start = ImGui.GetCursorScreenPos();
        var width = MathF.Max(1, ImGui.GetContentRegionAvail().X - 6 * s);
        var headerHeight = 32 * s;
        var gap = GratisTheme.Gap * s;
        var expanded = ActiveQuery.Length > 0 || !collapsed.Contains(bucket);
        var height = headerHeight + gap + (expanded ? quests.Length * (RowHeight(s) + gap) : 0);
        var headerY = MathF.Max(start.Y, MathF.Min(top, start.Y + height - headerHeight - gap));
        var header = new Vector2(start.X, headerY);
        ImGui.PushID((int)bucket);
        if (!sectionHeaders.TryGetValue(bucket, out var headingCache))
            sectionHeaders.Add(bucket, headingCache = new());
        if (SectionHeader.Sticky("##section", QuestBuckets.Label(bucket), headingCache.Count(quests.Length),
            header, width, s, expanded) && ActiveQuery.Length == 0) {
            if (!collapsed.Add(bucket))
                collapsed.Remove(bucket);
        }
        var b = ItemBounds();
        if (b.W > top && b.Y < ImGui.GetWindowPos().Y + ImGui.GetWindowHeight())
            sections[bucket] = b;
        var list = ImGui.GetWindowDrawList();
        ImGui.SetCursorScreenPos(start + new Vector2(0, headerHeight));
        ImGui.Dummy(new(0, gap));
        if (expanded) {
            list.PushClipRect(new(start.X, MathF.Max(top, headerY + headerHeight + gap)),
                ImGui.GetWindowPos() + ImGui.GetWindowSize(), true);
            foreach (var quest in quests)
                DrawRow(quest, width, headerY + headerHeight + gap, s);
            list.PopClipRect();
        }
        ImGui.PopID();
    }

    public static float ScenarioRimAlpha(double time, bool fullMotion) => fullMotion
        ? .16f + .06f * MathF.Sin((float)(time % 5) * MathF.Tau / 5) : .12f;

    private static float RowHeight(float s) => 52 * s;

    private void DrawRow(QuestLogQuest quest, float width, float clipTop, float s) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.QuestRow);
        var start = ImGui.GetCursorScreenPos();
        var height = RowHeight(s);
        var size = new Vector2(width, height);
        ImGui.PushID(presentation.For(quest).Id);
        var clicked = ChromeControls.Button("##quest", size);
        var hovered = ImGui.IsItemHovered() && ImGui.GetMousePos().Y >= clipTop;
        var b = ItemBounds();
        b.Y = MathF.Max(b.Y, clipTop);
        b.W = MathF.Min(b.W, ImGui.GetWindowPos().Y + ImGui.GetWindowHeight());
        if (b.W > b.Y)
            rows.Add((quest.RowId, b));
        var focused = ImGui.IsItemFocused() || !ImGui.GetIO().NavVisible && rowKeyboard && selected == quest.RowId;
        var mapKey = focused && !searchOpen && (ImGui.IsKeyPressed(ImGuiKey.M, false)
            || ImGui.GetIO().KeyShift && ImGui.IsKeyPressed(ImGuiKey.Enter, false));
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right) || mapKey) {
            rowKeyboard = true;
            selected = quest.RowId;
            ShowOnMap(quest);
        }
        else if (focused && !searchOpen && ImGui.IsKeyPressed(ImGuiKey.Enter, false)
            || clicked && (ImGui.GetIO().NavVisible || ImGui.GetMousePos().Y >= clipTop)) {
            rowKeyboard = true;
            selected = quest.RowId;
            if (DetailOpen && detailQuest?.RowId == quest.RowId)
                CloseDetail();
            else {
                source?.RequestDetail(quest.RowId);
                detailQuest = quest;
                DetailOpen = true;
            }
        }
        if (ImGui.IsItemVisible()) {
            var context = MapDrawContext.Current;
            var list = ImGui.GetWindowDrawList();
            PaletteRowDrawing.Background(list, start, size, context.Config.AccentColor, selected == quest.RowId,
                hovered, s);
            ChromeControls.Feedback(list, start, start + size, selected == quest.RowId, fill: false);
            if (quest.RowId == CurrentScenarioQuestId) {
                ScenarioRimQuestId = quest.RowId;
                ScenarioRimOpacity = ScenarioRimAlpha(ImGui.GetTime(), UiMotion.Full);
                var color = GratisTheme.WarmAccent with { W = ScenarioRimOpacity };
                var radius = GratisTheme.Radius.Control * s;
                MapWindowDrawing.DrawGradientRing(list, start, start + size, radius, 4 * s, color with { W = color.W / 2 }, 2);
                FrameMaterialDrawing.DrawStroke(list, start, start + size, radius, s, color);
            }

            var icon = RowIcon(quest);
            if (icon.Handle != default) {
                var iconSize = icon.Size * (24 * s / MathF.Max(1, MathF.Max(icon.Size.X, icon.Size.Y)));
                var iconMin = start + new Vector2(18, 25) * s - iconSize / 2;
                list.AddImage(icon.Handle, iconMin, iconMin + iconSize);
            }
            var text = start + new Vector2(38, 8) * s;
            var textWidth = MathF.Max(1, width - 46 * s);
            var muted = Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .22f);
            float levelWidth, priorityWidth = 0;
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                var level = presentation.For(quest).Level;
                levelWidth = TextDrawing.Measure(level).X + 12 * s;
                PaletteRowDrawing.Pill(list, start + new Vector2(width - levelWidth - 8 * s, 8 * s),
                    level, muted, s);
                if (QuestLogFlags.ShowPriority(quest, Tab)) {
                    priorityWidth = TextDrawing.Measure(QuestLogFlags.PriorityLabel).X + 12 * s;
                    PaletteRowDrawing.Pill(list, start + new Vector2(width - levelWidth - priorityWidth - 14 * s, 8 * s),
                        QuestLogFlags.PriorityLabel, GratisTheme.WarmAccent, s);
                    priorityWidth += 6 * s;
                }
            }
            var shownName = ChromeControls.FitLabel(quest.Name,
                MathF.Max(1, textWidth - levelWidth - priorityWidth - 8 * s));
            var rowCut = shownName != quest.Name;
            TextDrawing.Draw(list, text, ImGui.GetColorU32(GratisTheme.Primary), shownName);
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push()) {
                var dutyWidth = quest.Duty.Length > 0 ? TextDrawing.Measure("Duty").X + 12 * s : 0;
                var progress = Tab == QuestLogTab.Unaccepted ? "" : quest.ObjectiveProgress;
                var progressWidth = progress.Length > 0 ? TextDrawing.Measure(progress).X : 0;
                var hiddenWidth = QuestLogFlags.ShowHidden(quest, Tab)
                    ? TextDrawing.Measure(QuestLogFlags.HiddenLabel).X + 12 * s : 0;
                var dutyInset = dutyWidth > 0 ? dutyWidth + 8 * s : 0;
                var pillInset = dutyInset + (hiddenWidth > 0 ? hiddenWidth + (dutyWidth > 0 ? 6 : 8) * s : 0);
                // Available rows show where the quest starts and Completed rows have nothing left to do, so neither
                // repeats a constant status on every row.
                var objective = Tab == QuestLogTab.Unaccepted ? QuestLogTitleCase.Of(quest.StartNpc)
                    : Tab == QuestLogTab.Completed ? ""
                    : quest.Objective.Length > 0 ? quest.Objective
                    : QuestLogFlags.ObjectiveFallback(quest);
                var shownObjective = ChromeControls.FitLabel(objective,
                    MathF.Max(1, textWidth - pillInset - (progressWidth > 0 ? progressWidth + 8 * s : 0)));
                rowCut |= shownObjective != objective;
                TextDrawing.Draw(list, text + new Vector2(0, 20 * s), ImGui.GetColorU32(muted), shownObjective);
                if (progressWidth > 0)
                    TextDrawing.Draw(list, text + new Vector2(textWidth - progressWidth - pillInset, 20 * s),
                        ImGui.GetColorU32(GratisTheme.Primary), progress);
                if (dutyWidth > 0)
                    PaletteRowDrawing.Pill(list, start + new Vector2(width - dutyWidth - 8 * s, 28 * s),
                        "Duty", GratisTheme.Crystal, s);
                if (hiddenWidth > 0)
                    PaletteRowDrawing.Pill(list, start + new Vector2(width - dutyInset - (dutyWidth > 0 ? 6 : 8) * s
                        - hiddenWidth, 28 * s), QuestLogFlags.HiddenLabel, muted, s);
            }
            // The row already shows its name and objective, so the tooltip appears only when one of them is cut off.
            if (hovered && rowCut)
                ChromeControls.Tooltip(quest.Name + (quest.Objective.Length > 0 ? "\n" + quest.Objective : "")
                    + (quest.ObjectiveProgress.Length > 0 ? "\n" + quest.ObjectiveProgress : "")
                    + (quest.Duty.Length > 0 ? "\n" + quest.Duty : "")
                    + (quest.DestinationNote.Length > 0 ? "\n" + quest.DestinationNote
                        : quest.Targets.Count == 0 ? "\nNo map destination is currently available." : ""));
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, height));
        ImGui.Dummy(new(0, GratisTheme.Gap * s));
        ImGui.PopID();
    }

    private static Vector4 ItemBounds() {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        return new(min.X, min.Y, max.X, max.Y);
    }

    private static bool BeginPanel(Vector2 size, ImGuiWindowFlags flags) =>
#if GRATIS_PREVIEW
        ImGui.BeginChild("##quest-log", size, ImGuiChildFlags.AlwaysUseWindowPadding, flags);
#else
        ImGui.BeginChild("##quest-log", size, false, flags | ImGuiWindowFlags.AlwaysUseWindowPadding);
#endif

    public void DrawMarkerHover(Gratis.Classes.MarkerInfo marker) {
        if (!MapDrawContext.Current.Config.IsGratis || !IsOpen || HoveredQuestId == 0
            || marker.ObjectiveId is not { } id || (id < 65536 ? id + 65536 : id) != HoveredQuestId)
            return;
        var center = marker.Position + marker.Offset + ImGui.GetWindowPos();
        var radius = MarkerVisual.HalfSize(marker).Length() + 4 * GratisTheme.ChromeScale;
        if (!Gratis.Classes.MapShape.ContainsSymbol(center, new(radius)))
            return;
        var pulse = UiMotion.Full ? .65f + .2f * MathF.Sin((float)ImGui.GetTime() * 4) : .75f;
        ImGui.GetWindowDrawList().AddCircle(center, radius,
            ImGui.GetColorU32(GratisTheme.Crystal with { W = pulse }), 32, GratisTheme.ChromeScale);
    }
}
