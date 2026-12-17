using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Reveal TMP characters after layout so wrapping and rich text stay stable.
internal sealed class DialogueTypewriter
{
    private TMP_Text label;
    private int length;
    private float started;
    public bool IsTyping => label && label.maxVisibleCharacters < length;

    public void Begin(TMP_Text target, string text)
    {
        label = target;
        label.text = text ?? "";
        label.maxVisibleCharacters = int.MaxValue;
        label.ForceMeshUpdate(true);
        length = label.textInfo.characterCount;
        started = Time.unscaledTime;
        label.maxVisibleCharacters = 0;
    }

    public void Tick()
    {
        if (IsTyping)
            label.maxVisibleCharacters = Mathf.Min(length, Mathf.FloorToInt((Time.unscaledTime - started) * 40f));
    }

    public bool Complete()
    {
        if (!IsTyping) return false;
        label.maxVisibleCharacters = length;
        return true;
    }
}

// Shared talk box for story NPCs (guide cat, shopkeeper, neighbours) and the player's own lines, plus a small
// choice panel (the cauldron). One overlay kept across scenes, so the store scene can use it too.
// The look is borrowed from the village HUD's guide tooltip (panel sprite and font) when that HUD is loaded.
public sealed class StoryDialogue : MonoBehaviour
{
    public readonly struct Line
    {
        public readonly string speaker, text;
        public Line(string speaker, string text) { this.speaker = speaker; this.text = text; }
    }

    public readonly struct Choice
    {
        public readonly string label;
        public readonly bool enabled;
        public readonly Action picked;
        public Choice(string label, bool enabled, Action picked) { this.label = label; this.enabled = enabled; this.picked = picked; }
    }

    private const string VillageScene = "FarmLayout_WorkScene";
    private static StoryDialogue instance;
    private static int closedFrame = -1;

    private Canvas canvas;
    private RectTransform panel, choicePanel;
    private TMP_Text speaker, body, hint, choiceTitle;
    private readonly List<GameObject> choiceRows = new List<GameObject>();
    private bool styled, advance, choosing;
    private readonly DialogueTypewriter writer = new DialogueTypewriter();
    private int shownFrame;

    public static bool IsOpen => instance != null && instance.canvas != null && instance.canvas.enabled;

    // PlayerInteractor skips F while a talk is open and on the frame it closed (the same F press advanced it).
    public static bool BlocksInteraction => IsOpen || Time.frameCount - closedFrame <= 1;

    private static StoryDialogue Instance
    {
        get
        {
            if (instance == null)
            {
                var root = new GameObject("StoryDialogue");
                DontDestroyOnLoad(root);
                instance = root.AddComponent<StoryDialogue>();
                instance.Build();
            }
            instance.Style();
            return instance;
        }
    }

    public static IEnumerator Play(params Line[] lines)
    {
        StoryDialogue view = Instance;
        view.choosing = false;
        view.choicePanel.gameObject.SetActive(false);
        view.panel.gameObject.SetActive(true);
        view.canvas.enabled = true;
        foreach (Line line in lines)
        {
            view.Show(line);
            view.advance = false;
            while (!view.advance) yield return null;
        }
        view.Close();
    }

    // A modal list of buttons. Closing (button, Esc or a pick) ends it; a pick runs after the panel is closed.
    public static IEnumerator Choose(string title, IReadOnlyList<Choice> choices)
    {
        StoryDialogue view = Instance;
        Action picked = null;
        bool done = false;
        view.panel.gameObject.SetActive(false);
        view.choicePanel.gameObject.SetActive(true);
        view.canvas.enabled = true;
        view.choosing = true;
        view.writer.Begin(view.choiceTitle, title);
        foreach (GameObject row in view.choiceRows) Destroy(row);
        view.choiceRows.Clear();
        for (int i = 0; i <= choices.Count; i++)
        {
            bool close = i == choices.Count;
            Choice choice = close ? new Choice("닫기", true, null) : choices[i];
            view.choiceRows.Add(view.AddButton(i, choice.label, choice.enabled, () =>
            {
                picked = choice.picked;
                done = true;
            }));
        }
        float height = 70 + (choices.Count + 1) * 52;
        view.choicePanel.sizeDelta = new Vector2(560, height);
        while (!done && view.choosing) yield return null;
        view.Close();
        picked?.Invoke();
    }

    private void Show(Line line)
    {
        speaker.text = line.speaker ?? "";
        speaker.transform.parent.gameObject.SetActive(!string.IsNullOrEmpty(line.speaker));
        writer.Begin(body, line.text);
        hint.text = "클릭 / F  전체 보기";
        shownFrame = Time.frameCount;
    }

    // A talk that failed midway must not leave the full-screen click blocker up.
    public static void Abort()
    {
        if (instance != null && instance.canvas != null && instance.canvas.enabled) instance.Close();
    }

    private void Close()
    {
        choosing = false;
        canvas.enabled = false;
        closedFrame = Time.frameCount;
    }

    private void Update()
    {
        if (!IsOpen) return;
        writer.Tick();
        if (choosing)
        {
            if (UIEscape.WasPressed)
            {
                UIEscape.Consume();
                choosing = false;
            }
            return;
        }
        if (!writer.IsTyping) hint.text = "클릭 / F ▶";
        if (Time.frameCount == shownFrame) return;
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        if ((mouse != null && mouse.leftButton.wasPressedThisFrame) ||
            (keyboard != null && (keyboard.fKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame ||
                                  keyboard.enterKey.wasPressedThisFrame)))
        {
            if (writer.Complete()) hint.text = "클릭 / F ▶";
            else advance = true;
        }
    }

    // ---- Layout ----

    private void Build()
    {
        canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 300;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.matchWidthOrHeight = 0.5f;
        gameObject.AddComponent<GraphicRaycaster>();

        // Catches clicks so the store or HUD underneath is not operated while a line is shown.
        var blocker = NewRect("Blocker", transform);
        blocker.anchorMin = Vector2.zero;
        blocker.anchorMax = Vector2.one;
        blocker.offsetMin = blocker.offsetMax = Vector2.zero;
        blocker.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.001f);

        panel = Box("TalkPanel", transform, new Vector2(860, 150));
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0);
        panel.anchoredPosition = new Vector2(0, 40);
        var nameBox = Box("Speaker", panel, new Vector2(210, 40));
        nameBox.anchorMin = nameBox.anchorMax = nameBox.pivot = new Vector2(0, 1);
        nameBox.anchoredPosition = new Vector2(24, 22);
        speaker = Text(nameBox, 22, TextAlignmentOptions.Center, new Vector2(10, 2));
        body = Text(panel, 24, TextAlignmentOptions.TopLeft, new Vector2(36, 30));
        body.rectTransform.offsetMax = new Vector2(-36, -34);
        hint = Text(panel, 16, TextAlignmentOptions.BottomRight, new Vector2(20, 12));
        hint.text = "클릭 / F ▶";
        hint.alpha = 0.7f;

        choicePanel = Box("ChoicePanel", transform, new Vector2(560, 300));
        choicePanel.anchorMin = choicePanel.anchorMax = choicePanel.pivot = new Vector2(0.5f, 0.5f);
        choiceTitle = Text(choicePanel, 26, TextAlignmentOptions.Top, new Vector2(20, 18));
        canvas.enabled = false;
    }

    private GameObject AddButton(int index, string label, bool enabled, Action onClick)
    {
        var rect = Box("Choice" + index, choicePanel, new Vector2(500, 44));
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1);
        rect.anchoredPosition = new Vector2(0, -64 - index * 52);
        var image = rect.GetComponent<Image>();
        image.raycastTarget = true;
        image.color = enabled ? Color.white : new Color(1, 1, 1, 0.45f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.interactable = enabled;
        button.onClick.AddListener(() => onClick());
        TMP_Text text = Text(rect, 20, TextAlignmentOptions.Center, new Vector2(12, 4));
        text.text = label;
        Paint(rect);
        if (!enabled) text.alpha = 0.6f;
        EnsureEventSystem();
        return rect.gameObject;
    }

    // Buttons need an EventSystem in the active scene. Gameplay scenes already have one.
    private static void EnsureEventSystem()
    {
        if (EventSystem.current != null) return;
        var system = new GameObject("StoryEventSystem", typeof(EventSystem),
            typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
        DontDestroyOnLoad(system);
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static RectTransform Box(string name, Transform parent, Vector2 size)
    {
        RectTransform rect = NewRect(name, parent);
        rect.sizeDelta = size;
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(0.16f, 0.11f, 0.08f, 0.92f);
        image.raycastTarget = false;
        return rect;
    }

    private static TMP_Text Text(RectTransform parent, float size, TextAlignmentOptions alignment, Vector2 inset)
    {
        RectTransform rect = NewRect("Text", parent);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = inset;
        rect.offsetMax = -inset;
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.fontSize = size;
        text.alignment = alignment;
        text.color = new Color(0.98f, 0.95f, 0.88f);
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }

    // Same panel sprite and font as the HUD's guide tooltip (Mission/Tip theme), once that HUD can be found.
    private Image styleImage;
    private TMP_Text styleFont;

    private void Style()
    {
        if (styled && styleImage && styleFont) return;
        GameplayUI ui = GameplayUI.Local<GameplayUI>(SceneManager.GetSceneByName(VillageScene));
        if (!ui) ui = GameplayUI.Local<GameplayUI>(SceneManager.GetActiveScene());
        Transform sample = ui != null ? ui.transform.Find("InventoryTestCanvas/GuideTooltip/TooltipPanel") : null;
        if (sample == null) return;
        styled = true;
        styleImage = sample.GetComponent<Image>();
        styleFont = sample.Find("MainTextArea/MainText")?.GetComponent<TMP_Text>();
        Paint(transform);
        if (!panel.GetComponent<Shadow>()) DesignerGameplayHud.ReinforcePanel(panel);
        Transform nameBox = speaker.transform.parent;
        if (!nameBox.GetComponent<Shadow>()) DesignerGameplayHud.ReinforcePanel(nameBox);
    }

    private void Paint(Transform root)
    {
        if (!styled) return;
        foreach (Image image in root.GetComponentsInChildren<Image>(true))
        {
            if (image.name == "Blocker" || styleImage == null || styleImage.sprite == null) continue;
            Button button = image.GetComponent<Button>();
            image.sprite = styleImage.sprite;
            image.type = styleImage.type;
            image.pixelsPerUnitMultiplier = styleImage.pixelsPerUnitMultiplier;
            image.color = button != null && !button.interactable ? styleImage.color * new Color(1, 1, 1, 0.5f) : styleImage.color;
        }
        if (styleFont == null) return;
        foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
        {
            text.font = styleFont.font;
            text.fontSharedMaterial = styleFont.fontSharedMaterial;
            text.color = styleFont.color;
        }
    }
}
