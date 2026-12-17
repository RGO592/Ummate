using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody))]
[DisallowMultipleComponent]
public sealed class PlayerMovement : MonoBehaviour
{
    [SerializeField, Min(0f)] private float moveSpeed = 5f;
    [SerializeField, Min(0f)] private float runSpeed = 8f;
    // Facing is instant: the character looks along its movement the frame the input changes (no turn smoothing).
    [SerializeField, Tooltip("Visual yaw correction in degrees. Use 90 when the model faces Visual -X.")]
    private float modelFacingOffset = 90f;
    [SerializeField] private RuntimeAnimatorController visualController;
    [SerializeField] private Avatar visualAvatar;
    [Header("Ground follow (no jump: keeps the feet on ramps/bridges)")]
    [SerializeField, Min(0f), Tooltip("이 높이 안에 바닥이 있으면 달려서 넘어가도 바닥을 따라 붙습니다. 이보다 높은 낙차는 그대로 떨어집니다.")]
    private float groundSnapDistance = 0.6f;
    [SerializeField, Min(0f), Tooltip("바닥과 이 거리 이내면 서 있는 것으로 봅니다.")]
    private float groundTolerance = 0.08f;
    [SerializeField, Range(0f, 89f), Tooltip("발밑 탐지에서 이보다 가파른 면은 바닥으로 보지 않습니다.")]
    private float maxGroundAngle = 50f;

    private Rigidbody body;
    private CapsuleCollider capsule;
    private bool grounded;
    private const float MaxSnapSpeed = 10f;
    private readonly RaycastHit[] groundHits = new RaycastHit[8];
    // Walkable contact normals from the last physics step (OnCollisionStay runs after it, before the next FixedUpdate).
    private readonly System.Collections.Generic.List<Vector3> contactNormals = new System.Collections.Generic.List<Vector3>();
    private readonly System.Collections.Generic.List<ContactPoint> contactBuffer = new System.Collections.Generic.List<ContactPoint>();
    // The village player's own PlayerEnergy, or the suspended village one in region scenes (SpiritGridScene).
    // Energy 0 slows walking and running by PlayerEnergy's exhausted speed multiplier; moving never costs energy.
    private PlayerEnergy energy;
    private Vector2 moveInput;
    private bool runHeld;
    private Transform movementCamera;
    private Transform visual;
    private Animator visualAnimator;
    private static readonly int MovingParameter = Animator.StringToHash("Moving");
    private static readonly int WalkSpeedParameter = Animator.StringToHash("WalkSpeed");
    private static readonly int SeedParameter = Animator.StringToHash("Seed");
    private static readonly int WaterParameter = Animator.StringToHash("Water");
    private static readonly int HarvestParameter = Animator.StringToHash("Harvest");
    private static readonly int ChopParameter = Animator.StringToHash("Chop");
    // Action props temporarily take precedence over the equipped tool.
    private PlayerQuickbar quickbar;
    private const string WateringCanProp = "PlayerProps/WateringCan", AxeProp = "PlayerProps/Axe";
    private GameObject wateringCan, axe, activeProp;
    // While an action plays the player stands still (input ignored, no turning), then walks/idles again.
    private float actionUntil;
    public bool IsActing => Time.time < actionUntil;
    // v2.1_walk spans frames 0..47 at 24 fps and contains one left/right stride.
    private const float SourceWalkStepSeconds = 47f / (24f * 2f);
    private readonly FootstepTimer footsteps = new FootstepTimer();

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        capsule = GetComponent<CapsuleCollider>();
        visual = transform.Find("Visual");
        if (visualController != null && visual != null && visual.childCount > 0)
        {
            // Animate the imported skeleton, while the Visual parent keeps its yaw correction.
            GameObject model = visual.GetChild(0).gameObject;
            if (!model.TryGetComponent(out visualAnimator)) visualAnimator = model.AddComponent<Animator>();
            visualAnimator.applyRootMotion = false;
            if (visualAvatar != null) visualAnimator.avatar = visualAvatar;
            visualAnimator.runtimeAnimatorController = visualController;
            Transform hand = FindDeep(model.transform, "hand.R");
            if (!hand && visualAnimator.isHuman)
                hand = visualAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            wateringCan = AttachProp(hand, WateringCanProp);
            axe = AttachProp(hand, AxeProp);
        }
    }

    private void Start()
    {
        quickbar = GameplayUI.PlayerData<PlayerQuickbar>(gameObject.scene);
    }

    private static GameObject AttachProp(Transform hand, string resource)
    {
        GameObject prefab = hand != null ? Resources.Load<GameObject>(resource) : null;
        if (prefab == null) return null;
        GameObject prop = Instantiate(prefab, hand, false);
        prop.name = prefab.name;
        prop.SetActive(false);
        return prop;
    }

    private static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform child in root)
        {
            Transform found = FindDeep(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        moveInput = Vector2.zero;
        runHeld = false;
        if (keyboard == null || !Application.isFocused || SceneTransitionService.IsTraveling)
        {
            footsteps.Stop();
            UpdateLocomotion(false);
            return;
        }

        if (IsActing)
        {
            // Hold still for the length of the action; held keys resume walking as soon as it ends.
            footsteps.Stop();
            UpdateLocomotion(false);
            return;
        }

        // Ctrl+D is the DEV toggle: D with Ctrl held does not walk right.
        float x = (keyboard.dKey.isPressed && !EcoDevMode.CtrlHeld(keyboard) ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
        float z = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
        moveInput = Vector2.ClampMagnitude(new Vector2(x, z), 1f);
        runHeld = keyboard.leftShiftKey.isPressed;

        // Footsteps only while input moves the body for real (not standing, pushing a wall, paused or locked).
        bool moving = moveInput.sqrMagnitude > 0.01f && Time.timeScale > 0f && FootstepTimer.IsMovingFast(body);
        footsteps.Tick(moving, runHeld, energy != null ? energy.SpeedMultiplier : 1f, Time.deltaTime);
        UpdateLocomotion(moving);
    }

    // A disabled controller (sleep, trading post, travel lock) starts its next walk with a fresh step timer.
    private void OnDisable()
    {
        footsteps.Stop();
        UpdateLocomotion(false);
        moveInput = Vector2.zero;
        actionUntil = 0f;
        ShowProp(null);
        if (AnimatorReady)
        {
            visualAnimator.ResetTrigger(SeedParameter);
            visualAnimator.ResetTrigger(WaterParameter);
            visualAnimator.ResetTrigger(HarvestParameter);
            visualAnimator.ResetTrigger(ChopParameter);
        }
    }

    private bool AnimatorReady => visualAnimator != null && visualAnimator.isActiveAndEnabled &&
        visualAnimator.runtimeAnimatorController != null && visualAnimator.isInitialized;

    private void UpdateLocomotion(bool moving)
    {
        if (!AnimatorReady) return;
        visualAnimator.SetBool(MovingParameter, moving);
        if (!moving) return;
        Vector3 velocity = body.linearVelocity;
        float planarSpeed = new Vector2(velocity.x, velocity.z).magnitude;
        AudioLibrary audio = AudioManager.Instance != null ? AudioManager.Instance.Library : null;
        float stepInterval = runHeld ? (audio != null ? audio.runStepInterval : 0.28f)
                                     : (audio != null ? audio.walkStepInterval : 0.42f);
        float referenceSpeed = runHeld ? runSpeed : moveSpeed;
        float speedRatio = planarSpeed / Mathf.Max(referenceSpeed, 0.01f);
        visualAnimator.SetFloat(WalkSpeedParameter, SourceWalkStepSeconds * speedRatio / Mathf.Max(0.05f, stepInterval));
    }

    // Called by the interactables only after an action succeeded (and its energy was spent); a failed
    // action never reaches these. The optional target turns the player toward the plot / bed / tree.
    public void PlayPlantSeed(Component target = null) => PlayAction(SeedParameter, "Seed", null, target);
    public void PlayWater(Component target = null) => PlayAction(WaterParameter, "Water", wateringCan, target);
    public void PlayHarvest(Component target = null) => PlayAction(HarvestParameter, "Harvest", null, target);
    public void PlayChop(Component target = null) => PlayAction(ChopParameter, "Chop", axe, target);

    // The interactor passed to Interactable.Interact is the player root, which carries this component.
    public static PlayerMovement Of(GameObject interactor) =>
        interactor != null && interactor.TryGetComponent(out PlayerMovement movement) ? movement : null;

    private void PlayAction(int trigger, string clipName, GameObject prop, Component target)
    {
        if (!isActiveAndEnabled || !AnimatorReady) return;
        visualAnimator.ResetTrigger(SeedParameter);
        visualAnimator.ResetTrigger(WaterParameter);
        visualAnimator.ResetTrigger(HarvestParameter);
        visualAnimator.ResetTrigger(ChopParameter);
        visualAnimator.SetTrigger(trigger);
        // Stand still until the action state hands back to locomotion (its exit time), not a fixed guess.
        actionUntil = Time.time + ActionSeconds(clipName);
        moveInput = Vector2.zero;
        runHeld = false;
        Vector3 velocity = body.linearVelocity;
        body.linearVelocity = new Vector3(0f, velocity.y, 0f);
        ShowProp(prop);
        if (target != null && visual != null)
        {
            Vector3 toTarget = Vector3.ProjectOnPlane(target.transform.position - transform.position, Vector3.up);
            if (toTarget.sqrMagnitude > 0.0001f)
                visual.rotation = Quaternion.LookRotation(toTarget, Vector3.up) * Quaternion.Euler(0f, modelFacingOffset, 0f);
        }
    }

    // Matches the controller's exit time (0.92 of the clip) so walking resumes as the action blends out.
    private float ActionSeconds(string clipName)
    {
        foreach (AnimationClip clip in visualAnimator.runtimeAnimatorController.animationClips)
            if (clip != null && clip.name == clipName) return clip.length * 0.92f;
        return 1.2f;
    }

    private void ShowProp(GameObject prop)
    {
        if (activeProp == prop) return;
        if (activeProp != null) activeProp.SetActive(false);
        activeProp = prop;
        if (activeProp != null) activeProp.SetActive(true);
    }

    private void FixedUpdate()
    {
        if (SceneTransitionService.IsTraveling) { contactNormals.Clear(); return; }
        // Keep gravity and ground collision response on the vertical axis.
        if (movementCamera == null && Camera.main != null)
            movementCamera = Camera.main.transform;
        Vector3 moveDirection = CalculateMoveDirection(moveInput, movementCamera);
        Vector3 velocity = body.linearVelocity;
        if (energy == null) energy = PlayerEnergy.For(gameObject);
        float speed = (runHeld ? runSpeed : moveSpeed) * (energy != null ? energy.SpeedMultiplier : 1f);
        velocity.x = moveDirection.x * speed;
        velocity.z = moveDirection.z * speed;
        velocity.y = FollowGround(velocity);
        body.linearVelocity = velocity;

        // Players without a separate visual child turn the body itself, also at once.
        if (visual == null && moveDirection.sqrMagnitude > 0.0001f)
            body.MoveRotation(Quaternion.LookRotation(moveDirection, Vector3.up));
    }

    private void LateUpdate()
    {
        if (!IsActing) ShowProp(quickbar && quickbar.HasAxeEquipped ? axe : null);
        // Turn the visible body independently of physics rotation constraints/interpolation.
        // No input means no rotation update, preserving the last visible heading.
        if (visual == null || moveInput.sqrMagnitude < 0.0001f) return;
        if (movementCamera == null && Camera.main != null) movementCamera = Camera.main.transform;
        // The same direction FixedUpdate drives the body in, read this frame so a new key turns the model at once
        // (90° and 180° alike). Yaw only; the model's facing offset is applied on top.
        Vector3 direction = CalculateMoveDirection(moveInput, movementCamera);
        if (direction.sqrMagnitude < 0.0001f) return;
        visual.rotation = Quaternion.LookRotation(direction, Vector3.up) * Quaternion.Euler(0f, modelFacingOffset, 0f);
    }

    // Only X/Z are driven, so the upward speed a ramp gives the body used to survive its crest and launch the
    // player (more when running), and going down the body left the surface and fell by gravity alone.
    // While grounded, vertical speed may not exceed what follows the ground under the feet, and a ground within
    // groundSnapDistance below pulls the feet back down. Farther drops (map edges) fall with plain gravity.
    private float FollowGround(Vector3 velocity)
    {
        if (capsule == null || !capsule.enabled || body.isKinematic) { grounded = false; contactNormals.Clear(); return velocity.y; }
        float radius = capsule.radius * Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z));
        float halfHeight = Mathf.Max(radius, capsule.height * 0.5f * Mathf.Abs(transform.lossyScale.y));
        Vector3 bottomCentre = body.position + body.rotation * Vector3.Scale(capsule.center, transform.lossyScale)
                               + Vector3.down * (halfHeight - radius);
        const float lift = 0.1f;
        float castRadius = radius * 0.9f;
        float skin = radius - castRadius;
        int count = Physics.SphereCastNonAlloc(bottomCentre + Vector3.up * lift, castRadius, Vector3.down, groundHits,
            lift + skin + groundSnapDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float bestGap = float.MaxValue;
        Vector3 probeNormal = Vector3.up;
        float minNormalY = Mathf.Cos(maxGroundAngle * Mathf.Deg2Rad);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = groundHits[i];
            // distance 0 = overlap at the start: no usable point. Skip the player's own colliders.
            if (hit.distance <= 0f || hit.collider.attachedRigidbody == body || hit.normal.y < minNormalY) continue;
            float gap = hit.distance - lift - skin;
            if (gap < bestGap) { bestGap = gap; probeNormal = hit.normal; }
        }

        bool wasGrounded = grounded;
        bool groundNear = bestGap <= groundSnapDistance;
        bool touching = contactNormals.Count > 0;
        grounded = touching || bestGap <= groundTolerance || (wasGrounded && groundNear);
        float result = velocity.y;
        if (touching)
        {
            // Of the surfaces the feet touched, the one rising most against the movement sets the climb rate:
            // at a ramp's foot that is the ramp (climbing still works), at its crest the flat top (no launch).
            Vector3 normal = contactNormals[0];
            foreach (Vector3 n in contactNormals)
                if (n.x * velocity.x + n.z * velocity.z < normal.x * velocity.x + normal.z * velocity.z) normal = n;
            result = Mathf.Min(velocity.y, AlongGround(normal, velocity));
        }
        else if (grounded && groundNear)
        {
            // Just left the surface (a crest or the top of a downward ramp): nothing pushes up, so no upward
            // speed is kept, and the ground found below pulls the feet back onto it.
            float pull = bestGap > 0.02f ? Mathf.Min(MaxSnapSpeed, (bestGap - 0.01f) / Time.fixedDeltaTime) : 0f;
            result = Mathf.Min(velocity.y, Mathf.Min(0f, AlongGround(probeNormal, velocity)) - pull);
        }
        contactNormals.Clear();
        return result;
    }

    // Vertical speed that keeps the horizontal motion on the plane with this normal.
    private static float AlongGround(Vector3 normal, Vector3 velocity) =>
        -(normal.x * velocity.x + normal.z * velocity.z) / Mathf.Max(0.05f, normal.y);

    private void OnCollisionEnter(Collision collision) => CollectGround(collision);
    private void OnCollisionStay(Collision collision) => CollectGround(collision);

    private void CollectGround(Collision collision)
    {
        // Every contact on the lower half of the capsule, steep lips included: the clamp only removes speed, so a
        // step the body climbed before is still climbed; only the leftover upward speed after it is dropped.
        collision.GetContacts(contactBuffer);
        foreach (ContactPoint contact in contactBuffer)
            if (contact.normal.y > 0.05f) contactNormals.Add(contact.normal);
    }

    private static Vector3 CalculateMoveDirection(Vector2 input, Transform view)
    {
        if (view == null)
            return new Vector3(input.x, 0f, input.y);

        Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
        // Also support a camera looking straight down without losing forward input.
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.ProjectOnPlane(view.up, Vector3.up);
        forward.Normalize();
        Vector3 right = Vector3.ProjectOnPlane(view.right, Vector3.up).normalized;
        return Vector3.ClampMagnitude(right * input.x + forward * input.y, 1f);
    }
}
