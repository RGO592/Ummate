using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Both existing guide controllers own their own rules, typewriter and expanded/DEV state.
// Forward the designer controls to them and reflect the text they actually produced.
internal sealed class DesignerGuideView
{
    private readonly Transform panel, oldPanel, subArea, oldSubArea;
    private readonly RectTransform mainArea, oldMainArea;
    private readonly float mainOffset;
    private readonly Button reopen, oldReopen, close, oldClose, developer, oldDeveloper;
    private readonly TMP_Text text, oldText, sub, oldSub, dev, oldDev;

    public DesignerGuideView(Transform guide, Transform source, Button devButton, Button oldDevButton)
    {
        panel = guide.Find("TooltipPanel");
        oldPanel = source.Find("TooltipPanel");
        mainArea = (RectTransform)panel.Find("MainTextArea");
        oldMainArea = (RectTransform)oldPanel.Find("MainTextArea");
        mainOffset = mainArea.anchoredPosition.y - oldMainArea.anchoredPosition.y;
        subArea = panel.Find("SubTextArea");
        oldSubArea = oldPanel.Find("SubTextArea");
        text = panel.Find("MainTextArea/MainText").GetComponent<TMP_Text>();
        oldText = oldPanel.Find("MainTextArea/MainText").GetComponent<TMP_Text>();
        sub = subArea.Find("SubText").GetComponent<TMP_Text>();
        oldSub = oldSubArea.Find("SubText").GetComponent<TMP_Text>();
        dev = devButton.GetComponentInChildren<TMP_Text>(true);
        oldDev = oldDevButton.GetComponentInChildren<TMP_Text>(true);
        reopen = guide.Find("TooltipOpenButton").GetComponent<Button>();
        oldReopen = source.Find("TooltipOpenButton").GetComponent<Button>();
        close = panel.Find("CloseButton").GetComponent<Button>();
        oldClose = oldPanel.Find("CloseButton").GetComponent<Button>();
        developer = devButton;
        oldDeveloper = oldDevButton;
        Forward(reopen, oldReopen);
        Forward(close, oldClose);
        Forward(devButton, oldDevButton);
        Refresh();
    }

    public static bool CanBind(Transform guide, Transform source, Button dev, Button oldDev)
    {
        return dev && oldDev && Valid(guide) && Valid(source);
    }

    private static bool Valid(Transform guide)
    {
        return guide && guide.Find("TooltipPanel/MainTextArea/MainText")?.GetComponent<TMP_Text>() &&
            guide.Find("TooltipPanel/SubTextArea/SubText")?.GetComponent<TMP_Text>() &&
            guide.Find("TooltipOpenButton")?.GetComponent<Button>() &&
            guide.Find("TooltipPanel/CloseButton")?.GetComponent<Button>();
    }

    private static void Forward(Button button, Button source)
    {
        button.onClick.AddListener(() =>
        {
            if (source && source.isActiveAndEnabled && source.IsInteractable()) source.onClick.Invoke();
        });
    }

    public void Refresh()
    {
        if (!oldPanel || !panel) return;
        SetShown(panel.gameObject, oldPanel.gameObject.activeInHierarchy);
        MirrorButton(reopen, oldReopen);
        MirrorButton(close, oldClose);
        MirrorButton(developer, oldDeveloper);
        SetShown(subArea.gameObject, oldSubArea.gameObject.activeSelf);
        SetShown(sub.gameObject, oldSub.gameObject.activeSelf);
        Vector2 position = mainArea.anchoredPosition;
        float y = oldMainArea.anchoredPosition.y + mainOffset;
        if (!Mathf.Approximately(position.y, y))
            mainArea.anchoredPosition = new Vector2(position.x, y);
        if (text.text != oldText.text) text.text = oldText.text;
        if (text.maxVisibleCharacters != oldText.maxVisibleCharacters)
            text.maxVisibleCharacters = oldText.maxVisibleCharacters;
        if (sub.text != oldSub.text) sub.text = oldSub.text;
        if (dev && oldDev && dev.text != oldDev.text) dev.text = oldDev.text;
    }

    private static void MirrorButton(Button button, Button source)
    {
        SetShown(button.gameObject, source.gameObject.activeInHierarchy);
        button.interactable = source.isActiveAndEnabled && source.IsInteractable();
    }

    private static void SetShown(GameObject obj, bool value)
    {
        if (obj.activeSelf != value) obj.SetActive(value);
    }
}
