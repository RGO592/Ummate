using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using L = StoryDialogue.Line;

// The opening life tutorial after the forest (V01~F20), on top of the existing systems:
//   V02 "첫 실습을 위한 준비" (shop_supplies / guild_tools, any order) → Q01 밭 → Q02 첫 농사 → Q05 판매·씨앗 구매
//   → P01 "첫 물약" → Q06 (ecosystem).
// Progress lives in QuestLog (saved); this only plays the talks, grants the first supplies and drives hints.
// It never blocks movement or scene travel: a wrong order only gets a line or a hint.
public sealed class StarterStoryDirector : MonoBehaviour
{
    private const string VillageScene = "FarmLayout_WorkScene";
    private const string StoreScene = "StoreScene";
    private const string Prep = "V02", Field = "Q01", Farming = "Q02", Trade = "Q05", Potion = "P01";

    private StarterStoryConfig config;
    private Scene village;
    private QuestLog log;
    private PlayerInventory inventory;
    private PlayerWallet wallet;
    private GameplayUI villageUi;
    private PlayerFeedbackUI feedbackUi;
    private GuideCatPrompt cat;
    private Transform player;
    private int propsForScene = -1;
    private GameDay villageDay;
    private readonly List<StoryInteractable> weeds = new List<StoryInteractable>();

    private bool storyRunning;
    private bool catMissingWarned;
    private float villageIdle;
    private const string HouseSeenFlag = "V03_house";
    private bool pendingReadyNotice;
    private readonly HashSet<string> fieldLinesShown = new HashSet<string>();
    private bool? preparationShown;

    // Objective states one frame back, so a gameplay event can tell whether it was the one the story waited for
    // (QuestLog handles the same event first).
    private bool placePending, plantPending, waterPending, harvestPending, sellPending, buyPending;
    private bool brewOrangePending;

    private FarmPlot growingPlot;
    private float growthLeft;

    private string Guide => config.GuideName;
    private string Me => config.PlayerName;
    private string Shop => config.ShopkeeperName;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (StarterStoryConfig.Instance == null || FindAnyObjectByType<StarterStoryDirector>() != null) return;
        var root = new GameObject("StarterStoryDirector");
        DontDestroyOnLoad(root);
        root.AddComponent<StarterStoryDirector>();
    }

    private void Awake() => config = StarterStoryConfig.Instance;

    private void OnEnable()
    {
        StoryFlags.Restored += RestoreWeeds;
        SceneTransitionService.Arrived += OnArrived;
        QuestEvents.Raised += OnQuestEvent;
        FarmPlot.Watered += OnWatered;
        HouseDoorInteractable.BeforeSleep = OnHouseDoor;
        GameSaveSystem.SaveBlocker = SaveBlocked;
    }

    private void OnDisable()
    {
        StoryFlags.Restored -= RestoreWeeds;
        UnbindWeeds();
        propsForScene = -1;
        SceneTransitionService.Arrived -= OnArrived;
        QuestEvents.Raised -= OnQuestEvent;
        FarmPlot.Watered -= OnWatered;
        if (HouseDoorInteractable.BeforeSleep == OnHouseDoor) HouseDoorInteractable.BeforeSleep = null;
        if (GameSaveSystem.SaveBlocker == SaveBlocked) GameSaveSystem.SaveBlocker = null;
        if (cat != null) cat.TalkRequested -= OnCatTalk;
    }

    // ---- Binding to the loaded village ----

    private bool Bind()
    {
        Scene scene = SceneManager.GetSceneByName(VillageScene);
        if (!scene.IsValid() || !scene.isLoaded)
        {
            log = null;
            return false;
        }
        if (log == null || village != scene)
        {
            village = scene;
            log = GameplayUI.Local<QuestLog>(scene);
            inventory = GameplayUI.Local<PlayerInventory>(scene);
            wallet = GameplayUI.Local<PlayerWallet>(scene);
            villageUi = GameplayUI.Local<GameplayUI>(scene);
            feedbackUi = GameplayUI.Local<PlayerFeedbackUI>(scene);
            player = SceneTransitionService.FindPlayerRoot(scene);
            preparationShown = null;
        }
        GuideCatPrompt found = GameplayUI.Local<GuideCatPrompt>(scene);
        if (found != cat)
        {
            if (cat != null) cat.TalkRequested -= OnCatTalk;
            cat = found;
            if (cat != null) cat.TalkRequested += OnCatTalk;
        }
        if (cat == null && !catMissingWarned)
        {
            catMissingWarned = true;
            Debug.LogWarning($"StarterStoryDirector: {VillageScene}에 GuideCatPrompt가 없어 협회 도구 지급(V06)을 진행할 수 없습니다.");
        }
        return log != null && inventory != null;
    }

    private bool Busy => storyRunning || StoryDialogue.IsOpen;
    private bool VillageActive => SceneManager.GetActiveScene() == village;
    private QuestStatus Status(string id) => log.GetStatus(id);
    private bool Done(string quest, string objective) => log.GetStatus(quest) == QuestStatus.Completed || log.IsObjectiveDone(quest, objective);
    private bool At(string quest, string objective) => log.CurrentObjectiveId(quest) == objective;

    private void Update()
    {
        if (config == null || !Bind()) return;
        if (propsForScene != village.handle)
        {
            propsForScene = village.handle;
            BindVillageProps();
        }

        // V01 without a forest arrival (no tutorial in this run): a new game left standing in the village.
        bool idle = VillageActive && !Busy && !PrologueSequence.IsPlaying && !SceneTransitionService.IsTraveling &&
                    Status(Prep) == QuestStatus.Locked && log.CurrentMain == null && Time.timeScale > 0;
        villageIdle = idle ? villageIdle + Time.unscaledDeltaTime : 0;
        if (idle && villageIdle >= config.ArrivalFallbackSeconds) Run(Arrival());

        UpdatePreparation();
        if (VillageActive && !Busy && Status(Prep) == QuestStatus.Active) CheckFieldApproach();
        if (pendingReadyNotice && VillageActive && !Busy) ShowReadyNotice();
        UpdateGrowth();
        if (StoreTradeView.HighlightItem != null && !(Status(Trade) == QuestStatus.Active && At(Trade, "sell_item")))
            StoreTradeView.HighlightItem = null;

        // Snapshot for the next frame's events.
        placePending = log.IsObjectivePending(Field, "place_field");
        plantPending = log.IsObjectivePending(Farming, "plant_wheat");
        waterPending = log.IsObjectivePending(Farming, "water_wheat");
        harvestPending = log.IsObjectivePending(Farming, "harvest_wheat");
        sellPending = Status(Trade) == QuestStatus.Active && At(Trade, "sell_item");
        buyPending = Status(Trade) == QuestStatus.Active && At(Trade, "buy_seeds");
        brewOrangePending = Status(Potion) == QuestStatus.Active && At(Potion, "brew_orange");
    }

    // One talk at a time. The flag is set before the coroutine starts and cleared by the runner itself, so a talk
    // that ends in its first frame or throws can never leave the director "busy" (that silently swallowed every
    // later story F, e.g. the guild cat's V06 talk).
    private void Run(IEnumerator routine)
    {
        if (storyRunning) return;
        storyRunning = true;
        StartCoroutine(RunTalks(routine));
    }

    private void Later(IEnumerator routine)
    {
        queued.Enqueue(routine);
        if (storyRunning) return;
        storyRunning = true;
        StartCoroutine(RunTalks(null));
    }

    private IEnumerator RunTalks(IEnumerator first)
    {
        if (first != null) yield return Guarded(first);
        while (queued.Count > 0)
        {
            // Not over build mode: its clicks place facilities.
            while (StoryDialogue.IsOpen || InBuildMode) yield return null;
            yield return Guarded(queued.Dequeue());
        }
        storyRunning = false;
    }

    // Steps a talk (and the routines it yields) by hand: an exception is logged and ends only that talk.
    private static IEnumerator Guarded(IEnumerator routine)
    {
        var stack = new Stack<IEnumerator>();
        stack.Push(routine);
        while (stack.Count > 0)
        {
            IEnumerator top = stack.Peek();
            bool more;
            try { more = top.MoveNext(); }
            catch (System.Exception error)
            {
                Debug.LogException(error);
                StoryDialogue.Abort();
                yield break;
            }
            if (!more) stack.Pop();
            else if (top.Current is IEnumerator nested) stack.Push(nested);
            else yield return top.Current;
        }
    }

    private static IEnumerator Say(params L[] lines) => StoryDialogue.Play(lines);

    // ---- V01 / V02 ----

    private void OnArrived(Scene scene)
    {
        if (config == null || !Bind()) return;
        if (scene == village)
        {
            if (Status(Prep) == QuestStatus.Locked && log.CurrentMain == null) Run(Arrival());
        }
        else if (scene.name == StoreScene) Later(StoreVisit());
    }

    private IEnumerator Arrival()
    {
        yield return Say(
            new L(Me, "이곳이 내가 승급시험을 볼 실습장이구나!"),
            new L(Me, "이제 정말 시작이네. 긴장되는데, 자꾸 웃음이 나."),
            new L(Me, "좋아! 우선 주변부터 둘러볼까?"),
            new L(Guide, "상점에 정착하는 마녀들에게 모두 주는 아이템들을 맡겨뒀어.\n주인에게 인사를 하고 받아 가면 돼."),
            new L(Guide, "실습 도구는 협회에서 내가 챙겨 줄게.\n천천히 둘러보고 와!"),
            new L(Me, "알겠어! 이따 보자!"));
        log.StartManual(Prep);
    }

    // The quest UI already shows the two goals; the field hint needs the two receipt flags (progress, not items).
    private void UpdatePreparation()
    {
        if (villageUi == null) return;
        bool active = Status(Prep) == QuestStatus.Active;
        bool supplies = Done(Prep, "shop_supplies"), tools = Done(Prep, "guild_tools");
        string key = $"{active}{supplies}{tools}";
        if (preparationShown.HasValue && lastPreparationKey == key) return;
        preparationShown = active;
        lastPreparationKey = key;
        villageUi.SetPreparation(active, supplies, tools);
    }

    private string lastPreparationKey;

    // V03: the first F at the house door during the preparation talks instead of sleeping.
    private bool OnHouseDoor(GameObject interactor)
    {
        if (Busy) return true;
        if (config == null || !Bind() || StoryFlags.Has(HouseSeenFlag) || Status(Prep) != QuestStatus.Active) return false;
        StoryFlags.Set(HouseSeenFlag);
        Run(Say(new L(Me, "우와, 여기가 내 집이야?"),
            new L(Me, "일이 끝나면 집에 와서 푹 쉬면 좋을 것 같아!")));
        return true;
    }

    // V04: walking up to the field before both supplies are in. Each state speaks once per session.
    private void CheckFieldApproach()
    {
        if (player == null) player = SceneTransitionService.FindPlayerRoot(village);
        if (player == null) return;
        bool near = Vector3.Distance(Flat(player.position), Flat(config.FieldHintPosition)) <= config.FieldHintRadius;
        if (!near)
            foreach (GameObject root in village.GetRootGameObjects())
            {
                foreach (FarmPlot plot in root.GetComponentsInChildren<FarmPlot>())
                    if (Vector3.Distance(Flat(plot.transform.position), Flat(player.position)) <= 3f) { near = true; break; }
                if (near) break;
            }
        if (!near) return;
        bool supplies = Done(Prep, "shop_supplies"), tools = Done(Prep, "guild_tools");
        string state = supplies ? "supplies" : tools ? "tools" : "none";
        if (supplies && tools || !fieldLinesShown.Add(state)) return;
        Run(state switch
        {
            "none" => Say(new L(Me, "앗, 의욕만 앞섰네.\n도구와 심을 것이 필요해 보이는걸?"),
                new L(null, "먼저 아이템과 도구들을 상점과 협회에서 받아 주세요.")),
            "supplies" => Say(new L(Me, "심을 건 있는데, 도구가 아직 없네…\n협회에서 준다고 했던가?"),
                new L(null, "고양이가 기다리고 있는 협회에 한 번 가볼까요?")),
            _ => Say(new L(Me, "도구는 준비됐는데… 심을 씨앗이 없잖아!\n어딜 가야 하지?"),
                new L(null, "상점에서 상점 주인을 만나보세요."))
        });
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

    // ---- V06 guide cat at the guild ----

    private void OnCatTalk(GameObject interactor)
    {
        if (config == null || !Bind()) return;
        if (Busy)
        {
            // Only reachable while another talk is on screen or queued behind build mode; never a silent dead end.
            Debug.Log("StarterStoryDirector: 다른 대화가 진행 중이라 고양이 대화를 건너뜁니다.");
            return;
        }
        if (Status(Prep) == QuestStatus.Locked && log.CurrentMain == null) Run(Arrival());
        else if (Status(Prep) == QuestStatus.Active && !Done(Prep, "guild_tools")) Run(GuildTools());
        else if (Status(Prep) == QuestStatus.Active)
            Run(Say(new L(Guide, "상점에 정착하는 마녀들에게 모두 주는 아이템들을 맡겨뒀어.\n주인에게 인사를 하고 받아 가면 돼.")));
        else
            Run(Say(new L(Guide, "도끼는 나무를 벨 때, 물뿌리개는 씨앗을 심은 밭에 쓰면 돼."),
                new L(Guide, "사용법은 직접 해 보면서 익히면 돼.\n처음부터 서두를 필요는 없어.")));
    }

    private IEnumerator GuildTools()
    {
        yield return Say(
            new L(Guide, "왔구나! 네 실습용 도구는 여기 있다."),
            new L(Guide, "도끼랑 물뿌리개야.\n이거면 실습할 때 쓰기 좋을 거야."),
            new L(Guide, "사용법은 직접 해 보면서 익히면 돼.\n처음부터 서두를 필요는 없어."),
            new L(Me, "고마워! 소중하게 쓸게!"));
        // AddItem → FirstAcquired → the next empty quickbar slots, in this order.
        foreach (QuestDefinition.ItemGrant grant in config.GuildTools) Grant(grant.item, grant.quantity);
        FinishPreparationStep("guild_tools");
    }

    private void Grant(ItemDefinition item, int amount)
    {
        if (item == null || amount <= 0 || !inventory.AddItem(item, amount)) return;
        PlayerFeedback.Toast($"{item.DisplayName} {amount}개를 받았습니다.");
    }

    private void FinishPreparationStep(string objective)
    {
        QuestEvents.Raise(QuestEventType.StoryProgress, null, objective);
        if (Status(Prep) == QuestStatus.Completed) pendingReadyNotice = true;
    }

    // V07: no monologue, only the notice.
    private void ShowReadyNotice()
    {
        pendingReadyNotice = false;
        PlayerFeedback.NotifyUntilClick("실습에 필요한 모든 준비가 끝났습니다.\n농사 실습을 위해 [B]를 눌러 밭을 설치해볼까요?");
    }

    // ---- Store (V05, F11, next seeds, F12, F15) ----

    private IEnumerator StoreVisit()
    {
        yield return null; // Let the store view bind first.
        if (Status(Prep) == QuestStatus.Active && !Done(Prep, "shop_supplies"))
        {
            yield return Say(
                new L(Shop, "어서 오렴. 이번에 실습하러 온 마녀구나!"),
                new L(Me, "네! 오늘부터 잘 부탁드려요!"),
                new L(Shop, "이건 협회에서 맡겨 둔 씨앗들과 묘목이야.\n첫 농사로는 이걸로 충분할 거야."),
                new L(Shop, "그리고… 얼마 되진 않지만 이것도 받아두렴?"),
                new L(Me, "이건 돈 아니에요?! 저, 저 받을 수 없어요!"),
                new L(Shop, "많이 필요할 거야, 받아둬.\n그리고 네가 키운 농작물을 나에게 팔아줘.\n그래야 우리 상점에서 파는 씨앗들도 살 수 있겠지."),
                new L(Shop, "얼른 가봐! 곧 승급시험이 잘 마무리되길 바랄게."));
            foreach (QuestDefinition.ItemGrant grant in config.ShopGifts) Grant(grant.item, grant.quantity);
            if (config.ShopGiftGold > 0 && wallet != null && wallet.AddGold(config.ShopGiftGold))
                PlayerFeedback.Toast($"{config.ShopGiftGold} G를 받았습니다.");
            FinishPreparationStep("shop_supplies");
        }
        if (Status(Trade) == QuestStatus.Active && At(Trade, "buy_seeds"))
            yield return Say(new L(null, "수확한 작물을 판 돈으로\n다음에 심을 기본 씨앗을 구매해 주세요."));
        yield return PotionAtStore();
    }

    private IEnumerator PotionAtStore()
    {
        if (Status(Potion) != QuestStatus.Active) yield break;
        if (At(Potion, "hear_request"))
        {
            yield return Say(
                new L(Shop, "첫 수확을 잘 마쳤구나!\n그러고 보니, 이 섬에서만 자라는 특별한 풀 이야기 들어봤니?"),
                new L(Me, "특별한 풀이요? 오늘 길에 잡초만 잔뜩 보이던데…"),
                new L(Shop, "바로 그 잡초를 캐 보면 알록달록한 풀이 나올 거야.\n이 섬의 마력을 머금고 자란 풀이란다."),
                new L(Shop, "알맞은 풀을 골라 물과 함께 가마솥에 끓이면,\n신기한 물약을 만들 수 있지."),
                new L(Me, "제가 직접 캔 풀로 물약을요?\n재밌겠는데요!"),
                new L(Shop, "그럼 첫 의뢰를 부탁해도 될까?\n빨간풀과 노란풀로 주황물약 한 병을 만들어 주렴."),
                new L(Shop, "물은 마을 우물에서 길으면 돼.\n재료가 준비되면 집 앞 가마솥을 써 보렴."),
                new L(Me, "좋아요! 제 첫 물약, 기대해 주세요!"));
            QuestEvents.Raise(QuestEventType.StoryProgress, null, "hear_request");
            PlayerFeedback.Toast("새 레시피: 주황물약");
        }
    }

    // ---- First farming (F08~F11) and the next seeds ----

    private void OnQuestEvent(QuestEventType type, ItemDefinition item, string target)
    {
        if (config == null || log == null) return;
        switch (type)
        {
            case QuestEventType.FacilityPlaced when placePending:
                placePending = false;
                Later(Say(new L(null, "밭 설치, 씨앗 심기, 물주기에도 스태미나가 필요합니다.\n화면의 남은 스태미나를 확인해 주세요."),
                    new L(Me, "좋아, 밭이 생겼어!\n이제 받아 온 씨앗을 골라서 심어 보자.")));
                break;
            case QuestEventType.CropPlanted when plantPending:
                plantPending = false;
                Later(Say(new L(Me, "이제 물을 줄 차례네!\n물뿌리개를 골라 들고,\n씨앗을 심은 밭에 사용해 보자!")));
                break;
            case QuestEventType.CropHarvested when harvestPending:
                harvestPending = false;
                StoreTradeView.HighlightItem = item != null ? item : config.FirstCrop;
                growingPlot = null;
                feedbackUi?.ShowGrowthHint(0);
                Later(Say(new L(Me, "와, 내가 심은 씨앗이 이렇게 자랐어!"),
                    new L(Me, "첫 수확이니까 더 뿌듯한걸?\n상점에 가져가 보자!")));
                break;
            case QuestEventType.ItemSold when item == config.OrangePotion && item != null &&
                SceneManager.GetActiveScene().name == StoreScene &&
                Status(Potion) == QuestStatus.Active && At(Potion, "deliver_orange"):
                // TradeService has already removed the bottle and credited the wallet.
                QuestEvents.Raise(QuestEventType.StoryProgress, null, "deliver_orange");
                Later(Say(
                    new L(Shop, "잘 만들었구나!\n다른 주민들도 네 물약을 반기겠는걸?"),
                    new L(Shop, "광장에 있는 이웃도 물약이 필요하다고 했어.\n한번 말을 걸어 보렴.")));
                break;
            case QuestEventType.ItemSold when sellPending:
                sellPending = false;
                StoreTradeView.HighlightItem = null;
                Later(Say(new L(null, "수확한 작물을 판 돈으로\n다음에 심을 기본 씨앗을 구매해 주세요.")));
                break;
            case QuestEventType.ItemBought when buyPending && (config.BasicSeeds == null || item == config.BasicSeeds):
                buyPending = false;
                Later(AfterSeeds());
                break;
            case QuestEventType.PotionBrewed when brewOrangePending && item == config.OrangePotion:
                brewOrangePending = false;
                Later(Say(new L(Me, "빨간색이랑 노란색이 만나니까 주황색이 됐어!\n상점에 가져가야지!")));
                break;
        }
    }

    private IEnumerator AfterSeeds()
    {
        yield return Say(new L(Me, "직접 번 돈으로 다음에 심을 씨앗까지 샀네!\n이제 혼자서도 잘할 수 있겠어."));
        if (SceneManager.GetActiveScene().name == StoreScene) yield return PotionAtStore();
    }

    // Events arrive inside other components' updates; the talk starts as soon as nothing else is playing.
    private readonly Queue<IEnumerator> queued = new Queue<IEnumerator>();

    private bool InBuildMode
    {
        get
        {
            VillageBuildModeController build = log != null ? GameplayUI.Local<VillageBuildModeController>(village) : null;
            return build != null && build.IsBuildMode;
        }
    }

    // F09: the first watered crop grows on a short timer. The player is free to walk around meanwhile.
    private void OnWatered(FarmPlot plot)
    {
        if (!waterPending || plot == null || plot.gameObject.scene != village) return;
        waterPending = false;
        growingPlot = plot;
        growthLeft = config.FirstGrowthSeconds;
        Later(Say(new L(Me, "물이 잘 스며드는 동안 조금만 기다리면 수확할 수 있겠지?")));
    }

    // The 30-second timer is not saved: saving is refused while it runs (sleeping grows the crop as usual,
    // so the auto-save after sleep is never blocked).
    private string SaveBlocked() =>
        growingPlot != null && growingPlot.State == FarmPlot.CropState.Growing
            ? "첫 작물이 자라는 중에는 저장할 수 없습니다.\n다 자란 뒤 다시 저장해 주세요." : null;

    private void UpdateGrowth()
    {
        if (growingPlot == null) return;
        if (growingPlot.State != FarmPlot.CropState.Growing)
        {
            growingPlot = null;
            feedbackUi?.ShowGrowthHint(0);
            return;
        }
        growthLeft -= Time.deltaTime;
        int seconds = Mathf.CeilToInt(growthLeft);
        feedbackUi?.ShowGrowthHint(seconds);
        if (seconds > 0) return;
        growingPlot.CompleteGrowthNow();
        growingPlot = null;
        feedbackUi?.ShowGrowthHint(0);
        PlayerFeedback.Notify("밀이 다 자랐어요! 밭 앞에서 [F]로 수확해 보세요.");
    }

    // ---- Herbs, well, cauldron, neighbour (F12~F20) ----

    private bool HerbsOpen => Status(Potion) == QuestStatus.Completed || Done(Potion, "hear_request");

    private bool RecipeOpen(StarterStoryConfig.Recipe recipe) =>
        string.IsNullOrEmpty(recipe.unlockQuestId) || log.GetStatus(recipe.unlockQuestId) == QuestStatus.Completed ||
        log.IsObjectiveDone(recipe.unlockQuestId, recipe.unlockObjectiveId);

    // Weeds, the well, the cauldron and the plaza villager are placed in the village scene (StoryInteractable with
    // a Role). Nothing is generated at runtime; a missing role only disables its step, with one warning.
    private void BindVillageProps()
    {
        UnbindWeeds();
        villageDay = GameplayUI.Local<GameDay>(village);
        if (villageDay) villageDay.DayChanged += RegrowWeeds;
        var found = new List<StoryInteractable>();
        foreach (GameObject root in village.GetRootGameObjects())
            found.AddRange(root.GetComponentsInChildren<StoryInteractable>(true));
        foreach (StoryInteractable.StoryRole role in System.Enum.GetValues(typeof(StoryInteractable.StoryRole)))
            if (!found.Any(f => f.Role == role))
                Debug.LogWarning($"StarterStoryDirector: {VillageScene}에 Role={role}인 StoryInteractable이 없습니다. " +
                                 "해당 단계(풀 캐기/물 긷기/가마솥/주민)는 씬에 배치될 때까지 진행되지 않습니다.");
        foreach (StoryInteractable target in found)
        {
            StoryInteractable item = target;
            switch (item.Role)
            {
                case StoryInteractable.StoryRole.Weed:
                    weeds.Add(item);
                    item.SetDepleted(StoryFlags.Has(WeedKey(item)));
                    item.Available = _ => HerbsOpen;
                    item.Prompt = _ => "캐기";
                    item.Interacted = _ => DigWeed(item);
                    break;
                case StoryInteractable.StoryRole.Well:
                    item.Available = _ => HerbsOpen && config.Water != null;
                    item.Prompt = _ => "물 긷기";
                    item.Interacted = _ =>
                    {
                        var energy = PlayerEnergy.For(inventory.gameObject);
                        if (!PlayerEnergy.CheckAction(energy, EnergyAction.DrawWater) || !inventory.AddItem(config.Water)) return;
                        PlayerEnergy.SpendAction(energy, EnergyAction.DrawWater);
                        PlayerFeedback.Notify($"{config.Water.DisplayName} 1개를 얻었습니다.");
                    };
                    break;
                case StoryInteractable.StoryRole.Cauldron:
                    item.Available = _ => HerbsOpen;
                    item.Prompt = _ => "물약 만들기";
                    item.Interacted = _ => Run(Brew());
                    break;
                case StoryInteractable.StoryRole.Neighbor:
                    item.Available = _ => Status(Potion) == QuestStatus.Active &&
                                          (At(Potion, "meet_neighbor") || At(Potion, "brew_purple") || At(Potion, "deliver_purple"));
                    item.Prompt = _ => "말 걸기";
                    item.Interacted = _ => Run(TalkToNeighbor());
                    break;
            }
        }
    }

    private void DigWeed(StoryInteractable weed)
    {
        var herbs = config.Herbs.Where(h => h != null).ToArray();
        if (herbs.Length == 0) return;
        var energy = PlayerEnergy.For(inventory.gameObject);
        if (!PlayerEnergy.CheckAction(energy, EnergyAction.GatherHerb)) return;
        ItemDefinition herb = herbs[Random.Range(0, herbs.Length)];
        if (!inventory.AddItem(herb)) return;
        PlayerEnergy.SpendAction(energy, EnergyAction.GatherHerb);
        PlayerFeedback.Notify($"{herb.DisplayName} 1개를 얻었습니다.");
        StoryFlags.Set(WeedKey(weed));
        weed.SetDepleted(true);
    }

    // Each authored StoryWeed_01 ... StoryWeed_08 has a unique name across saves.
    private static string WeedKey(StoryInteractable weed) => "gathered:" + weed.name;

    private void UnbindWeeds()
    {
        if (villageDay) villageDay.DayChanged -= RegrowWeeds;
        villageDay = null;
        weeds.Clear();
    }

    private void RestoreWeeds()
    {
        foreach (var weed in weeds)
            if (weed) weed.SetDepleted(StoryFlags.Has(WeedKey(weed)));
    }

    private void RegrowWeeds(int previousDay, int newDay)
    {
        foreach (var weed in weeds)
        {
            if (!weed) continue;
            StoryFlags.Clear(WeedKey(weed));
            weed.SetDepleted(false);
        }
    }

    private IEnumerator Brew()
    {
        bool firstOrange = Status(Potion) == QuestStatus.Active && At(Potion, "brew_orange");
        if (firstOrange && !brewIntroShown)
        {
            brewIntroShown = true;
            yield return Say(new L(Me, "풀의 색을 잘 확인하고…\n물도 넣고! 좋아, 첫 물약을 만들어 보자."));
        }
        var choices = new List<StoryDialogue.Choice>();
        foreach (StarterStoryConfig.Recipe recipe in config.Recipes)
        {
            if (recipe?.output == null || !RecipeOpen(recipe)) continue;
            var needs = recipe.inputs.Where(i => i != null).GroupBy(i => i).ToArray();
            bool ready = needs.All(g => inventory.GetQuantity(g.Key) >= g.Count());
            string parts = string.Join(" + ", needs.Select(g => $"{g.Key.DisplayName} {inventory.GetQuantity(g.Key)}/{g.Count()}"));
            StarterStoryConfig.Recipe chosen = recipe;
            choices.Add(new StoryDialogue.Choice($"{recipe.output.DisplayName}  ({parts})", ready, () => Make(chosen)));
        }
        yield return StoryDialogue.Choose(choices.Count > 0 ? "가마솥 — 만들 물약을 고르세요" : "아직 아는 레시피가 없어요", choices);
    }

    private bool brewIntroShown;

    private void Make(StarterStoryConfig.Recipe recipe)
    {
        var needs = recipe.inputs.Where(i => i != null).GroupBy(i => i).ToArray();
        if (!needs.All(g => inventory.GetQuantity(g.Key) >= g.Count())) return;
        var energy = PlayerEnergy.For(inventory.gameObject);
        if (!PlayerEnergy.CheckAction(energy, EnergyAction.BrewPotion)) return;
        foreach (var need in needs) inventory.TryConsume(need.Key, need.Count());
        if (!inventory.AddItem(recipe.output))
        {
            foreach (var need in needs) inventory.AddItem(need.Key, need.Count());
            PlayerFeedback.Notify("물약을 가방에 넣을 수 없어 재료를 돌려받았습니다.");
            return;
        }
        PlayerEnergy.SpendAction(energy, EnergyAction.BrewPotion);
        if (villageUi && villageUi.TryGetComponent<DesignerInventoryPopup>(out var bag))
            bag.FocusOnNextOpen(recipe.output);
        PlayerFeedback.Notify($"{recipe.output.DisplayName} 1병을 가방에 넣었습니다. (보유 {inventory.GetQuantity(recipe.output)}병)");
        QuestEvents.Raise(QuestEventType.PotionBrewed, recipe.output);
    }

    private IEnumerator TalkToNeighbor()
    {
        if (At(Potion, "meet_neighbor"))
        {
            yield return Say(
                new L(config.NeighborName, "그럼 나도 보라물약 한 병 부탁해도 될까?"),
                new L(config.NeighborName, "빨간풀과 파란풀을 물에 넣고 끓이면 돼.\n각각 하나씩 있으면 한 병을 만들 수 있어."),
                new L(Me, "빨간풀, 파란풀, 물!\n금방 만들어 올게요!"));
            QuestEvents.Raise(QuestEventType.StoryProgress, null, "meet_neighbor");
            PlayerFeedback.Toast("새 레시피: 보라물약");
        }
        else if (At(Potion, "deliver_purple") && config.PurplePotion != null && inventory.TryConsume(config.PurplePotion))
        {
            PlayerFeedback.Notify($"{config.PurplePotion.DisplayName}을 전달했습니다.");
            // F20: the life tutorial ends; Q06 (ecosystem) follows P01 by its prerequisite.
            yield return Say(
                new L(Me, "농사도 짓고, 물약도 만들고…\n이제 좀 익숙해진 것 같아!"),
                new L(Me, "좋아, 차근차근 해 보는 거야.\n이 땅에서라면 멋진 마녀가 될 수 있겠어!"));
            QuestEvents.Raise(QuestEventType.StoryProgress, null, "deliver_purple");
        }
        else
            yield return Say(new L(config.NeighborName, "빨간풀과 파란풀을 물에 넣고 끓이면 돼.\n각각 하나씩 있으면 한 병을 만들 수 있어."));
    }
}
