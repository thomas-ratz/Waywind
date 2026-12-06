using System;
using System.Collections.Generic;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class QuestLogPanel {
    private readonly List<Vector4> rewardBounds = [];
    private readonly ItemTooltipDrawing itemTooltip = new();
    public IReadOnlyList<Vector4> RewardBounds => rewardBounds;
    public Vector4 RewardMenuBounds => itemTooltip.MenuBounds;

    private void DrawDetailContent(QuestLogQuest quest, float s) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.QuestSummary);
        rewardBounds.Clear();
        if (DetailOpen) itemTooltip.Prepare(quest.RowId, quest.Rewards, source?.Items);
        var text = presentation.For(quest);
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, width - 30 * s), 0));
        if (ChromeControls.IconButton("##quest-detail-close", GratisIcons.X,
            Layout.DetailOverlay ? "Back to Quest Log\nEsc" : "", new(30 * s)))
            CloseDetail();
        DetailCloseBounds = ItemBounds();
        // The title shares the close button's row, wrapping within the width left of it; chips sit directly beneath.
        ImGui.SetCursorScreenPos(start);
        using (context.GetChromeFont(24 * s, ChromeFontRole.Title)?.Push()) {
            ImGui.PushTextWrapPos(ImGui.GetCursorPos().X + MathF.Max(1, width - 36 * s));
            ImGui.TextWrapped(quest.Name);
            ImGui.PopTextWrapPos();
        }
        ImGui.Dummy(new(0, 4 * s));
        DetailChips(quest, s);
        DetailDivider(s);
        var bodyTop = ImGui.GetCursorScreenPos().Y;
        var remaining = ImGui.GetContentRegionAvail();
        var footerHeight = 56 * s;
        if (remaining.Y < footerHeight + 40 * s) {
            EmptyState.Draw("Enlarge the map to read this quest.", EmptyFaces.QuestHelper);
            return;
        }
        var footerY = bodyTop + remaining.Y - footerHeight;
        UiMotion.Child(text.ChildId, new(remaining.X, remaining.Y - footerHeight - 8 * s),
            ImGuiWindowFlags.NoBackground);
        try {
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), ImGui.GetWindowPos(), detailOpacity,
                UiMotion.Full ? new Vector2((1 - detailOpacity) * 18 * s, 0) : Vector2.Zero);
            UiMotion.Scroll();
            if (quest.StartNpc.Length > 0) {
                DetailHeading("WHERE", s);
                ImGui.TextWrapped(QuestLogTitleCase.Of(quest.StartNpc));
                if (quest.StartArea.Length > 0) {
                    ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Secondary);
                    ImGui.TextWrapped(QuestLogTitleCase.Of(quest.StartArea));
                    ImGui.PopStyleColor();
                }
            }
            // An accepted quest is already unlocked, so what to do next comes first and the requirements go.
            var accepted = Tab == QuestLogTab.Accepted && !quest.Completed;
            if (accepted)
                DrawObjectives(quest, context, s);
            else if (quest.Jobs.Length > 0 || quest.RequiredClass.Length > 0 || quest.Prerequisites.Length > 0) {
                DetailHeading("REQUIRES", s);
                if (quest.Jobs.Length > 0) DetailRow("Class", quest.Jobs, s);
                if (quest.RequiredClass.Length > 0) DetailRow("Job", quest.RequiredClass, s);
                if (quest.Prerequisites.Length > 0) ImGui.TextWrapped(quest.Prerequisites);
            }
            DrawRewards(quest.Rewards, text, s);
            if (DetailOpen) itemTooltip.Finish(source?.Items, s);
            DrawUnlocks(quest, s);
            if (quest.Description.Length > 0) {
                DetailHeading("DESCRIPTION", s);
                ImGui.TextWrapped(quest.Description);
            }
            if (!accepted)
                DrawObjectives(quest, context, s);
            ImGui.Dummy(new(0, 8 * s));
        }
        finally { ImGui.EndChild(); }
        ImGui.SetCursorScreenPos(new(start.X, footerY));
        DetailDivider(s);
        var label = quest.Targets.Count > 0 ? "Show on map"
            : quest.DestinationNote.Length > 0 ? quest.DestinationNote : "No map destination";
        var canAbandon = quest.CanAbandon && source != null;
        var gap = 8 * s;
        var abandonWidth = canAbandon ? MathF.Round(MathF.Min(width * .42f, 150 * s)) : 0;
        var clicked = ActionButton.Draw("##quest-detail-map", label,
            new(ActionFaces.QuestMap, Enabled: quest.Targets.Count > 0,
                Size: new(width - (canAbandon ? abandonWidth + gap : 0), GratisTheme.ControlHeight * s)));
        if (clicked || ImGui.IsItemClicked(ImGuiMouseButton.Right)) ShowOnMap(quest);
        DetailMapBounds = ItemBounds();
        if (quest.Targets.Count == 0)
            UnavailableDrawing.Control(UnavailableReason.Action(UnavailableAction.NoQuestDestination), s);
        if (canAbandon) {
            ImGui.SameLine(0, gap);
            DrawAbandon(quest, abandonWidth, s);
        }
    }

    private static void DrawObjectives(QuestLogQuest quest, MapDrawContext context, float s) {
        if (quest.Objective.Length > 0) {
            DetailHeading("OBJECTIVES", s);
            using var objectiveFont = context.GetChromeFont(16 * s, ChromeFontRole.Chip)?.Push();
            ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.WarmAccent);
            ImGui.TextWrapped(quest.Objective);
            ImGui.PopStyleColor();
        }
        if (quest.Duty.Length > 0) {
            DetailHeading("DUTY", s);
            ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Crystal);
            ImGui.TextWrapped(quest.Duty);
            ImGui.PopStyleColor();
        }
    }

    private readonly ArmedConfirm abandonConfirm = new();
    public Vector4 DetailAbandonBounds { get; private set; }

    // Abandoning cannot be undone, so the first click only arms the button; a second click within a few seconds
    // on the same quest does it.
    private void DrawAbandon(QuestLogQuest quest, float width, float s) {
        var key = "abandon:" + quest.RowId;
        var confirming = abandonConfirm.IsArmed(key);
        // The labels carry the meaning, so neither button needs a tooltip.
        var clicked = ActionButton.Draw("##quest-detail-abandon", confirming ? "Confirm abandon" : "Abandon",
            new(confirming ? ActionFaces.QuestAbandonConfirm : ActionFaces.QuestAbandon,
                Size: new(width, GratisTheme.ControlHeight * s)));
        DetailAbandonBounds = ItemBounds();
        if (!clicked)
            return;
        if (abandonConfirm.Click(key) && source?.Abandon(quest) == true)
            CloseDetail();
    }

    private static void DetailDivider(float s) {
        var p = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(p, p + new Vector2(ImGui.GetContentRegionAvail().X, 0),
            ImGui.GetColorU32(GratisTheme.Border), s);
        ImGui.Dummy(new(0, 2 * s));
    }

    private static void DetailRow(string label, string value, float s) {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var list = ImGui.GetWindowDrawList();
        var valueSize = TextDrawing.Measure(value);
        bool stacked;
        using (MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
            var labelSize = TextDrawing.Measure(label);
            stacked = labelSize.X + valueSize.X + 12 * s > width;
            if (stacked) ImGui.TextColored(GratisTheme.Secondary, label);
            else TextDrawing.Draw(list, start + new Vector2(0, (valueSize.Y - labelSize.Y) / 2),
                ImGui.GetColorU32(GratisTheme.Secondary), label);
        }
        if (stacked) {
            ImGui.TextWrapped(value);
            return;
        }
        TextDrawing.Draw(list, start + new Vector2(width - valueSize.X, 0), ImGui.GetColorU32(GratisTheme.Primary), value);
        ImGui.Dummy(new(width, valueSize.Y));
    }

    private static void DetailHeading(string title, float s) =>
        SectionHeader.Draw(title, SectionFaces.Detail, s);

    private void DetailChips(QuestLogQuest quest, float s) {
        var x = ImGui.GetCursorScreenPos().X;
        var right = x + ImGui.GetContentRegionAvail().X;
        var first = true;
        void Chip(string label, Vector4 ink) {
            using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
            var width = TextDrawing.Measure(label).X + 12 * s;
            if (!first && ImGui.GetItemRectMax().X + 8 * s + width <= right) ImGui.SameLine(0, 8 * s);
            PaletteRowDrawing.Pill(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos(), label, ink, s);
            ImGui.Dummy(new(width, 22 * s));
            first = false;
        }
        Chip(presentation.For(quest).Level, GratisTheme.WarmAccent);
        Chip(quest.Completed ? "Completed" : Tab == QuestLogTab.Unaccepted ? QuestLogText.Available : "Accepted",
            GratisTheme.Crystal);
        // The Journal's own choices for this quest; they are changed there, so these are labels, not buttons.
        if (QuestLogFlags.ShowPriority(quest, Tab)) Chip(QuestLogFlags.PriorityLabel, GratisTheme.WarmAccent);
        if (QuestLogFlags.ShowHidden(quest, Tab)) Chip(QuestLogFlags.HiddenChip, GratisTheme.Secondary);
    }

    private void DrawRewards(QuestLogRewards? rewards, QuestLogPresentation.Text text, float s) {
        if (rewards == null || rewards.Gil == 0 && rewards.Exp is not > 0 && rewards.Items.Count == 0) return;
        DetailHeading("REWARDS", s);
        var metricRight = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        if (rewards.Gil > 0) RewardMetric(text.Gil, GratisTheme.WarmAccent, s);
        if (rewards.Exp is > 0) {
            if (rewards.Gil > 0) {
                var nextWidth = TextDrawing.Measure(text.Exp).X + 24 * s;
                if (ImGui.GetItemRectMax().X + nextWidth + 8 * s <= metricRight)
                    ImGui.SameLine(0, 8 * s);
            }
            RewardMetric(text.Exp, GratisTheme.Crystal, s);
        }
        DrawRewardGroup(rewards.Items, text.Counts, false, s);
        DrawRewardGroup(rewards.Items, text.Counts, true, s);
    }

    // What the quest opens up and where it leads, from Quest Atlas: content unlocks, then the quests that need it.
    private void DrawUnlocks(QuestLogQuest quest, float s) {
        if (quest.Unlocks.Count > 0) {
            DetailHeading("UNLOCKS", s);
            foreach (var unlock in quest.Unlocks)
                DetailRow(unlock.Kind, unlock.Name, s);
        }
        if (quest.LeadsTo.Count == 0)
            return;
        DetailHeading("LEADS TO", s);
        var further = quest.Downstream - quest.LeadsTo.Count;
        if (further > 0) {
            using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
            ImGui.TextColored(GratisTheme.Secondary, $"{further} more quest{(further == 1 ? "" : "s")} further down the line");
        }
        foreach (var next in quest.LeadsTo) {
            ImGui.PushID((int)next.RowId);
            if (ImGui.Selectable($"Lv. {next.Level}  {next.Name}"))
                OpenQuest(next.RowId);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Open this quest");
            ImGui.PopID();
        }
    }

    private static void RewardMetric(string text, Vector4 ink, float s) {
        var p = ImGui.GetCursorScreenPos();
        Pill.Draw(ImGui.GetWindowDrawList(), p, text, PillFaces.RewardMetric, s, ink);
    }

    private void DrawRewardGroup(IReadOnlyList<QuestLogRewardItem> items, string[] counts, bool optional, float s) {
        var count = 0;
        foreach (var item in items) if (item.Optional == optional) count++;
        if (count == 0) return;
        if (optional) {
            using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
            ImGui.TextColored(GratisTheme.Secondary, "Choose one");
        }
        var origin = ImGui.GetCursorScreenPos();
        var slot = 48 * s;
        var stride = slot + 8 * s;
        var columns = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + 8 * s) / stride));
        var index = 0;
        for (var i = 0; i < items.Count; i++) {
            var item = items[i];
            if (item.Optional != optional) continue;
            var p = origin + new Vector2(index % columns * stride, index / columns * stride);
            ImGui.SetCursorScreenPos(p);
            ImGui.PushID(i);
            ChromeControls.Button("##quest-reward", new(slot));
            rewardBounds.Add(ItemBounds());
            var list = ImGui.GetWindowDrawList();
            list.AddRectFilled(p, p + new Vector2(slot), ImGui.GetColorU32(GratisTheme.Crystal with { W = .06f }),
                GratisTheme.Radius.Control * s);
            list.AddRect(p, p + new Vector2(slot), ImGui.GetColorU32(GratisTheme.Border), GratisTheme.Radius.Control * s);
            var icon = MapDrawContext.Current.GetIcon(item.Icon);
            if (icon.Handle != default) list.AddImage(icon.Handle, p + new Vector2(4 * s), p + new Vector2(slot - 4 * s));
            using (MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                var label = counts[i];
                Pill.Draw(list, p + new Vector2(slot), label, PillFaces.RewardCount, s);
            }
            ChromeControls.Feedback(list, p, p + new Vector2(slot), fill: false);
            itemTooltip.Draw(item, source?.Items, s);
            ImGui.PopID();
            index++;
        }
        ImGui.SetCursorScreenPos(origin + new Vector2(0, (index + columns - 1) / columns * stride - 8 * s));
        ImGui.Dummy(Vector2.Zero);
    }
}
