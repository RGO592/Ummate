using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The designer's guide controls are shared by the village and ecosystem presenters.
internal sealed class DesignerGuideView
{
    public readonly RectTransform Panel, MainArea, SubArea;
    public readonly TMP_Text MainText, SubText;
    public readonly Button Close, Reopen;
    public readonly Vector2 MainPosition;

    private readonly Image collapsedHeader;
    private readonly float panelHeight, contentHeight;

    private DesignerGuideView(Transform root)
    {
        Panel = root.Find("TooltipPanel") as RectTransform;
        MainArea = Panel?.Find("MainTextArea") as RectTransform;
        SubArea = Panel?.Find("SubTextArea") as RectTransform;
        MainText = MainArea?.Find("MainText")?.GetComponent<TMP_Text>();
        SubText = SubArea?.Find("SubText")?.GetComponent<TMP_Text>();
        Close = Panel?.Find("CloseButton")?.GetComponent<Button>();
        Reopen = root.Find("TooltipOpenButton")?.GetComponent<Button>();
        if (Panel && Close && Reopen)
        {
            var title = Panel.Find("TipTitle").GetComponent<TMP_Text>();
            var header = new GameObject("TipHeader", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            header.SetParent(root, false);
            header.anchorMin = Panel.anchorMin;
            header.anchorMax = Panel.anchorMax;
            header.pivot = Panel.pivot;
            header.anchoredPosition = Panel.anchoredPosition;
            header.sizeDelta = new Vector2(Panel.sizeDelta.x, 25f);
            header.localScale = Panel.localScale;
            collapsedHeader = header.GetComponent<Image>();
            var source = Panel.GetComponent<Image>();
            collapsedHeader.sprite = source.sprite;
            collapsedHeader.type = source.type;
            collapsedHeader.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
            collapsedHeader.color = source.color;
            collapsedHeader.raycastTarget = false;
            title.transform.SetParent(header, false);
            Panel.Find("TipIcon")?.SetParent(header, false);
            CollapsibleMissionUI.PlaceHeaderButton(Close, header, true, title.color, .4f);
            CollapsibleMissionUI.PlaceHeaderButton(Reopen, header, false, title.color, .4f);
        }
        panelHeight = Panel ? Panel.sizeDelta.y : 0f;
        contentHeight = MainArea ? MainArea.sizeDelta.y : 0f;
        if (SubArea) SubArea.gameObject.SetActive(false);
        MainPosition = MainArea ? MainArea.anchoredPosition : Vector2.zero;
    }

    public void SetExpanded(bool expanded)
    {
        Panel.gameObject.SetActive(expanded);
        collapsedHeader.enabled = !expanded;
        Close.gameObject.SetActive(expanded);
        Reopen.gameObject.SetActive(!expanded);
    }

    public void FitMessage(string message)
    {
        float textHeight = MainText.GetPreferredValues(message ?? "", MainArea.rect.width - 8f, Mathf.Infinity).y;
        float extra = Mathf.Max(0, Mathf.Ceil(textHeight + 4f) - contentHeight);
        MainArea.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, contentHeight + extra);
        Panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, panelHeight + extra);
    }

    public static DesignerGuideView Find(Transform root)
    {
        if (!root) return null;
        var view = new DesignerGuideView(root);
        return view.MainText && view.Close && view.Reopen ? view : null;
    }
}
