using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Image = UnityEngine.UI.Image;
using Button = UnityEngine.UI.Button;

// Build overlay above the quickbar, styled from the local HUD's Tip panel.
[DisallowMultipleComponent]
public sealed class VillageBuildPalette : MonoBehaviour
{
    [Header("Appearance")]
    [SerializeField] private TMP_FontAsset font;
    [SerializeField] private Sprite panelSprite;
    [SerializeField] private Sprite buttonSprite;
    [SerializeField, Tooltip("Below PlayerFeedbackUI (100) and QuestWindow (250).")]
    private int sortingOrder = 90;

    private static readonly Color Cream = new Color32(255, 244, 218, 255);
    private static readonly Color Ink = new Color32(65, 39, 19, 255);
    private static readonly Color Wood = new Color32(105, 82, 65, 255);
    private static readonly Color Gold = new Color32(255, 206, 114, 255);
    private const string IdleHint = "시설을 선택하거나 설치한 시설을 클릭해 옮기세요.     WASD / 휠 드래그  시점 이동     휠  확대     B / ESC  종료";
    private TMP_Text themeText;

    private readonly List<(VillageFacilityDefinition facility, Button button, Image image)> entries =
        new List<(VillageFacilityDefinition, Button, Image)>();
    private GameObject root;
    private TMP_Text hint;

    public event Action<VillageFacilityDefinition> FacilityPicked;
    public event Action ExitRequested;

    public void Show(IReadOnlyList<VillageFacilityDefinition> facilities, Func<VillageFacilityDefinition, bool> isUnlocked)
    {
        EnsureBuilt(facilities);
        foreach (var entry in entries) entry.button.interactable = isUnlocked(entry.facility);
        SetSelected(null);
        root.SetActive(true);
    }

    public void Hide()
    {
        if (root != null) root.SetActive(false);
    }

    public void SetSelected(VillageFacilityDefinition selected)
    {
        foreach (var entry in entries)
        {
            bool locked = !entry.button.interactable;
            bool active = !locked && entry.facility == selected;
            entry.image.color = active ? Gold : Wood;
            var label = entry.button.GetComponentInChildren<TMP_Text>(true);
            label.color = locked ? new Color32(210, 196, 173, 255) : active ? Ink : Cream;
            var size = entry.facility.Footprint;
            string detail = locked ? $"잠김  ·  {size.x}×{size.y}" : $"{size.x}×{size.y}";
            label.text = $"{entry.facility.DisplayName}\n<size=75%>{detail}</size>";
        }
        SetHint(selected != null ? $"{selected.DisplayName}: 좌클릭 설치   R: 회전   우클릭 / ESC: 취소" : null);
    }

    // Null restores the idle guidance.
    public void SetHint(string message)
    {
        if (hint != null) hint.text = string.IsNullOrEmpty(message) ? IdleHint : message;
    }

    private void EnsureBuilt(IReadOnlyList<VillageFacilityDefinition> facilities)
    {
        if (root != null) return;
        root = new GameObject("VillageBuildPaletteCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform panel = CreateRect("Panel", root.transform);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0f);
        // Above the quickbar, which ends at 150 in these canvas units.
        panel.anchoredPosition = new Vector2(0f, 160f);
        panel.sizeDelta = new Vector2(1160f, 170f);
        Image background = panel.gameObject.AddComponent<Image>();
        var hud = GameplayUI.Local<DesignerGameplayHud>(gameObject.scene);
        var tip = hud ? hud.transform.Find("GuideTooltip/TooltipPanel") : null;
        var sample = tip ? tip.GetComponent<Image>() : null;
        themeText = tip ? tip.Find("MainTextArea/MainText")?.GetComponent<TMP_Text>() : null;
        if (sample)
        {
            background.sprite = sample.sprite;
            background.type = sample.type;
            background.pixelsPerUnitMultiplier = sample.pixelsPerUnitMultiplier;
            background.color = sample.color;
        }
        else
        {
            ApplySprite(background, panelSprite);
            background.color = new Color32(57, 43, 35, 240);
        }
        DesignerGameplayHud.ReinforcePanel(panel);

        hint = CreateText("Hint", panel, "", 21f);
        hint.enableAutoSizing = true;
        hint.fontSizeMin = 16f;
        hint.fontSizeMax = 21f;
        RectTransform hintRect = hint.rectTransform;
        hintRect.anchorMin = new Vector2(0f, 1f);
        hintRect.anchorMax = Vector2.one;
        hintRect.pivot = new Vector2(0.5f, 1f);
        hintRect.anchoredPosition = new Vector2(0f, -12f);
        hintRect.sizeDelta = new Vector2(-40f, 36f);

        RectTransform row = CreateRect("Buttons", panel);
        row.anchorMin = Vector2.zero;
        row.anchorMax = Vector2.one;
        row.offsetMin = new Vector2(24f, 18f);
        row.offsetMax = new Vector2(-24f, -52f);
        HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 14f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = true;

        foreach (VillageFacilityDefinition facility in facilities)
        {
            if (facility == null) continue;
            VillageFacilityDefinition picked = facility;
            Button button = CreateButton(facility.Id, row, facility.DisplayName,
                () => FacilityPicked?.Invoke(picked));
            entries.Add((facility, button, button.GetComponent<Image>()));
        }
        var exit = CreateButton("Exit", row, "건설 종료  (B)", () => ExitRequested?.Invoke());
        exit.image.color = new Color32(255, 222, 157, 255);
        exit.GetComponentInChildren<TMP_Text>().color = Ink;
        root.SetActive(false);
    }

    private static RectTransform CreateRect(string objectName, Transform parent)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static void ApplySprite(Image image, Sprite sprite)
    {
        image.sprite = sprite;
        image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
    }

    private TMP_Text CreateText(string objectName, Transform parent, string text, float size)
    {
        TextMeshProUGUI label = CreateRect(objectName, parent).gameObject.AddComponent<TextMeshProUGUI>();
        if (themeText)
        {
            label.font = themeText.font;
            label.fontSharedMaterial = themeText.fontSharedMaterial;
            label.fontStyle = themeText.fontStyle;
        }
        else if (font != null) label.font = font;
        label.text = text;
        label.fontSize = size;
        label.color = themeText ? themeText.color : Cream;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
        return label;
    }

    private Button CreateButton(string objectName, Transform parent, string text, UnityEngine.Events.UnityAction onClick)
    {
        RectTransform rect = CreateRect(objectName, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        ApplySprite(image, buttonSprite);
        var rim = rect.gameObject.AddComponent<UnityEngine.UI.Outline>();
        rim.effectColor = new Color32(226, 185, 117, 180);
        rim.effectDistance = new Vector2(1.5f, -1.5f);
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None }; // WASD pans the camera, not UI focus.
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.18f, 1.16f, 1.12f);
        colors.pressedColor = new Color32(213, 193, 170, 255);
        colors.disabledColor = new Color32(141, 143, 150, 255);
        button.colors = colors;
        button.onClick.AddListener(onClick);
        TMP_Text label = CreateText("Label", rect, text, 26f);
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
        return button;
    }
}
