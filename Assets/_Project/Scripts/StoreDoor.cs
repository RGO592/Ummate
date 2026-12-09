using UnityEngine;
using UnityEngine.InputSystem;

public sealed class StoreDoor : Interactable
{
    [SerializeField] private SceneSpawnPoint localSpawn;
    [SerializeField] private bool insideStore;

    [SerializeField] private UnityEngine.UI.Button returnButton;

    private void OnEnable() { if (returnButton) returnButton.onClick.AddListener(Leave); }
    private void OnDisable() { if (returnButton) returnButton.onClick.RemoveListener(Leave); }

    public override string GetInteractionPrompt(GameObject player) => "상점 입장";

    public override void Interact(GameObject player)
    {
        if (!insideStore && player.GetComponent<PlayerMovement>() != null)
            SceneTransitionService.Travel(gameObject.scene, localSpawn, "StoreScene", "StoreInterior", .3f);
    }

    private void Update()
    {
        if (insideStore && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            Leave();
    }

    private void Leave() =>
        SceneTransitionService.Travel(gameObject.scene, localSpawn, "FarmLayout_WorkScene", "StoreToVillage", .3f);
}
