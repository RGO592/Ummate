using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

// A visual resident of the forest. Discovery persists when the player rearranges the Hexes.
// Place At Habitat: the animal lives only on the Hexes that currently form its habitat (HabitatRecords.CellsOf;
// for the deer the four Tree / Rock / Mushroom / Flower cells) and never steps onto any other cell. While the
// habitat does not stand (taken apart, or before the grid was read) it is hidden; rebuilt, it returns.
// Off: the fixed Ground Position below (local to this object), as before.
// Prefab (Assets/_Project/Prefabs/Animals): a rigged model with its own Animator Controller, already facing +Z with
// its feet on the prefab origin and its longest side 1 unit. Movement stays in this script (no root motion); the
// Animator only gets "Moving" (Idle <-> Walk/Jump), "Swimming" (otter on a Water Hex) and the occasional idle action.
public sealed class HabitatAnimalView : MonoBehaviour
{
    [SerializeField] private HabitatDefinition habitat;
    [SerializeField, Tooltip("Animal prefab (model + Animator Controller). When set, Model Resource is not used.")]
    private GameObject prefab;
    [SerializeField, Tooltip("Older path: an FBX under Resources, fitted at runtime. Used only without a Prefab.")]
    private string modelResource;
    [SerializeField, Tooltip("Live on the habitat's own Hexes. Any animal can use this.")]
    private bool placeAtHabitat;
    [SerializeField, Tooltip("The grid the habitat is built on. Empty = EcoGridManager on this object.")]
    private EcoGridManager grid;
    [SerializeField, Tooltip("Fixed position (local to this object) when Place At Habitat is off.")]
    private Vector3 groundPosition;
    [SerializeField, Min(0.1f)] private float modelSize = 2f;

    [Header("Wander (Place At Habitat; no animation clips needed)")]
    [SerializeField, Tooltip("Walk between points on the habitat's Hexes, pause, walk again, with a small step bob.")]
    private bool wander;
    [SerializeField, Tooltip("Yaw added so the model's front faces where it walks. The deer model faces +X: -90.")]
    private float facingOffset;
    [SerializeField, Min(0.01f)] private float walkSpeed = 1.2f;
    [SerializeField, Min(1f), Tooltip("Degrees per second while turning toward the next point.")]
    private float turnSpeed = 240f;
    [SerializeField, Min(0f)] private float minPause = 1.5f;
    [SerializeField, Min(0f)] private float maxPause = 4f;
    [SerializeField, Min(0f), Tooltip("Height of the hop on each step.")]
    private float stepBob = 0.08f;
    [SerializeField, Min(0.1f)] private float stepsPerSecond = 3f;
    [SerializeField, Tooltip("Feet above the grid plane on top of the tiles.")]
    private float standHeight = 0.03f;

    [Header("Animation (from the model file)")]
    [SerializeField, Tooltip("Take played on a loop, matched by name (Blender's 'metarig|idle' matches 'idle'). A model without such a take (deer, otter) uses no animation.")]
    private string loopClip = "idle";

    [Header("Animator (Prefab with an Animator Controller)")]
    [SerializeField, Tooltip("Otter: Bool set while walking across a Water Hex of its habitat. Empty = never.")]
    private string swimParameter;
    [SerializeField, Tooltip("Animator states played now and then while standing still (deer: Eating, HeadTurn, Sit). Each returns to Idle by itself.")]
    private string[] idleActions = new string[0];
    [SerializeField, Min(1f), Tooltip("Seconds between two idle actions (at least).")]
    private float idleActionMinInterval = 10f;
    [SerializeField, Min(1f)] private float idleActionMaxInterval = 20f;
    [SerializeField, Min(0f), Tooltip("Flying animals (bee): height of the feet above the tiles.")]
    private float hoverHeight;
    [SerializeField, Min(0f), Tooltip("Gentle up-and-down drift while hovering.")]
    private float hoverBob;

    private static readonly int MovingHash = Animator.StringToHash("Moving");
    private GameObject resident;
    private Animator animator;
    private bool hasMovingParameter, hasSwimParameter, moving, swimming;
    private int swimHash, actionHash;
    private float actionStartedAt = -1f, nextIdleActionAt, hoverPhase;
    private Vector3 pivotFromFeet;
    private Quaternion authoredRotation;
    private Vector3 feet;
    private float yaw, pause, stepPhase;
    private bool placed;
    private readonly Queue<Vector3> path = new Queue<Vector3>();
    private readonly HashSet<HexCoord> cellSet = new HashSet<HexCoord>();
    private readonly List<CapsuleCollider> obstacles = new List<CapsuleCollider>();
    private bool sceneryChanged;
    private PlayableGraph graph;
    private AnimationClipPlayable clipPlayable;
    private double clipLength;

    private EcoGridManager Map => grid != null ? grid : grid = GetComponent<EcoGridManager>();

    private void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
    }

    // The imported takes are not marked to loop, so the time wraps here: the idle plays on forever.
    private void LateUpdate()
    {
        if (!graph.IsValid() || clipLength <= 0d) return;
        double time = clipPlayable.GetTime();
        if (time >= clipLength) clipPlayable.SetTime(time % clipLength);
    }

    // Plays the model's looping take on its imported Animator. False when the model has none (no animation).
    private bool StartLoopClip(Animator animator)
    {
        if (animator == null || string.IsNullOrEmpty(loopClip)) return false;
        AnimationClip chosen = null;
        foreach (AnimationClip clip in Resources.LoadAll<AnimationClip>(modelResource))
        {
            if (clip == null || clip.name.StartsWith("__preview__")) continue;
            string take = clip.name.Substring(clip.name.LastIndexOf('|') + 1);
            if (!string.Equals(take, loopClip, System.StringComparison.OrdinalIgnoreCase)) continue;
            // Prefer the armature-bound take ("metarig|idle") over the scene-level one ("idle").
            if (chosen == null || (clip.name.Contains("|") && !chosen.name.Contains("|"))) chosen = clip;
        }
        if (chosen == null) return false;
        animator.enabled = true;
        animator.applyRootMotion = false;
        graph = PlayableGraph.Create($"{name} {chosen.name}");
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        clipPlayable = AnimationClipPlayable.Create(graph, chosen);
        AnimationPlayableOutput.Create(graph, "Animal", animator).SetSourcePlayable(clipPlayable);
        clipLength = chosen.length;
        // Each animal starts at its own point of the loop.
        clipPlayable.SetTime(Random.Range(0f, Mathf.Max(0.01f, chosen.length)));
        graph.Play();
        return true;
    }

    private void OnEnable()
    {
        HabitatRecords.FirstDiscovered += OnHabitatChanged;
        HabitatRecords.GroupChanged += OnHabitatChanged;
        HabitatRecords.Restored += Refresh;
        if (placeAtHabitat && Map)
        {
            Map.CellChanged += OnSceneryChanged;
            Map.GridRestored += MarkSceneryChanged;
        }
        Refresh();
    }

    private void OnDisable()
    {
        HabitatRecords.FirstDiscovered -= OnHabitatChanged;
        HabitatRecords.GroupChanged -= OnHabitatChanged;
        HabitatRecords.Restored -= Refresh;
        if (grid)
        {
            grid.CellChanged -= OnSceneryChanged;
            grid.GridRestored -= MarkSceneryChanged;
        }
    }

    private void OnHabitatChanged(string id)
    {
        if (habitat != null && id == habitat.Id) Refresh();
    }

    private void Refresh()
    {
        if (habitat == null) return;
        cellSet.Clear();
        if (placeAtHabitat) foreach (HexCoord coord in HabitatRecords.CellsOf(habitat.Id)) cellSet.Add(coord);
        bool visible = HabitatRecords.IsDiscovered(habitat.Id) && (!placeAtHabitat || (cellSet.Count > 0 && Map != null));
        if (resident == null && (!visible || !CreateResident())) return;
        if (visible)
        {
            // The habitat changed under it: stop, and stay put only if it still stands on one of the cells.
            path.Clear();
            pause = Random.Range(0f, minPause);
            if (!placeAtHabitat) feet = transform.TransformPoint(groundPosition);
            else if (!placed || !cellSet.Contains(CellAt(feet))) feet = Centre(NearestCell(feet));
            else if (!WellInside(feet)) feet = Centre(CellAt(feet)); // Was crossing toward a cell that just left.
            placed = true;
            if (placeAtHabitat) RefreshObstacles();
            Pose(0f);
        }
        resident.SetActive(visible);
        // Shown again (or moved): start from Idle, never mid-action.
        actionStartedAt = -1f;
        SetMoving(false, false);
    }

    private void SetMoving(bool isMoving, bool isSwimming)
    {
        if (animator == null || !animator.isActiveAndEnabled) { moving = isMoving; swimming = isSwimming; return; }
        if (hasMovingParameter && (moving != isMoving || animator.GetBool(MovingHash) != isMoving)) animator.SetBool(MovingHash, isMoving);
        if (hasSwimParameter && (swimming != isSwimming || animator.GetBool(swimHash) != isSwimming)) animator.SetBool(swimHash, isSwimming);
        moving = isMoving;
        swimming = isSwimming;
    }

    // An idle action started by TryStartIdleAction is still showing (or blending in).
    private bool IdleActionPlaying()
    {
        if (actionStartedAt < 0f || animator == null) return false;
        if (Time.time - actionStartedAt < 0.2f) return true; // The cross-fade has not reached the Animator yet.
        bool playing = animator.GetCurrentAnimatorStateInfo(0).shortNameHash == actionHash
                       || (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).shortNameHash == actionHash);
        if (!playing) actionStartedAt = -1f;
        return playing;
    }

    // Standing still long enough: play one of the idle actions (not too often), then rest a moment afterwards.
    private bool TryStartIdleAction()
    {
        if (animator == null || idleActions == null || idleActions.Length == 0 || Time.time < nextIdleActionAt) return false;
        nextIdleActionAt = Time.time + Random.Range(idleActionMinInterval, Mathf.Max(idleActionMinInterval, idleActionMaxInterval));
        string state = idleActions[Random.Range(0, idleActions.Length)];
        int hash = Animator.StringToHash(state);
        if (string.IsNullOrEmpty(state) || !animator.HasState(0, hash)) return false;
        animator.CrossFadeInFixedTime(hash, 0.5f, 0);
        actionHash = hash;
        actionStartedAt = Time.time;
        pause = Random.Range(0.5f, Mathf.Max(0.5f, minPause));
        return true;
    }

    private bool OnWater(Vector3 world)
    {
        EcoGridCell cell = Map.GetCell(CellAt(world));
        return cell != null && cell.TileType == EnvironmentTileType.Water;
    }

    private void Update()
    {
        if (resident == null || !resident.activeSelf) return;
        if (sceneryChanged && placeAtHabitat && cellSet.Count > 0) RefreshObstacles();
        float dt = Time.deltaTime;
        if (hoverHeight > 0f && hoverBob > 0f) { hoverPhase += dt; if (path.Count == 0) Pose(0f); }
        if (!wander || !placeAtHabitat || cellSet.Count == 0) return;
        if (path.Count == 0)
        {
            SetMoving(false, false);
            if (IdleActionPlaying()) return;
            pause -= dt;
            if (pause > 0f) return;
            if (TryStartIdleAction()) return;
            PlanWalk();
            if (path.Count == 0) { pause = NextPause(); return; }
        }
        // Walk (or Jump / Swim) for the whole route, turns included: no Idle flicker at each waypoint.
        SetMoving(true, hasSwimParameter && OnWater(feet));
        Vector3 waypoint = path.Peek();
        Vector3 toWaypoint = waypoint - feet;
        toWaypoint.y = 0f;
        if (toWaypoint.sqrMagnitude < 0.0025f)
        {
            feet = waypoint;
            path.Dequeue();
            if (path.Count == 0) { pause = NextPause(); SetMoving(false, false); Pose(0f); }
            return;
        }
        // Turn first, then walk: no sliding sideways.
        float wantedYaw = Mathf.Atan2(toWaypoint.x, toWaypoint.z) * Mathf.Rad2Deg + facingOffset;
        yaw = Mathf.MoveTowardsAngle(yaw, wantedYaw, turnSpeed * dt);
        float bob = 0f;
        if (Mathf.Abs(Mathf.DeltaAngle(yaw, wantedYaw)) < 25f)
        {
            feet = Vector3.MoveTowards(feet, waypoint, walkSpeed * dt);
            stepPhase += dt * stepsPerSecond;
            // The hop is only for models without animation; an animated walk / jump moves its own body.
            if (animator == null) bob = Mathf.Abs(Mathf.Sin(stepPhase * Mathf.PI)) * stepBob;
        }
        Pose(bob);
    }

    private float NextPause() => Random.Range(minPause, Mathf.Max(minPause, maxPause));

    private void OnSceneryChanged(EcoGridCell cell) => MarkSceneryChanged();
    private void MarkSceneryChanged() => sceneryChanged = true;

    private void RefreshObstacles()
    {
        sceneryChanged = false;
        obstacles.Clear();
        // Include the next ring: a resident's body can extend beyond the cell its feet occupy.
        var nearby = new HashSet<HexCoord>(cellSet);
        foreach (HexCoord cell in cellSet)
            for (int d = 0; d < 6; d++) nearby.Add(cell.Neighbor(d));
        foreach (HexCoord cell in nearby)
        {
            GameObject visual = Map.GetCell(cell)?.Visual;
            if (visual && visual.TryGetComponent<EcoPlaceholderTileView>(out _))
                obstacles.AddRange(visual.GetComponentsInChildren<CapsuleCollider>());
        }
        if (obstacles.Count == 0) return;
        path.Clear();
        if (ClearSegment(feet, feet)) return;

        // A restored or newly placed rock can cover the old spawn point.
        float best = float.PositiveInfinity;
        Vector3 safe = feet;
        foreach (HexCoord cell in cellSet)
        {
            Vector3 origin = Centre(cell);
            float inner = Map.CellSize * 0.5f - Margin;
            for (int i = 0; i <= 64; i++)
            {
                float angle = i * 2.399963f;
                Vector3 point = origin + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle))
                    * (inner * Mathf.Sqrt(i / 64f));
                float distance = (point - feet).sqrMagnitude;
                if (distance >= best || !ClearSegment(point, point)) continue;
                safe = point;
                best = distance;
            }
        }
        feet = safe;
        Pose(0f);
    }

    // Residents are moved by Transform, so test the swept body against the same
    // upright colliders as the player before accepting a route.
    private bool ClearSegment(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        delta.y = 0;
        float lengthSquared = delta.sqrMagnitude;
        foreach (CapsuleCollider body in obstacles)
        {
            if (!body || !body.enabled || !body.gameObject.activeInHierarchy) continue;
            Transform root = body.transform;
            float scale = Mathf.Abs(root.lossyScale.x);
            Vector3 center = root.TransformPoint(body.center);
            if (center.y + body.height * scale * 0.5f < from.y + hoverHeight - hoverBob) continue;
            Vector3 offset = center - from;
            offset.y = 0;
            float t = lengthSquared > 0f ? Mathf.Clamp01(Vector3.Dot(offset, delta) / lengthSquared) : 0f;
            float clearance = body.radius * scale + modelSize * 0.32f;
            if ((offset - t * delta).sqrMagnitude < clearance * clearance) return false;
        }
        return true;
    }

    private void PlanClearWalk(HexCoord here)
    {
        float inner = Map.CellSize * 0.5f - Margin;
        int start = Random.Range(0, 6);
        for (int i = 0; i < 6; i++)
        {
            HexCoord next = here.Neighbor((start + i) % 6);
            if (!cellSet.Contains(next)) continue;
            Vector3 a = Centre(here), b = Centre(next);
            Vector3 along = Vector3.Cross(Vector3.up, (b - a).normalized);
            float room = Mathf.Max(0f, HexMetrics.Radius(Map.CellSize) * 0.5f - Margin);
            for (int j = 0; j < 6; j++)
            {
                Vector3 edge = (a + b) * 0.5f + along * Random.Range(-room, room);
                if (!ClearSegment(feet, edge)) continue;
                Vector2 p = Random.insideUnitCircle * inner;
                Vector3 goal = b + new Vector3(p.x, 0, p.y);
                if (!ClearSegment(edge, goal)) continue;
                path.Enqueue(edge);
                path.Enqueue(goal);
                return;
            }
        }
        // A local step can open a line of sight around a trunk on the next walk.
        for (int i = 0; i < 24; i++)
        {
            Vector2 p = Random.insideUnitCircle * inner;
            Vector3 goal = Centre(here) + new Vector3(p.x, 0, p.y);
            if ((goal - feet).sqrMagnitude < 0.25f || !ClearSegment(feet, goal)) continue;
            path.Enqueue(goal);
            return;
        }
    }

    // Route: back to the centre of the cell it stands on, then centre to centre across habitat cells only (each
    // step crosses the edge two habitat cells share), then a point well inside the target cell. Every leg stays
    // inside habitat Hexes, and the body (half its size from the feet) never reaches a cell outside the habitat.
    private void PlanWalk()
    {
        path.Clear();
        HexCoord here = CellAt(feet);
        if (!cellSet.Contains(here)) { feet = Centre(NearestCell(feet)); here = CellAt(feet); }
        if (obstacles.Count != 0)
        {
            PlanClearWalk(here);
            return;
        }
        var targets = new List<HexCoord>(cellSet);
        HexCoord goal = targets[Random.Range(0, targets.Count)];
        List<HexCoord> route = Route(here, goal);
        if (route == null) return;
        path.Enqueue(Centre(here));
        foreach (HexCoord step in route) path.Enqueue(Centre(step));
        float inner = Mathf.Max(0f, Map.CellSize * 0.5f - Margin);
        Vector2 offset = Random.insideUnitCircle * inner;
        path.Enqueue(Centre(goal) + new Vector3(offset.x, 0f, offset.y));
    }

    // Breadth-first over neighbouring habitat cells (excluding the start); null if unreachable.
    private List<HexCoord> Route(HexCoord from, HexCoord to)
    {
        var route = new List<HexCoord>();
        if (from == to) return route;
        var previous = new Dictionary<HexCoord, HexCoord> { { from, from } };
        var frontier = new Queue<HexCoord>();
        frontier.Enqueue(from);
        while (frontier.Count > 0)
        {
            HexCoord current = frontier.Dequeue();
            if (current == to) break;
            for (int d = 0; d < HexCoord.Directions.Count; d++)
            {
                HexCoord next = current.Neighbor(d);
                if (!cellSet.Contains(next) || previous.ContainsKey(next)) continue;
                previous[next] = current;
                frontier.Enqueue(next);
            }
        }
        if (!previous.ContainsKey(to)) return null;
        for (HexCoord step = to; step != from; step = previous[step]) route.Add(step);
        route.Reverse();
        return route;
    }

    // Half the fitted model, capped so a little room is always left in the middle of a Hex.
    private float Margin => Mathf.Min(modelSize * 0.5f, Map.CellSize * 0.4f);

    private HexCoord CellAt(Vector3 world) => HexMetrics.WorldToHex(Map.GridRoot, world, Map.CellSize);

    // Far enough from every edge of its cell that the body cannot reach a neighbouring cell.
    private bool WellInside(Vector3 world)
    {
        Vector3 offset = world - Map.GridToWorld(CellAt(world));
        offset.y = 0f;
        return offset.magnitude <= Map.CellSize * 0.5f - Margin + 0.001f;
    }

    private Vector3 Centre(HexCoord coord) => Map.GridToWorld(coord) + Map.GridRoot.up * standHeight;

    private HexCoord NearestCell(Vector3 world)
    {
        HexCoord best = default;
        float bestDistance = float.PositiveInfinity;
        foreach (HexCoord coord in cellSet)
        {
            float distance = (Map.GridToWorld(coord) - world).sqrMagnitude;
            if (distance < bestDistance) { bestDistance = distance; best = coord; }
        }
        return best;
    }

    // Rotates around the model's visual centre (not its imported pivot), feet on the ground plus the step hop.
    private void Pose(float bob)
    {
        Quaternion turn = Quaternion.AngleAxis(yaw, Vector3.up);
        float lift = hoverHeight > 0f ? hoverHeight + Mathf.Sin(hoverPhase * 1.6f) * hoverBob : 0f;
        resident.transform.SetPositionAndRotation(feet + Vector3.up * (bob + lift) + turn * pivotFromFeet, turn * authoredRotation);
    }

    private bool CreateResident()
    {
        if (prefab != null) return CreateFromPrefab();
        var model = Resources.Load<GameObject>(modelResource);
        if (model == null)
        {
            Debug.LogError($"Habitat model missing at Resources/{modelResource}.", this);
            return false;
        }
        resident = Instantiate(model, transform, false);
        resident.name = model.name;
        // A model with a looping take (the squirrel's idle) plays it on its Animator; one without animation (deer,
        // otter) has an Animator with no controller that would only hold the bind pose, so that one is switched off.
        Animator[] animators = resident.GetComponentsInChildren<Animator>(true);
        bool animated = StartLoopClip(animators.Length > 0 ? animators[0] : null);
        for (int i = animated ? 1 : 0; i < animators.Length; i++) animators[i].enabled = false;
        authoredRotation = resident.transform.rotation;
        yaw = 0f;
        pivotFromFeet = Vector3.zero;
        // The supplied FBXs use different units and pivots. Fit their rendered bounds once and remember where the
        // feet sit relative to the pivot, so the resident can be moved and turned anywhere afterwards.
        var renderers = resident.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return true;
        Bounds bounds = GetBounds(renderers);
        float longestSide = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
        if (longestSide > Mathf.Epsilon) resident.transform.localScale *= modelSize / longestSide;
        bounds = GetBounds(renderers);
        Vector3 feetPoint = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        pivotFromFeet = resident.transform.position - feetPoint;
        return true;
    }

    // The prefab is already normalised (faces +Z, feet on its origin, longest side 1): scale it to Model Size and
    // let its Animator Controller play. No runtime bounds fitting (skinned bounds cover every take and are too big).
    private bool CreateFromPrefab()
    {
        resident = Instantiate(prefab, transform, false);
        resident.name = prefab.name;
        resident.transform.localScale = prefab.transform.localScale * modelSize;
        authoredRotation = prefab.transform.rotation;
        pivotFromFeet = Vector3.zero;
        yaw = Random.Range(0f, 360f);
        animator = resident.GetComponentInChildren<Animator>(true);
        if (animator != null && animator.runtimeAnimatorController == null) animator = null;
        if (animator != null)
        {
            animator.applyRootMotion = false;
            swimHash = string.IsNullOrEmpty(swimParameter) ? 0 : Animator.StringToHash(swimParameter);
            foreach (AnimatorControllerParameter parameter in animator.parameters)
            {
                if (parameter.type != AnimatorControllerParameterType.Bool) continue;
                if (parameter.nameHash == MovingHash) hasMovingParameter = true;
                if (swimHash != 0 && parameter.nameHash == swimHash) hasSwimParameter = true;
            }
            // Each animal starts at its own point of its loop.
            animator.Update(Random.Range(0f, 2f));
        }
        nextIdleActionAt = Time.time + Random.Range(idleActionMinInterval * 0.5f, idleActionMinInterval);
        return true;
    }

    private static Bounds GetBounds(Renderer[] renderers)
    {
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }
}
