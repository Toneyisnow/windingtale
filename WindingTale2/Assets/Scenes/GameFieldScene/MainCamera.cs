using System.Collections;
using System.Collections.Generic;
using UnityEngine;


public class MainCamera : MonoBehaviour
{
    public float moveSpeed = 20f; // �����ƶ��ٶ�
    public float acceleration = 12f; // ���ٶ� -- higher so the camera catches up with the cursor faster
    public float deceleration = 5f; // ���ٶ�
    public float minHeight = 8f; // ��͸߶ȣ�ƽ���ڵ��棩
    public float maxHeight = 48f; // ��߸߶ȣ�45�Ƚǣ�
    public float rotationAngle = 45f; // ��ʼ���ӽǶ�

    // How much higher the whole view stands than the framing the numbers here were tuned for,
    // in world units: three creatures (a creature model is 2.4 tall). It lifts the opening
    // view, the top zoom (maxHeight) and the conversation framing alike, each at its old
    // angle, so the camera backs off rather than tipping over. minHeight is not lifted: the
    // wheel still closes in as far as before. 0 gives the old camera.
    public float heightLift = 7.2f;

    // The highest the camera goes: maxHeight, lifted.
    private float TopHeight { get { return maxHeight + heightLift; } }

    // Look-down angle at minHeight (fully zoomed in). Must stay clear of 0: a level camera
    // is aimed at the horizon, so the ground point it frames sits height / tan(pitch) away
    // -- which runs off to infinity as the pitch flattens. Zooming in then reads as the
    // camera retreating from the character instead of closing in on it.
    public float minRotationAngle = 25f;
    public float edgeScrollSpeed = 10f; // ��Ե�����ٶ�
    public float edgeScrollThreshold = 50f; // ��Ե����������ֵ
    public float zoomSpeed = 0.5f; // �����ٶ�
    public float zoomDeceleration = 8f; // ���ż���ٶȣ�Խ������ͣ��

    private Vector3 velocity = Vector3.zero;
    private float zoomVelocity = 0f;

    // Right-drag orbit: hold the right mouse button and move left/right to rotate the
    // whole camera around the world point currently under the cursor.
    public float rotateSpeed = 4.0f;   // degrees per unit of horizontal mouse movement

    // Keyboard camera controls: A/D orbit the view left/right (like the right-drag),
    // W/S tilt it up/down (see the vertical orbit). Zoom is on the mouse wheel only.
    // J/I/K/L do the old A/W/S/D panning.
    public float keyboardRotateSpeed = 60f;   // degrees per second while A/D held

    private bool isRotating = false;
    private Vector3 rotatePivot = Vector3.zero;
    private Camera cam;

    // ---- Conversation camera follow ----
    // Default framing of the cursor while following it during a conversation slide.
    public const float FollowPitchAngle = 45f;      // look-down angle, degrees
    public const float FollowDistanceTiles = 8f;    // camera-to-cursor distance, tiles
    private const float WorldUnitsPerTile = 2f;     // see MapCoordinate (scales by 2)

    // When the dialog sits at the top of the screen, slide the whole camera this many
    // tiles horizontally across the map (toward the top of the view). The Camera->Cursor
    // framing is unchanged; the camera just translates on the ground plane, so the cursor
    // lands lower on screen, clear of the top dialog.
    public const float FollowTopCameraUpTiles = 3f;
    private float cameraUpTiles = 0f;

    private const float EnterDuration = 0.4f;       // min ease-in from gameplay, seconds
    private bool followActive = false;              // camera is framing the cursor
    private bool isSliding = false;                 // currently interpolating the framing
    private Vector3 slideStartPosition = Vector3.zero;
    private Quaternion slideStartRotation = Quaternion.identity;
    private Vector3 slideTargetPosition = Vector3.zero;
    private Quaternion slideTargetRotation = Quaternion.identity;
    private float slideDuration = 0f;
    private float slideElapsed = 0f;

    private const float ReturnDuration = 0.4f;      // ease back to gameplay framing, seconds
    private bool isReturning = false;
    private float returnDuration = ReturnDuration;  // this return's length; see ReturnToGameplayAt

    // Set by PanFocusTo: the slide under way is the player's own (cycling to a friend,
    // parking on a target), not a cutscene's. It keeps the camera's height and angle and,
    // on arriving, simply lets go -- there is no earlier framing to go back to.
    private bool releaseOnArrive = false;
    private float returnElapsed = 0f;
    // Camera transform captured just before the follow took over, restored on return.
    private Vector3 savedPosition = Vector3.zero;
    private Quaternion savedRotation = Quaternion.identity;
    private Vector3 returnStartPosition = Vector3.zero;
    private Quaternion returnStartRotation = Quaternion.identity;

    /// <summary>
    /// Smoothly moves the camera to frame the given ground point with the fixed
    /// 45deg / 8-tile framing, easing (accelerate / decelerate) from wherever the
    /// camera currently is. The first call of a sequence eases in from the gameplay
    /// camera (mirroring the ease-out on ReturnToGameplay); later calls track the
    /// cursor. The next manual camera input returns control to the player.
    /// </summary>
    // True while the follow camera is easing toward a framing (not while merely holding).
    public bool IsFollowSliding => isSliding;

    // True while the camera is easing back to the gameplay framing.
    public bool IsReturning => isReturning;

    public void SlideFocusTo(Vector3 groundTarget, float duration, bool keepCursorLow)
    {
        // Remember the gameplay camera transform the first time follow takes over,
        // so it can be restored exactly when the conversation ends.
        // A pan the player started is no framing to return to: a cutscene that takes over
        // part way through it saves the camera from where it stands now.
        bool firstEntry = !followActive || releaseOnArrive;
        releaseOnArrive = false;
        if (firstEntry)
        {
            savedPosition = transform.position;
            savedRotation = transform.rotation;
        }

        cameraUpTiles = keepCursorLow ? FollowTopCameraUpTiles : 0f;

        float yaw = GetYaw();
        slideTargetRotation = Quaternion.Euler(FollowPitchAngle, yaw, 0f);
        slideTargetPosition = FramePositionFor(groundTarget, slideTargetRotation);

        slideStartPosition = transform.position;
        slideStartRotation = transform.rotation;

        // First entry eases in from the gameplay camera over at least EnterDuration;
        // later follow slides track the cursor's own timing.
        slideDuration = firstEntry ? Mathf.Max(duration, EnterDuration) : Mathf.Max(0.0001f, duration);
        slideElapsed = 0f;
        isSliding = true;
        isReturning = false;
        followActive = true;
    }

    /// <summary>
    /// Glides the camera, at its current height and angle, until it looks at the given
    /// ground point, and hands control straight back once there. For slides the player
    /// makes (see GameMap.SlideCursorTo's keepCameraFraming): SlideFocusTo would remember
    /// the framing it left, and the next time the activity queue ran dry ReturnToGameplay
    /// would fly the camera back to that stale spot -- the jump away from the creature
    /// the player had just picked, and back again, on opening its move range.
    /// </summary>
    public void PanFocusTo(Vector3 groundTarget, float duration)
    {
        Vector3 forward = transform.rotation * Vector3.forward;
        if (forward.y > -0.01f)
        {
            return; // looking level or up: no ground point to aim at
        }

        // Same height, same rotation; only the spot on the ground the view centres on moves.
        float along = (groundTarget.y - transform.position.y) / forward.y;
        Vector3 target = groundTarget - forward * along;

        slideStartPosition = transform.position;
        slideStartRotation = transform.rotation;
        slideTargetPosition = new Vector3(target.x, transform.position.y, target.z);
        slideTargetRotation = transform.rotation;

        slideDuration = Mathf.Max(duration, 0.15f);
        slideElapsed = 0f;
        isSliding = true;
        isReturning = false;
        followActive = true;
        releaseOnArrive = true;
    }

    /// <summary>
    /// Moves the camera at once, at its current height and angle, so it looks at the given
    /// ground point -- no slide and no follow state. For the battle's opening framing (hero
    /// 001 on a chapter start or a load). Called before Start has set the opening angle, it
    /// waits and is applied at the end of Start.
    /// </summary>
    public void JumpFocusTo(Vector3 groundTarget)
    {
        if (!hasStarted)
        {
            pendingJumpFocus = groundTarget;
            return;
        }

        Vector3 forward = transform.rotation * Vector3.forward;
        if (forward.y > -0.01f)
        {
            return; // looking level or up: no ground point to aim at
        }

        float along = (groundTarget.y - transform.position.y) / forward.y;
        Vector3 target = groundTarget - forward * along;
        transform.position = new Vector3(target.x, transform.position.y, target.z);
    }

    // Set once Start has run; until then JumpFocusTo parks its target in pendingJumpFocus.
    private bool hasStarted = false;
    private Vector3? pendingJumpFocus = null;

    private Vector3 FramePositionFor(Vector3 groundFocus, Quaternion rotation)
    {
        Vector3 forward = rotation * Vector3.forward;

        // Keep the fixed 45deg / 8-tile Camera->Cursor framing, then slide the whole
        // camera horizontally across the map toward the top of the view (the camera's
        // ground-forward direction) -- NOT world-up, NOT the camera's local axes -- so
        // the cursor lands lower on screen, clear of a top dialog.
        // heightLift raises it along the same line of sight, and the slide grows with the
        // distance so the cursor still lands on the same spot of the screen.
        float baseDistance = FollowDistanceTiles * WorldUnitsPerTile;
        float distance = baseDistance + heightLift / Mathf.Sin(FollowPitchAngle * Mathf.Deg2Rad);
        Vector3 position = groundFocus - forward * distance;

        Vector3 mapForward = new Vector3(forward.x, 0f, forward.z).normalized;
        position += mapForward * (cameraUpTiles * WorldUnitsPerTile * distance / baseDistance);

        return position;
    }

    private void UpdateFollow()
    {
        if (!isSliding)
        {
            return; // hold the current framing between slides
        }

        slideElapsed += Time.deltaTime;
        float t = Mathf.Clamp01(slideElapsed / slideDuration);
        float eased = Mathf.SmoothStep(0f, 1f, t); // ease in / ease out
        transform.position = Vector3.Lerp(slideStartPosition, slideTargetPosition, eased);
        transform.rotation = Quaternion.Slerp(slideStartRotation, slideTargetRotation, eased);

        if (t >= 1f)
        {
            isSliding = false;

            if (releaseOnArrive)
            {
                // The player's own pan: nothing to return to, control is theirs again.
                releaseOnArrive = false;
                followActive = false;
            }
        }
    }

    /// <summary>
    /// Smoothly hands the camera back to gameplay when a conversation ends: eases the
    /// camera from its follow framing back to the exact transform it had before the
    /// follow took over, so control returns without a snap. No-op if not following.
    /// </summary>
    public void ReturnToGameplay()
    {
        if (!followActive || isReturning || releaseOnArrive)
        {
            // A pan of the player's releases itself when it lands; it has no framing to
            // hand back to.
            return;
        }

        returnStartPosition = transform.position;
        returnStartRotation = transform.rotation;
        returnElapsed = 0f;
        returnDuration = ReturnDuration;
        isSliding = false;
        isReturning = true;
    }

    /// <summary>
    /// Hands the camera back to the player looking at the given ground point, in one move
    /// over <paramref name="duration"/> (at least ReturnDuration): a follow eases straight
    /// to the framing it saved, rebased onto the point; with no follow the camera pans
    /// there at its own height and angle. For the start of the player's turn, which used
    /// to slide to hero 001 in the follow framing and only then ease back to the player's
    /// height and angle -- two moves where one will do.
    /// </summary>
    public void ReturnToGameplayAt(Vector3 groundFocus, float duration)
    {
        if (followActive && !releaseOnArrive)
        {
            RebaseSavedFraming(groundFocus);
            isReturning = false;
            ReturnToGameplay();
            returnDuration = Mathf.Max(duration, ReturnDuration);
            return;
        }

        PanFocusTo(groundFocus, duration);
    }

    /// <summary>
    /// Makes the framing the follow will hand the camera back to one that looks at the
    /// given ground point, at the angle and height it was already saved with. Without
    /// this the follow returns to wherever the camera stood before it took over, which
    /// after the turn-start slide to hero 001 is somewhere else entirely: the camera
    /// reaches 001 and then drifts on to the old spot. No-op while not following.
    /// </summary>
    public void RebaseSavedFraming(Vector3 groundFocus)
    {
        if (!followActive)
        {
            return;
        }

        Vector3 forward = savedRotation * Vector3.forward;
        if (forward.y > -0.01f)
        {
            return; // looking level or up: no ground point to aim at
        }

        // The camera keeps its saved height and angle; only the spot on the ground the
        // view is centred on moves.
        float distance = -savedPosition.y / forward.y;
        savedPosition = groundFocus - forward * distance;
    }

    /// <summary>
    /// Hands the camera back to the player once a batch of activities (an action, a
    /// conversation) is over, making sure the cursor -- where the player picks up from --
    /// is on screen. A follow eases back to the framing it saved, rebased onto the cursor
    /// when the cursor would be off screen there (an action that ended far from where it
    /// started: 传送术, or a dialog that slid off to the caster). With no follow to end, a
    /// cursor off screen gets the camera panned over to it at its own height and angle.
    /// </summary>
    public void SettleOnCursor(Vector3 cursorPoint)
    {
        if (cam == null || isSliding || isReturning)
        {
            ReturnToGameplay();
            return;
        }

        if (followActive && !releaseOnArrive)
        {
            if (!IsPointInView(savedPosition, savedRotation, cursorPoint))
            {
                RebaseSavedFraming(cursorPoint);
            }
            ReturnToGameplay();
            return;
        }

        if (!IsPointInView(transform.position, transform.rotation, cursorPoint))
        {
            PanFocusTo(cursorPoint, SettlePanDuration);
        }
    }

    private const float SettlePanDuration = 0.4f;

    /// <summary>
    /// Whether a world point would be drawn inside the screen, clear of the hard cursor
    /// margin, by this camera standing at the given position and rotation.
    /// </summary>
    private bool IsPointInView(Vector3 position, Quaternion rotation, Vector3 point)
    {
        Vector3 local = Quaternion.Inverse(rotation) * (point - position);
        if (local.z <= 0f)
        {
            return false;
        }

        // Camera space looks down -z.
        Vector3 ndc = cam.projectionMatrix.MultiplyPoint(new Vector3(local.x, local.y, -local.z));
        float bound = 1f - 2f * CursorHardMargin;
        return Mathf.Abs(ndc.x) <= bound && Mathf.Abs(ndc.y) <= bound;
    }

    private void UpdateReturn()
    {
        returnElapsed += Time.deltaTime;
        float t = Mathf.Clamp01(returnElapsed / returnDuration);
        float eased = Mathf.SmoothStep(0f, 1f, t);
        transform.position = Vector3.Lerp(returnStartPosition, savedPosition, eased);
        transform.rotation = Quaternion.Slerp(returnStartRotation, savedRotation, eased);

        if (t >= 1f)
        {
            isReturning = false;
            followActive = false; // restored to the pre-conversation gameplay transform
        }
    }

    // ---- Field cursor edge follow (keyboard control) ----
    // While the player drives the field cursor by keyboard, the camera pans to keep it
    // on screen: it moves whenever the cursor sits inside the outer margin on any side,
    // and holds still otherwise.
    private const float CursorEdgeMargin = 0.25f;   // outer 25% of the screen on each side

    // The cursor outruns a moveSpeed pan: held arrow keys step it one tile every
    // PlayerInterface.RepeatInterval (2 world units per 0.08s = 25 units/s). The follow
    // pan therefore runs on its own, faster speed, and ramps up with how deep the cursor
    // has pushed into the margin so it eases instead of snapping on and off.
    public float cursorFollowSpeed = 60f;
    public float cursorFollowAcceleration = 30f;

    // Hard bound: the cursor is never allowed outside this margin. Whatever the pan
    // fails to keep up with (a slide, a zoom, a low frame) is corrected by translating
    // the camera the minimum amount that puts the cursor back on the bound.
    private const float CursorHardMargin = 0.12f;

    private Transform cursorFollowTarget = null;
    private bool cursorFollowActive = false;

    // ---- Menu framing ----
    // A menu covers part of the board, so the camera lifts to its highest, most top-down
    // framing while one is open. Only the height is driven: the pitch already follows it
    // (see the zoom section of Update), so maxHeight is by definition the steepest angle.
    private const float ZoomToTopDuration = 0.5f;
    private bool zoomToTopActive = false;
    private float zoomToTopStartHeight = 0f;
    private float zoomToTopElapsed = 0f;

    // The menu also squares the view up with the map: the left/right orbit (the A/D and
    // right-drag rotation) is turned back to the heading the game starts at, about the
    // point at the screen centre so the board does not slide away. The pitch is left to
    // the height framing above.
    private const float MapFacingYaw = 180f;        // the heading Start gives the camera
    private bool yawAlignActive = false;
    private float yawAlignDelta = 0f;               // total signed turn needed, degrees
    private float yawAlignApplied = 0f;             // how much of it has been turned so far
    private float yawAlignElapsed = 0f;

    // And it slides across the map until the cursor (the creature the menu is for) sits at
    // MenuFocusScreenY -- the middle of the screen, a fifth of its height lower: the ground
    // point under that spot glides from where it is to the cursor, over the same time. A
    // pure translation -- the pitch and the player's tilt are left exactly as they are.
    // Manual panning takes it back.
    private const float MenuFocusScreenY = 0.3f;    // share of the screen height, from the bottom
    private bool menuPanActive = false;
    private Vector3 menuPanStart = Vector3.zero;
    private Vector3 menuPanTarget = Vector3.zero;
    private float menuPanElapsed = 0f;

    /// <summary>
    /// Eases the camera up to its highest, most top-down framing, turns its heading back
    /// to face the map square on, and slides it to centre the given ground point. Any
    /// manual zoom hands the height back to the player, any manual rotation the heading,
    /// and any manual pan the slide.
    /// </summary>
    public void ZoomToTop(Vector3 focus)
    {
        if (TryGetGroundPoint(MenuFocusScreenPoint(), out Vector3 under))
        {
            menuPanStart = under;
            menuPanTarget = new Vector3(focus.x, 0f, focus.z);
            menuPanElapsed = 0f;
            menuPanActive = true;
        }

        SyncZoomHeight();
        zoomToTopStartHeight = zoomHeight;
        zoomToTopElapsed = 0f;
        zoomToTopActive = true;

        yawAlignDelta = Mathf.DeltaAngle(GetYaw(), MapFacingYaw);
        yawAlignApplied = 0f;
        yawAlignElapsed = 0f;
        yawAlignActive = Mathf.Abs(yawAlignDelta) > 0.01f;

        // The conversation follow drives the transform itself and returns out of Update
        // before the zoom runs, so it has to let go or the camera would never rise.
        followActive = false;
        isSliding = false;
        isReturning = false;
    }

    // Height the ease wants this frame, as a delta in the same sense as zoomVelocity
    // (positive zooms in, i.e. drops the camera).
    private float ZoomToTopVelocity()
    {
        zoomToTopElapsed += Time.deltaTime;

        float t = Mathf.Clamp01(zoomToTopElapsed / ZoomToTopDuration);
        float target = Mathf.Lerp(zoomToTopStartHeight, TopHeight, Mathf.SmoothStep(0f, 1f, t));

        if (t >= 1f)
        {
            zoomToTopActive = false;
        }

        return zoomHeight - target;
    }

    // One frame of the heading turn: orbits the camera about the ground point at the screen
    // centre, easing over the same time as the height framing.
    private void UpdateYawAlign()
    {
        yawAlignElapsed += Time.deltaTime;

        float t = Mathf.Clamp01(yawAlignElapsed / ZoomToTopDuration);
        float applied = yawAlignDelta * Mathf.SmoothStep(0f, 1f, t);

        transform.RotateAround(GetKeyboardOrbitPivot(), Vector3.up, applied - yawAlignApplied);
        yawAlignApplied = applied;

        if (t >= 1f)
        {
            yawAlignActive = false;
        }
    }

    /// <summary>
    /// Starts (or refreshes) keyboard cursor follow around the given cursor transform.
    /// Any active conversation follow is released so gameplay follow can take over.
    /// </summary>
    public void BeginCursorFollow(Transform cursor)
    {
        cursorFollowTarget = cursor;
        cursorFollowActive = true;

        followActive = false;
        isSliding = false;
        isReturning = false;
    }

    // Returns the pan velocity that keeps the followed cursor out of the screen margins,
    // or zero when it is comfortably inside the safe zone. The speed scales with how far
    // into the margin the cursor sits: a gentle drift as it enters, full cursorFollowSpeed
    // once it reaches the screen edge -- which is faster than the cursor itself moves, so
    // the camera closes the gap instead of trailing further behind every step.
    private Vector3 ComputeCursorEdgeVelocity()
    {
        Vector3 screen = cam.WorldToScreenPoint(cursorFollowTarget.position);
        if (screen.z <= 0f)
        {
            return Vector3.zero; // cursor is behind the camera
        }

        float pushX = MarginPush(screen.x, Screen.width);
        float pushY = MarginPush(screen.y, Screen.height);

        Vector3 groundForward = GetGroundForward();
        Vector3 direction = transform.right * pushX + groundForward * pushY;

        if (direction.sqrMagnitude < 0.0001f)
        {
            return Vector3.zero;
        }

        // Diagonals must not pan faster than a straight edge.
        if (direction.sqrMagnitude > 1f)
        {
            direction.Normalize();
        }

        return direction * cursorFollowSpeed;
    }

    // How far the cursor has pushed into the margin on one screen axis: 0 inside the safe
    // zone, -1 / +1 at the low / high screen edge.
    private static float MarginPush(float screenPos, float screenSize)
    {
        float margin = screenSize * CursorEdgeMargin;

        if (screenPos < margin)
        {
            return -Mathf.Clamp01((margin - screenPos) / margin);
        }
        if (screenPos > screenSize - margin)
        {
            return Mathf.Clamp01((screenPos - (screenSize - margin)) / margin);
        }

        return 0f;
    }

    /// <summary>
    /// Translates the camera along the ground so the followed cursor stays inside the
    /// hard margin on every side. The pan alone can fall behind (the cursor steps a whole
    /// tile at a time and the camera accelerates into it), so this is the guarantee that
    /// it never leaves the screen -- most visibly on the left/right edges, where a held
    /// arrow key walks the cursor across the map faster than the camera builds up speed.
    /// </summary>
    private void ClampCursorOnScreen()
    {
        Vector3 cursorPosition = cursorFollowTarget.position;
        Vector3 screen = cam.WorldToScreenPoint(cursorPosition);
        if (screen.z <= 0f)
        {
            return; // cursor is behind the camera: nothing sensible to clamp against
        }

        float clampedX = Mathf.Clamp(screen.x, Screen.width * CursorHardMargin, Screen.width * (1f - CursorHardMargin));
        float clampedY = Mathf.Clamp(screen.y, Screen.height * CursorHardMargin, Screen.height * (1f - CursorHardMargin));
        if (Mathf.Approximately(clampedX, screen.x) && Mathf.Approximately(clampedY, screen.y))
        {
            return; // already in bounds
        }

        // Translating the camera by d shifts every world point's projection by d, so
        // landing the cursor on the clamped screen point means moving by the offset
        // between the cursor and whatever sits on that point now (taken at the cursor's
        // own height, so the offset stays on the ground plane).
        if (!TryGetPointAtHeight(new Vector3(clampedX, clampedY, 0f), cursorPosition.y, out Vector3 pointAtBound))
        {
            return;
        }

        Vector3 delta = cursorPosition - pointAtBound;
        transform.position += new Vector3(delta.x, 0f, delta.z);
    }

    // private float lowestHeight = 24f;

    void Start()
    {
        // ���ó�ʼ�Ƕ�
        cam = GetComponent<Camera>();
        if (cam == null)
        {
            cam = Camera.main;
        }

        // Start out at the default viewing angle, at the height that goes with it.
        Vector3 position = transform.position;
        transform.position = new Vector3(position.x, GetHeightForPitch(DefaultPitch), position.z);
        transform.rotation = Quaternion.Euler(DefaultPitch, 180, 0);

        zoomHeight = transform.position.y;
        lastAppliedHeight = zoomHeight;
        pitchOffset = 0f;

        hasStarted = true;
        if (pendingJumpFocus.HasValue)
        {
            JumpFocusTo(pendingJumpFocus.Value);
            pendingJumpFocus = null;
        }
    }

    // ---- Vertical orbit ----
    // Up/down on the right-drag (and W/S) tips the camera over about the ground point at
    // the screen centre, all the way to straight down. It is a true orbit: the camera keeps
    // its distance to that point, the distance the zoom level gives (zoomHeight / sin of the
    // zoom's own pitch), so near and at 90 degrees the view neither races in nor backs off.
    // Nothing is divided by the pitch's cosine, so straight down is just another angle.
    //
    // zoomHeight is the zoom level: the height the camera would stand at with no tilt, and
    // what minHeight / maxHeight and the height -> pitch curve apply to. With pitchOffset 0
    // the camera height is exactly zoomHeight, as before the vertical orbit existed.
    public float keyboardPitchSpeed = 60f;          // degrees per second while W/S held
    private const float MaxOrbitPitch = 90f;
    private float zoomHeight = 0f;
    private float pitchOffset = 0f;                 // the player's tilt on top of the zoom's pitch
    private float lastAppliedHeight = 0f;           // camera height this script last set

    // Anything else that moved the camera up or down (a conversation framing, say) owns its
    // height now: take that as the zoom level and drop the tilt, as the camera did before.
    private void SyncZoomHeight()
    {
        if (Mathf.Abs(transform.position.y - lastAppliedHeight) > 0.001f)
        {
            zoomHeight = Mathf.Clamp(transform.position.y, minHeight, TopHeight);
            pitchOffset = 0f;
            lastAppliedHeight = transform.position.y;
        }
    }

    void Update()
    {
        // While following the cursor during a conversation, the camera drives itself.
        // Any manual camera input hands control back to the player.
        if (followActive)
        {
            bool manualInput = !WindingTale.Scenes.GameFieldScene.MapInput.IsBlocked && (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.D)
                || Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.S)
                || Input.GetKey(KeyCode.J) || Input.GetKey(KeyCode.I)
                || Input.GetKey(KeyCode.K) || Input.GetKey(KeyCode.L)
                || Input.GetMouseButton(1) || Input.GetAxis("Mouse ScrollWheel") != 0f);
            if (!manualInput)
            {
                if (isReturning)
                {
                    UpdateReturn();
                }
                else
                {
                    UpdateFollow();
                }
                return;
            }
            // Player took over: drop all follow state and resume normal control.
            followActive = false;
            isSliding = false;
            isReturning = false;
            releaseOnArrive = false;
        }

        // The map is shut off from the player (a battle animation is up, say): no camera
        // control at all, and nothing left coasting from the last frame.
        if (WindingTale.Scenes.GameFieldScene.MapInput.IsBlocked)
        {
            velocity = Vector3.zero;
            zoomVelocity = 0f;
            isRotating = false;
            return;
        }

        Vector3 targetVelocity = Vector3.zero;
        float heightFactor = Mathf.InverseLerp(minHeight, TopHeight, transform.position.y);

        // ��ȡ���λ��
        Vector3 mousePos = Input.mousePosition;

        // Camera panning moved from A/W/S/D to J/I/K/L (same layout: I=forward,
        // K=back, J=left, L=right). Horizontal strafe on J/L (screen-horizontal).
        if (Input.GetKey(KeyCode.J))
        {
            targetVelocity -= transform.right * moveSpeed;
        }
        if (Input.GetKey(KeyCode.L))
        {
            targetVelocity += transform.right * moveSpeed;
        }

        // Forward / back on I/K, along the ground plane.
        if (Input.GetKey(KeyCode.I))
        {
            targetVelocity += GetGroundForward() * moveSpeed * (float)1.5;
        }
        if (Input.GetKey(KeyCode.K))
        {
            targetVelocity -= GetGroundForward() * moveSpeed * (float)1.5;
        }


        if (targetVelocity.sqrMagnitude > 0.0001f)
        {
            menuPanActive = false; // the player is panning: abandon the menu slide
        }

        // No manual pan this frame: let the field cursor pull the camera along when it
        // reaches the screen margins (keyboard control).
        bool followingCursor = targetVelocity.sqrMagnitude < 0.0001f
            && cursorFollowActive && cursorFollowTarget != null && cam != null;
        if (followingCursor)
        {
            targetVelocity = ComputeCursorEdgeVelocity();
        }

        // ƽ���˶�����
        float accel = followingCursor ? cursorFollowAcceleration : acceleration;
        velocity = Vector3.Lerp(velocity, targetVelocity, Time.deltaTime * (targetVelocity.magnitude > 0 ? accel : deceleration));
        transform.position += velocity * Time.deltaTime;

        if (followingCursor)
        {
            ClampCursorOnScreen();
        }

        // Right-drag orbit: pick the pivot under the cursor on press, then rotate the
        // camera around it (about world up) as the mouse moves left/right.
        if (Input.GetMouseButtonDown(1))
        {
            if (TryGetGroundPoint(Input.mousePosition, out Vector3 pivot))
            {
                rotatePivot = pivot;
                isRotating = true;
            }
        }
        if (Input.GetMouseButtonUp(1))
        {
            isRotating = false;
        }
        if (isRotating)
        {
            float dx = Input.GetAxis("Mouse X");
            if (Mathf.Abs(dx) > Mathf.Epsilon)
            {
                transform.RotateAround(rotatePivot, Vector3.up, dx * rotateSpeed);
            }

            // Up/down tips the camera over (see the vertical orbit): moving the mouse up
            // raises it towards straight down.
            float dy = Input.GetAxis("Mouse Y");
            if (Mathf.Abs(dy) > Mathf.Epsilon)
            {
                pitchOffset += dy * rotateSpeed;
            }
        }

        // W/S keyboard tilt: W tips the view over towards straight down, S flattens it.
        float keyPitch = 0f;
        if (Input.GetKey(KeyCode.W)) keyPitch += 1f;
        if (Input.GetKey(KeyCode.S)) keyPitch -= 1f;
        if (keyPitch != 0f)
        {
            pitchOffset += keyPitch * keyboardPitchSpeed * Time.deltaTime;
        }

        // A/D keyboard orbit: rotate the view left/right around the ground point at the
        // screen centre (same effect as the right-drag, but driven by keys).
        float keyRotate = 0f;
        if (Input.GetKey(KeyCode.A)) keyRotate += 1f;
        if (Input.GetKey(KeyCode.D)) keyRotate -= 1f;
        if (keyRotate != 0f)
        {
            Vector3 orbitPivot = GetKeyboardOrbitPivot();
            transform.RotateAround(orbitPivot, Vector3.up, keyRotate * keyboardRotateSpeed * Time.deltaTime);
            yawAlignActive = false; // the player is steering the heading now
        }

        if (isRotating && Mathf.Abs(Input.GetAxis("Mouse X")) > Mathf.Epsilon)
        {
            yawAlignActive = false;
        }

        if (yawAlignActive)
        {
            UpdateYawAlign();
        }

        // ���㾵ͷ���� -- mouse wheel.
        SyncZoomHeight();

        float scroll = Input.GetAxis("Mouse ScrollWheel");

        if (scroll != 0)
        {
            zoomVelocity = scroll * zoomSpeed;
            zoomToTopActive = false; // player is zooming: abandon the menu framing
        }
        else if (zoomToTopActive)
        {
            zoomVelocity = ZoomToTopVelocity();
        }
        else
        {
            zoomVelocity = Mathf.Lerp(zoomVelocity, 0, Time.deltaTime * zoomDeceleration);
        }
        float oldZoomHeight = zoomHeight;
        zoomHeight = Mathf.Clamp(zoomHeight - zoomVelocity, minHeight, TopHeight);

        // The pitch the zoom level gives, plus the player's tilt, up to straight down.
        float basePitch = GetPitchForHeight(zoomHeight);
        pitchOffset = Mathf.Clamp(pitchOffset, minRotationAngle - basePitch, MaxOrbitPitch - basePitch);
        float newAngle = basePitch + pitchOffset;

        float currentPitch = Mathf.Asin(Mathf.Clamp(-transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        bool reframe = Mathf.Abs(zoomHeight - oldZoomHeight) > 0.0001f || Mathf.Abs(currentPitch - newAngle) > 0.01f;

        // Zooming drops the camera and flattens its pitch, which on its own would drag the
        // framed ground point away from under the camera. Pin it instead: capture whatever
        // the camera is aimed at now, and put the camera back on the ray through the screen
        // centre, at the distance the zoom level gives. Zooming then dollies straight in
        // toward that point -- closer with every step, and standing still once the height
        // clamps at minHeight -- and tilting swings the camera round it at a fixed distance.
        float yaw = GetYaw();
        Quaternion rotation = Quaternion.Euler(newAngle, yaw, 0);
        float distance = zoomHeight / Mathf.Sin(basePitch * Mathf.Deg2Rad);

        if (menuPanActive)
        {
            reframe = true;
        }

        Vector3 screenCenter = new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 0f);
        if (reframe && TryGetGroundPoint(screenCenter, out Vector3 zoomAnchor))
        {
            transform.rotation = rotation;
            transform.position = zoomAnchor - (rotation * Vector3.forward) * distance;
        }
        else
        {
            transform.rotation = rotation;
            transform.position = new Vector3(transform.position.x, distance * Mathf.Sin(newAngle * Mathf.Deg2Rad), transform.position.z);
        }

        // While the menu slide runs, the framing above is slid along the ground until the
        // point gliding to the cursor sits under MenuFocusScreenPoint.
        if (menuPanActive)
        {
            menuPanElapsed += Time.deltaTime;
            float panT = Mathf.Clamp01(menuPanElapsed / ZoomToTopDuration);
            Vector3 glide = Vector3.Lerp(menuPanStart, menuPanTarget, Mathf.SmoothStep(0f, 1f, panT));
            if (TryGetGroundPoint(MenuFocusScreenPoint(), out Vector3 under))
            {
                transform.position += new Vector3(glide.x - under.x, 0f, glide.z - under.z);
            }
            if (panT >= 1f)
            {
                menuPanActive = false;
            }
        }

        lastAppliedHeight = transform.position.y;
    }

    // ---- Height -> pitch ----
    // From WideViewMinPitch to TailStartPitch, the pitch is chosen so the screen keeps
    // showing the same width -- about 13 tiles across on 16:9, about 21 with heightLift at
    // three creatures: a camera that tilts up without backing off
    // would sit closer and closer to the ground in front of it. Below that the camera is
    // free to close in, the way zooming in is meant to; above it the last stretch to
    // straight down is spread evenly over the remaining height (up to maxHeight), so the
    // view turns over slowly instead of in a rush.
    private const float DefaultPitch = 53f;         // the angle the game starts at
    private const float WideViewDepth = 12.67f;     // camera-space distance at which 13 tiles span a 16:9 screen (60 deg vertical FOV)
    private const float WideViewRefY = 0.2f;        // where that width is measured: this share of half the screen height below centre
    private const float WideViewMinPitch = 45f;
    private float TailStartPitch { get { return Mathf.Min(63f, rotationAngle); } }   // never past the top angle, or the tail would tilt back down

    /// <summary>
    /// The pitch for a camera height. Three stretches, meeting without a kink:
    /// zoomed in (minRotationAngle up to WideViewMinPitch, linear in height); the wide
    /// stretch, where height and pitch keep the width constant (the ground point a fifth
    /// of the way down the screen stays WideViewDepth away, measured square to the
    /// screen, i.e. h = K sin(pitch + a)); and the tail, linear in height up to
    /// rotationAngle at maxHeight.
    /// </summary>
    private float GetPitchForHeight(float height)
    {
        GetWideViewParameters(out float k, out float a, out float wideStartHeight, out float tailStartHeight);

        if (height <= wideStartHeight)
        {
            return Mathf.Lerp(minRotationAngle, WideViewMinPitch, Mathf.InverseLerp(minHeight, wideStartHeight, height));
        }
        if (height < tailStartHeight)
        {
            return (Mathf.Asin(height / k) - a) * Mathf.Rad2Deg;
        }
        return Mathf.Lerp(TailStartPitch, rotationAngle, Mathf.InverseLerp(tailStartHeight, TopHeight, height));
    }

    /// <summary>The camera height at which GetPitchForHeight gives this pitch.</summary>
    private float GetHeightForPitch(float pitch)
    {
        GetWideViewParameters(out float k, out float a, out float wideStartHeight, out float tailStartHeight);

        if (pitch <= WideViewMinPitch)
        {
            return Mathf.Lerp(minHeight, wideStartHeight, Mathf.InverseLerp(minRotationAngle, WideViewMinPitch, pitch));
        }
        if (pitch <= TailStartPitch)
        {
            return k * Mathf.Sin(pitch * Mathf.Deg2Rad + a);
        }
        return Mathf.Lerp(tailStartHeight, TopHeight, Mathf.InverseLerp(TailStartPitch, rotationAngle, pitch));
    }

    // k: the height a pitch of 90 - a would sit at (h = k sin(pitch + a)); a: how far below
    // the view axis the width reference sits; and the heights where the wide stretch and
    // the tail begin.
    private void GetWideViewParameters(out float k, out float a, out float wideStartHeight, out float tailStartHeight)
    {
        float fov = cam != null ? cam.fieldOfView : 60f;
        a = Mathf.Atan(WideViewRefY * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad));

        // The lift goes in here, sized so the opening view (DefaultPitch) rises by exactly
        // heightLift; the rest of the wide stretch rises in proportion.
        k = WideViewDepth / Mathf.Cos(a) + heightLift / Mathf.Sin(DefaultPitch * Mathf.Deg2Rad + a);
        wideStartHeight = k * Mathf.Sin(WideViewMinPitch * Mathf.Deg2Rad + a);
        tailStartHeight = k * Mathf.Sin(TailStartPitch * Mathf.Deg2Rad + a);
    }

    /// <summary>
    /// The direction the camera faces along the ground (the way "up the screen" points on
    /// the map). Looking straight down (the top zoom is 90 degrees) the forward vector has
    /// no ground part left, but the camera's up vector then points exactly that way.
    /// </summary>
    private Vector3 GetGroundForward()
    {
        Vector3 flat = new Vector3(transform.forward.x, 0f, transform.forward.z);
        if (flat.sqrMagnitude < 1e-4f)
        {
            flat = new Vector3(transform.up.x, 0f, transform.up.z);
        }
        return flat.normalized;
    }

    /// <summary>
    /// The camera's heading in degrees. eulerAngles.y is unreliable at 90 degrees of
    /// pitch (gimbal lock spills the heading into the roll), so it is read off the
    /// ground direction instead.
    /// </summary>
    private float GetYaw()
    {
        Vector3 groundForward = GetGroundForward();
        return Mathf.Atan2(groundForward.x, groundForward.z) * Mathf.Rad2Deg;
    }

    private static Vector3 MenuFocusScreenPoint()
    {
        return new Vector3(Screen.width * 0.5f, Screen.height * MenuFocusScreenY, 0f);
    }

    // Farthest the A/D orbit pivot may sit in front of the camera, in world units.
    // At the lowest zoom the view is almost horizontal, so the screen-centre ray hits
    // the ground far away (or not at all); without this cap the pivot races toward
    // infinity and a single A/D press flings the camera clean off the map.
    private const float MaxKeyboardOrbitPivotDistance = 24f;

    // Ground point (on y = 0) the A/D orbit rotates around, clamped to a sane distance
    // in front of the camera. The screen-centre ray runs along the camera's forward, so
    // its ground hit lies exactly along the flattened forward direction -- meaning this
    // clamp leaves the zoomed-in behaviour untouched and only reins in the near-horizontal
    // edge case.
    private Vector3 GetKeyboardOrbitPivot()
    {
        Vector3 groundForward = GetGroundForward();

        Vector3 flatCamPos = new Vector3(transform.position.x, 0f, transform.position.z);

        float distance = MaxKeyboardOrbitPivotDistance;
        Vector3 screenCenter = new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 0f);
        if (TryGetGroundPoint(screenCenter, out Vector3 groundPoint))
        {
            Vector3 flatPivot = new Vector3(groundPoint.x, 0f, groundPoint.z);
            distance = Mathf.Min(Vector3.Distance(flatCamPos, flatPivot), MaxKeyboardOrbitPivotDistance);
        }

        return flatCamPos + groundForward * distance;
    }

    // Intersects the cursor ray with the ground plane (y = 0) to find the world point
    // to orbit around. Returns false if the ray doesn't hit the plane (e.g. aimed at
    // the sky), in which case no rotation pivot is set.
    private bool TryGetGroundPoint(Vector3 screenPos, out Vector3 point)
    {
        return TryGetPointAtHeight(screenPos, 0f, out point);
    }

    // Same, against a horizontal plane at an arbitrary height rather than the ground.
    private bool TryGetPointAtHeight(Vector3 screenPos, float planeHeight, out Vector3 point)
    {
        if (cam != null)
        {
            Ray ray = cam.ScreenPointToRay(screenPos);
            Plane plane = new Plane(Vector3.up, new Vector3(0f, planeHeight, 0f));
            if (plane.Raycast(ray, out float enter))
            {
                point = ray.GetPoint(enter);
                return true;
            }
        }

        point = Vector3.zero;
        return false;
    }
}
