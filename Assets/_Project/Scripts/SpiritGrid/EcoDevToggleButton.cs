using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Forest HUD: the designer DEV button is no longer an input (Ctrl+D toggles EcoDevMode). It stays only as a small,
// non-clickable "DEV" badge shown while DEV is on, hidden while it is off.
[DisallowMultipleComponent]
public sealed class EcoDevToggleButton : MonoBehaviour
{
    [SerializeField] private Color offColor = Color.white;
    [SerializeField] private Color onColor = Color.white;
    private Button button;
    private TMP_Text label;

    internal void Bind(DesignerGuideView view)
    {
        button = view.Developer;
        label = view.DeveloperLabel;
        Refresh();
    }

    private void OnEnable()
    {
        EcoDevMode.Changed += Refresh;
        Refresh();
    }

    private void OnDisable() => EcoDevMode.Changed -= Refresh;

    private void Refresh() => ShowBadge(button, label, EcoDevMode.FreePlacement, onColor);

    // Shared with the village GuideTooltip, which binds the same kind of button.
    internal static void ShowBadge(Button button, TMP_Text label, bool on, Color onColor)
    {
        if (!button) return;
        button.interactable = false;
        button.transition = Selectable.Transition.None; // no greyed "disabled" tint
        if (button.targetGraphic)
        {
            button.targetGraphic.raycastTarget = false;
            button.targetGraphic.color = onColor;
        }
        if (label)
        {
            label.text = "DEV";
            label.raycastTarget = false;
        }
        button.gameObject.SetActive(on);
    }
}
