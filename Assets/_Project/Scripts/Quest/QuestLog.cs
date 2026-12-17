using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

// Runtime quest progress for the whole game. Lives on the village player next to PlayerInventory.
// The village (FarmLayout_WorkScene) stays loaded (only suspended) while a region is visited, so this subscribes in Awake, not
// OnEnable, and keeps counting events raised there (arriving in SpiritGridScene completes Q05).
// Any number of quests can be Active at once; the "current main quest" is just the first Active Main one.
// Progress only comes from QuestEvents (real gameplay successes) and travel arrivals; loading copies
// the saved values and never grants items, rewards or progress.
[DisallowMultipleComponent]
public sealed class QuestLog : MonoBehaviour
{
    public sealed class Entry
    {
        internal Entry(QuestDefinition definition)
        {
            Definition = definition;
            Progress = new int[definition.Objectives.Length];
        }

        public QuestDefinition Definition { get; }
        public QuestStatus Status { get; internal set; }
        internal int[] Progress { get; }
        public int ObjectiveCount => Progress.Length;
        public int GetProgress(int objective) => Progress[objective];
        public int GetRequired(int objective) => Mathf.Max(1, Definition.Objectives[objective].requiredAmount);
        public bool IsObjectiveDone(int objective) => Progress[objective] >= GetRequired(objective);
        // A quest without objectives (condition not implemented yet) never completes on its own.
        public bool AllObjectivesDone => Progress.Length > 0 && Enumerable.Range(0, Progress.Length).All(IsObjectiveDone);
        // A running sequential quest hides objectives whose turn has not come.
        public bool IsObjectiveVisible(int objective) =>
            !Definition.SequentialObjectives || Status != QuestStatus.Active || objective <= CurrentObjective;
        // First unfinished objective in data order, or -1.
        public int CurrentObjective
        {
            get
            {
                for (int i = 0; i < Progress.Length; i++) if (!IsObjectiveDone(i)) return i;
                return -1;
            }
        }
    }

    [SerializeField, Tooltip("Every quest of the game in display order (Q01 ... Q10).")]
    private QuestDefinition[] quests = new QuestDefinition[0];
    [SerializeField] private PlayerInventory inventory;
    [SerializeField] private PlayerWallet wallet;
    [Header("HUD (the former mission panel label)")]
    [SerializeField] private TMP_Text hudLabel;
    [SerializeField] private string noQuestText = "진행 중인 퀘스트가 없습니다.";
    [SerializeField] private string noQuestTip = "J 키로 퀘스트 목록을 볼 수 있습니다.";

    private readonly List<Entry> entries = new List<Entry>();
    private readonly Queue<(QuestEventType type, ItemDefinition item, string target)> pending =
        new Queue<(QuestEventType, ItemDefinition, string)>();
    private bool built, processing, subscribed;

    // Raised after any state or progress change (gameplay, load, new game).
    public event Action Changed;

    public IReadOnlyList<Entry> Entries { get { EnsureBuilt(); return entries; } }

    public Entry CurrentMain
    {
        get
        {
            EnsureBuilt();
            return entries.FirstOrDefault(e => e.Status == QuestStatus.Active && e.Definition.Category == QuestDefinition.QuestCategory.Main)
                ?? entries.FirstOrDefault(e => e.Status == QuestStatus.Active);
        }
    }

    // What the Tip panel shows: the current main quest's first unfinished objective.
    public string CurrentTip
    {
        get
        {
            Entry main = CurrentMain;
            if (main == null) return noQuestTip;
            int index = main.CurrentObjective;
            if (index < 0) return main.Definition.Description;
            QuestDefinition.Objective objective = main.Definition.Objectives[index];
            return string.IsNullOrWhiteSpace(objective.tip) ? objective.description : objective.tip;
        }
    }

    public bool SaveReferencesValid
    {
        get
        {
            if (inventory == null || wallet == null || quests == null || quests.Length == 0 || quests.Any(q => q == null)) return false;
            // Story quests registered by StarterStoryConfig count as part of the list (Q01 follows V02).
            QuestDefinition[] all = quests.Concat(StoryQuests().Where(q => !quests.Any(s => s.Id == q.Id))).ToArray();
            string[] ids = all.Select(q => q.Id).ToArray();
            if (ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct().Count() != ids.Length) return false;
            foreach (QuestDefinition quest in all)
            {
                string[] objectiveIds = quest.Objectives.Select(o => o != null ? o.id : null).ToArray();
                if (objectiveIds.Any(string.IsNullOrWhiteSpace) || objectiveIds.Distinct().Count() != objectiveIds.Length) return false;
                // By ID: progress is keyed by ID, and a scene's list may hold another asset of the same quest.
                if (quest.Prerequisites.Any(p => p == null || !ids.Contains(p.Id))) return false;
            }
            return true;
        }
    }

    // The HUD line: the current main quest's title and first unfinished objective.
    public string HudText
    {
        get
        {
            Entry main = CurrentMain;
            if (main == null) return noQuestText;
            int index = main.CurrentObjective;
            string line = index >= 0
                ? $"{main.Definition.Objectives[index].description} {main.GetProgress(index)} / {main.GetRequired(index)}"
                : "목표 준비 중";
            return $"<b>{main.Definition.Title}</b>\n<size=85%>{line}</size>";
        }
    }

    public QuestStatus GetStatus(string id)
    {
        Entry entry = Find(id);
        return entry != null ? entry.Status : QuestStatus.Locked;
    }

    public bool IsObjectiveDone(string questId, string objectiveId)
    {
        EnsureBuilt();
        Entry entry = Find(questId);
        if (entry == null || entry.Status == QuestStatus.Locked) return false;
        if (entry.Status == QuestStatus.Completed) return true;
        int index = Array.FindIndex(entry.Definition.Objectives, o => o != null && o.id == objectiveId);
        return index >= 0 && entry.IsObjectiveDone(index);
    }

    // The quest is running and this objective of it is not done yet. False if this log's quest has no such objective.
    public bool IsObjectivePending(string questId, string objectiveId)
    {
        EnsureBuilt();
        Entry entry = Find(questId);
        if (entry == null || entry.Status != QuestStatus.Active) return false;
        int index = Array.FindIndex(entry.Definition.Objectives, o => o != null && o.id == objectiveId);
        return index >= 0 && !entry.IsObjectiveDone(index);
    }

    // The quest is running and has not reached this objective yet. False if this log's quest has no such objective.
    public bool IsBeforeObjective(string questId, string objectiveId)
    {
        EnsureBuilt();
        Entry entry = Find(questId);
        if (entry == null || entry.Status != QuestStatus.Active) return false;
        int index = Array.FindIndex(entry.Definition.Objectives, o => o != null && o.id == objectiveId);
        return index >= 0 && entry.CurrentObjective < index;
    }

    // A running quest is waiting for this habitat right now (its current habitat objective accepts the id:
    // Q06 → rabbit, Q08 → any of its four). Used to pick the one discovery when an action completes several.
    public bool WantsHabitat(string habitatId)
    {
        EnsureBuilt();
        foreach (Entry entry in entries)
        {
            if (entry.Status != QuestStatus.Active) continue;
            QuestDefinition.Objective[] objectives = entry.Definition.Objectives;
            for (int i = 0; i < objectives.Length; i++)
            {
                QuestDefinition.Objective objective = objectives[i];
                if (objective == null || entry.IsObjectiveDone(i)) continue;
                if (entry.Definition.SequentialObjectives && i != entry.CurrentObjective) continue;
                if ((objective.eventType == QuestEventType.HabitatCompleted || objective.eventType == QuestEventType.HabitatPatternStanding)
                    && objective.Accepts(habitatId)) return true;
            }
        }
        return false;
    }

    private void Awake()
    {
        EnsureBuilt();
        ResetToInitial();
        // The village loads fresh for New Game and Load; a story line left from the previous run must not carry over.
        PlayerFeedback.ClearUntilClick();
        if (!SaveReferencesValid) Debug.LogWarning("QuestLog: 퀘스트 목록(ID·목표 ID·선행 퀘스트)과 인벤토리/지갑 연결을 확인해 주세요.", this);
        QuestEvents.Raised += OnQuestEvent;
        SceneTransitionService.Arrived += OnArrived;
        HabitatRecords.Restored += OnHabitatRecordsRestored;
        subscribed = true;
    }

    private void Start() => RefreshHud();

    private void OnDestroy()
    {
        if (!subscribed) return;
        QuestEvents.Raised -= OnQuestEvent;
        SceneTransitionService.Arrived -= OnArrived;
        HabitatRecords.Restored -= OnHabitatRecordsRestored;
    }

    private void EnsureBuilt()
    {
        if (built) return;
        built = true;
        entries.Clear();
        if (quests == null) return;
        foreach (QuestDefinition quest in quests)
            if (quest != null && Find(quest.Id) == null) entries.Add(new Entry(quest));
        // Story quests registered by data (Resources StarterStoryConfig) without editing the scene's list.
        // Listing one in the scene as well is harmless: each id is added once.
        StarterStoryConfig story = StarterStoryConfig.Instance;
        if (story == null) return;
        foreach (StarterStoryConfig.QuestInsert insert in story.Quests)
        {
            if (insert == null || insert.quest == null || Find(insert.quest.Id) != null) continue;
            int index = entries.FindIndex(e => e.Definition.Id == insert.insertBeforeId);
            entries.Insert(index >= 0 ? index : entries.Count, new Entry(insert.quest));
        }
    }

    private static IEnumerable<QuestDefinition> StoryQuests()
    {
        StarterStoryConfig story = StarterStoryConfig.Instance;
        if (story == null) yield break;
        foreach (StarterStoryConfig.QuestInsert insert in story.Quests)
            if (insert != null && insert.quest != null) yield return insert.quest;
    }

    private Entry Find(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (Entry entry in entries) if (entry.Definition.Id == id) return entry;
        return null;
    }

    // Quests without prerequisites start Active. Their start items are never granted here: the new-game
    // inventory (GameSaveSystem.NewGame / PlayerInventory starting items) already supplies the first quest.
    private void ResetToInitial()
    {
        pending.Clear();
        foreach (Entry entry in entries)
        {
            entry.Status = QuestStatus.Locked;
            Array.Clear(entry.Progress, 0, entry.Progress.Length);
        }
        ActivateEligible(grant: false, announce: false);
    }

    // ---- Gameplay progress ----

    private void OnArrived(Scene scene) => QuestEvents.Raise(QuestEventType.RegionEntered, null, scene.name);

    private void OnQuestEvent(QuestEventType type, ItemDefinition item, string target)
    {
        // Rewards change the inventory; listeners reacting to that must not re-enter the same pass.
        pending.Enqueue((type, item, target));
        if (processing) return;
        processing = true;
        try
        {
            while (pending.Count > 0)
            {
                var next = pending.Dequeue();
                Apply(next.type, next.item, next.target);
            }
        }
        finally { processing = false; }
    }

    private void Apply(QuestEventType type, ItemDefinition item, string target)
    {
        bool changed = false, completed = false;
        foreach (Entry entry in entries)
        {
            if (entry.Status != QuestStatus.Active) continue;
            QuestDefinition.Objective[] objectives = entry.Definition.Objectives;
            bool sequential = entry.Definition.SequentialObjectives;
            int current = entry.CurrentObjective;
            for (int i = 0; i < objectives.Length; i++)
            {
                QuestDefinition.Objective objective = objectives[i];
                if (objective == null || objective.eventType != type || entry.IsObjectiveDone(i)) continue;
                // Q06 teaches flower first, but either tile can start the pair. The final
                // objective still requires HabitatTracker to confirm adjacent tiles.
                if (sequential && i != current)
                {
                    bool earlyMushroom = entry.Definition.Id == "Q06"
                        && type == QuestEventType.EnvironmentTilePlaced
                        && current >= 0 && objectives[current].id == "place_flower"
                        && objective.id == "place_mushroom";
                    if (!earlyMushroom) continue;
                }
                if (objective.item != null && objective.item != item) continue;
                if (!objective.Accepts(target)) continue; // Target filter and excluded targets.
                int next = type == QuestEventType.HabitatCompleted
                    ? RecordedHabitatProgress(entry, i, objective)
                    : Mathf.Min(entry.GetRequired(i), entry.Progress[i] + 1);
                if (next == entry.Progress[i]) continue;
                entry.Progress[i] = next;
                changed = true;
                if (entry.IsObjectiveDone(i))
                    PlayerFeedback.Toast($"퀘스트 목표 완료: {objective.description} {entry.Progress[i]} / {entry.GetRequired(i)}");
            }
            if (entry.AllObjectivesDone)
            {
                Complete(entry);
                completed = true;
            }
            else if (sequential && entry.CurrentObjective != current)
                PlayerFeedback.NotifyUntilClick(objectives[entry.CurrentObjective].startMessage);
        }
        // Quests unlocked by this event start only now, so the same event never counts for them.
        if (completed) ActivateEligible(grant: true, announce: true);
        if (changed) NotifyChanged();
    }

    private void Complete(Entry entry)
    {
        QuestDefinition quest = entry.Definition;
        entry.Status = QuestStatus.Completed;
        GrantItems(quest.RewardItems, quest);
        if (quest.RewardGold > 0 && !wallet.AddGold(quest.RewardGold))
            Debug.LogWarning($"{quest.Id} 골드 보상을 지급하지 못했습니다(골드 한도).", this);
        Debug.Log($"퀘스트 완료: {quest.Id} {quest.Title}", this);
        AudioManager.Play(GameSfx.QuestComplete);
        PlayerFeedback.Toast($"퀘스트 완료: {quest.Title}");
    }

    private void ActivateEligible(bool grant, bool announce)
    {
        List<Entry> started = null;
        foreach (Entry entry in entries)
        {
            if (entry.Status != QuestStatus.Locked || entry.Definition.ManualStart) continue;
            if (!entry.Definition.Prerequisites.All(p => p != null && GetStatus(p.Id) == QuestStatus.Completed)) continue;
            entry.Status = QuestStatus.Active;
            Array.Clear(entry.Progress, 0, entry.Progress.Length);
            if (grant) (started ??= new List<Entry>()).Add(entry);
            if (announce)
            {
                Debug.Log($"새 퀘스트: {entry.Definition.Id} {entry.Definition.Title}", this);
                // Waits for a completion jingle played just before (AudioLibrary.questStartAfterCompleteDelay).
                AudioManager.Play(GameSfx.QuestStart);
                PlayerFeedback.Toast($"새 퀘스트: {entry.Definition.Title}");
                if (entry.Definition.StartMessageUntilClick) PlayerFeedback.NotifyUntilClick(entry.Definition.StartMessage);
                else PlayerFeedback.Toast(entry.Definition.StartMessage);
            }
            if (grant) GrantItems(entry.Definition.StartItems, entry.Definition);
        }
        // A quest started during play picks up habitats already revealed (records are current here; loads sync
        // later, in OnHabitatRecordsRestored, once the saved records are back).
        if (started != null) SyncHabitatObjectives(started);
        // After play activation, a load or a new game: a transition quest left Active (e.g. Q07), or one whose
        // objectives are already done, finishes next frame.
        ScheduleDueQuests();
    }

    // ---- Habitat objectives (HabitatCompleted with no single target, e.g. Q08 "any two") ----

    // Load / new game: HabitatRecords.Restore runs after RestoreState, so the habitat count is re-read here.
    // A save stuck before this existed (habitats revealed, Q08 still 0/2) catches up the same way.
    private void OnHabitatRecordsRestored()
    {
        if (SyncHabitatObjectives(entries)) NotifyChanged();
        ScheduleDueQuests();
    }

    // Progress = distinct revealed habitats the objective accepts (each id once; excluded ids never).
    // Only raises progress, never lowers it, and never past the required amount.
    private static int RecordedHabitatProgress(Entry entry, int index, QuestDefinition.Objective objective)
    {
        int count = HabitatRecords.Discovered.Count(objective.Accepts);
        return Mathf.Min(entry.GetRequired(index), Mathf.Max(entry.GetProgress(index), count));
    }

    private static bool SyncHabitatObjectives(IEnumerable<Entry> candidates)
    {
        bool changed = false;
        foreach (Entry entry in candidates)
        {
            if (entry.Status != QuestStatus.Active) continue;
            QuestDefinition.Objective[] objectives = entry.Definition.Objectives;
            for (int i = 0; i < objectives.Length; i++)
            {
                QuestDefinition.Objective objective = objectives[i];
                if (objective == null || objective.eventType != QuestEventType.HabitatCompleted) continue;
                if (entry.Definition.SequentialObjectives && i != entry.CurrentObjective) continue;
                int value = RecordedHabitatProgress(entry, i, objective);
                if (value == entry.Progress[i]) continue;
                entry.Progress[i] = value;
                changed = true;
            }
        }
        return changed;
    }

    // ---- Completion outside a gameplay event: transition quests (CompleteOnStart) and synced objectives ----

    private bool dueScheduled;

    private void ScheduleDueQuests()
    {
        if (dueScheduled || !entries.Any(IsDue)) return;
        dueScheduled = true;
        // Next frame, not this one: the "새 퀘스트" notice and sound of the start come first.
        // Runs from a scene-independent object, because the village is suspended while the forest is visited.
        QuestDeferredStep.NextFrame(CompleteDueQuests);
    }

    private static bool IsDue(Entry entry) =>
        entry.Status == QuestStatus.Active && (entry.Definition.CompleteOnStart || entry.AllObjectivesDone);

    private void CompleteDueQuests()
    {
        if (this == null) return; // The village was unloaded in between (main menu).
        dueScheduled = false;
        if (processing)
        {
            ScheduleDueQuests();
            return;
        }
        List<Entry> due = entries.Where(IsDue).ToList();
        if (due.Count == 0) return;
        processing = true;
        try
        {
            foreach (Entry entry in due)
            {
                // Transition placeholders count as done, so a later save holds a consistent Completed quest.
                for (int i = 0; i < entry.ObjectiveCount; i++) entry.Progress[i] = entry.GetRequired(i);
                Complete(entry);
            }
            // Same as a gameplay completion: the next quest starts with its notice and start items.
            ActivateEligible(grant: true, announce: true);
            NotifyChanged();
            // Events that arrived while this ran are applied now, as OnQuestEvent would.
            while (pending.Count > 0)
            {
                var next = pending.Dequeue();
                Apply(next.type, next.item, next.target);
            }
        }
        finally { processing = false; }
    }

    private void GrantItems(QuestDefinition.ItemGrant[] grants, QuestDefinition quest)
    {
        foreach (QuestDefinition.ItemGrant grant in grants)
        {
            if (grant == null || grant.item == null || grant.quantity <= 0) continue;
            if (inventory != null && inventory.AddItem(grant.item, grant.quantity))
                PlayerFeedback.Toast($"{grant.item.DisplayName} {grant.quantity}개를 받았습니다.");
            else Debug.LogWarning($"{quest.Id}: {grant.item.DisplayName} {grant.quantity}개를 지급하지 못했습니다.", this);
        }
    }

    private void NotifyChanged()
    {
        RefreshHud();
        try { Changed?.Invoke(); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    private void RefreshHud()
    {
        if (hudLabel != null) hudLabel.text = HudText;
    }

    // ---- Save / load ----

    public GameSaveData.QuestSaveState[] CaptureState()
    {
        EnsureBuilt();
        return entries.Select(entry => new GameSaveData.QuestSaveState
        {
            id = entry.Definition.Id,
            state = entry.Status,
            objectives = entry.Definition.Objectives.Select((objective, i) =>
                new GameSaveData.ObjectiveSaveState { id = objective.id, progress = entry.Progress[i] }).ToArray()
        }).ToArray();
    }

    // Checked before any gameplay state changes. Unknown quest / objective IDs are rejected like unknown
    // item IDs; quests missing from the save (added later) are allowed and load as Locked.
    public bool TryValidateState(GameSaveData.QuestSaveState[] saved, out string error)
    {
        EnsureBuilt();
        error = null;
        if (saved == null || saved.Length == 0) return true;
        if (saved.Any(s => s == null || string.IsNullOrWhiteSpace(s.id)) || saved.Select(s => s.id).Distinct().Count() != saved.Length)
            return Fail("퀘스트 ID 누락/중복", out error);
        var byId = saved.ToDictionary(s => s.id);
        foreach (GameSaveData.QuestSaveState state in saved)
        {
            Entry entry = Find(state.id);
            if (entry == null) return Fail($"저장 파일의 퀘스트({state.id})가 현재 퀘스트 목록에 없습니다.", out error);
            if (!Enum.IsDefined(typeof(QuestStatus), state.state)) return Fail("퀘스트 상태 오류", out error);
            var objectives = state.objectives ?? new GameSaveData.ObjectiveSaveState[0];
            if (objectives.Any(o => o == null || string.IsNullOrWhiteSpace(o.id)) || objectives.Select(o => o.id).Distinct().Count() != objectives.Length)
                return Fail("퀘스트 목표 ID 누락/중복", out error);
            foreach (GameSaveData.ObjectiveSaveState objective in objectives)
            {
                if (entry.Definition.RetiredObjectiveIds.Contains(objective.id)) continue;
                int index = Array.FindIndex(entry.Definition.Objectives, o => o.id == objective.id);
                if (index < 0) return Fail($"저장 파일의 퀘스트 목표({state.id}/{objective.id})가 현재 데이터에 없습니다.", out error);
                if (objective.progress < 0 || objective.progress > entry.GetRequired(index)) return Fail("퀘스트 진행도 오류", out error);
            }
            // A prerequisite missing from an older save counts as done when it is one of the "assume completed" intros.
            if (state.state != QuestStatus.Locked && entry.Definition.Prerequisites.Any(p =>
                    !byId.TryGetValue(p.Id, out GameSaveData.QuestSaveState before)
                        ? !p.AssumeCompletedInOlderSaves
                        : before.state != QuestStatus.Completed))
                return Fail("퀘스트 진행 순서 오류", out error);
        }
        return true;
    }

    private static bool Fail(string message, out string error)
    {
        error = message;
        return false;
    }

    // Load / new game only: states and counts are copied as saved. No start items, rewards or notices.
    public void RestoreState(GameSaveData.QuestSaveState[] saved)
    {
        EnsureBuilt();
        // A story line still waiting for its click belongs to the run being replaced.
        PlayerFeedback.ClearUntilClick();
        if (saved == null || saved.Length == 0)
        {
            ResetToInitial();
            NotifyChanged();
            return;
        }
        pending.Clear();
        foreach (Entry entry in entries)
        {
            entry.Status = QuestStatus.Locked;
            Array.Clear(entry.Progress, 0, entry.Progress.Length);
        }
        // A quest added after this save was written but marked "assume completed" (story intros such as V00/P01)
        // loads as done, so an older run continues where it was instead of replaying them.
        foreach (Entry entry in entries)
        {
            if (!entry.Definition.AssumeCompletedInOlderSaves || saved.Any(s => s != null && s.id == entry.Definition.Id)) continue;
            entry.Status = QuestStatus.Completed;
            for (int i = 0; i < entry.ObjectiveCount; i++) entry.Progress[i] = entry.GetRequired(i);
        }
        foreach (GameSaveData.QuestSaveState state in saved)
        {
            Entry entry = Find(state.id);
            entry.Status = state.state;
            // An objective added after this quest was completed in the save counts as done.
            if (state.state == QuestStatus.Completed)
                for (int i = 0; i < entry.ObjectiveCount; i++) entry.Progress[i] = entry.GetRequired(i);
            foreach (GameSaveData.ObjectiveSaveState objective in state.objectives ?? new GameSaveData.ObjectiveSaveState[0])
            {
                int index = Array.FindIndex(entry.Definition.Objectives, o => o.id == objective.id);
                if (index >= 0) entry.Progress[index] = objective.progress;
            }
        }
        // A quest added to the data after this save was written opens quietly; nothing is granted.
        ActivateEligible(grant: false, announce: false);
        NotifyChanged();
    }

    // ---- Story ----

    // Starts a Manual Start quest (QuestDefinition.ManualStart) once its prerequisites are complete, with the
    // usual start toast and start items. False when it is unknown, already started or still blocked.
    public bool StartManual(string id)
    {
        EnsureBuilt();
        Entry entry = Find(id);
        if (entry == null || entry.Status != QuestStatus.Locked || processing) return false;
        if (!entry.Definition.Prerequisites.All(p => p != null && GetStatus(p.Id) == QuestStatus.Completed)) return false;
        entry.Status = QuestStatus.Active;
        Array.Clear(entry.Progress, 0, entry.Progress.Length);
        Debug.Log($"새 퀘스트: {entry.Definition.Id} {entry.Definition.Title}", this);
        AudioManager.Play(GameSfx.QuestStart);
        PlayerFeedback.Toast($"새 퀘스트: {entry.Definition.Title}");
        if (entry.Definition.StartMessageUntilClick) PlayerFeedback.NotifyUntilClick(entry.Definition.StartMessage);
        else PlayerFeedback.Toast(entry.Definition.StartMessage);
        GrantItems(entry.Definition.StartItems, entry.Definition);
        SyncHabitatObjectives(new[] { entry });
        ScheduleDueQuests();
        NotifyChanged();
        return true;
    }

    // The objective an Active quest is on: the first unfinished one (sequential or not). Null when the quest is
    // not Active or has nothing left.
    public string CurrentObjectiveId(string questId)
    {
        EnsureBuilt();
        Entry entry = Find(questId);
        if (entry == null || entry.Status != QuestStatus.Active) return null;
        for (int i = 0; i < entry.ObjectiveCount; i++)
            if (!entry.IsObjectiveDone(i)) return entry.Definition.Objectives[i].id;
        return null;
    }

    // ---- Development ----

    // DEV Ctrl+] (DesignerGameplayHud, DEV on only): one step of the current main quest, through the same steps a
    // gameplay event takes in Apply: +1 on the first unfinished objective (a count objective, e.g. Q08 0/2, moves
    // by one), the same toasts, and on the last step Complete + the normal next-quest start. Only quest progress
    // changes: habitat records, items and facilities are never faked. Transition quests (Complete On Start) and
    // quests already due finish through CompleteDueQuests, so this leaves them alone and nothing completes twice.
    public bool DebugAdvanceCurrentMain()
    {
        Entry main = CurrentMain;
        if (main == null || processing)
        {
            Debug.Log("[DEV] 진행할 퀘스트가 없습니다.", this);
            return false;
        }
        if (main.Definition.CompleteOnStart || main.AllObjectivesDone)
        {
            Debug.Log($"[DEV] {main.Definition.Id}는 자동 완료 대기 중입니다.", this);
            return false;
        }
        QuestDefinition.Objective[] objectives = main.Definition.Objectives;
        int index = -1;
        for (int i = 0; i < objectives.Length; i++)
            if (!main.IsObjectiveDone(i)) { index = i; break; }
        if (index < 0) return false;
        processing = true;
        try
        {
            bool sequential = main.Definition.SequentialObjectives;
            int current = main.CurrentObjective;
            main.Progress[index] = Mathf.Min(main.GetRequired(index), main.Progress[index] + 1);
            QuestDefinition.Objective objective = objectives[index];
            Debug.Log($"[DEV 퀘스트 진행] {main.Definition.Id} {objective?.id} {main.Progress[index]} / {main.GetRequired(index)}", this);
            if (main.IsObjectiveDone(index))
                PlayerFeedback.Toast($"퀘스트 목표 완료: {objective?.description} {main.Progress[index]} / {main.GetRequired(index)}");
            if (main.AllObjectivesDone)
            {
                Complete(main);
                ActivateEligible(grant: true, announce: true);
            }
            else if (sequential && main.CurrentObjective != current)
                PlayerFeedback.NotifyUntilClick(objectives[main.CurrentObjective].startMessage);
            NotifyChanged();
            return true;
        }
        finally { processing = false; }
    }

    // MissionDebugCube: finish the current main quest as if its objectives were done (rewards included).
    public void DebugCompleteCurrentMain()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Entry main = CurrentMain;
        if (main == null || processing)
        {
            Debug.Log("[개발용] 완료할 진행 중 퀘스트가 없습니다.", this);
            return;
        }
        processing = true;
        try
        {
            for (int i = 0; i < main.ObjectiveCount; i++) main.Progress[i] = main.GetRequired(i);
            Complete(main);
            ActivateEligible(grant: true, announce: true);
            NotifyChanged();
            Debug.Log($"[개발용 퀘스트 완료] {main.Definition.Id} {main.Definition.Title}", this);
        }
        finally { processing = false; }
#endif
    }
}
