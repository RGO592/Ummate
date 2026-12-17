using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The scene's quest window owns the journal and its input lock. GameplayUI supplies the book artwork.
[DisallowMultipleComponent]
public sealed class HabitatJournalUI : MonoBehaviour
{
    private static readonly Color TextColor = new Color(0.27f, 0.19f, 0.12f);
    private static readonly Color MutedColor = new Color(0.45f, 0.38f, 0.3f);
    private static readonly Color FoundColor = new Color(0.25f, 0.5f, 0.22f);
    private static readonly Color PanelFallback = new Color(0.98f, 0.95f, 0.88f);
    private static readonly Color SlotFill = new Color(0.93f, 0.89f, 0.8f);
    private static readonly Color SlotEdge = new Color(0.55f, 0.42f, 0.28f);
    private const float SlotWidth = 84f;
    private static Sprite hexSprite;

    private TMP_FontAsset font, titleFont;
    private Sprite coverSprite, bookmarkSprite;
    private Sprite panelSprite, closeSprite;
    private int sortingOrder = 255;
    private Behaviour[] inputComponents;
    private Rigidbody playerBody;
    private PauseMenu pauseMenu;
    private TradingPostUI tradingPost;
    private SleepTransition sleepTransition;
    private QuestWindow questWindow;

    private HabitatCatalog catalog;
    private GameObject root;
    private GameObject designerBook;
    private Transform tabs, titles, cards, details;
    private Sprite selectedCard;
    private int region, animal;
    private static readonly string[] ForestIds = { "bee", "rabbit", "squirrel", "otter", "deer" };
    [System.Serializable]
    public struct HintIcons
    {
        public Sprite flower, tree, mushroom, water, rock;

        public Sprite Get(EnvironmentTileType tile) => tile switch
        {
            EnvironmentTileType.Flower => flower,
            EnvironmentTileType.Tree => tree,
            EnvironmentTileType.Mushroom => mushroom,
            EnvironmentTileType.Water => water,
            EnvironmentTileType.Rock => rock,
            _ => null
        };
    }

    private HintIcons hintIcons;
    private RectTransform listRoot, previewRoot, requirementIcons;
    private TMP_Text nameText, stateText, requirementText;
    private readonly List<(HabitatDefinition habitat, Image background, TMP_Text label)> rows =
        new List<(HabitatDefinition, Image, TMP_Text)>();
    private HabitatDefinition selected;
    private bool[] previouslyEnabled;

    public bool IsOpen { get; private set; }

    public void Configure(TMP_FontAsset uiFont, Sprite panel, Sprite button, Sprite close, int order, Behaviour[] inputs,
        Rigidbody body, PauseMenu pause, TradingPostUI trading, SleepTransition sleep, QuestWindow quests)
    {
        font = uiFont; panelSprite = panel; closeSprite = close; sortingOrder = order;
        inputComponents = inputs; playerBody = body; pauseMenu = pause; tradingPost = trading; sleepTransition = sleep;
        questWindow = quests;
    }

    public void BindBook(Sprite cover, Sprite pages, Sprite bookmark, Sprite close, TMP_FontAsset heading, TMP_FontAsset body,
        GameObject prefab = null, HintIcons icons = default)
    {
        hintIcons = icons;
        designerBook = prefab;
        coverSprite = cover;
        panelSprite = pages;
        bookmarkSprite = bookmark;
        closeSprite = close;
        titleFont = heading;
        font = body;
    }

    private static bool TogglePressed => Application.isFocused && Keyboard.current != null && Keyboard.current.kKey.wasPressedThisFrame;

    private void Update()
    {
        if (IsOpen)
        {
            // Consumed so the same Esc press does not also open the pause menu.
            if (UIEscape.WasPressed) { UIEscape.Consume(); Close(); }
            else if (TogglePressed) Close();
            return;
        }
        if (TogglePressed) Open();
    }

    private void OnEnable()
    {
        HabitatRecords.FirstDiscovered += OnRecordsChanged;
        HabitatRecords.Restored += Refresh;
    }

    // Suspending or unloading the scene must never leave the player locked.
    private void OnDisable()
    {
        HabitatRecords.FirstDiscovered -= OnRecordsChanged;
        HabitatRecords.Restored -= Refresh;
        Close();
    }

    private void OnRecordsChanged(string id) => Refresh();

    private bool CanOpen() =>
        isActiveAndEnabled && !SceneTransitionService.IsTraveling &&
        (pauseMenu == null || !pauseMenu.IsOpen) && (tradingPost == null || !tradingPost.IsOpen) &&
        (sleepTransition == null || !sleepTransition.IsSleeping) && (questWindow == null || !questWindow.IsOpen);

    public void Open()
    {
        if (IsOpen || !CanOpen()) return;
        catalog = catalog != null ? catalog : HabitatCatalog.Load();
        if (catalog == null)
        {
            Debug.LogWarning($"도감 데이터가 없습니다 (Resources/{HabitatCatalog.ResourcePath}).", this);
            return;
        }
        EnsureBuilt();
        IsOpen = true;
        LockInput();
        if (selected == null && catalog.Habitats.Count > 0) selected = catalog.Habitats[0];
        root.SetActive(true);
        AudioManager.Play(GameSfx.MenuToggle);
        Refresh();
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        if (root != null) root.SetActive(false);
        UnlockInput();
        // Player closes only: suspending or unloading the scene (OnDisable) stays quiet.
        if (isActiveAndEnabled) AudioManager.Play(GameSfx.MenuToggle);
    }

    private void Select(HabitatDefinition habitat)
    {
        selected = habitat;
        Refresh();
    }

    // ---- View ----

    private void Refresh()
    {
        if (!IsOpen || root == null || catalog == null) return;
        if (tabs) { RefreshBook(); return; }
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            bool found = HabitatRecords.IsDiscovered(row.habitat.Id);
            row.label.text = $"{i + 1:00}     {(found ? row.habitat.DisplayName : "미발견")}";
            row.label.color = found ? TextColor : MutedColor;
            row.background.color = row.habitat == selected
                ? new Color(0.78f, 0.56f, 0.26f, 0.38f) : new Color(0.76f, 0.60f, 0.38f, 0.12f);
        }
        if (selected == null) return;
        bool discovered = HabitatRecords.IsDiscovered(selected.Id);
        nameText.text = discovered ? selected.DisplayName : "미발견 서식지";
        stateText.text = discovered ? "발견함" : "아직 발견하지 못했어";
        stateText.color = discovered ? FoundColor : MutedColor;
        requirementText.text = discovered ? $"필요한 환경   {selected.RequirementText}" : "서식지를 발견하면 동물 이름과 필요한 환경이 기록돼요.";
        BuildPreview(selected, discovered);
    }

    // Axial offsets illustrate one possible layout for freely connected habitats.
    private void BuildPreview(HabitatDefinition habitat, bool discovered)
    {
        for (int i = previewRoot.childCount - 1; i >= 0; i--)
        {
            var previous = previewRoot.GetChild(i).gameObject;
            previous.SetActive(false);
            Destroy(previous);
        }
        IReadOnlyList<HabitatDefinition.PatternCell> pattern = habitat.Pattern;
        if (pattern.Count == 0) return;
        var centres = new List<Vector2>();
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
        foreach (HabitatDefinition.PatternCell cell in pattern)
        {
            Vector3 local = HexMetrics.LocalCenter(cell.offset, SlotWidth);
            var point = new Vector2(local.x, local.z);
            centres.Add(point);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        Vector2 middle = (min + max) * 0.5f;
        float height = SlotWidth * 2f / HexMetrics.Sqrt3;
        if (tabs)
        {
            Vector2 span = max - min + new Vector2(SlotWidth, height);
            Vector2 area = previewRoot.sizeDelta;
            previewRoot.localScale = Vector3.one * Mathf.Min(1f, area.x / span.x, area.y / span.y);
        }
        for (int i = 0; i < centres.Count; i++)
        {
            Vector2 position = centres[i] - middle;
            EnvironmentTileType tile = pattern[i].tile;
            Color fill = discovered ? Color.Lerp(SlotFill, EnvironmentTileTypes.DefaultColor(tile), 0.45f) : SlotFill;
            Image edge = CreateHex("SlotEdge", previewRoot, position, new Vector2(SlotWidth, height) * 0.96f, SlotEdge);
            CreateHex("Slot", edge.transform, Vector2.zero, new Vector2(SlotWidth, height) * 0.86f, fill);
            TMP_Text mark = CreateText("Mark", edge.transform, discovered ? EnvironmentTileTypes.DisplayName(tile) : "?",
                discovered ? 24f : 30f, TextAlignmentOptions.Center);
            mark.color = discovered ? TextColor : MutedColor;
            Stretch((RectTransform)mark.transform);
        }
    }

    private void BuildBook()
    {
        root = Instantiate(designerBook, transform, false);
        var canvas = root.GetComponent<Canvas>();
        canvas.sortingOrder = sortingOrder;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        var dim = CreateRect("Dim", root.transform);
        Stretch(dim);
        dim.SetAsFirstSibling();
        dim.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .3f);
        tabs = root.transform.Find("Tap_Panel");
        titles = root.transform.Find("Selection Window/Title");
        cards = root.transform.Find("Selection Window/Animal selection");
        details = root.transform.Find("Animal Description");
        var selection = cards.Find("Animal_Choice").GetComponent<Image>();
        selectedCard = selection.sprite;
        selection.gameObject.SetActive(false);
        for (int i = 0; i < tabs.childCount; i++)
        {
            int tab = i;
            BindChoice(tabs.GetChild(i), () => { region = tab; animal = 0; Refresh(); });
            var group = cards.GetChild(i);
            for (int j = 0; j < group.childCount; j++)
            {
                int index = j;
                BindChoice(group.GetChild(j), () => { animal = index; Refresh(); });
            }
        }
        var close = CreateButton("Close", root.transform, Close);
        var closeRect = (RectTransform)close.transform;
        closeRect.anchoredPosition = new Vector2(790, 387);
        closeRect.sizeDelta = new Vector2(88, 89);
        ApplySprite(close.image, closeSprite, PanelFallback);
        Stretch(CreateText("Cross", closeRect, "×", 48, TextAlignmentOptions.Center).rectTransform);
    }

    private void BindChoice(Transform target, UnityEngine.Events.UnityAction action)
    {
        var hit = CreateButton("Select", target, action);
        Stretch((RectTransform)hit.transform);
        hit.image.color = Color.clear;
    }

    private HabitatDefinition ForestEntry(int index)
    {
        foreach (var habitat in catalog.Habitats)
            if (habitat && habitat.Id == ForestIds[index]) return habitat;
        return null;
    }

    private void RefreshBook()
    {
        for (int i = 0; i < tabs.childCount; i++)
        {
            bool active = i == region;
            var tab = tabs.GetChild(i);
            tab.Find(tab.name + "_on").gameObject.SetActive(active);
            tab.Find(tab.name + "_off").gameObject.SetActive(!active);
            titles.GetChild(i).gameObject.SetActive(active);
            cards.GetChild(i).gameObject.SetActive(active);
            details.GetChild(i).gameObject.SetActive(active);
        }
        var group = cards.GetChild(region);
        for (int i = 0; i < group.childCount; i++)
        {
            var entry = region == 0 ? ForestEntry(i) : null;
            bool found = entry && HabitatRecords.IsDiscovered(entry.Id);
            // Animal_Choice includes opaque paper. Replace the backing, never cover the art.
            var backing = group.GetChild(i).Find("Animal_").GetComponent<Image>();
            backing.overrideSprite = i == animal ? selectedCard : null;
            foreach (Transform part in group.GetChild(i))
                foreach (Transform state in part)
                {
                    if (state.name == "A_Undeveloped") state.gameObject.SetActive(!found);
                    else if (state.name.StartsWith("A_Discovery")) state.gameObject.SetActive(found);
                }
        }
        selected = region == 0 ? ForestEntry(animal) : null;
        bool discovered = selected && HabitatRecords.IsDiscovered(selected.Id);
        var pages = details.GetChild(region);
        Transform page = null;
        foreach (Transform candidate in pages)
        {
            // Desert and Snowfield each have five matching silhouettes and one shared page.
            bool match = pages.childCount == 1 || candidate.name.StartsWith((animal + 1) + ".");
            if (region == 0 && animal == 0) match &= candidate.name.EndsWith(discovered ? "_on" : "_off");
            candidate.gameObject.SetActive(match);
            if (match) page = candidate;
        }
        if (previewRoot) previewRoot.gameObject.SetActive(false);
        if (requirementIcons) requirementIcons.gameObject.SetActive(false);
        if (!page) return;
        // Only the bee has a separate locked page. Use the card's silhouette
        // for all forest entries, restoring the authored portrait on discovery.
        if (region == 0)
        {
            var portrait = page.Find("Animal").GetComponent<Image>();
            var silhouette = group.GetChild(animal).Find("Animal_/A_Undeveloped").GetComponent<Image>();
            portrait.overrideSprite = discovered ? null : silhouette.sprite;
            portrait.preserveAspect = true;
            page.Find("Title_NameTag/Name").GetComponent<TMP_Text>().text =
                discovered ? selected.DisplayName : "???";
        }
        if (region != 0) return;
        var diagram = page.Find("Layout diagram");
        if (diagram) diagram.gameObject.SetActive(!discovered);
        var heading = page.Find("Category_Layout diagram")?.GetComponentInChildren<TMP_Text>(true);
        if (heading)
        {
            heading.text = discovered && selected.AnyConnectedShape ? "배치 예시" : "배치도";
            if (!heading.enableAutoSizing) heading.fontSizeMax = heading.fontSize;
            heading.fontSizeMin = 14f;
            heading.enableAutoSizing = true;
        }
        if (discovered)
        {
            if (!previewRoot) previewRoot = CreateRect("Pattern", page);
            previewRoot.SetParent(page, false);
            previewRoot.anchoredPosition = new Vector2(205f, 224f);
            previewRoot.sizeDelta = new Vector2(220f, 126f);
            previewRoot.gameObject.SetActive(true);
            BuildPreview(selected, true);
        }

        var hint = page.Find("Hint/Background");
        if (!hint) return;
        var hidden = hint.Find("off");
        if (hidden) hidden.gameObject.SetActive(!discovered);
        var authoredIcons = hint.Find("on");
        if (authoredIcons) authoredIcons.gameObject.SetActive(false);
        if (!discovered || selected.Pattern.Count == 0) return;

        if (!requirementIcons) requirementIcons = CreateRect("RequiredTiles", hint);
        requirementIcons.SetParent(hint, false);
        Stretch(requirementIcons);
        requirementIcons.gameObject.SetActive(true);
        // Keep duplicate cells: the otter, for example, requires two water tiles.
        int count = selected.Pattern.Count;
        float spacing = Mathf.Min(235f, 630f / count);
        for (int i = 0; i < count; i++)
        {
            var icon = i < requirementIcons.childCount
                ? requirementIcons.GetChild(i).GetComponent<Image>()
                : CreateRect("Tile", requirementIcons).gameObject.AddComponent<Image>();
            icon.sprite = hintIcons.Get(selected.Pattern[i].tile);
            icon.gameObject.SetActive(icon.sprite != null);
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            icon.rectTransform.sizeDelta = Vector2.one * Mathf.Min(192f, spacing);
            icon.rectTransform.anchoredPosition = new Vector2((i - (count - 1) * .5f) * spacing, 0f);
        }
        for (int i = count; i < requirementIcons.childCount; i++)
            requirementIcons.GetChild(i).gameObject.SetActive(false);
    }

    // Retain the runtime book for scenes without the shared GameplayUI.

    private void EnsureBuilt()
    {
        if (root != null) return;
        if (designerBook) { BuildBook(); return; }
        root = new GameObject("HabitatJournalCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        RectTransform dim = CreateRect("Dim", root.transform);
        Stretch(dim);
        dim.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.38f);

        RectTransform book = CreateRect("Book", root.transform);
        book.sizeDelta = new Vector2(1765f, 975f);
        ApplySprite(book.gameObject.AddComponent<Image>(), coverSprite, SlotEdge);

        RectTransform pages = CreateRect("Pages", book);
        pages.sizeDelta = new Vector2(1703f, 932f);
        pages.anchoredPosition = new Vector2(0f, 9f);
        // The ver.3 book includes its paper and spine in the cover artwork.
        if (panelSprite || !coverSprite)
            ApplySprite(pages.gameObject.AddComponent<Image>(), panelSprite, PanelFallback);

        // Both pages have an inner margin at the fold. The single ribbon marks the forest/river section.
        RectTransform left = PageContent("Index", pages, -416f);
        TMP_Text title = CreateText("Title", left, "생태 도감", 64f, TextAlignmentOptions.Left);
        if (titleFont != null) title.font = titleFont;
        Strip(title.rectTransform, -52f, 88f);
        TMP_Text category = CreateText("Category", left, "숲과 강", 36f, TextAlignmentOptions.Left);
        category.color = FoundColor;
        Strip(category.rectTransform, -151f, 56f);
        listRoot = CreateRect("List", left);
        Strip(listRoot, -417f, 440f);
        VerticalLayoutGroup list = listRoot.gameObject.AddComponent<VerticalLayoutGroup>();
        list.spacing = 12f;
        list.childControlWidth = list.childControlHeight = true;
        list.childForceExpandWidth = true;
        list.childForceExpandHeight = false;
        foreach (HabitatDefinition habitat in catalog.Habitats)
        {
            if (habitat == null) continue;
            HabitatDefinition target = habitat;
            Button row = CreateButton($"Row_{habitat.Id}", listRoot, () => Select(target));
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 76f;
            TMP_Text label = CreateText("Label", row.transform, "", 34f, TextAlignmentOptions.MidlineLeft);
            Stretch(label.rectTransform);
            label.margin = new Vector4(24f, 0f, 12f, 0f);
            rows.Add((habitat, row.GetComponent<Image>(), label));
        }

        RectTransform detail = PageContent("Detail", pages, 416f);
        nameText = CreateText("Name", detail, "", 52f, TextAlignmentOptions.Left);
        if (titleFont != null) nameText.font = titleFont;
        Strip(nameText.rectTransform, -52f, 82f);
        stateText = CreateText("State", detail, "", 32f, TextAlignmentOptions.Left);
        Strip(stateText.rectTransform, -138f, 52f);
        TMP_Text patternLabel = CreateText("PatternLabel", detail, "서식지 패턴", 32f, TextAlignmentOptions.Left);
        Strip(patternLabel.rectTransform, -235f, 52f);
        RectTransform frame = CreateRect("PreviewFrame", detail);
        Strip(frame, -402f, 266f);
        frame.gameObject.AddComponent<Image>().color = new Color(0.68f, 0.54f, 0.33f, 0.12f);
        previewRoot = CreateRect("Preview", frame);
        previewRoot.sizeDelta = Vector2.zero;
        requirementText = CreateText("Requirement", detail, "", 32f, TextAlignmentOptions.TopLeft);
        requirementText.textWrappingMode = TextWrappingModes.Normal;
        Strip(requirementText.rectTransform, -609f, 96f);
        TMP_Text rule = CreateText("Rule", detail, "칸 모양과 위치가 그림과 같아야 해요. 돌리거나 좌우를 뒤집어 놓아도 괜찮아요.", 26f, TextAlignmentOptions.TopLeft);
        rule.color = MutedColor;
        rule.textWrappingMode = TextWrappingModes.Normal;
        Strip(rule.rectTransform, -704f, 88f);

        RectTransform bookmark = CreateRect("ForestRiverBookmark", book);
        bookmark.anchoredPosition = new Vector2(-695f, 493f);
        bookmark.sizeDelta = new Vector2(77f, 85f);
        Image ribbon = bookmark.gameObject.AddComponent<Image>();
        ApplySprite(ribbon, bookmarkSprite, FoundColor);
        ribbon.raycastTarget = false;

        Button close = CreateButton("Close", book, Close);
        RectTransform closeRect = (RectTransform)close.transform;
        closeRect.anchoredPosition = new Vector2(822f, 442f);
        closeRect.sizeDelta = new Vector2(88f, 89f);
        ApplySprite(close.GetComponent<Image>(), closeSprite, PanelFallback);
        TMP_Text cross = CreateText("Cross", closeRect, "×", 48f, TextAlignmentOptions.Center);
        Stretch(cross.rectTransform);
        root.SetActive(false);
    }

    private void LockInput()
    {
        int count = inputComponents != null ? inputComponents.Length : 0;
        previouslyEnabled = new bool[count];
        for (int i = 0; i < count; i++)
        {
            Behaviour input = inputComponents[i];
            if (input == null || input == this) continue;
            previouslyEnabled[i] = input.enabled;
            input.enabled = false;
        }
        if (playerBody != null && !playerBody.isKinematic)
        {
            Vector3 velocity = playerBody.linearVelocity;
            playerBody.linearVelocity = new Vector3(0f, velocity.y, 0f);
        }
    }

    private void UnlockInput()
    {
        if (previouslyEnabled == null) return;
        for (int i = 0; i < previouslyEnabled.Length; i++)
            if (inputComponents[i] != null && inputComponents[i] != this && previouslyEnabled[i])
                inputComponents[i].enabled = true;
        previouslyEnabled = null;
    }

    // ---- Small UI helpers ----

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

    private static RectTransform PageContent(string name, Transform pages, float x)
    {
        RectTransform rect = CreateRect(name, pages);
        rect.anchoredPosition = new Vector2(x, 0f);
        rect.sizeDelta = new Vector2(670f, 760f);
        return rect;
    }

    private static void Strip(RectTransform rect, float y, float height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = Vector2.one;
        rect.anchoredPosition = new Vector2(0f, y);
        rect.sizeDelta = new Vector2(0f, height);
    }

    private static void ApplySprite(Image image, Sprite sprite, Color fallback)
    {
        image.sprite = sprite;
        image.color = sprite != null ? Color.white : fallback;
        image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
    }

    private TMP_Text CreateText(string objectName, Transform parent, string text, float size, TextAlignmentOptions alignment)
    {
        TextMeshProUGUI label = CreateRect(objectName, parent).gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) label.font = font;
        label.text = text;
        label.fontSize = size;
        label.color = TextColor;
        label.alignment = alignment;
        label.raycastTarget = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        return label;
    }

    private Button CreateButton(string objectName, Transform parent, UnityEngine.Events.UnityAction onClick)
    {
        RectTransform rect = CreateRect(objectName, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(onClick);
        return button;
    }

    private static Image CreateHex(string objectName, Transform parent, Vector2 position, Vector2 size, Color color)
    {
        RectTransform rect = CreateRect(objectName, parent);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = HexSprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    // A white pointy-top hexagon (placeholder art), generated once.
    private static Sprite HexSprite
    {
        get
        {
            if (hexSprite != null) return hexSprite;
            const int width = 110, height = 127;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[width * height];
            float cx = (width - 1) * 0.5f, cy = (height - 1) * 0.5f, inner = width * 0.5f;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    // Pointy-top: flat sides left/right (|x| <= inner) and two slanted pairs.
                    float px = Mathf.Abs(x - cx), py = Mathf.Abs(y - cy);
                    float d = Mathf.Max(px, px * 0.5f + py * (HexMetrics.Sqrt3 * 0.5f));
                    byte alpha = (byte)(Mathf.Clamp01(inner - d + 0.5f) * 255f);
                    pixels[y * width + x] = new Color32(255, 255, 255, alpha);
                }
            texture.SetPixels32(pixels);
            texture.Apply();
            hexSprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f);
            return hexSprite;
        }
    }
}
