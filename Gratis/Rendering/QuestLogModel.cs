using System;
using System.Collections.Generic;
using System.Linq;
using Gratis.Controllers;

namespace Gratis.Rendering;

public enum QuestLogStatus { Loading, Ready, Unavailable }
public enum QuestLogTab { Accepted, Completed, Unaccepted }

public sealed record QuestLogQuest(uint RowId, string Name, ushort Level, QuestBucket Bucket,
    uint Icon, string Objective, string Duty, IReadOnlyList<PlaceEntry> Targets) {
    public uint Expansion { get; init; }
    public uint ExpansionIcon { get; init; }
    public string Description { get; init; } = "";
    public QuestLogRewards? Rewards { get; init; }
    public bool Completed { get; init; }
    public bool ClientKnown { get; init; }
    public bool Repeatable { get; init; }
    // An accepted quest the game itself lets you abandon (never a Main Scenario quest).
    public bool CanAbandon { get; init; }
    public string ObjectiveProgress { get; init; } = "";
    public string DestinationNote { get; init; } = "";
    // Where the player enters a quest instance: the game marks only the instance map, so Gratis marks this itself.
    public PlaceEntry? EntryMarker { get; init; }
    public string StartNpc { get; init; } = "";
    public string StartArea { get; init; } = "";
    public string Jobs { get; init; } = "";
    public string RequiredClass { get; init; } = "";
    public string Prerequisites { get; init; } = "";
    public bool MoreConditions { get; init; }
    // The game's own priority and hidden-from-map state for an accepted quest, read from its quest work every refresh.
    public bool Priority { get; init; }
    public bool Hidden { get; init; }
    // What the quest opens up besides items, the quests that need it, and how many more follow those.
    public IReadOnlyList<QuestLogUnlock> Unlocks { get; init; } = [];
    public IReadOnlyList<QuestLogLink> LeadsTo { get; init; } = [];
    public int Downstream { get; init; }
}

public sealed record QuestLogUnlock(string Kind, string Name, uint Icon);

public sealed record QuestLogLink(uint RowId, string Name, ushort Level);

public sealed record QuestLogRewards(uint Gil, uint? Exp, IReadOnlyList<QuestLogRewardItem> Items);

public sealed record QuestLogRewardItem(uint Id, string Name, uint Icon, uint Count, bool Optional = false);

public sealed record QuestLogProgress(uint Expansion, string Name, uint Icon, int Completed, int Total) {
    public int Percentage => Total > 0 ? (int)Math.Round(100d * Completed / Total) : 0;
}

public sealed record QuestLogSnapshot(int Revision, QuestLogStatus Status, IReadOnlyList<QuestLogQuest> Quests,
    string CurrentScenario = "", QuestLogProgress? Progress = null, ulong Character = 0) {
    public static readonly QuestLogSnapshot Loading = new(0, QuestLogStatus.Loading, []);
    public IReadOnlyList<QuestLogQuest> Completed { get; init; } = [];
    public IReadOnlyList<QuestLogQuest> Unaccepted { get; init; } = [];
    public bool HistoryLoading { get; init; }
    public bool HistoryCapped { get; init; }
    public bool UnacceptedCapped { get; init; }
}

public interface IQuestLogSource {
    QuestLogSnapshot Snapshot { get; }
    IItemTooltipSource? Items => null;
    bool Show(QuestLogQuest quest);
    void RequestDetail(uint id) { }
    // Any quest by row id, for links to quests the log does not list (leads-to, unlock routes).
    QuestLogQuest? Lookup(uint id) => null;
    // Abandons an accepted quest; true when the request was made. Callers ask the player to confirm first.
    bool Abandon(QuestLogQuest quest) => false;
}

public static class QuestLogModel {
    public static QuestLogQuest[] Filter(QuestLogSnapshot snapshot, string query,
        QuestLogTab tab = QuestLogTab.Accepted, bool showLocked = false) {
        var words = PlaceSearch.Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var quests = tab switch {
            QuestLogTab.Completed => snapshot.Completed,
            QuestLogTab.Unaccepted => snapshot.Unaccepted.Where(q => showLocked || q.ClientKnown),
            _ => snapshot.Quests,
        };
        return quests.Where(q => {
            var text = PlaceSearch.Normalize(q.Name + " " + q.Objective + " " + q.Duty + " "
                + QuestBuckets.Label(q.Bucket));
            return words.All(w => text.Contains(w, StringComparison.Ordinal));
        }).ToArray();
    }

    public static uint[] ScenarioCategories(uint expansion) => expansion switch {
        0 => [1, 2], 1 => [3, 4, 5], 2 => [6, 7], 3 => [8, 9, 10], 4 => [11, 12], 5 => [13, 14, 15], _ => [],
    };
}
