using System.Collections;
using Line = StoryDialogue.Line;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Tutorial-only sequence. The village owns persistent player data and story progress.
[DisallowMultipleComponent]
public sealed class TutorialHud : MonoBehaviour
{
    [SerializeField] private Transform destination;
    [SerializeField] private Sprite villageMap;
    public Sprite VillageMap => villageMap;
    public Transform Destination => destination;
    public int Step { get; private set; } = 1;

    private DesignerInventoryPopup inventory;
    private QuestWindow quest;
    private HabitatJournalUI journal;
    private GameplayMinimap map;
    private RectTransform minimap;
    private Button skipButton;
    private CanvasGroup promptGroup;
    private RectTransform strip;
    private TMP_Text message;
    private readonly TMP_Text[] keys = new TMP_Text[4];
    private SceneSpawnPoint spawn;
    private GuideCatPrompt nero;
    private TutorialLandmark overlook;
    private BoxCollider exit;
    private bool talked, speaking;
    private SceneSpawnPoint.InputLock talkLock;

    private void Awake()
    {
        exit = destination.GetComponent<BoxCollider>();
        exit.enabled = false;
    }

    // Scene.isLoaded can still be false during Awake on additive loads.
    private void BindLandmarks()
    {
        spawn = GameplayUI.Local<SceneSpawnPoint>(gameObject.scene);
        nero = GameplayUI.Local<GuideCatPrompt>(gameObject.scene);
        foreach (var root in gameObject.scene.GetRootGameObjects())
            foreach (var landmark in root.GetComponentsInChildren<TutorialLandmark>())
                if (landmark.Step == 9) overlook = landmark;
    }

    private void OnTalk(GameObject player)
    {
        if (Step == 3 && !speaking && player == quest.PlayerBody.gameObject) talked = true;
    }

    private void OnDisable()
    {
        ReleaseDialogue();
    }

    private void ReleaseDialogue()
    {
        if (nero) nero.TalkRequested -= OnTalk;
        if (speaking) StoryDialogue.Abort();
        talkLock?.Dispose();
        talkLock = null;
        speaking = false;
    }

    private void SkipTutorial()
    {
        if (!isActiveAndEnabled || SceneTransitionService.IsTraveling) return;
        ReleaseDialogue();
        StopAllCoroutines();
        if (inventory.IsOpen) inventory.Close();
        if (journal.IsOpen) journal.Close();
        if (quest.IsOpen) quest.Close();
        if (map && map.IsOpen) map.Close();
        ShowStep(10);
        exit.enabled = true;
        destination.GetComponent<SceneTransitionTrigger>().TravelToDestination();
    }

    private IEnumerator Say(params Line[] lines)
    {
        speaking = true;
        talkLock = spawn.LockInput();
        try { yield return StoryDialogue.Play(lines); }
        finally
        {
            talkLock?.Dispose();
            talkLock = null;
            speaking = false;
        }
    }

    private static Line Me(string text) => new Line("주인공", text);
    private static Line Cat(string text) => new Line("네로", text);

    private IEnumerator RunTutorial()
    {
        // The path runs east from the spawn to the exit. Keep both sides of the
        // lesson area closed during the menu steps, even if the player runs.
        BoxCollider forward = Gate("TutorialPathGate", nero.transform.position.x + 3.5f);
        while (SceneTransitionService.IsTraveling || StoryDialogue.IsOpen) yield return null;
        yield return Say(
            Me("으음… 실습장은 이쪽이라고 했는데."),
            Me("나무밖에 안 보이잖아? 길을 잘못 들었나…."),
            new Line("???", "안녕! 네가 이번에 실습하러 온 신입 마녀지?"),
            Me("누구야? …어? 방금 네가 말한 거야?"),
            Cat("나는 협회에서 온 안내 고양이, 네로야. 널 마중 나왔어."),
            Cat("길은 제대로 찾아왔어. 이 숲을 지나면 네 실습장이 나와."),
            Me("휴, 다행이다! 첫날부터 길을 잃은 줄 알았네."),
            Cat("출발하기 전에, 앞으로 필요한 것들을 같이 확인해 보자."),
            Cat("먼저 이쪽으로 와 볼래?"));

        ShowStep(2);
        var player = quest.PlayerBody;
        var interactor = player.GetComponent<PlayerInteractor>();
        var catBody = nero.GetComponentInChildren<Collider>();
        while ((catBody.ClosestPoint(player.position) - player.position).sqrMagnitude >
               interactor.InteractionDistance * interactor.InteractionDistance) yield return null;
        yield return Say(Cat("좋아. 이제 내게 말을 걸어 봐!"));
        ShowStep(3);
        nero.TalkRequested += OnTalk;
        while (!talked) yield return null;
        nero.TalkRequested -= OnTalk;
        BoxCollider rear = Gate("TutorialReturnGate", nero.transform.position.x - 3.5f);
        yield return Say(
            Cat("누군가에게 말을 걸거나 물건을 사용할 때는 이렇게 가까이 다가가면 돼."),
            Cat("다음은 가방을 확인해 볼까?"));

        yield return Explain(4, () => inventory.IsOpen, inventory.Close,
            Cat("씨앗이나 재료, 도구는 이곳에 보관돼. 마을에서 실습 물품을 받으면 여기서 확인할 수 있어."));
        yield return Say(Cat("이번엔 도감을 펼쳐 봐."));
        yield return Explain(5, () => journal.IsOpen, journal.Close,
            Cat("앞으로 만나게 될 생명들에 관한 기록이야. 어떤 환경을 좋아하는지 힌트도 적혀 있지."),
            Me("어떤 친구들을 만나게 될까? 벌써 궁금한걸!"));
        yield return Say(Cat("이제 실습장으로 가면 돼. 해야 할 일도 적어 뒀으니 확인해 볼래?"));
        yield return Explain(6, () => quest.IsOpen, quest.Close,
            Cat("부탁받은 일이나 실습 목표는 여기에 표시돼. 무엇부터 해야 할지 헷갈리면 확인해 봐."));
        yield return Say(Cat("마지막으로, 우리가 갈 실습장을 먼저 봐볼까?"));
        ShowStep(7);
        while (!map.IsOpen) yield return null;
        while (map.IsOpen) yield return null;
        map.enabled = false;
        yield return Say(Cat("좋아, 준비는 끝났어! 이 길을 쭉 따라오면 돼."),
            Cat("나는 먼저 가서 기다릴게."));
        nero.gameObject.SetActive(false);
        yield return Say(Me("드디어 내 차례네. 좋아, 가 보자!"));

        ShowStep(8);
        forward.enabled = rear.enabled = false;
        // Use the landmark's approach edge across the whole path, including its shoulders.
        float sightLine = overlook.GetComponent<BoxCollider>().bounds.min.x;
        while (player.position.x < sightLine) yield return null;
        ShowStep(9);
        yield return Say(Me("아… 저기 보인다!"));
        ShowStep(10);
        exit.enabled = true;
    }

    private BoxCollider Gate(string name, float x)
    {
        var gate = new GameObject(name).AddComponent<BoxCollider>();
        gate.transform.SetParent(transform, false);
        gate.transform.position = new Vector3(x, nero.transform.position.y + 1f, nero.transform.position.z);
        gate.size = new Vector3(0.6f, 6f, 80f);
        return gate;
    }

    private IEnumerator Explain(int step, System.Func<bool> isOpen, System.Action close, params Line[] lines)
    {
        ShowStep(step);
        while (!isOpen()) yield return null;
        yield return Say(lines);
        close();
        // Do not reopen the previous popup while the next instruction is playing.
        inventory.enabled = journal.enabled = quest.enabled = false;
    }

    internal void Bind(Transform hud, DesignerInventoryPopup bag, QuestWindow book,
        HabitatJournalUI encyclopedia, GameplayMinimap minimapView)
    {
        BindLandmarks();
        inventory = bag;
        quest = book;
        journal = encyclopedia;
        map = minimapView;

        // Keep the shared HUD wired, including its theme sources, but hide its normal exploration controls.
        var normal = hud.gameObject.AddComponent<CanvasGroup>();
        normal.alpha = 0;
        normal.interactable = normal.blocksRaycasts = false;
        var overlay = new GameObject("TutorialCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        overlay.transform.SetParent(transform, false);
        var canvas = overlay.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;
        var scaler = overlay.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.matchWidthOrHeight = .5f;

        minimap = hud.Find("Minimap") as RectTransform;
        if (minimap)
        {
            minimap.SetParent(overlay.transform, false);
            minimap.anchoredPosition = new Vector2(-18, -18);
        }

        var sample = hud.Find("GuideTooltip/TooltipPanel");
        var guide = sample.Find("MainTextArea/MainText").GetComponent<TMP_Text>();
        var skip = Panel("SkipTutorial", overlay.transform, sample.GetComponent<Image>());
        skip.anchorMin = skip.anchorMax = skip.pivot = new Vector2(0, 1);
        skip.anchoredPosition = new Vector2(18, -18);
        skip.sizeDelta = new Vector2(190, 46);
        // Keep the button above the dialogue's full-screen click blocker.
        var skipCanvas = skip.gameObject.AddComponent<Canvas>();
        skipCanvas.overrideSorting = true;
        skipCanvas.sortingOrder = 310;
        skip.gameObject.AddComponent<GraphicRaycaster>();
        skipButton = skip.gameObject.AddComponent<Button>();
        skipButton.targetGraphic = skip.GetComponent<Image>();
        skipButton.targetGraphic.raycastTarget = true;
        skipButton.onClick.AddListener(SkipTutorial);
        Label(skip, guide).text = "튜토리얼 건너뛰기";
        var key = hud.Find("Panel/SlotRow/QuickSlotCell_01/Visual/KeyBackground").GetComponent<Image>();
        strip = Panel("TutorialPrompt", overlay.transform, sample.GetComponent<Image>());
        strip.anchorMin = strip.anchorMax = new Vector2(.5f, 0);
        strip.anchoredPosition = new Vector2(0, 78);
        DesignerGameplayHud.ReinforcePanel(strip);
        promptGroup = strip.gameObject.AddComponent<CanvasGroup>();
        promptGroup.interactable = promptGroup.blocksRaycasts = false;
        for (int i = 0; i < keys.Length; ++i)
        {
            var cap = Panel("Key" + (i + 1), strip, key);
            cap.sizeDelta = new Vector2(26, 26);
            cap.anchoredPosition = new Vector2(29 + i * 31, 0);
            keys[i] = Label(cap, guide);
            keys[i].color = new Color32(70, 43, 28, 255);
        }
        message = Label(strip, guide);
        ShowStep(1);
        StartCoroutine(RunTutorial());
    }

    private static RectTransform Panel(string name, Transform parent, Image sample)
    {
        var panel = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        panel.transform.SetParent(parent, false);
        panel.sprite = sample.sprite;
        panel.type = sample.type;
        panel.color = sample.color;
        panel.pixelsPerUnitMultiplier = sample.pixelsPerUnitMultiplier;
        panel.raycastTarget = false;
        panel.rectTransform.anchorMin = panel.rectTransform.anchorMax = new Vector2(0, .5f);
        return panel.rectTransform;
    }

    private static TMP_Text Label(Transform parent, TMP_Text sample)
    {
        var text = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TMP_Text>();
        text.transform.SetParent(parent, false);
        text.font = sample.font;
        text.fontSharedMaterial = sample.fontSharedMaterial;
        text.color = sample.color;
        text.fontSize = 18;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
        return text;
    }

    private void ShowStep(int step)
    {
        Step = step;
        if (map && map.IsOpen && Step != 7) map.Close();
        inventory.enabled = Step == 4;
        journal.enabled = Step == 5;
        quest.enabled = Step == 6;
        if (map) map.enabled = Step == 7 || Step == 8;

        // T03 uses the real proximity prompt. T10 is owned by the transition curtain.
        (string letters, string caption) = Step switch
        {
            2 or 3 => ("WASD", "를 눌러 고양이가 있는 곳으로 이동해 보세요."),
            4 => ("I", "를 눌러 인벤토리를 열어 보세요."),
            5 => ("K", "를 눌러 도감을 열어 보세요."),
            6 => ("J", "를 눌러 퀘스트를 확인해 보세요."),
            7 => ("M", "을 눌러 실습장 위치를 확인해 보세요."),
            8 => ("", "숲길을 따라 실습장으로 이동하세요."),
            10 => ("", "다리를 건너 실습장으로 가세요."),
            _ => ("", "")
        };
        for (int i = 0; i < keys.Length; ++i)
        {
            keys[i].transform.parent.gameObject.SetActive(i < letters.Length);
            if (i < letters.Length) keys[i].text = letters[i].ToString();
        }
        message.text = caption;
        float inset = letters.Length * 31f;
        float width = Mathf.Min(500f, message.GetPreferredValues(caption).x + 40 + inset);
        float height = message.GetPreferredValues(caption, width - inset - 30, 0).y;
        strip.sizeDelta = new Vector2(width, Mathf.Max(48, height + 22));
        message.rectTransform.offsetMin = new Vector2(15 + inset, 0);
        message.rectTransform.offsetMax = new Vector2(-15, 0);
        strip.gameObject.SetActive(caption.Length > 0);
    }

    private void LateUpdate()
    {
        if (!promptGroup) return;
        skipButton.gameObject.SetActive(!SceneTransitionService.IsTraveling);
        bool popup = inventory.IsOpen || journal.IsOpen || quest.IsOpen || (map && map.IsOpen);
        bool inRange = Step == 3 && quest.PlayerBody.GetComponent<PlayerInteractor>().FindTarget() == nero;
        bool covered = inRange || SceneTransitionService.IsTraveling || StoryDialogue.IsOpen || PlayerFeedback.CurrentUntilClick != null;
        promptGroup.alpha = popup || covered ? 0 : 1;
        if (minimap) minimap.gameObject.SetActive(!popup && !covered && (Step == 7 || Step == 8));
    }
}
