using System;
using System.Collections;
using UnityEngine;
using RootMotion.FinalIK;

[RequireComponent(typeof(FullBodyBipedIK))]
public class FielderIKController : MonoBehaviour
{
    [Header("FinalIK References")]
    [SerializeField] private FullBodyBipedIK fbbik;
    [SerializeField] private LookAtIK lookAtIK;

    [Header("Outfielder Pickup Timing (Natural Bend & Scoop)")]
    [Tooltip("How long the fielder takes to bend down and reach the ball")]
    [SerializeField] private float fielderReachDuration = 0.42f;
    [Tooltip("Brief natural pause at the bottom of the scoop before standing up")]
    [SerializeField] private float fielderGatherHoldDuration = 0.12f;
    [Tooltip("How long the fielder takes to stand back up into throwing posture")]
    [SerializeField] private float fielderRecoverDuration = 0.45f;

    [Header("Keeper Catch Timing (Crisp & In Front of Body)")]
    [Tooltip("How long keeper takes to get gloves into position in front of body")]
    [SerializeField] private float keeperReachDuration = 0.24f;
    [Tooltip("Brief settle in the gloves after impact")]
    [SerializeField] private float keeperGiveDuration = 0.12f;
    [Tooltip("Return gloves to idle stance")]
    [SerializeField] private float keeperRecoverDuration = 0.35f;
    [Tooltip("How far in front of keeper's root pivot the gloves meet the ball")]
    [SerializeField] private float keeperCatchFrontOffset = 0.55f;

    [Header("Hand Spacing")]
    [SerializeField] private float handSpread = 0.08f;

    public float FielderReachDuration => fielderReachDuration;
    public float KeeperReachDuration => keeperReachDuration;
    public float KeeperCatchFrontOffset => keeperCatchFrontOffset;

    private Coroutine activeRoutine;
    private FielderBrain ownerBrain;

    private void Awake()
    {
        if (fbbik == null) fbbik = GetComponent<FullBodyBipedIK>();
        if (lookAtIK == null) lookAtIK = GetComponent<LookAtIK>();
        ownerBrain = GetComponent<FielderBrain>();
    }

    public void ExecuteCatchOrPickup(CricketBall ball, bool isKeeper, Vector3 predictedInterceptPoint, Action onComplete)
    {
        if (activeRoutine != null) StopCoroutine(activeRoutine);

        if (isKeeper)
            activeRoutine = StartCoroutine(KeeperCatchRoutine(ball, predictedInterceptPoint, onComplete));
        else
            activeRoutine = StartCoroutine(FielderPickupRoutine(ball, onComplete));
    }

    /// <summary>
    /// Keeper-specific routine: Gloves ALWAYS stay in front of keeper's torso and wait for ball plane crossing.
    /// </summary>
    private IEnumerator KeeperCatchRoutine(CricketBall ball, Vector3 predictedPoint, Action onComplete)
    {
        if (fbbik == null || ball == null)
        {
            onComplete?.Invoke();
            yield break;
        }

        Transform rightHand = fbbik.references.rightHand;
        Transform leftHand = fbbik.references.leftHand;

        IKEffector rHandEff = fbbik.solver.rightHandEffector;
        IKEffector lHandEff = fbbik.solver.leftHandEffector;
        IKEffector bodyEff = fbbik.solver.bodyEffector;

        if (lookAtIK != null)
        {
            lookAtIK.solver.target = ball.transform;
            lookAtIK.solver.IKPositionWeight = 0.9f;
        }

        Vector3 rStart = rightHand.position;
        Vector3 lStart = leftHand.position;

        float elapsed = 0f;
        bool ballCaptured = false;

        // Wait until gloves reach position AND ball crosses the front glove plane (max 0.65s timeout safety)
        float maxWait = keeperReachDuration + 0.35f;

        while (elapsed < maxWait && !ballCaptured)
        {
            if (ball == null || ball.State == CricketBall.BallState.Dead ||
                (ball.State == CricketBall.BallState.Fielded && ball.CurrentHolder != ownerBrain))
            {
                ResetIKImmediate();
                yield break;
            }

            elapsed += Time.deltaTime;
            float reachT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / keeperReachDuration));

            // Compute catch point strictly IN FRONT of keeper's chest/knees (NEVER behind!)
            Vector3 glovePlaneCenter = transform.position + transform.forward * keeperCatchFrontOffset;

            // Track live lateral X/Y of incoming ball, but CLAMP forward offset so hands never go behind keeper
            Vector3 toBall = ball.transform.position - transform.position;
            float lateralOffset = Mathf.Clamp(Vector3.Dot(toBall, transform.right), -1.1f, 1.1f);
            float catchHeight = Mathf.Clamp(ball.transform.position.y, transform.position.y + 0.2f, transform.position.y + 2.1f);

            Vector3 catchWorldTarget = new Vector3(glovePlaneCenter.x, catchHeight, glovePlaneCenter.z)
                                       + (transform.right * lateralOffset)
                                       - (transform.right * Vector3.Dot(glovePlaneCenter - transform.position, transform.right));

            // Simpler & exact local-to-world construction so forward distance is always >= keeperCatchFrontOffset:
            catchWorldTarget = transform.position
                               + transform.forward * keeperCatchFrontOffset
                               + transform.right * lateralOffset
                               + Vector3.up * (catchHeight - transform.position.y);

            Vector3 rGoal = catchWorldTarget + transform.right * handSpread;
            Vector3 lGoal = catchWorldTarget - transform.right * handSpread;

            rHandEff.position = Vector3.Lerp(rStart, rGoal, reachT);
            lHandEff.position = Vector3.Lerp(lStart, lGoal, reachT);
            rHandEff.positionWeight = reachT;
            lHandEff.positionWeight = reachT;

            // Subtle crouch for low takes
            float heightAboveFeet = catchHeight - transform.position.y;
            if (heightAboveFeet < 0.85f)
            {
                float dip = Mathf.Clamp(0.85f - heightAboveFeet, 0f, 0.4f);
                bodyEff.positionOffset = Vector3.down * (dip * reachT);
            }

            // Check if ball has reached or just crossed our front glove plane!
            float forwardDist = Vector3.Dot(ball.transform.position - transform.position, transform.forward);
            float nextForwardDist = Vector3.Dot((ball.transform.position + ball.Rb.linearVelocity * Time.fixedDeltaTime) - transform.position, transform.forward);

            bool crossedGlovePlane = forwardDist <= keeperCatchFrontOffset + 0.15f || nextForwardDist <= keeperCatchFrontOffset;
            float lateralMiss = Mathf.Abs(Vector3.Dot(ball.transform.position - catchWorldTarget, transform.right));
            float verticalMiss = Mathf.Abs(ball.transform.position.y - catchWorldTarget.y);

            if (crossedGlovePlane && lateralMiss <= 0.85f && verticalMiss <= 0.85f)
            {
                // Snap effectors cleanly to final catch point in front of body & claim ball!
                rHandEff.position = rGoal;
                lHandEff.position = lGoal;
                rHandEff.positionWeight = 1f;
                lHandEff.positionWeight = 1f;

                ballCaptured = ball.TryClaimBall(ownerBrain, rightHand);
                break;
            }

            // Safety: if ball somehow blew completely past the keeper (> 0.5m behind back), abort catch!
            if (forwardDist < -0.5f)
            {
                ResetIKImmediate();
                yield break;
            }

            yield return null;
        }

        if (!ballCaptured)
        {
            ResetIKImmediate();
            yield break;
        }

        // Natural soft "give" with the gloves (absorb momentum slightly toward chest, never behind back)
        float giveElapsed = 0f;
        Vector3 catchHandPosR = rHandEff.position;
        Vector3 catchHandPosL = lHandEff.position;
        Vector3 absorbOffset = -transform.forward * 0.12f;

        while (giveElapsed < keeperGiveDuration)
        {
            giveElapsed += Time.deltaTime;
            float gt = Mathf.Sin(Mathf.Clamp01(giveElapsed / keeperGiveDuration) * Mathf.PI * 0.5f);
            rHandEff.position = catchHandPosR + absorbOffset * gt;
            lHandEff.position = catchHandPosL + absorbOffset * gt;
            yield return null;
        }

        // Smooth blend out to idle
        yield return BlendOutIK(keeperRecoverDuration, true);

        ResetIKImmediate();
        activeRoutine = null;
        onComplete?.Invoke();
    }

    /// <summary>
    /// Outfielder-specific routine: Smooth, weighted bend down, gather hold, and natural stand-up.
    /// </summary>
    private IEnumerator FielderPickupRoutine(CricketBall ball, Action onComplete)
    {
        if (fbbik == null || ball == null)
        {
            onComplete?.Invoke();
            yield break;
        }

        Transform rightHand = fbbik.references.rightHand;
        Transform leftHand = fbbik.references.leftHand;

        IKEffector rHandEff = fbbik.solver.rightHandEffector;
        IKEffector lHandEff = fbbik.solver.leftHandEffector;
        IKEffector bodyEff = fbbik.solver.bodyEffector;

        if (lookAtIK != null)
        {
            lookAtIK.solver.target = ball.transform;
            lookAtIK.solver.IKPositionWeight = 0.85f;
        }

        Vector3 rStart = rightHand.position;
        Vector3 lStart = leftHand.position;

        // Two-handed scoop for ground/chest balls, single-hand option if high/wide
        bool twoHanded = true;

        // 1. Smoothly bend down & reach toward the ball over fielderReachDuration (~0.42s)
        float elapsed = 0f;
        while (elapsed < fielderReachDuration)
        {
            if (ball == null || ball.State == CricketBall.BallState.Dead ||
                (ball.State == CricketBall.BallState.Fielded && ball.CurrentHolder != ownerBrain))
            {
                ResetIKImmediate();
                yield break;
            }

            elapsed += Time.deltaTime;
            float rawT = Mathf.Clamp01(elapsed / fielderReachDuration);
            // Ease-out curve so the bend starts promptly and settles smoothly onto the ball
            float t = 1f - Mathf.Pow(1f - rawT, 2.2f);

            // Predict where the ball will be at the end of the remaining reach time so hands meet a rolling ball cleanly!
            float remainingTime = Mathf.Max(0f, fielderReachDuration - elapsed);
            Vector3 predictedBallPos = ball.transform.position + ball.Rb.linearVelocity * (remainingTime * 0.6f);
            predictedBallPos.y = Mathf.Max(ball.transform.position.y, transform.position.y + 0.05f);

            // Clamp reach in front/side so outfielder never twists awkwardly behind their own heels
            Vector3 offsetFromRoot = predictedBallPos - transform.position;
            float forwardComp = Mathf.Max(0.15f, Vector3.Dot(offsetFromRoot, transform.forward));
            float rightComp = Mathf.Clamp(Vector3.Dot(offsetFromRoot, transform.right), -0.85f, 0.85f);
            Vector3 clampedTarget = transform.position
                                    + transform.forward * Mathf.Min(forwardComp, 0.9f)
                                    + transform.right * rightComp
                                    + Vector3.up * (predictedBallPos.y - transform.position.y);

            Vector3 rGoal = clampedTarget + transform.right * handSpread;
            Vector3 lGoal = clampedTarget - transform.right * handSpread;

            rHandEff.position = Vector3.Lerp(rStart, rGoal, t);
            rHandEff.positionWeight = t;

            if (twoHanded)
            {
                lHandEff.position = Vector3.Lerp(lStart, lGoal, t);
                lHandEff.positionWeight = t;
            }

            // Deeper, natural knee/hip bend when scooping near the turf
            float heightAboveFeet = clampedTarget.y - transform.position.y;
            if (heightAboveFeet < 0.95f)
            {
                float dip = Mathf.Clamp(0.95f - heightAboveFeet, 0f, 0.55f);
                bodyEff.positionOffset = (Vector3.down * dip + transform.forward * (dip * 0.25f)) * t;
            }

            // If ball physically reaches the hands slightly early during the bend, grab it right on contact!
            if (rawT > 0.55f && Vector3.Distance(rightHand.position, ball.transform.position) <= 0.28f)
            {
                break;
            }

            yield return null;
        }

        // 2. Claim & Attach Ball
        bool claimed = ball.TryClaimBall(ownerBrain, rightHand);
        if (!claimed)
        {
            ResetIKImmediate();
            yield break;
        }

        // 3. Brief natural gather hold at the bottom of the scoop (~0.12s) so it feels grounded and weighty
        float holdElapsed = 0f;
        while (holdElapsed < fielderGatherHoldDuration)
        {
            holdElapsed += Time.deltaTime;
            rHandEff.position = rightHand.position;
            if (twoHanded) lHandEff.position = rightHand.position - transform.right * (handSpread * 1.5f);
            yield return null;
        }

        // 4. Smoothly stand back up over fielderRecoverDuration (~0.45s)
        yield return BlendOutIK(fielderRecoverDuration, twoHanded);

        ResetIKImmediate();
        activeRoutine = null;
        onComplete?.Invoke();
    }

    private IEnumerator BlendOutIK(float duration, bool twoHanded)
    {
        IKEffector rHandEff = fbbik.solver.rightHandEffector;
        IKEffector lHandEff = fbbik.solver.leftHandEffector;
        IKEffector bodyEff = fbbik.solver.bodyEffector;

        Vector3 startBodyOffset = bodyEff.positionOffset;
        float startLookWeight = lookAtIK != null ? lookAtIK.solver.IKPositionWeight : 0f;

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float inv = 1f - Mathf.SmoothStep(0f, 1f, elapsed / duration);

            rHandEff.positionWeight = inv;
            if (twoHanded) lHandEff.positionWeight = inv;
            bodyEff.positionOffset = startBodyOffset * inv;

            if (lookAtIK != null)
                lookAtIK.solver.IKPositionWeight = startLookWeight * inv;

            yield return null;
        }
    }

    public void ResetIKImmediate()
    {
        if (activeRoutine != null)
        {
            StopCoroutine(activeRoutine);
            activeRoutine = null;
        }

        if (fbbik != null && fbbik.solver != null)
        {
            fbbik.solver.rightHandEffector.positionWeight = 0f;
            fbbik.solver.leftHandEffector.positionWeight = 0f;
            fbbik.solver.bodyEffector.positionOffset = Vector3.zero;
        }

        if (lookAtIK != null && lookAtIK.solver != null)
        {
            lookAtIK.solver.IKPositionWeight = 0f;
            lookAtIK.solver.target = null;
        }
    }
}