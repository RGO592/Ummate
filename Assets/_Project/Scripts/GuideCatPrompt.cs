using System;
using UnityEngine;

// The scene only supplies a target and a label. Dialogue and rewards belong to the story controller.
[DisallowMultipleComponent]
public sealed class GuideCatPrompt : Interactable
{
    public event Action<GameObject> TalkRequested;
    private TutorialHud tutorial;

    private void Start() => tutorial = GameplayUI.Local<TutorialHud>(gameObject.scene);

    public override bool IsAvailableTo(GameObject interactor) =>
        tutorial ? tutorial.Step == 3 : TalkRequested != null;

    public override string GetInteractionPrompt(GameObject interactor) => "말 걸기";
    public override void Interact(GameObject interactor) => TalkRequested?.Invoke(interactor);
}
