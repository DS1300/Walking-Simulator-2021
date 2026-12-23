using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : InterpolatedTransform
{
    public float walkSpeed = 4.0f;
    public float runSpeed = 8.0f;
    public float crouchSpeed = 2f;
    [SerializeField]
    private float jumpSpeed = 8.0f;
    [SerializeField]
    private float gravity = 20.0f;
    [SerializeField]
    private float antiBumpFactor = .75f;
    [HideInInspector]
    public Vector3 moveDirection = Vector3.zero;
    [HideInInspector]
    public Vector3 contactPoint;
    [HideInInspector]
    public CharacterController controller;
    [HideInInspector]
    public bool playerControl = false;

    public bool grounded = false;
    public Vector3 jump = Vector3.zero;
    Vector3 jumpedDir;

    private bool forceGravity;
    private float forceTime = 0;
    private float jumpPower;
    private PickupMovementGuard pickupGuard;
    private bool pickupSupport;
    UnityEvent onReset = new UnityEvent();

    public override void OnEnable()
    {
        base.OnEnable();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.pauseStateChanged += EditorPauseChanged;
#endif
        controller = GetComponent<CharacterController>();
    }

#if UNITY_EDITOR
    Vector3 positionAtEditorPause;
    bool recordedEditorPause;

    void OnDisable()
    {
        UnityEditor.EditorApplication.pauseStateChanged -= EditorPauseChanged;
        recordedEditorPause = false;
    }

    void EditorPauseChanged(UnityEditor.PauseState state)
    {
        if (state == UnityEditor.PauseState.Paused)
        {
            positionAtEditorPause = transform.position;
            recordedEditorPause = true;
            return;
        }
        if (recordedEditorPause && positionAtEditorPause != transform.position)
        {
            ForgetPreviousTransforms();
            Physics.SyncTransforms();
        }
        recordedEditorPause = false;
    }
#endif

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        pickupGuard = GetComponent<PickupMovementGuard>();
        if (!pickupGuard) pickupGuard = gameObject.AddComponent<PickupMovementGuard>();
    }

    public void AddToReset(UnityAction call)
    {
        onReset.AddListener(call);
    }

    public override void ResetPositionTo(Vector3 resetTo)
    {
        controller.enabled = false;
        StartCoroutine(forcePosition());
        IEnumerator forcePosition()
        {
            //Reset position to 'resetTo'
            transform.position = resetTo;
            //Remove old interpolation
            ForgetPreviousTransforms();
            yield return new WaitForEndOfFrame();
        }
        controller.enabled = true;
        onReset.Invoke();
    }

    public override void Update()
    {
        base.Update();

        if (forceTime > 0)
            forceTime -= Time.deltaTime;
    }

    public override void FixedUpdate()
    {
        base.FixedUpdate();
        if (forceTime > 0)
        {
            if(forceGravity)
                moveDirection.y -= gravity * Time.deltaTime;
            grounded = HasGroundSupport(MoveController(moveDirection * Time.deltaTime));
        }
    }

    public override void LateFixedUpdate()
    {
        base.LateFixedUpdate();
    }

    public void Move(Vector2 input, bool sprint, bool crouching)
    {
        if(forceTime > 0)
            return;

        float speed = (!sprint) ? walkSpeed : runSpeed;
        if (crouching) speed = crouchSpeed;

        if (grounded)
        {
            moveDirection = new Vector3(input.x, -antiBumpFactor, input.y);
            moveDirection = transform.TransformDirection(moveDirection) * speed;
            UpdateJump();
        }
        else if (pickupSupport)
        {
            // A rejected prop contact must not trap the player with zero air control.
            Vector3 escape = transform.TransformDirection(new Vector3(input.x, 0f, input.y)) * speed;
            moveDirection.x = escape.x;
            moveDirection.z = escape.z;
        }
        else
        {
            Vector3 adjust = new Vector3(input.x, 0, input.y);
            adjust = transform.TransformDirection(adjust);
            jumpedDir += adjust * Time.fixedDeltaTime * jumpPower * 2f;
            jumpedDir = Vector3.ClampMagnitude(jumpedDir, jumpPower);
            moveDirection.x = jumpedDir.x;
            moveDirection.z = jumpedDir.z;
        }
        
        // Apply gravity
        moveDirection.y -= gravity * Time.deltaTime;
        // Move the controller, and set grounded true or false depending on whether we're standing on something
        grounded = HasGroundSupport(MoveController(moveDirection * Time.deltaTime)); 
    }

    public void Move(Vector3 direction, float speed, float appliedGravity)
    {
        if (forceTime > 0)
            return;

        Vector3 move = direction * speed;
        if (appliedGravity > 0)
        {
            moveDirection.x = move.x;
            moveDirection.y -= gravity * Time.deltaTime * appliedGravity;
            moveDirection.z = move.z;
        }
        else
            moveDirection = move;

        UpdateJump();

        grounded = HasGroundSupport(MoveController(moveDirection * Time.deltaTime));
    }

    public void Move(Vector3 direction, float speed, float appliedGravity, float setY)
    {
        if (forceTime > 0)
            return;

        Vector3 move = direction * speed;
        if (appliedGravity > 0)
        {
            moveDirection.x = move.x;
            if (setY != 0) moveDirection.y = setY * speed;
            moveDirection.y -= gravity * Time.deltaTime * appliedGravity;
            moveDirection.z = move.z;
        }
        else
            moveDirection = move;

        UpdateJump();

        grounded = HasGroundSupport(MoveController(moveDirection * Time.deltaTime));
    }

    public void Jump(Vector3 dir, float mult)
    {
        jump = dir * mult;
    }

    public void UpdateJump()
    {
        if (jump != Vector3.zero)
        {
            Vector3 dir = (jump * jumpSpeed);
            if (dir.x != 0) moveDirection.x = dir.x;
            if (dir.y != 0) moveDirection.y = dir.y;
            if (dir.z != 0) moveDirection.z = dir.z;

            Vector3 move = moveDirection;
            jumpedDir = move; move.y = 0;
            jumpPower = Mathf.Min(move.magnitude, jumpSpeed);
            jumpPower = Mathf.Max(jumpPower, walkSpeed);
        }
        else
            jumpedDir = Vector3.zero;
        jump = Vector3.zero;
    }

    public void ForceMove(Vector3 direction, float speed, float time, bool applyGravity)
    {
        forceTime = time;
        forceGravity = applyGravity;
        moveDirection = direction * speed;
    }

    CollisionFlags MoveController(Vector3 movement)
    {
        pickupSupport = false;
        if (!controller.enabled) return CollisionFlags.None;
        return pickupGuard && pickupGuard.enabled ? pickupGuard.Move(movement) : controller.Move(movement);
    }

    bool HasGroundSupport(CollisionFlags flags)
    {
        if ((flags & CollisionFlags.Below) != 0 && !pickupSupport)
            return true;
        if (controller == null || !controller.enabled || moveDirection.y > 0f)
            return false;

        Bounds bounds = controller.bounds;
        float radius = Mathf.Max(.05f, controller.radius * .8f);
        float distance = bounds.extents.y - radius + controller.stepOffset + .12f;
        RaycastHit groundHit;
        return Physics.SphereCast(bounds.center, radius, Vector3.down, out groundHit,
            distance, ~0, QueryTriggerInteraction.Ignore) &&
            groundHit.collider != controller && !PickupMovementGuard.IsPickup(groundHit.collider) && groundHit.normal.y > .25f;
    }
    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        contactPoint = hit.point;
        if (hit.normal.y > .25f && PickupMovementGuard.IsPickup(hit.collider)) pickupSupport = true;
    }
}
