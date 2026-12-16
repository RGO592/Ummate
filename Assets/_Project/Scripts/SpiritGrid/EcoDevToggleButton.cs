using UnityEngine;
using UnityEngine.UI;

// Older scenes can still carry the former DEV button. The shortcut is owned by EcoDevMode.
[DisallowMultipleComponent]
public sealed class EcoDevToggleButton : MonoBehaviour
{
    private void Awake()
    {
        Button legacyButton = GetComponent<Button>();
        if (legacyButton) legacyButton.gameObject.SetActive(false);
    }
}
