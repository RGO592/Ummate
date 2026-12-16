using UnityEngine;

// The old on-screen quest skip (MissionDebugCube). Replaced by DEV Ctrl+] (QuestLog.DebugAdvanceCurrentMain), so it is
// no longer an input: the cube hides its renderers and colliders and is never an F target. Kept, not deleted, because
// scenes still reference it; the scenes themselves are left untouched.
[DisallowMultipleComponent]
public sealed class MissionDebugInteractable : Interactable
{
    private void Awake()
    {
        foreach (Renderer shown in GetComponentsInChildren<Renderer>(true)) shown.enabled = false;
        foreach (Collider blocking in GetComponentsInChildren<Collider>(true)) blocking.enabled = false;
        enabled = false;
    }

    public override bool IsAvailableTo(GameObject interactor) => false;

    public override void Interact(GameObject interactor) { }
}
