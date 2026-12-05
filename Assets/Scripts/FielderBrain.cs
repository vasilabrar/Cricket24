using UnityEngine;

[RequireComponent(typeof(Animator), typeof(FielderIKController))]
public class FielderBrain : MonoBehaviour
{
    public enum State
    {
        Idle,
        MovingToIntercept,
        WaitingToCollect,
        ChasingBall,
        KeeperStance,
        CoveringStumps,
        CollectingIK,
        Throwing
    }

    [Header("Role & Speed")]
    public bool isKeeper;
    [SerializeField] private float runSpeed = 5.0f;
    [SerializeField] private float keeperShuffleSpeed = 4.0f;
    [SerializeField] private float rotationSpeed = 10f;
    public float RunSpeed => runSpeed;

    [Header("Collection & Throw")]
    [SerializeField] private float collectionTriggerRadius = 0.90f;
    [SerializeField] private Transform throwingHandBone;
    [Tooltip("Set true via Animation Event on the 'throw' clip when releasing the ball")]
    public bool releaseThrowNow;

    public State CurrentState { get; private set; } = State.Idle;

    private Animator animator;
    private FielderIKController ikController;
    private CricketBall targetBall;

    private Vector3 startPos;
    private Quaternion startRot;
    private float groundY;

    private Vector3 assignedInterceptWorld;
    private bool isAerialAttempt;
    private Transform stumpsToCover;
    private float throwFallbackTimer;
    private bool keeperReceivingThrow;

    private void Awake()
    {
        animator = GetComponent<Animator>();
        ikController = GetComponent<FielderIKController>();
        startPos = transform.position;
        startRot = transform.rotation;
        groundY = transform.position.y;
    }

    #region Assignments from FieldingCoordinator

    public void AssignIntercept(CricketBall ball, Vector3 interceptPoint, bool isAerial)
    {
        targetBall = ball;
        assignedInterceptWorld = interceptPoint;
        isAerialAttempt = isAerial;
        TransitionTo(State.MovingToIntercept);
    }

    public void AssignBackupChase(CricketBall ball, Vector3 backupPoint)
    {
        targetBall = ball;
        assignedInterceptWorld = backupPoint;
        isAerialAttempt = false;
        TransitionTo(State.ChasingBall);
    }

    public void AssignKeeperTake(CricketBall ball, Vector3 predictedCatchPoint, float predictedTime)
    {
        targetBall = ball;
        assignedInterceptWorld = predictedCatchPoint;
        keeperReceivingThrow = false;
        TransitionTo(State.KeeperStance);
    }

    public void AssignCoverStumps(CricketBall ball, Transform stumps)
    {
        targetBall = ball;
        stumpsToCover = stumps;
        TransitionTo(State.CoveringStumps);
    }

    public void PrepareReceiveThrow(CricketBall ball)
    {
        targetBall = ball;
        keeperReceivingThrow = true;
        assignedInterceptWorld = transform.position + transform.forward * ikController.KeeperCatchFrontOffset + Vector3.up * 1.15f;
        TransitionTo(State.KeeperStance);
    }

    public void StopCurrentTask()
    {
        if (CurrentState == State.CollectingIK || CurrentState == State.Throwing) return;
        TransitionTo(State.Idle);
    }

    public void ResetToStartPosition()
    {
        ikController.ResetIKImmediate();
        targetBall = null;
        releaseThrowNow = false;
        keeperReceivingThrow = false;
        transform.SetPositionAndRotation(startPos, startRot);
        TransitionTo(State.Idle);
    }

    #endregion

    private void TransitionTo(State next)
    {
        CurrentState = next;

        switch (next)
        {
            case State.Idle:
            case State.WaitingToCollect:
            case State.KeeperStance:
                animator.Play("idle");
                break;

            case State.MovingToIntercept:
            case State.ChasingBall:
            case State.CoveringStumps:
                animator.Play("running");
                break;

            case State.Throwing:
                releaseThrowNow = false;
                throwFallbackTimer = 0.45f;
                animator.Play("throw");
                break;
        }
    }

    private void Update()
    {
        if (CurrentState == State.Idle) return;

        if (targetBall == null || targetBall.State == CricketBall.BallState.Dead)
        {
            TransitionTo(State.Idle);
            return;
        }

        if (targetBall.State == CricketBall.BallState.Fielded &&
            targetBall.CurrentHolder != this &&
            !isKeeper)
        {
            TransitionTo(State.Idle);
            return;
        }

        switch (CurrentState)
        {
            case State.MovingToIntercept:
                TickMovingToIntercept();
                break;
            case State.WaitingToCollect:
                TickWaitingToCollect();
                break;
            case State.ChasingBall:
                TickChasingBall();
                break;
            case State.KeeperStance:
                TickKeeperStance();
                break;
            case State.CoveringStumps:
                TickCoveringStumps();
                break;
            case State.Throwing:
                TickThrowing();
                break;
        }
    }

    private void TickMovingToIntercept()
    {
        if (IsBallInReach())
        {
            BeginBallCollection();
            return;
        }

        if (HasBallPassedFielder() || (targetBall.HasBouncedAfterHit && targetBall.Rb.linearVelocity.sqrMagnitude < 4f))
        {
            TransitionTo(State.ChasingBall);
            return;
        }

        Vector3 groundTarget = new Vector3(assignedInterceptWorld.x, groundY, assignedInterceptWorld.z);
        float distToSpot = Vector3.Distance(transform.position, groundTarget);

        if (distToSpot <= 0.35f)
        {
            TransitionTo(State.WaitingToCollect);
            return;
        }

        MoveTowardsXZ(groundTarget, runSpeed);
    }

    private void TickWaitingToCollect()
    {
        FaceTargetXZ(targetBall.transform.position);

        if (IsBallInReach())
        {
            BeginBallCollection();
            return;
        }

        float flatDist = Vector2.Distance(
            new Vector2(transform.position.x, transform.position.z),
            new Vector2(targetBall.transform.position.x, targetBall.transform.position.z));

        if (HasBallPassedFielder() || (targetBall.Rb.linearVelocity.magnitude < 2.5f && flatDist > collectionTriggerRadius))
        {
            TransitionTo(State.ChasingBall);
        }
    }

    private void TickChasingBall()
    {
        if (IsBallInReach())
        {
            BeginBallCollection();
            return;
        }

        Vector3 ballVelXZ = new Vector3(targetBall.Rb.linearVelocity.x, 0f, targetBall.Rb.linearVelocity.z);
        float leadTime = Mathf.Clamp(Vector3.Distance(transform.position, targetBall.transform.position) / runSpeed, 0f, 0.55f);
        Vector3 liveTarget = targetBall.transform.position + ballVelXZ * leadTime;
        liveTarget.y = groundY;

        MoveTowardsXZ(liveTarget, runSpeed);
    }

    private void TickKeeperStance()
    {
        // Only rotate toward ball if receiving a throw from outfield; for bowled deliveries, stay locked facing the stumps/pitch!
        if (keeperReceivingThrow)
        {
            Vector3 toBall = targetBall.transform.position - transform.position;
            if (Vector3.Dot(toBall, transform.forward) > 0.5f)
                FaceTargetXZ(targetBall.transform.position);
        }
        else
        {
            transform.rotation = Quaternion.Slerp(transform.rotation, startRot, rotationSpeed * Time.deltaTime);
        }

        // 1. If ball already blew past keeper's back without being caught, DO NOT reach backward!
        float forwardDistToBall = Vector3.Dot(targetBall.transform.position - transform.position, transform.forward);
        if (forwardDistToBall < -0.25f)
        {
            // Missed by keeper (e.g., wild wide/byes) — don't twist arms behind spine
            return;
        }

        // 2. Shuffle laterally along keeper's local right axis toward predicted point (or live incoming throw)
        Vector3 lateralReference = keeperReceivingThrow ? targetBall.transform.position : assignedInterceptWorld;
        float lateralError = Vector3.Dot(lateralReference - transform.position, transform.right);

        if (Mathf.Abs(lateralError) > 0.08f && targetBall.State != CricketBall.BallState.Fielded)
        {
            float step = Mathf.Sign(lateralError) * keeperShuffleSpeed * Time.deltaTime;
            if (Mathf.Abs(step) > Mathf.Abs(lateralError)) step = lateralError;
            transform.position += transform.right * step;
        }

        // 3. Compute exact time until ball crosses the FRONT glove plane (0.55m in front of keeper)
        float distToFrontPlane = forwardDistToBall - ikController.KeeperCatchFrontOffset;
        float closingSpeed = -Vector3.Dot(targetBall.Rb.linearVelocity, transform.forward);

        if (closingSpeed > 0.5f)
        {
            float timeToGlovePlane = distToFrontPlane / closingSpeed;

            // Start glove reach BEFORE ball arrives (keeperReachDuration + 0.14s buffer) so hands are ready in front!
            float triggerLeadTime = ikController.KeeperReachDuration + 0.14f;
            if (timeToGlovePlane <= triggerLeadTime && distToFrontPlane >= -0.1f)
            {
                BeginBallCollection();
            }
        }
        else if (distToFrontPlane <= 0.6f && distToFrontPlane >= 0f)
        {
            BeginBallCollection();
        }
    }

    private void TickCoveringStumps()
    {
        if (stumpsToCover == null)
        {
            TransitionTo(State.Idle);
            return;
        }

        Vector3 ballDir = targetBall.transform.position - stumpsToCover.position;
        ballDir.y = 0f;
        Vector3 standDir = ballDir.sqrMagnitude > 0.01f ? -ballDir.normalized : Vector3.forward;
        Vector3 coverSpot = new Vector3(stumpsToCover.position.x, groundY, stumpsToCover.position.z) + standDir * 1.0f;

        if (Vector3.Distance(transform.position, coverSpot) > 0.25f)
        {
            MoveTowardsXZ(coverSpot, keeperShuffleSpeed);
        }
        else
        {
            animator.Play("idle");
            FaceTargetXZ(targetBall.transform.position);
        }
    }

    private void BeginBallCollection()
    {
        CurrentState = State.CollectingIK;
        animator.Play("idle");

        if (!isKeeper)
        {
            // Face the ball cleanly before bending down so hands scoop in front of toes
            FaceTargetXZImmediate(targetBall.transform.position);
            FieldingCoordinator.Instance?.NotifyBallFielded(this);
        }

        ikController.ExecuteCatchOrPickup(targetBall, isKeeper, assignedInterceptWorld, OnBallSecuredInHand);
    }

    private void OnBallSecuredInHand()
    {
        // Check Caught Out!
        if (targetBall.WasHitByBat && !targetBall.HasBouncedAfterHit)
        {
            Debug.Log($"CAUGHT OUT by {name}!");
            if (Gameplay.instance != null && !Gameplay.instance.deliveryDead)
            {
                Gameplay.instance.Out();
            }
            targetBall.MarkDead();
            TransitionTo(State.Idle);
            return;
        }

        if (isKeeper)
        {
            targetBall.MarkDead();
            TransitionTo(State.Idle);
            return;
        }

        FielderBrain keeper = FieldingCoordinator.Instance != null ? FieldingCoordinator.Instance.wicketKeeper : null;
        if (keeper != null)
        {
            FaceTargetXZImmediate(keeper.transform.position);
            keeper.PrepareReceiveThrow(targetBall);
            TransitionTo(State.Throwing);
        }
        else
        {
            targetBall.MarkDead();
            TransitionTo(State.Idle);
        }
    }

    private void TickThrowing()
    {
        FielderBrain keeper = FieldingCoordinator.Instance.wicketKeeper;
        if (keeper != null) FaceTargetXZ(keeper.transform.position);

        throwFallbackTimer -= Time.deltaTime;

        if (releaseThrowNow || throwFallbackTimer <= 0f)
        {
            releaseThrowNow = false;
            Vector3 targetGloves = keeper != null
                ? keeper.transform.position + keeper.transform.forward * ikController.KeeperCatchFrontOffset + Vector3.up * 1.25f
                : transform.position + transform.forward * 15f + Vector3.up * 1.0f;

            float distance = Vector3.Distance(transform.position, targetGloves);
            float flightTime = Mathf.Clamp(distance / 22f, 0.35f, 1.6f);

            targetBall.ThrowBallistic(targetGloves, flightTime);
            TransitionTo(State.Idle);
        }
    }

    #region Movement & Geometry Helpers

    private bool IsBallInReach()
    {
        // Never field a ball that has already crossed outside the boundary rope!
        if (FieldingCoordinator.Instance != null &&
            !FieldingCoordinator.Instance.IsInsideBoundary(targetBall.transform.position, 0.1f))
        {
            return false;
        }
        Vector2 myXZ = new Vector2(transform.position.x, transform.position.z);
        Vector2 ballXZ = new Vector2(targetBall.transform.position.x, targetBall.transform.position.z);

        float horizDist = Vector2.Distance(myXZ, ballXZ);
        float heightAboveFeet = targetBall.transform.position.y - groundY;

        // Anticipate over 75% of fielderReachDuration so the fielder starts bending down BEFORE a fast ground ball rolls past!
        float anticipationTime = ikController.FielderReachDuration * 0.75f;
        Vector3 anticipatedBallPos = targetBall.transform.position + targetBall.Rb.linearVelocity * anticipationTime;
        float anticipatedHorizDist = Vector2.Distance(myXZ, new Vector2(anticipatedBallPos.x, anticipatedBallPos.z));

        bool heightReachable = heightAboveFeet >= -0.2f && heightAboveFeet <= 2.35f;
        return heightReachable && (horizDist <= collectionTriggerRadius || anticipatedHorizDist <= collectionTriggerRadius * 0.9f);
    }

    private bool HasBallPassedFielder()
    {
        Vector3 v = targetBall.Rb.linearVelocity;
        v.y = 0f;
        if (v.sqrMagnitude < 1.0f) return false;

        Vector3 ballToFielder = transform.position - targetBall.transform.position;
        ballToFielder.y = 0f;

        return Vector3.Dot(v.normalized, ballToFielder.normalized) < -0.25f && ballToFielder.magnitude > 1.5f;
    }

    private void MoveTowardsXZ(Vector3 target, float speed)
    {
        target.y = groundY;

        // 1. Never target a point outside the boundary rope (clamps chase lead-points automatically!)
        if (!isKeeper && FieldingCoordinator.Instance != null)
        {
            target = FieldingCoordinator.Instance.ClampInsideBoundary(target);
        }

        // If we are already standing at the clamped boundary edge waiting/stopping, go idle instead of running in place
        Vector2 myXZ = new Vector2(transform.position.x, transform.position.z);
        Vector2 targetXZ = new Vector2(target.x, target.z);
        if (Vector2.Distance(myXZ, targetXZ) <= 0.08f)
        {
            animator.Play("idle");
            if (targetBall != null) FaceTargetXZ(targetBall.transform.position);
            return;
        }

        if (CurrentState == State.MovingToIntercept || CurrentState == State.ChasingBall)
        {
            animator.Play("running");
        }

        FaceTargetXZ(target);
        Vector3 nextPos = Vector3.MoveTowards(transform.position, target, speed * Time.deltaTime);

        // 2. Hard physical guarantee: feet never step outside the boundary ellipse
        if (!isKeeper && FieldingCoordinator.Instance != null)
        {
            nextPos = FieldingCoordinator.Instance.ClampInsideBoundary(nextPos);
        }

        transform.position = nextPos;
    }

    private void FaceTargetXZ(Vector3 worldPoint)
    {
        Vector3 dir = worldPoint - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.001f)
        {
            Quaternion rot = Quaternion.LookRotation(dir.normalized);
            transform.rotation = Quaternion.Slerp(transform.rotation, rot, rotationSpeed * Time.deltaTime);
        }
    }

    private void FaceTargetXZImmediate(Vector3 worldPoint)
    {
        Vector3 dir = worldPoint - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(dir.normalized);
    }

    public void AnimEvent_ReleaseBall()
    {
        releaseThrowNow = true;
    }

    #endregion
}