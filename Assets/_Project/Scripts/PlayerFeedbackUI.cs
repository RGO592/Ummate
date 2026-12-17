using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Function-check view for the shared player feedback; the team will replace the presentation later.
// Bottom centre: "[F] ..." for the target PlayerInteractor would actually pick (same FindTarget rule).
// Above the quickbar / interaction prompt: result notifications from PlayerFeedback.Notify, stacked so consecutive messages are not lost.
// Bottom right, above the quickbar: small toasts from PlayerFeedback.Toast (quest progress, rewards, items, system notices),
// at most 3 readable at once; the oldest fades out as a new one arrives.
// PlayerFeedback.NotifyUntilClick lines use the same panel look, sit nearest the quickbar and never fade;
// while one is up a transparent full-screen blocker takes left clicks, so the dismissing click reaches no HUD button or Hex.
// Builds its own overlay canvas at runtime (same approach as TradingPostUI); one per scene that needs it.
[DisallowMultipleComponent]
public sealed class PlayerFeedbackUI : MonoBehaviour
{
    [Header("Appearance (UI ver.2 assets)")]
    [SerializeField] private TMP_FontAsset font;
    [SerializeField] private Sprite promptSprite;
    [SerializeField] private Sprite notificationSprite;
    [SerializeField, Tooltip("Above the HUD, below modal UI such as TradingPostUI (200).")]
    private int sortingOrder = 100;

    [Header("Interaction prompt")]
    [SerializeField] private PlayerInteractor interactor;
    [SerializeField] private string interactKeyLabel = "F";
    [SerializeField, Tooltip("Canvas units (1280×720) above the bottom edge. The quickbar ends at 100.")]
    private float promptBottomOffset = 112f;

    [Header("Notifications")]
    [SerializeField, Min(0.5f)] private float notificationDuration = 2f;
    [SerializeField, Min(0.05f)] private float fadeDuration = 0.4f;
    [SerializeField, Min(1)] private int maxVisible = 4;
    [SerializeField, Tooltip("Canvas units (1280×720) above the bottom edge. Keeps the 112–156 interaction-prompt lane clear.")]
    private float notificationBottomOffset = 168f;

    [Header("Toasts (PlayerFeedback.Toast: quest progress, rewards, items received, system notices)")]
    [SerializeField, Min(0.5f)] private float toastDuration = 2.5f;
    [SerializeField, Min(1)] private int maxToasts = 3;
    [SerializeField, Tooltip("Canvas units (1280×720) from the right edge; 27 ≈ 40 px at 1920×1080.")]
    private float toastRightOffset = 27f;
    [SerializeField, Tooltip("Canvas units (1280×720) above the bottom edge; the quickbar ends at 100.")]
    private float toastBottomOffset = 112f;

    // 260 × 40 canvas units = 390 × 60 px at 1920×1080; a second line grows the toast, nothing is clipped.
    private const float ToastWidth = 260f;
    private const float ToastMinHeight = 40f;
    private const float ToastFontSize = 15f;
    private const float ToastInsetX = 14f;
    private const float ToastInsetY = 9f;
    private const float FadeInDuration = 0.15f;
    private const float EntryHeight = 44f;
    private const float NotificationWidth = 480f;
    private const float TextInsetX = 20f;
    private const float TextInsetY = 12f;
    private const float EntrySpacing = 6f;
    private static readonly Color TextColor = new Color(0.27f, 0.19f, 0.12f);
    private static readonly Color PanelFallback = new Color(0.98f, 0.95f, 0.88f);

    private sealed class Entry
    {
        public RectTransform rect;
        public CanvasGroup group;
        public string message;
        public float age;
        public float targetY;
    }

    // One column of fading messages: the centre notifications above the prompt, or the bottom-right toasts.
    private sealed class Stack
    {
        public RectTransform area;
        public readonly List<Entry> entries = new List<Entry>();
        public float width, minHeight, fontSize, insetX, insetY, duration;
        public int maxVisible;
        public Vector2 anchor;
        public TextAlignmentOptions alignment;
        public bool glide; // Toasts slide to their new slot and let the oldest fade out instead of vanishing.
    }

    private Image themePanel;
    private TMP_Text themeText;
    private SpiritBuildModeController spiritBuild;
    private bool storyTheme;

    public void SetFeedbackTheme(Image panel, TMP_Text label)
    {
        themePanel = panel;
        themeText = label;
        spiritBuild = GameplayUI.Local<SpiritBuildModeController>(gameObject.scene);
        if (promptPanel)
        {
            StyleFeedback(promptPanel.GetComponent<Image>(), promptText);
            if (shownPrompt != null) SizePrompt();
        }
        // Story notices (first tools, harvest, potions) share the same appearance as their prompts.
        storyTheme = gameObject.scene.name == "Lv_Tutorial_Scene" || gameObject.scene.name == "FarmLayout_WorkScene"
            || gameObject.scene.name == "SpiritGridScene";
        if (storyTheme)
        {
            if (untilClickPanel) StyleFeedback(untilClickPanel.GetComponent<Image>(), untilClickText);
            Restyle(notifications);
        }
        Restyle(toasts);
    }

    // A quest can announce itself before the scene's shared HUD finishes binding.
    private void Restyle(Stack stack)
    {
        if (stack == null || stack.entries.Count == 0) return;
        foreach (Entry entry in stack.entries)
        {
            TMP_Text text = entry.rect.GetComponentInChildren<TMP_Text>(true);
            StyleFeedback(entry.rect.GetComponent<Image>(), text);
            SizeEntry(stack, text, entry.rect);
        }
        Layout(stack, snapNewest: true);
    }

    private void StyleFeedback(Image background, TMP_Text label)
    {
        if (!themePanel || !themeText)
        {
            // Keep early feedback readable while the shared guide is binding.
            ApplySprite(background, promptSprite);
            if (!promptSprite) background.color = new Color32(48, 36, 30, 240);
            label.color = Color.white;
            return;
        }
        background.raycastTarget = false;
        background.sprite = themePanel.sprite;
        background.type = themePanel.type;
        background.pixelsPerUnitMultiplier = themePanel.pixelsPerUnitMultiplier;
        background.color = themePanel.color;
        if (!background.GetComponent<Shadow>()) DesignerGameplayHud.ReinforcePanel(background.transform);
        label.font = themeText.font;
        label.fontSharedMaterial = themeText.fontSharedMaterial;
        label.fontStyle = themeText.fontStyle;
        label.color = themeText.color;
    }

    private Stack notifications;
    private Stack toasts;
    private GameObject root;
    private RectTransform promptPanel;
    private TMP_Text promptText;
    private string shownPrompt;
    private string fieldHint, growthHint;
    private int growthSeconds;
    private bool actionPrompt;
    private readonly Collider[] fieldHits = new Collider[32];

    // The narrative controller supplies receipt flags and the actual timer. No inventory checks or gates here.
    public void ShowPreparationHint(bool supplies, bool tools)
    {
        fieldHint = (supplies, tools) switch
        {
            (false, false) => "상점에서 물품을, 협회에서 도구를 받아 오세요.",
            (false, true) => "상점에서 물품을 받아 오세요.",
            (true, false) => "협회에서 도구를 받아 오세요.",
            _ => null
        };
    }

    public void ShowGrowthHint(int secondsRemaining)
    {
        if (growthSeconds == secondsRemaining) return;
        growthSeconds = secondsRemaining;
        growthHint = secondsRemaining > 0 ? $"성장 중... {secondsRemaining}초" : null;
    }

    private bool NearField()
    {
        // Before the first plot is placed there is only the story's practice area.
        var config = StarterStoryConfig.Instance;
        if (config)
        {
            var offset = interactor.transform.position - config.FieldHintPosition;
            offset.y = 0;
            if (offset.sqrMagnitude <= config.FieldHintRadius * config.FieldHintRadius) return true;
        }
        // Empty plots without seeds are deliberately excluded from PlayerInteractor's F targets.
        int count = Physics.OverlapSphereNonAlloc(interactor.transform.position, interactor.InteractionDistance,
            fieldHits, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < count; ++i)
            if (fieldHits[i].GetComponentInParent<FarmPlot>()) return true;
        return false;
    }
    private RectTransform untilClickPanel;
    private CanvasGroup untilClickGroup;
    private TMP_Text untilClickText;
    private readonly DialogueTypewriter storyWriter = new DialogueTypewriter();
    private GameObject clickBlocker;
    // Every live until-click blocker. It only swallows left clicks meant for the world (hex placement, picks);
    // CameraFollow lets the wheel zoom and right-drag pitch pass through it, as through no UI at all.
    private static readonly HashSet<GameObject> untilClickBlockers = new HashSet<GameObject>();
    public static bool IsUntilClickBlocker(GameObject target) => target != null && untilClickBlockers.Contains(target);
    private readonly List<RaycastResult> uiHits = new List<RaycastResult>();
    private float untilClickAge;
    private bool waitingForRelease;

    private void OnEnable()
    {
        EnsureBuilt();
        PlayerFeedback.Notified += Show;
        PlayerFeedback.Toasted += ShowToast;
        PlayerFeedback.UntilClickChanged += RefreshUntilClick;
        RefreshUntilClick();
    }

    // Suspended scenes (regional travel) and disabled views drop what they were showing; nothing stale returns.
    // An undismissed NotifyUntilClick line stays queued in PlayerFeedback and shows again on the next enable.
    private void OnDestroy() { if (clickBlocker != null) untilClickBlockers.Remove(clickBlocker); }

    private void OnDisable()
    {
        PlayerFeedback.Notified -= Show;
        PlayerFeedback.Toasted -= ShowToast;
        PlayerFeedback.UntilClickChanged -= RefreshUntilClick;
        foreach (Stack stack in new[] { notifications, toasts })
        {
            if (stack == null) continue;
            foreach (Entry entry in stack.entries) if (entry.rect != null) Destroy(entry.rect.gameObject);
            stack.entries.Clear();
        }
        SetPrompt(null);
        waitingForRelease = false;
        if (untilClickPanel != null) untilClickPanel.gameObject.SetActive(false);
        if (clickBlocker != null) clickBlocker.SetActive(false);
    }

    private void Update() => HandleUntilClickInput();

    private void LateUpdate()
    {
        RefreshPrompt();
        if (spiritBuild && notifications?.area != null)
            notifications.area.anchoredPosition = Vector2.up * (spiritBuild.IsBuildMode
                ? Mathf.Max(notificationBottomOffset, 246f) : notificationBottomOffset);
        if (spiritBuild && toasts.entries.Count > 0)
        {
            // Clear the build bar and status line while the ecosystem tools are open.
            float bottom = spiritBuild.IsBuildMode ? 246f : 128f;
            toasts.area.anchoredPosition = new Vector2(-toastRightOffset, Mathf.Max(toastBottomOffset, bottom));
        }
        Age(notifications, Time.unscaledDeltaTime);
        Age(toasts, Time.unscaledDeltaTime);
        FadeInUntilClick(Time.unscaledDeltaTime);
    }

    // ---- Interaction prompt ----

    private void RefreshPrompt()
    {
        string prompt = null;
        // Modal UI and sleep disable PlayerInteractor through their existing input lock lists, which hides this too.
        if (interactor != null && interactor.isActiveAndEnabled && !SceneTransitionService.IsTraveling && !StoryDialogue.IsOpen)
        {
            Interactable target = interactor.FindTarget();
            if (fieldHint != null && (target is FarmPlot || (target == null && NearField())))
            {
                SetPrompt(fieldHint, false);
                return;
            }
            if (target != null) prompt = target.GetInteractionPrompt(interactor.gameObject);
            if (growthHint != null && string.IsNullOrEmpty(prompt))
            {
                SetPrompt(growthHint, false);
                return;
            }
            if (target is FarmPlot)
            {
                if (prompt == "씨앗 심기") prompt = "퀵바에서 씨앗 선택 후 심기";
                else if (prompt == "물 주기") prompt = "물뿌리개 선택 후 물 주기";
            }
        }
        SetPrompt(prompt);
    }

    private void SetPrompt(string prompt, bool action = true)
    {
        if (string.IsNullOrWhiteSpace(prompt)) prompt = null;
        if ((prompt == shownPrompt && action == actionPrompt) || promptPanel == null) return;
        actionPrompt = action;
        shownPrompt = prompt;
        promptPanel.gameObject.SetActive(prompt != null);
        if (prompt == null) return;
        promptText.text = action ? $"<b>[{interactKeyLabel}]</b>  {prompt}" : prompt;
        SizePrompt();
    }

    private void SizePrompt()
    {
        promptPanel.sizeDelta = new Vector2(promptText.GetPreferredValues(promptText.text).x + 32f, 36f);
    }

    // ---- Notifications ----

    private void Show(string message) => Push(notifications, message);
    private void ShowToast(string message) => Push(toasts, message);

    private void Push(Stack stack, string message)
    {
        if (root == null || stack == null) return;
        List<Entry> entries = stack.entries;
        // The same message again (e.g. a repeated failure) restarts its timer instead of stacking.
        Entry newest = entries.Count > 0 ? entries[entries.Count - 1] : null;
        if (newest != null && newest.message == message)
        {
            newest.age = Mathf.Min(newest.age, FadeInDuration);
            return;
        }
        if (stack.glide)
        {
            // At most maxVisible readable toasts: the oldest starts fading as a new one arrives
            // (a previous one still fading out is dropped), so a burst never piles up.
            while (entries.Count >= stack.maxVisible) RemoveAt(stack, 0);
            if (entries.Count == stack.maxVisible - 1 && entries.Count > 0) entries[0].age = Mathf.Max(entries[0].age, stack.duration - fadeDuration);
        }
        // Oldest first: every message is shown at least briefly before it is pushed out.
        else while (entries.Count >= stack.maxVisible) RemoveAt(stack, 0);

        RectTransform rect = CreateRect("Notification", stack.area);
        rect.anchorMin = rect.anchorMax = rect.pivot = stack.anchor;
        var background = rect.gameObject.AddComponent<Image>();
        CanvasGroup group = rect.gameObject.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = group.interactable = false;
        TMP_Text text = CreateText("Text", rect, message, stack.fontSize);
        if (stack == toasts || storyTheme) StyleFeedback(background, text);
        else ApplySprite(background, notificationSprite);
        Stretch((RectTransform)text.transform);
        text.rectTransform.offsetMin = new Vector2(stack.insetX, stack.insetY);
        text.rectTransform.offsetMax = new Vector2(-stack.insetX, -stack.insetY);
        text.alignment = stack.alignment;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        SizeEntry(stack, text, rect);
        entries.Add(new Entry { rect = rect, group = group, message = message });
        Layout(stack, snapNewest: true);
    }

    private static void SizeEntry(Stack stack, TMP_Text text, RectTransform rect)
    {
        // Typical short feedback fits one or two lines. Measure instead of clipping
        // unusually long notices: the same fixed width can grow vertically if necessary.
        float textHeight = text.GetPreferredValues(text.text, stack.width - stack.insetX * 2f, Mathf.Infinity).y;
        rect.sizeDelta = new Vector2(stack.width, Mathf.Max(stack.minHeight, Mathf.Ceil(textHeight) + stack.insetY * 2f));
    }

    private void Age(Stack stack, float deltaTime)
    {
        if (stack == null) return;
        List<Entry> entries = stack.entries;
        bool removed = false;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            Entry entry = entries[i];
            entry.age += deltaTime;
            float fadeStart = stack.duration;
            if (entry.age >= fadeStart + fadeDuration) { RemoveAt(stack, i); removed = true; continue; }
            entry.group.alpha = entry.age < FadeInDuration ? entry.age / FadeInDuration
                : entry.age < fadeStart ? 1f : 1f - (entry.age - fadeStart) / fadeDuration;
            if (stack.glide)
            {
                Vector2 position = entry.rect.anchoredPosition;
                position.y = Mathf.Lerp(position.y, entry.targetY, 1f - Mathf.Exp(-14f * deltaTime));
                entry.rect.anchoredPosition = position;
            }
        }
        if (removed) Layout(stack, snapNewest: false);
    }

    private static void RemoveAt(Stack stack, int index)
    {
        if (stack.entries[index].rect != null) Destroy(stack.entries[index].rect.gameObject);
        stack.entries.RemoveAt(index);
    }

    private void LayoutNotifications() => Layout(notifications, snapNewest: false);

    private void Layout(Stack stack, bool snapNewest)
    {
        if (stack == null) return;
        List<Entry> entries = stack.entries;
        float offset = 0f;
        if (stack == notifications && untilClickPanel != null && untilClickPanel.gameObject.activeSelf)
            offset = untilClickPanel.sizeDelta.y + EntrySpacing;
        // Keep the latest message nearest the bottom; older entries stack upward.
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            Entry entry = entries[i];
            entry.targetY = offset;
            // Gliding toasts move to their slot in Age; a new one appears in place.
            if (!stack.glide || (snapNewest && i == entries.Count - 1))
                entry.rect.anchoredPosition = new Vector2(0f, offset);
            offset += entry.rect.sizeDelta.y + EntrySpacing;
        }
    }

    // ---- Click-to-dismiss line ----

    private void RefreshUntilClick()
    {
        if (untilClickPanel == null) return;
        string message = PlayerFeedback.CurrentUntilClick;
        bool show = message != null;
        if (show && (!untilClickPanel.gameObject.activeSelf || untilClickText.text != message))
        {
            untilClickPanel.gameObject.SetActive(true);
            float textHeight = untilClickText.GetPreferredValues(message, NotificationWidth - TextInsetX * 2f, Mathf.Infinity).y;
            untilClickPanel.sizeDelta = new Vector2(NotificationWidth, Mathf.Max(EntryHeight, Mathf.Ceil(textHeight) + TextInsetY * 2f));
            storyWriter.Begin(untilClickText, message);
            untilClickAge = 0f;
            untilClickGroup.alpha = 0f;
        }
        untilClickPanel.gameObject.SetActive(show);
        // The blocker outlives the line until the dismissing press is released (see HandleUntilClickInput).
        clickBlocker.SetActive(show || waitingForRelease);
        LayoutNotifications();
    }

    private void HandleUntilClickInput()
    {
        if (clickBlocker == null || !clickBlocker.activeSelf) return;
        Mouse mouse = Mouse.current;
        if (waitingForRelease)
        {
            // Hex placement / camera pan check the UI under the pointer on press and while held, so the
            // blocker stays until release; a click that started on it never turns into a drag or pick.
            if (mouse != null && mouse.leftButton.isPressed) return;
            waitingForRelease = false;
            RefreshUntilClick();
            return;
        }
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame || !PointerOnBlocker(mouse.position.ReadValue())) return;
        waitingForRelease = true;
        if (storyWriter.Complete()) return;
        PlayerFeedback.DismissUntilClick();
    }

    // Only a press that lands on the blocker dismisses: modal UI drawn above this canvas
    // (TradingPostUI, QuestWindow, PauseMenu) keeps its own clicks.
    private bool PointerOnBlocker(Vector2 screen)
    {
        EventSystem events = EventSystem.current;
        if (events == null) return true;
        uiHits.Clear();
        events.RaycastAll(new PointerEventData(events) { position = screen }, uiHits);
        return uiHits.Count > 0 && uiHits[0].gameObject == clickBlocker;
    }

    private void FadeInUntilClick(float deltaTime)
    {
        if (untilClickPanel == null || !untilClickPanel.gameObject.activeSelf) return;
        storyWriter.Tick();
        if (untilClickGroup.alpha >= 1f) return;
        untilClickAge += deltaTime;
        untilClickGroup.alpha = Mathf.Clamp01(untilClickAge / FadeInDuration);
    }

    // ---- Construction ----

    private void EnsureBuilt()
    {
        if (root != null) return;
        root = new GameObject("PlayerFeedbackCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        root.transform.SetParent(transform, false);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        // Same reference as the existing HUD canvas, so offsets line up with the quickbar and Tip panel.
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        scaler.matchWidthOrHeight = 0.5f;
        // The raycaster only ever hits the click blocker below; every other graphic here has raycastTarget off,
        // so ordinary notifications never take clicks from the HUD or the build bar.
        root.AddComponent<GraphicRaycaster>();

        RectTransform blocker = CreateRect("UntilClickBlocker", root.transform);
        Stretch(blocker);
        Image blockerImage = blocker.gameObject.AddComponent<Image>();
        blockerImage.color = Color.clear;
        blockerImage.raycastTarget = true;
        clickBlocker = blocker.gameObject;
        untilClickBlockers.Add(clickBlocker);
        clickBlocker.SetActive(false);

        promptPanel = CreateRect("InteractionPrompt", root.transform);
        promptPanel.anchorMin = promptPanel.anchorMax = promptPanel.pivot = new Vector2(0.5f, 0f);
        promptPanel.anchoredPosition = new Vector2(0f, promptBottomOffset);
        promptText = CreateText("Text", promptPanel, "", 17f);
        StyleFeedback(promptPanel.gameObject.AddComponent<Image>(), promptText);
        Stretch((RectTransform)promptText.transform);
        promptPanel.gameObject.SetActive(false);

        RectTransform notificationArea = CreateRect("Notifications", root.transform);
        notificationArea.anchorMin = notificationArea.anchorMax = notificationArea.pivot = new Vector2(0.5f, 0f);
        notificationArea.anchoredPosition = new Vector2(0f, notificationBottomOffset);
        notifications = new Stack
        {
            area = notificationArea, width = NotificationWidth, minHeight = EntryHeight, fontSize = 19f,
            insetX = TextInsetX, insetY = TextInsetY, duration = notificationDuration, maxVisible = maxVisible,
            anchor = new Vector2(0.5f, 0f), alignment = TextAlignmentOptions.Center,
        };

        // Bottom-right toast column, above the quickbar (which spans x 23–77 %, y 16–100) and clear of it.
        RectTransform toastArea = CreateRect("Toasts", root.transform);
        toastArea.anchorMin = toastArea.anchorMax = toastArea.pivot = new Vector2(1f, 0f);
        toastArea.anchoredPosition = new Vector2(-toastRightOffset, Mathf.Max(toastBottomOffset, 128f));
        toasts = new Stack
        {
            area = toastArea, width = ToastWidth, minHeight = ToastMinHeight, fontSize = ToastFontSize,
            insetX = ToastInsetX, insetY = ToastInsetY, duration = toastDuration, maxVisible = maxToasts,
            anchor = new Vector2(1f, 0f), alignment = TextAlignmentOptions.Left, glide = true,
        };

        // Same pill as a notification (sprite, 480 width, wrapped 19pt text), built once and reused.
        untilClickPanel = CreateRect("UntilClickNotification", notificationArea);
        untilClickPanel.anchorMin = untilClickPanel.anchorMax = untilClickPanel.pivot = new Vector2(0.5f, 0f);
        ApplySprite(untilClickPanel.gameObject.AddComponent<Image>(), notificationSprite);
        untilClickGroup = untilClickPanel.gameObject.AddComponent<CanvasGroup>();
        untilClickGroup.blocksRaycasts = untilClickGroup.interactable = false;
        untilClickText = CreateText("Text", untilClickPanel, "", 19f);
        if (storyTheme) StyleFeedback(untilClickPanel.GetComponent<Image>(), untilClickText);
        Stretch((RectTransform)untilClickText.transform);
        untilClickText.rectTransform.offsetMin = new Vector2(TextInsetX, TextInsetY);
        untilClickText.rectTransform.offsetMax = new Vector2(-TextInsetX, -TextInsetY);
        untilClickText.textWrappingMode = TextWrappingModes.Normal;
        untilClickText.overflowMode = TextOverflowModes.Overflow;
        untilClickPanel.anchoredPosition = Vector2.zero;
        untilClickPanel.gameObject.SetActive(false);
    }

    private static RectTransform CreateRect(string objectName, Transform parent)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static void ApplySprite(Image image, Sprite sprite)
    {
        image.raycastTarget = false;
        image.sprite = sprite;
        image.color = sprite != null ? Color.white : PanelFallback;
        image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        // HUD panel sprites have ~24-28 px borders; halve them so 40-44 unit tall pills keep round corners.
        if (image.type == Image.Type.Sliced) image.pixelsPerUnitMultiplier = 2f;
    }

    private TMP_Text CreateText(string objectName, Transform parent, string text, float size)
    {
        TextMeshProUGUI label = CreateRect(objectName, parent).gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) label.font = font;
        label.text = text;
        label.fontSize = size;
        label.color = TextColor;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Ellipsis;
        return label;
    }
}
