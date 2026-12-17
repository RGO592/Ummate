using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Presentation only. The intro sequence can call ShowStep before or after GameplayUI initializes.
[DisallowMultipleComponent]
public sealed class TutorialHud : MonoBehaviour
{
    [SerializeField] private Transform destination;
    public Transform Destination => destination;
    public int Step { get; private set; } = 1;

    private DesignerInventoryPopup inventory;
    private QuestWindow quest;
    private HabitatJournalUI journal;
    private GameplayMinimap map;
    private RectTransform minimap;
    private CanvasGroup promptGroup;
    private RectTransform strip;
    private TMP_Text message;
    private readonly TMP_Text[] keys = new TMP_Text[4];
    private string dialogue;
    private bool externallyDriven;

    // In a standalone scene, follow visible controls until the story supplies its first cue.
    // This only changes hints. It never advances a quest, starts travel or grants an item.
    private bool popupWasOpen;
    private float firstFrame;

    private void OnLandmark(int step)
    {
        if (externallyDriven) return;
        if (step == 2 && Step <= 2) ShowLocalHint(3);
        if (step == 9 && Step == 8) ShowLocalHint(9);
    }

    private void OnTalk(GameObject player)
    {
        if (!externallyDriven && Step == 3) ShowLocalHint(4);
    }

    private void ShowLocalHint(int step)
    {
        Step = step;
        Apply();
    }

    internal void Bind(Transform hud, DesignerInventoryPopup bag, QuestWindow book,
        HabitatJournalUI encyclopedia, GameplayMinimap minimapView)
    {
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
        if (!externallyDriven)
        {
            firstFrame = -1;
            foreach (var root in gameObject.scene.GetRootGameObjects())
                foreach (var landmark in root.GetComponentsInChildren<TutorialLandmark>())
                    landmark.Reached += OnLandmark;
            var cat = GameplayUI.Local<GuideCatPrompt>(gameObject.scene);
            if (cat) cat.TalkRequested += OnTalk;
        }
        Apply();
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

    public void ShowStep(int step) => Present(step, null);

    // Pass an empty line when dialogue is drawn by the story UI instead.
    public void Present(int step, string line)
    {
        externallyDriven = true;
        Step = step;
        dialogue = line;
        if (strip) Apply();
    }

    private void Apply()
    {
        if (map && map.IsOpen && Step != 7) map.Close();
        inventory.enabled = Step == 4;
        journal.enabled = Step == 5;
        quest.enabled = Step == 6;
        if (map) map.enabled = Step == 7 || Step == 8;

        // T03 uses the real proximity prompt. T10 is owned by the transition curtain.
        (string letters, string caption) = Step switch
        {
            1 => ("", dialogue ?? "숲길을 따라 실습장으로 가 보자."),
            2 => ("WASD", "표지판 옆 고양이에게 이동하세요"),
            4 => ("I", "인벤토리 열기"),
            5 => ("K", "도감 열기"),
            6 => ("J", "퀘스트 열기"),
            7 => ("M", "지도 열기"),
            8 => ("", "다리를 건너 실습장으로 가세요"),
            9 => ("", dialogue ?? "아… 저기 보인다!"),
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
        bool popup = inventory.IsOpen || journal.IsOpen || quest.IsOpen || (map && map.IsOpen);
        if (!externallyDriven)
        {
            if (firstFrame < 0f) firstFrame = Time.unscaledTime;
            if (Step == 1 && Time.unscaledTime - firstFrame > 2.5f) ShowLocalHint(2);
            if (popupWasOpen && !popup && Step >= 4 && Step <= 7) ShowLocalHint(Step + 1);
            popupWasOpen = popup;
        }
        bool covered = SceneTransitionService.IsTraveling || StoryDialogue.IsOpen || PlayerFeedback.CurrentUntilClick != null;
        promptGroup.alpha = popup || covered ? 0 : 1;
        if (minimap) minimap.gameObject.SetActive(!popup && !covered && (Step == 7 || Step == 8));
    }
}
