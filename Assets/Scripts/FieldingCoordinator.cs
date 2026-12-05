using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class FieldingCoordinator : MonoBehaviour
{
    public static FieldingCoordinator Instance { get; private set; }

    [Header("References")]
    public List<FielderBrain> outfielders = new List<FielderBrain>();
    public FielderBrain wicketKeeper;
    public Transform keeperEndStumps;
    public Transform bowlerEndStumps;
    public Transform debugInterceptMarker;

    [Header("Tuning")]
    [SerializeField] private float groundY = 0f;
    [SerializeField] private float fielderReactionDelay = 0.15f;
    [SerializeField] private float groundPickupReach = 0.75f;
    [SerializeField] private float aerialCatchReach = 0.85f;
    [SerializeField] private float maxCatchHeight = 2.3f;
    [SerializeField] private float keeperZoneRadius = 4.0f;

    private CricketBall activeBall;

    private void Awake()
    {
        Instance = this;
    }

    public void NotifyBallBowled(CricketBall ball)
    {
        // Pre-calculate keeper take right from bowler's hand (essential for Full Tosses that never hit the pitch!)
        // If the ball later hits the pitch, HandleBallPitched automatically refines the keeper's target.
        HandleBallPitched(ball);
    }

    /// <summary>
    /// Call this whenever Gameplay spawns or resets the current delivery's ball.
    /// </summary>
    public void BindBall(CricketBall ball)
    {
        if (activeBall != null)
        {
            activeBall.OnBallPitched -= HandleBallPitched;
            activeBall.OnBatHit -= HandleBatHit;
            activeBall.OnBoundaryScored -= HandleBoundaryOrDead;
            activeBall.OnDeliveryDead -= HandleBoundaryOrDead;
        }

        activeBall = ball;

        if (activeBall != null)
        {
            activeBall.OnBallPitched += HandleBallPitched;
            activeBall.OnBatHit += HandleBatHit;
            activeBall.OnBoundaryScored += HandleBoundaryOrDead;
            activeBall.OnDeliveryDead += HandleBoundaryOrDead;
        }
    }

    public bool IsInsideBoundary(Vector3 worldPos, float margin = 0f)
    {
        if (Gameplay.instance == null) return true;

        Bounds b = Gameplay.instance.stadiumBounds;
        float rx = Mathf.Max(1f, b.extents.x - margin);
        float rz = Mathf.Max(1f, b.extents.z - margin);

        float dx = (worldPos.x - b.center.x) / rx;
        float dz = (worldPos.z - b.center.z) / rz;

        // Ellipse equation: (dx/rx)^2 + (dz/rz)^2 <= 1
        return (dx * dx + dz * dz) <= 1f;
    }

    [Header("Boundary Settings")]
    [Tooltip("Safety margin inside the boundary rope so fielders stop just short of stepping on it")]
    [SerializeField] private float boundaryInnerMargin = 0.85f;

    public Vector3 ClampInsideBoundary(Vector3 worldPos, float margin = -1f)
    {
        if (Gameplay.instance == null) return worldPos;
        if (margin < 0f) margin = boundaryInnerMargin;

        Bounds b = Gameplay.instance.stadiumBounds;
        float rx = Mathf.Max(1f, b.extents.x - margin);
        float rz = Mathf.Max(1f, b.extents.z - margin);

        float offX = worldPos.x - b.center.x;
        float offZ = worldPos.z - b.center.z;

        float normDistSq = (offX * offX) / (rx * rx) + (offZ * offZ) / (rz * rz);
        if (normDistSq <= 1f)
            return worldPos; // Already safely inside the rope

        // Project radially back onto the inner boundary ellipse
        float scale = 1f / Mathf.Sqrt(normDistSq);
        return new Vector3(
            b.center.x + offX * scale,
            worldPos.y,
            b.center.z + offZ * scale
        );
    }

    private void HandleBallPitched(CricketBall ball)
    {
        if (wicketKeeper == null) return;

        var samples = BallTrajectorySimulator.Simulate(
            ball.transform.position,
            ball.Rb.linearVelocity,
            ball.Rb.linearDamping,
            ball.Radius,
            groundY,
            maxDuration: 2.0f
        );

        Vector3 keeperForward = wicketKeeper.transform.forward; // Points toward pitch/bowler
        Vector3 frontGlovePlane = wicketKeeper.transform.position + keeperForward * 0.55f;

        foreach (var s in samples)
        {
            Vector3 toSample = s.position - frontGlovePlane;
            if (Vector3.Dot(toSample, keeperForward) <= 0f)
            {
                wicketKeeper.AssignKeeperTake(ball, s.position, s.time);
                if (debugInterceptMarker) debugInterceptMarker.position = s.position;
                return;
            }
        }
    }

    private void HandleBatHit(CricketBall ball, Vector3 contactPoint)
    {
        StartCoroutine(EvaluateShotNextFixedFrame(ball));
    }

    private IEnumerator EvaluateShotNextFixedFrame(CricketBall ball)
    {
        // Wait one FixedUpdate so Unity's collision impulse is fully applied to ball.Rb.linearVelocity
        yield return new WaitForFixedUpdate();
        if (ball == null || ball.State != CricketBall.BallState.HitByBat) yield break;

        var trajectory = BallTrajectorySimulator.Simulate(
            ball.transform.position,
            ball.Rb.linearVelocity,
            ball.Rb.linearDamping,
            ball.Radius,
            groundY
        );

        if (trajectory.Count == 0) yield break;

        float stadiumRadius = 65f;
        if (Gameplay.instance != null)
        {
            stadiumRadius = Mathf.Min(
                Gameplay.instance.stadiumBounds.extents.x,
                Gameplay.instance.stadiumBounds.extents.z) - 0.5f;
        }
        Vector3 stadiumCenter = Gameplay.instance != null ? Gameplay.instance.stadiumBounds.center : Vector3.zero;

        // 1. Check if WicketKeeper can cleanly intercept an edge / dab near the stumps
        if (wicketKeeper != null && TryFindBestIntercept(
            wicketKeeper, trajectory, stadiumCenter, stadiumRadius, true, 0.08f,
            out Vector3 wkBallPt, out float wkTime, out bool wkAerial))
        {
            wicketKeeper.StopCurrentTask();
            wicketKeeper.AssignKeeperTake(ball, wkBallPt, wkTime);
            AssignBackupFielder(ball, trajectory, stadiumCenter, stadiumRadius, null, wkTime + 0.25f);
            yield break;
        }

        // 2. Evaluate all Outfielders
        FielderBrain primary = null;
        Vector3 primaryBallPt = Vector3.zero;
        float primaryTime = float.MaxValue;
        bool primaryAerial = false;

        foreach (var fielder in outfielders)
        {
            if (fielder == null || fielder.isKeeper) continue;

            if (TryFindBestIntercept(
                fielder, trajectory, stadiumCenter, stadiumRadius, false, 0.12f,
                out Vector3 ballPt, out float hitTime, out bool isAerial))
            {
                // Earliest clean interception wins (prioritizing aerial catches slightly)
                float effectiveScore = hitTime - (isAerial ? 0.25f : 0f);
                float bestEffective = primaryTime - (primaryAerial ? 0.25f : 0f);

                if (primary == null || effectiveScore < bestEffective)
                {
                    primary = fielder;
                    primaryBallPt = ballPt;
                    primaryTime = hitTime;
                    primaryAerial = isAerial;
                }
            }
        }

        // 3. Fallback: Find the last point BEFORE the ball crosses the boundary rope so deep fielders chase to the rope, never past it
        if (primary == null)
        {
            Vector3 ropeCrossingPt = ClampInsideBoundary(trajectory[0].position);
            foreach (var sample in trajectory)
            {
                if (IsInsideBoundary(sample.position, boundaryInnerMargin))
                    ropeCrossingPt = sample.position;
                else
                    break; // Crossed the boundary!
            }
            ropeCrossingPt = ClampInsideBoundary(ropeCrossingPt, boundaryInnerMargin);

            float bestDist = float.MaxValue;
            foreach (var fielder in outfielders)
            {
                if (fielder == null || fielder.isKeeper) continue;
                float d = Vector3.Distance(fielder.transform.position, ropeCrossingPt);
                if (d < bestDist)
                {
                    bestDist = d;
                    primary = fielder;
                    primaryBallPt = ropeCrossingPt;
                    primaryAerial = false;
                }
            }
        }

        if (primary != null)
        {
            if (debugInterceptMarker) debugInterceptMarker.position = primaryBallPt;
            primary.AssignIntercept(ball, primaryBallPt, primaryAerial);
            AssignBackupFielder(ball, trajectory, stadiumCenter, stadiumRadius, primary, primaryTime + 0.35f);
        }

        // 4. Send WicketKeeper to cover the stumps for the incoming return throw
        if (wicketKeeper != null && keeperEndStumps != null)
        {
            wicketKeeper.AssignCoverStumps(ball, keeperEndStumps);
        }
    }

    private void OnDrawGizmosSelected()
    {
        if (Gameplay.instance == null) return;
        Bounds b = Gameplay.instance.stadiumBounds;
        float rx = Mathf.Max(1f, b.extents.x - boundaryInnerMargin);
        float rz = Mathf.Max(1f, b.extents.z - boundaryInnerMargin);

        Gizmos.color = Color.green;
        Vector3 prev = b.center + new Vector3(rx, 0.1f, 0f);
        for (int i = 1; i <= 64; i++)
        {
            float angle = (i / 64f) * Mathf.PI * 2f;
            Vector3 next = b.center + new Vector3(Mathf.Cos(angle) * rx, 0.1f, Mathf.Sin(angle) * rz);
            Gizmos.DrawLine(prev, next);
            prev = next;
        }
    }

    private void AssignBackupFielder(
        CricketBall ball,
        List<TrajectorySample> trajectory,
        Vector3 center,
        float radius,
        FielderBrain excludePrimary,
        float minTime)
    {
        FielderBrain backup = null;
        Vector3 backupPt = Vector3.zero;
        float bestTime = float.MaxValue;

        foreach (var f in outfielders)
        {
            if (f == null || f.isKeeper || f == excludePrimary) continue;

            if (TryFindBestIntercept(f, trajectory, center, radius, false, minTime,
                out Vector3 pt, out float t, out _))
            {
                if (t < bestTime)
                {
                    bestTime = t;
                    backup = f;
                    backupPt = pt;
                }
            }
        }

        if (backup != null)
        {
            backup.AssignBackupChase(ball, backupPt);
        }
    }

    private bool TryFindBestIntercept(
        FielderBrain fielder,
        List<TrajectorySample> trajectory,
        Vector3 stadiumCenter,
        float stadiumRadius,
        bool keeperRestriction,
        float minTime,
        out Vector3 bestBallPos,
        out float bestTime,
        out bool bestIsAerial)
    {
        bestBallPos = Vector3.zero;
        bestTime = float.MaxValue;
        bestIsAerial = false;

        Vector2 fielderXZ = new Vector2(fielder.transform.position.x, fielder.transform.position.z);
        Vector2 centerXZ = new Vector2(stadiumCenter.x, stadiumCenter.z);
        Vector2 stumpsXZ = keeperEndStumps != null
            ? new Vector2(keeperEndStumps.position.x, keeperEndStumps.position.z)
            : fielderXZ;

        float speed = Mathf.Max(fielder.RunSpeed, 1f);
        float reaction = keeperRestriction ? 0.06f : fielderReactionDelay;

        foreach (var sample in trajectory)
        {
            if (sample.time < minTime) continue;

            Vector2 ptXZ = new Vector2(sample.position.x, sample.position.z);
            //if ((ptXZ - centerXZ).sqrMagnitude > stadiumRadius * stadiumRadius)
            //    continue;

            // Stop evaluating the trajectory the moment the ball leaves the playable boundary!
            if (!IsInsideBoundary(sample.position, boundaryInnerMargin))
            {
                // Once a ball crosses the boundary rope, no later trajectory sample is playable
                break;
            }

            float heightAboveTurf = sample.position.y - groundY;
            if (heightAboveTurf > maxCatchHeight)
                continue;

            if (keeperRestriction && (ptXZ - stumpsXZ).sqrMagnitude > keeperZoneRadius * keeperZoneRadius)
                continue;

            bool isAerialCatch = !sample.hasBounced && heightAboveTurf > 0.12f;
            float reach = isAerialCatch ? aerialCatchReach : groundPickupReach;

            float distToRun = Mathf.Max(0f, Vector2.Distance(fielderXZ, ptXZ) - reach);
            float fielderArrival = reaction + (distToRun / speed);

            if (fielderArrival <= sample.time)
            {
                bestBallPos = sample.position;
                bestTime = sample.time;
                bestIsAerial = isAerialCatch;
                return true; // Earliest reachable point along trajectory!
            }
        }

        return false;
    }

    public void NotifyBallFielded(FielderBrain winner)
    {
        foreach (var f in outfielders)
        {
            if (f != null && f != winner)
                f.StopCurrentTask();
        }
    }

    private void HandleBoundaryOrDead(CricketBall ball)
    {
        foreach (var f in outfielders)
        {
            if (f != null) f.StopCurrentTask();
        }
        if (wicketKeeper != null) wicketKeeper.StopCurrentTask();
    }

    public void ResetAllFielders()
    {
        foreach (var f in outfielders)
        {
            if (f != null) f.ResetToStartPosition();
        }
        if (wicketKeeper != null) wicketKeeper.ResetToStartPosition();
    }
}