using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// The store visits the suspended village. All quantities, prices and transactions belong to that village.
public sealed class StoreTradeView : MonoBehaviour
{
    [SerializeField] private Canvas popup;
    private readonly List<ItemDefinition> products = new();
    private readonly Transform[] cards = new Transform[5];
    private readonly Vector2[] cardPositions = new Vector2[5];
    private TradingPostUI catalog;
    private PlayerInventory inventory;
    private PlayerWallet wallet;
    private MarketPriceSystem market;
    private QuickbarIconSet icons;
    private Transform detail, normalFace, happyFace;
    private TMP_Text speech;
    private string speechMessage;
    private Image buyTab, sellTab, purchaseHeading;
    private TMP_Text saleHeading;
    private Sprite selectedTab, otherTab;
    private Button previous, next;
    private Slider quantitySlider;
    private Image quantityFill;
    private GraphicRaycaster mainRaycaster;
    private ItemDefinition selected;
    private bool selling, trading, initialized;
    private int page, quantity;
    private float smileUntil;

    // Set by the opening story while the first crop is waiting to be sold. Null = no mark.
    public static ItemDefinition HighlightItem { get; set; }

    private void Start()
    {
        icons = Resources.Load<QuickbarIconSet>("DesignerItemIcons");
        var scene = gameObject.scene;
        inventory = GameplayUI.PlayerData<PlayerInventory>(scene);
        wallet = GameplayUI.PlayerData<PlayerWallet>(scene);
        catalog = GameplayUI.PlayerData<TradingPostUI>(scene);
        market = MarketPriceSystem.Active;
        mainRaycaster = GetComponent<GraphicRaycaster>();
        var main = transform.Find("MainUIPanel");
        normalFace = transform.Find("NpcPanel/BasicExpression");
        happyFace = transform.Find("NpcPanel/SmilingExpression");
        speech = transform.Find("GameObject/Dialogue_1").GetComponent<TMP_Text>();
        var leave = main.Find("ReturnToVillage").GetComponent<Button>();

        // Transparent foreground decorations cover the cards. Only the authored controls should receive hits.
        foreach (Graphic graphic in GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        leave.targetGraphic.raycastTarget = true;
        Hook(transform.Find("BackgroundPanel/CloseButton"), leave.onClick.Invoke);
        buyTab = Hook(main.Find("SelectTab"), () => SwitchTab(false)).targetGraphic as Image;
        sellTab = Hook(main.Find("UnselectedTab"), () => SwitchTab(true)).targetGraphic as Image;
        selectedTab = buyTab.sprite;
        otherTab = sellTab.sprite;
        previous = Hook(main.Find("PreviousButton"), () => TurnPage(-1));
        next = Hook(main.Find("NextButton"), () => TurnPage(1));
        for (int i = 0; i < cards.Length; i++)
        {
            int slot = i;
            cards[i] = main.Find($"ItemlistPanel/Itemlist_{i + 1:00}");
            cardPositions[i] = ((RectTransform)cards[i]).anchoredPosition;
            LayoutProductCard(cards[i]);
            Hook(cards[i], () => Open(slot));
        }

        var scaler = popup.GetComponent<CanvasScaler>();
        var mainScaler = GetComponent<CanvasScaler>();
        scaler.uiScaleMode = mainScaler.uiScaleMode;
        scaler.referenceResolution = mainScaler.referenceResolution;
        scaler.screenMatchMode = mainScaler.screenMatchMode;
        scaler.matchWidthOrHeight = mainScaler.matchWidthOrHeight;
        popup.sortingOrder = GetComponent<Canvas>().sortingOrder + 1;
        detail = popup.transform.Find("BackgroundPanel");
        foreach (Graphic graphic in popup.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        // The purchase heading is lettering baked into a sprite. Reuse the popup's own
        // text style at exactly that location when the same sheet is used for a sale.
        purchaseHeading = popup.transform.Find("TitlePanel/Title/TitleTextImage").GetComponent<Image>();
        saleHeading = Instantiate(Label("ItemNamePanel/ItemName"), purchaseHeading.transform, false);
        saleHeading.name = "SaleHeading";
        saleHeading.text = "아이템 판매";
        var titleRect = saleHeading.rectTransform;
        titleRect.localScale = Vector3.one;
        titleRect.anchorMin = Vector2.zero;
        titleRect.anchorMax = Vector2.one;
        titleRect.offsetMin = titleRect.offsetMax = Vector2.zero;
        saleHeading.enableAutoSizing = true;
        saleHeading.fontSizeMax = purchaseHeading.rectTransform.rect.height;
        saleHeading.alignment = TextAlignmentOptions.Center;
        saleHeading.raycastTarget = false;
        Hook(popup.transform.Find("CloseButton"), Close);
        Hook(detail.Find("ConfirmButton"), Confirm);
        Hook(detail.Find("QuantityPanel/-Button"), () => Step(-1));
        Hook(detail.Find("QuantityPanel/+Button"), () => Step(1));
        var shortcuts = detail.Find("QuantityButtonPanel");
        Hook(shortcuts.Find("Button"), () => SetQuantity(1));
        Hook(shortcuts.Find("Button (1)"), () => Step(-10));
        Hook(shortcuts.Find("Button (2)"), () => Step(-1));
        Hook(shortcuts.Find("Button (3)"), () => Step(1));
        Hook(shortcuts.Find("Button (4)"), () => Step(10));
        Hook(shortcuts.Find("Button (5)"), () => SetQuantity(Limit()));
        var track = detail.Find("Quantity Control Slider");
        quantitySlider = track.GetComponent<Slider>() ?? track.gameObject.AddComponent<Slider>();
        quantitySlider.transition = Selectable.Transition.None;
        quantityFill = track.Find("Slider").GetComponent<Image>();
        quantityFill.type = Image.Type.Filled;
        quantityFill.fillMethod = Image.FillMethod.Horizontal;
        quantityFill.fillOrigin = (int)Image.OriginHorizontal.Left;
        quantityFill.raycastTarget = false;
        quantitySlider.handleRect = (RectTransform)track.Find("Button");
        quantitySlider.handleRect.anchoredPosition = Vector2.zero;
        track.Find("Background").GetComponent<Image>().raycastTarget = true;
        quantitySlider.handleRect.GetComponent<Image>().raycastTarget = true;
        quantitySlider.wholeNumbers = true;
        quantitySlider.onValueChanged.AddListener(v => SetQuantity(Mathf.RoundToInt(v)));
        initialized = true;
        Subscribe();
        Close();
        SwitchTab(false);
    }

    private static Button Hook(Transform control, UnityAction click)
    {
        var b = control.GetComponent<Button>() ?? control.gameObject.AddComponent<Button>();
        b.targetGraphic = control.GetComponentInChildren<Image>(true);
        b.targetGraphic.raycastTarget = true;
        b.transition = Selectable.Transition.None;
        b.onClick.AddListener(click);
        return b;
    }

    private void OnEnable()
    {
        if (!initialized) return;
        Subscribe();
        Close();
        SwitchTab(false);
    }

    private void Subscribe()
    {
        if (inventory) inventory.Changed += Refresh;
        if (wallet) wallet.Changed += Refresh;
        if (market) market.MarketChanged += Refresh;
    }

    private void OnDisable()
    {
        if (!initialized) return;
        if (inventory) inventory.Changed -= Refresh;
        if (wallet) wallet.Changed -= Refresh;
        if (market) market.MarketChanged -= Refresh;
        Close();
    }

    private void SwitchTab(bool sell)
    {
        selling = sell;
        page = 0;
        buyTab.sprite = sell ? otherTab : selectedTab;
        sellTab.sprite = sell ? selectedTab : otherTab;
        Refresh();
        Say(!inventory || !wallet || !catalog ? "마을에서 상점에 입장해 주세요." :
            sell && products.Count == 0 ? "판매할 수 있는 물건이 없어요." :
            sell ? "어떤 물건을 판매할까요?" : "우리 상점엔 이런 게 있어");
    }

    private void Say(string text)
    {
        speechMessage = text;
        RefreshSpeech();
    }

    private void RefreshSpeech()
    {
        speech.text = wallet ? $"{speechMessage}\n보유 골드 {wallet.Gold} G" : speechMessage;
    }

    private void TurnPage(int delta)
    {
        page += delta;
        Refresh();
    }

    private void Refresh()
    {
        if (trading) return;
        RefreshSpeech();
        products.Clear();
        if (inventory && wallet && catalog)
        {
            if (selling)
                products.AddRange(inventory.CaptureQuantities().Where(p => p.Key && p.Value > 0 && p.Key.CanSell)
                    .Select(p => p.Key).OrderBy(i => i.DisplayName, StringComparer.Ordinal));
            else
                products.AddRange(catalog.BuyCatalog.Where(i => i && i.CanBuy).Distinct());
        }
        int last = Mathf.Max(0, (products.Count - 1) / cards.Length);
        page = Mathf.Clamp(page, 0, last);
        previous.interactable = page > 0;
        next.interactable = page < last;
        int visible = Mathf.Min(cards.Length, products.Count - page * cards.Length);
        float shift = !selling && visible > 0
            ? (cardPositions[cards.Length - 1].x - cardPositions[visible - 1].x) * .5f : 0f;
        for (int i = 0; i < cards.Length; i++)
        {
            int index = page * cards.Length + i;
            Transform card = cards[i];
            ((RectTransform)card).anchoredPosition = cardPositions[i] + Vector2.right * shift;
            card.gameObject.SetActive(index < products.Count);
            if (index >= products.Count) continue;
            var item = products[index];
            SetIcon(card.Find("Itemicon"), item);
            // F11: the story marks the first harvest in the sell list.
            string title = item.name == "StaminaPotion" ? "회복 물약" : item.DisplayName;
            card.Find("ItemnameText").GetComponent<TMP_Text>().text = selling && item == HighlightItem
                ? $"<color=#D9531E>★ {title}</color>" : title;
            card.Find("AmountText").GetComponent<TMP_Text>().text = Price(item) + " G";
        }
        if (!selected) return;
        if (products.Contains(selected)) SetQuantity(quantity);
        else Close();
    }

    // Card space is 701 x 909 before the authored canvas scaling. Reserve
    // independent bands so two lines of Korean never displace the price.
    private static void LayoutProductCard(Transform card)
    {
        RectTransform Band(string child, float left, float bottom, float right, float top)
        {
            var rect = (RectTransform)card.Find(child);
            rect.localScale = Vector3.one;
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        Band("Itemicon", .14f, .47f, .86f, .95f).GetComponent<Image>().preserveAspect = true;
        Band("Goldicon", .18f, .065f, .32f, .175f).GetComponent<Image>().preserveAspect = true;
        var title = Band("ItemnameText", .045f, .205f, .955f, .47f).GetComponent<TMP_Text>();
        var amount = Band("AmountText", .34f, .045f, .88f, .195f).GetComponent<TMP_Text>();
        foreach (var label in new[] { title, amount })
        {
            label.alignment = TextAlignmentOptions.Center;
            label.margin = Vector4.zero;
            label.enableAutoSizing = true;
            label.fontSizeMin = 58f;
            label.fontSizeMax = label == title ? 79f : 87f;
            label.textWrappingMode = label == title ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
        }
    }

    private int Price(ItemDefinition item) => selling ? TradeService.GetUnitSellPrice(item) : TradeService.GetUnitBuyPrice(item);

    private void Open(int slot)
    {
        if (selected || SceneTransitionService.IsTraveling) return;
        int index = page * cards.Length + slot;
        if (index >= products.Count) return;
        selected = products[index];
        purchaseHeading.enabled = !selling;
        saleHeading.gameObject.SetActive(selling);
        popup.gameObject.SetActive(true);
        mainRaycaster.enabled = false;
        SetIcon(detail.Find("Item_List/icon_wheatseeds"), selected);
        Label("ItemNamePanel/ItemName").text = selected.DisplayName;
        Label("ItemDescription").text = selected.EnergyRestore > 0 ? $"사용 시 기운 {selected.EnergyRestore} 회복" : selected.DisplayName;
        Label("QuantityPanel/PurchaseQuantity_Background/Text (TMP)").text = selling ? "판매 수량" : "구매 수량";
        Label("ConfirmButton/Text (TMP)").text = selling ? "판매" : "구매";
        SetQuantity(1);
    }

    private TMP_Text Label(string path) => detail.Find(path).GetComponent<TMP_Text>();

    private void SetIcon(Transform target, ItemDefinition item)
    {
        var image = target.GetComponent<Image>();
        image.sprite = icons ? icons.GetIcon(item) : null;
        image.enabled = image.sprite != null;
        image.preserveAspect = true;
    }

    private int Limit() => selling ? Mathf.Max(1, inventory.GetQuantity(selected)) :
        Mathf.Clamp(wallet.Gold / Mathf.Max(1, Price(selected)), 1, catalog.MaxBuyQuantity);

    private void Step(int delta) => SetQuantity((int)Math.Clamp((long)quantity + delta, 1L, int.MaxValue));

    private void SetQuantity(int value)
    {
        if (!selected) return;
        int limit = Limit();
        quantity = Mathf.Clamp(value, 1, limit);
        quantitySlider.minValue = 1;
        quantitySlider.maxValue = limit;
        quantitySlider.SetValueWithoutNotify(quantity);
        // The artwork extends slightly beyond the handle's travel at both ends.
        // Keep its original size and align the fill edge with the handle center.
        var fill = quantityFill.rectTransform;
        var handle = quantitySlider.handleRect;
        float center = fill.InverseTransformPoint(handle.TransformPoint(handle.rect.center)).x;
        quantityFill.fillAmount = Mathf.InverseLerp(fill.rect.xMin, fill.rect.xMax, center);
        quantitySlider.interactable = limit > 1;
        Label("QuantityPanel/Check Quantity/Text (TMP)").text = quantity + "개";
        Label("Text/Text (TMP)").text = inventory.GetQuantity(selected) + "개";
        Label("Text/Text (TMP) (1)").text = Price(selected) + " G";
        Label("Text/Text (TMP) (2)").text = selling && market && market.HasMarket(selected)
            ? $"{market.GetBaseChangePercent(selected):+0.#;-0.#;0}%" : "—";
        Label("Text/Text (TMP) (3)").text = ((long)Price(selected) * quantity) + " G";
    }

    private void Confirm()
    {
        if (!selected || trading || SceneTransitionService.IsTraveling) return;
        trading = true;
        try
        {
            bool success;
            string message;
            if (selling)
            {
                var result = TradeService.TrySell(inventory, wallet, selected, quantity, out int earned);
                success = result == TradeService.SellResult.Sold;
                message = TradingPostUI.Describe(result, selected, quantity, earned);
            }
            else
            {
                var result = TradeService.TryBuy(inventory, wallet, selected, quantity, out int spent);
                success = result == TradeService.BuyResult.Bought;
                message = TradingPostUI.Describe(result, selected, quantity, spent);
            }
            Close();
            Say(message);
            normalFace.gameObject.SetActive(!success);
            happyFace.gameObject.SetActive(success);
            smileUntil = Time.unscaledTime + 1.5f;
            AudioManager.Play(!success ? GameSfx.ActionFail : selling ? GameSfx.Sell : GameSfx.Buy);
        }
        finally { trading = false; Refresh(); }
    }

    private void Update()
    {
        if (initialized && happyFace.gameObject.activeSelf && Time.unscaledTime >= smileUntil)
        {
            happyFace.gameObject.SetActive(false);
            normalFace.gameObject.SetActive(true);
        }
    }

    private void Close()
    {
        selected = null;
        if (popup) popup.gameObject.SetActive(false);
        if (mainRaycaster) mainRaycaster.enabled = true;
    }
}
