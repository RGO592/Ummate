using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

// The one DEV state for village and forest (free placement, no energy cost, T/Y, DEV shop buttons, Ctrl+]).
// Toggled by Ctrl+D only; the on-screen DEV button is now just a small "DEV" badge while it is on.
// OFF by default every play session.
public static class EcoDevMode
{
    public static bool FreePlacement { get; private set; }
    public static event Action Changed;
    private static int lastToggleFrame = -1;

    public static void SetFreePlacement(bool enabled)
    {
        if (FreePlacement == enabled) return;
        FreePlacement = enabled;
        Changed?.Invoke();
    }

    public static void ToggleFreePlacement() => SetFreePlacement(!FreePlacement);

    public static bool CtrlHeld(Keyboard keyboard) =>
        keyboard != null && (keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed);

    // A focused text field owns the keyboard: shortcuts must not fire while typing.
    public static bool TextInputFocused
    {
        get
        {
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null &&
                (selected.GetComponent<TMP_InputField>() != null || selected.GetComponent<UnityEngine.UI.InputField>() != null);
        }
    }

    // Ctrl+D. wasPressedThisFrame: one toggle per press, never repeated while held. Two HUDs reading the same
    // frame (village + forest) still toggle once.
    public static void ReadToggleShortcut()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || !keyboard.dKey.wasPressedThisFrame || !CtrlHeld(keyboard)) return;
        if (!Application.isFocused || TextInputFocused || lastToggleFrame == Time.frameCount) return;
        lastToggleFrame = Time.frameCount;
        ToggleFreePlacement();
        Debug.Log($"[DEV] {(FreePlacement ? "ON" : "OFF")} (Ctrl+D)");
    }

    // Runtime-only reset so a previous play session (with domain reload disabled) never leaks DEV ON.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetForPlay()
    {
        FreePlacement = false;
        Changed = null;
        lastToggleFrame = -1;
    }
}
