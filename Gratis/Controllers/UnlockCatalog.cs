using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FFXIVClientStructs.FFXIV.Client.Game;
using Gratis.Rendering;
using Lumina.Excel.Sheets;

namespace Gratis.Controllers;

/// <summary>
/// Every unlock any quest grants (from <see cref="QuestUnlocks"/>), with the quests that grant it, and the route of
/// unfinished quests leading to one (ported from Quest Atlas's planner). The index is built once in the background.
/// </summary>
public static class UnlockCatalog {
    public sealed record Entry(QuestLogUnlock Unlock, string Section, uint[] Quests, uint Icon, ushort Level,
        string FirstQuest);

    // The blue quest marker the game uses for quests that unlock content or features.
    public const uint FeatureQuestIcon = 71141;

    // A quest's "available" map marker. EventIconType holds the base of the icon range, which is a placeholder
    // image; the available marker is the next icon (71001 main story, 71021 side quest, 71141 unlock quest).
    public static uint JobIcon(uint classJob) => 62100 + classJob;

    // For the panel's rows: a class or job quest shows its job's icon, any other quest its map marker.
    public static uint RowIcon(Quest quest) =>
        quest.ClassJobRequired.RowId != 0 ? JobIcon(quest.ClassJobRequired.RowId) : MarkerIcon(quest);

    public static uint MarkerIcon(Quest quest) =>
        quest.EventIconType.ValueNullable?.MapIconAvailable is { } first and not 0 ? first + 1 : FeatureQuestIcon;

    // Section order in the panel; duty types the list does not name (Guildhests, PvP...) go with "Duties".
    private static readonly string[] Sections =
        ["Class / job", "Feature", "Dungeons", "Trials", "Raids", "Duties", "Action", "Emote", "Other"];

    public static int Order(string section) =>
        Array.IndexOf(Sections, section) is var i and >= 0 ? i : Array.IndexOf(Sections, "Duties");

    private static Task<Entry[]>? index;

    /// <summary>The index, or null while it is still being built (or failed: see <see cref="Failed"/>).</summary>
    public static Entry[]? Entries {
        get {
            index ??= Task.Run(Build);
            return index.IsCompletedSuccessfully ? index.Result : null;
        }
    }

    public static bool Failed => index?.IsFaulted == true;

    public static string Key(Entry entry) => entry.Unlock.Kind + "|" + entry.Unlock.Name;

    public sealed record Next(Entry Entry, uint Quest, string QuestName, bool Accepted, PlaceEntry? Giver);

    private static (string Key, double Time, Next? Value) next;

    /// <summary>
    /// The tracked unlock's next quest and where its giver stands, rechecked every 2 s (the route only changes when a
    /// quest is accepted or turned in). Tracking stops once the unlock is done.
    /// </summary>
    public static Next? Tracked(MapDrawingConfig config, double now) {
        var key = config.TrackedUnlock;
        if (key.Length == 0 || Entries is not { } entries)
            return null;
        if (next.Key == key && now - next.Time < 2)
            return next.Value;
        Next? value = null;
        if (entries.FirstOrDefault(e => Key(e) == key) is not { } entry || entry.Quests.Any(Done)) {
            config.TrackedUnlock = "";
            MapDrawContext.Current.SaveConfig();
        }
        else if (ClosestRoute(entry) is [var first, ..]
            && Service.DataManager.GetExcelSheet<Quest>().GetRowOrDefault(first) is { } quest) {
            var giver = quest.IssuerLocation.ValueNullable is { } level && level.Map.ValueNullable is { } map
                && float.IsFinite(level.X) && float.IsFinite(level.Z)
                ? new PlaceEntry($"unlock-track:{first}", PlaceKind.Quest, quest.Name.ExtractText(), entry.Unlock.Name,
                    map.RowId, map.TerritoryType.RowId, new global::System.Numerics.Vector2(level.X, level.Z)) {
                    QuestRowId = first, Icon = MarkerIcon(quest),
                }
                : null;
            value = new(entry, first, quest.Name.ExtractText(), Accepted(first), giver);
        }
        next = (key, now, value);
        return value;
    }

    public static bool Done(uint id) =>
        Service.DataManager.GetExcelSheet<Quest>().GetRowOrDefault(id) is { } row && Service.UnlockState.IsQuestCompleted(row);

    public static unsafe bool Accepted(uint id) {
        var manager = QuestManager.Instance();
        return manager != null && manager->IsQuestAccepted((ushort)(id - 65536));
    }

    /// <summary>The route to whichever granting quest is closest: unfinished quests, prerequisites first.</summary>
    public static List<uint>? ClosestRoute(Entry entry) =>
        entry.Quests.Select(Route).OrderBy(r => r == null ? 1 : 0).ThenBy(r => r?.Count ?? 0).First();

    // Unfinished quests needed for this one (itself last); null if it cannot be reached. Where any one of several
    // prerequisites will do, the shortest branch is taken.
    public static List<uint>? Route(uint id) {
        var sheet = Service.DataManager.GetExcelSheet<Quest>();
        var memo = new Dictionary<uint, HashSet<uint>?>();
        var visiting = new HashSet<uint>();

        HashSet<uint>? Resolve(uint quest) {
            if (memo.TryGetValue(quest, out var cached))
                return cached;
            if (Done(quest))
                return memo[quest] = [];
            if (Accepted(quest))
                return memo[quest] = [quest];
            if (!visiting.Add(quest) || sheet.GetRowOrDefault(quest) is not { } row)
                return null;
            HashSet<uint>? result = Locked(row) ? null : [];
            var previous = row.PreviousQuest.Select(r => r.RowId).Where(r => r != 0 && r != quest).ToArray();
            if (result != null && previous.Length > 0) {
                if (row.PreviousQuestJoin == 2)
                    result = previous.Select(Resolve).Where(s => s != null).OrderBy(s => s!.Count).FirstOrDefault()
                        is { } best ? [.. best] : null;
                else
                    foreach (var p in previous)
                        if (Resolve(p) is { } sub) result!.UnionWith(sub);
                        else { result = null; break; }
            }
            result?.Add(quest);
            visiting.Remove(quest);
            return memo[quest] = result;
        }

        bool Locked(Quest row) {
            var locks = row.QuestLock.Select(r => r.RowId).Where(r => r != 0).ToArray();
            var done = locks.Count(Done);
            return locks.Length > 0 && (row.QuestLockJoin == 1 ? done == locks.Length : done > 0);
        }

        // ponytail: ordered by level then id, not a full topological sort; prerequisites are almost always lower level.
        return Resolve(id)?.Select(q => sheet.GetRow(q)).OrderBy(q => q.ClassJobLevel[0]).ThenBy(q => q.RowId)
            .Select(q => q.RowId).ToList();
    }

    private static Entry[] Build() {
        var granted = new Dictionary<(string, string), (QuestLogUnlock Unlock, List<Quest> Quests)>();
        foreach (var quest in Service.DataManager.GetExcelSheet<Quest>()) {
            if (quest.Name.IsEmpty)
                continue;
            foreach (var unlock in QuestUnlocks.Unlocks(quest)) {
                if (!granted.TryGetValue((unlock.Kind, unlock.Name), out var entry))
                    granted[(unlock.Kind, unlock.Name)] = entry = (unlock, []);
                entry.Quests.Add(quest);
            }
        }
        return granted.Values.Select(g => {
            var quests = g.Quests.OrderBy(q => q.ClassJobLevel[0]).ToArray();
            var first = quests[0];
            var icon = g.Unlock.Icon != 0 ? g.Unlock.Icon : FeatureQuestIcon;
            return new Entry(g.Unlock, Section(first, g.Unlock), quests.Select(q => q.RowId).ToArray(), icon,
                first.ClassJobLevel[0], first.Name.ExtractText());
        }).OrderBy(e => e.Level).ThenBy(e => e.Unlock.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    // Duties are split by their duty finder type (Dungeons, Trials, Raids...).
    private static string Section(Quest quest, QuestLogUnlock unlock) => unlock.Kind switch {
        "Duty" => quest.InstanceContentUnlock.ValueNullable?.ContentFinderCondition.ValueNullable?.ContentType
            .ValueNullable?.Name.ExtractText() is { Length: > 0 } type ? type : "Duties",
        "Unlock" => "Other",
        var kind => kind,
    };
}
