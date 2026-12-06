using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game;
using Gratis.Rendering;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace Gratis.Controllers;

/// <summary>
/// What a quest opens up besides its item rewards: classes and jobs, duties, actions, emotes, system features, and
/// the quests that need it (ported from Quest Atlas). Built from the Quest sheet; the reverse "leads to" index is
/// built once.
/// </summary>
internal static class QuestUnlocks {
    // System features the game data does not describe, matched by English quest name (from Quest Atlas's catalog).
    private static readonly Dictionary<string, string> Features = new(StringComparer.OrdinalIgnoreCase) {
        ["Simply the Hest"] = "Guildhests",
        ["An Ill-conceived Venture"] = "Retainers",
        ["If I Had a Glamour"] = "Glamours",
        ["It Could Happen to You"] = "The Gold Saucer",
        ["My Little Chocobo"] = "Chocobo mount",
        ["My Feisty Little Chocobo"] = "Chocobo companion",
        ["Forging the Spirit"] = "Materia melding",
        ["Gone to Pieces"] = "Desynthesis",
        ["Beauty Is Only Scale Deep"] = "Aesthetician (change hairstyle)",
        ["Let the Hunt Begin"] = "The Hunt (A Realm Reborn)",
        ["A Pup No Longer"] = "PvP",
        ["Squadron and Commander"] = "Adventurer Squadrons",
        ["Keeping Up with the Aliapohs"] = "Wondrous Tails",
        ["The Rise and Fall of Gentlemen"] = "Hildibrand Adventures",
        ["A Relic Reborn"] = "Zodiac relic weapons",
        ["Arms Wide Open"] = "Custom Deliveries (Zhloe Aliapoh)",
        ["And We Shall Call It Eureka"] = "Eureka",
        ["Precious Reclamation"] = "Doman Enclave reconstruction",
        ["Hail to the Queen"] = "Save the Queen (Bozja)",
        ["Seeking Sanctuary"] = "Island Sanctuary",
    };

    private static Dictionary<uint, List<uint>>? followUps;
    private static readonly Dictionary<uint, int> DownstreamCache = [];

    public static IReadOnlyList<QuestLogUnlock> Unlocks(Quest quest) {
        var result = new List<QuestLogUnlock>();
        if (quest.ClassJobUnlock.RowId != 0 && quest.ClassJobUnlock.ValueNullable is { } job)
            result.Add(new("Class / job", Title(job.Name.ExtractText()), UnlockCatalog.JobIcon(job.RowId)));
        if (quest.InstanceContentUnlock.RowId != 0)
            result.Add(new("Duty", DutyName(quest.InstanceContentUnlock), 0));
        if (quest.EmoteReward.RowId != 0 && quest.EmoteReward.ValueNullable is { } emote)
            result.Add(new("Emote", emote.Name.ExtractText(), emote.Icon));
        if (quest.ActionReward.RowId != 0 && quest.ActionReward.ValueNullable is { } action)
            result.Add(new("Action", action.Name.ExtractText(), action.Icon));
        foreach (var reference in quest.GeneralActionReward)
            if (reference.RowId != 0 && reference.ValueNullable is { } general)
                result.Add(new("Action", general.Name.ExtractText(), (uint)Math.Max(0, general.Icon)));
        if (quest.OtherReward.RowId != 0 && quest.OtherReward.ValueNullable is { } other
            && other.Name.ExtractText() is { Length: > 0 } otherName)
            result.Add(new("Unlock", otherName, other.Icon));
        var english = Service.DataManager.GetExcelSheet<Quest>(ClientLanguage.English).GetRowOrDefault(quest.RowId);
        if (english is { } row && Features.TryGetValue(row.Name.ExtractText(), out var feature))
            result.Add(new("Feature", feature, 0));
        return result;
    }

    /// <summary>Quests that list this one as a prerequisite, by level then name.</summary>
    public static IReadOnlyList<QuestLogLink> LeadsTo(uint questId) {
        var sheet = Service.DataManager.GetExcelSheet<Quest>();
        return FollowUps(sheet).GetValueOrDefault(questId)?
            .Select(id => sheet.GetRow(id))
            .Select(q => new QuestLogLink(q.RowId, q.Name.ExtractText(), q.ClassJobLevel[0]))
            .OrderBy(q => q.Level).ThenBy(q => q.Name, StringComparer.CurrentCulture)
            .ToArray() ?? [];
    }

    /// <summary>How many quests sit somewhere after this one in the prerequisite graph.</summary>
    public static int Downstream(uint questId) {
        lock (DownstreamCache) return DownstreamLocked(questId);
    }

    private static int DownstreamLocked(uint questId) {
        if (DownstreamCache.TryGetValue(questId, out var count))
            return count;
        var index = FollowUps(Service.DataManager.GetExcelSheet<Quest>());
        var seen = new HashSet<uint>();
        var queue = new Queue<uint>([questId]);
        while (queue.TryDequeue(out var id))
            foreach (var next in index.GetValueOrDefault(id) ?? [])
                if (seen.Add(next))
                    queue.Enqueue(next);
        return DownstreamCache[questId] = seen.Count;
    }

    private static readonly object FollowUpsLock = new();

    // Called from the framework update, the draw thread and the unlock browser's background index.
    private static Dictionary<uint, List<uint>> FollowUps(ExcelSheet<Quest> sheet) {
        lock (FollowUpsLock) return FollowUpsLocked(sheet);
    }

    private static Dictionary<uint, List<uint>> FollowUpsLocked(ExcelSheet<Quest> sheet) {
        if (followUps != null)
            return followUps;
        var index = new Dictionary<uint, List<uint>>();
        foreach (var quest in sheet) {
            if (quest.Name.IsEmpty)
                continue;
            foreach (var previous in quest.PreviousQuest)
                if (previous.RowId != 0 && previous.RowId != quest.RowId) {
                    if (!index.TryGetValue(previous.RowId, out var list))
                        index[previous.RowId] = list = [];
                    list.Add(quest.RowId);
                }
        }
        return followUps = index;
    }

    private static string DutyName(RowRef<InstanceContent> instance) {
        var name = instance.ValueNullable?.ContentFinderCondition.ValueNullable?.Name.ExtractText();
        return string.IsNullOrEmpty(name) ? $"Duty #{instance.RowId}" : Title(name);
    }

    private static string Title(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];
}
