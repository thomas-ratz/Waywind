using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Gratis.Classes;

namespace Gratis.MapRenderer;

public partial class MapRenderer {
    // Tracked instance quests: the game marks only the instance map, so the entry NPC gets the quest's own icon here.
    private unsafe void DrawQuestEntries() {
        var agent = AgentMap.Instance();
        if (agent == null || Rendering.MapDrawContext.Current.QuestLogSource?.Snapshot is not { Status: Rendering.QuestLogStatus.Ready } snapshot)
            return;
        foreach (var quest in snapshot.Quests) {
            if (quest.Completed || quest.EntryMarker is not { World: { } world, Icon: not 0 } entry
                || entry.MapId != agent->SelectedMapId)
                continue;
            DrawHelpers.DrawMapMarker(new MarkerInfo {
                Source = Rendering.MapMarkerSource.NativeEvent,
                Position = world * Scale * DrawHelpers.GetMapScaleFactor() + DrawHelpers.GetCombinedOffsetVector() * Scale,
                IconId = entry.Icon,
                Category = Rendering.MarkerCategory.Objective,
                Offset = DrawPosition,
                Scale = Scale,
            });
        }
    }

    // The tracked unlock's next quest: its giver, until the quest is picked up (then the game marks it itself).
    private unsafe void DrawTrackedUnlock() {
        var agent = AgentMap.Instance();
        var context = Rendering.MapDrawContext.Current;
        if (agent == null || Controllers.UnlockCatalog.Tracked(context.Config, Dalamud.Bindings.ImGui.ImGui.GetTime())
                is not { Accepted: false, Giver: { World: { } world } giver } next
            || giver.MapId != agent->SelectedMapId)
            return;
        DrawHelpers.DrawMapMarker(new MarkerInfo {
            Source = Rendering.MapMarkerSource.NativeEvent,
            Position = world * Scale * DrawHelpers.GetMapScaleFactor() + DrawHelpers.GetCombinedOffsetVector() * Scale,
            IconId = giver.Icon,
            Category = Rendering.MarkerCategory.Objective,
            IsTracked = true,
            PrimaryText = () => next.QuestName,
            SecondaryText = () => "Next for " + next.Entry.Unlock.Name,
            OnLeftClicked = () => context.QuestLog.OpenQuest(next.Quest),
            Offset = DrawPosition,
            Scale = Scale,
        });
    }

    private unsafe void DrawFlag() {
        DrawQuestEntries();
        DrawTrackedUnlock();
        if (AgentMap.Instance()->FlagMarkerCount is not 0
            && AgentMap.Instance()->FlagMapMarkers[0].TerritoryId == AgentMap.Instance()->SelectedTerritoryId) {
            ref var flagMarker = ref AgentMap.Instance()->FlagMapMarkers[0];

            DrawHelpers.DrawMapMarker(new MarkerInfo {
                Source = Rendering.MapMarkerSource.NativeFlag,
                Position = new Vector2(flagMarker.XFloat, flagMarker.YFloat) * Scale * DrawHelpers.GetMapScaleFactor()
                    + DrawHelpers.GetCombinedOffsetVector() * Scale,
                IconId = flagMarker.MapMarker.IconId,
                Category = Rendering.MarkerCategory.Objective,
                IsFlag = true,
                Offset = DrawPosition,
                Scale = Scale,
            });
        }
    }
}