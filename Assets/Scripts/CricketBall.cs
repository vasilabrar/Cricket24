using System;
using UnityEngine;

[RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
public class CricketBall : MonoBehaviour
{
    public enum BallState { InHand, Bowled, HitByBat, Fielded, Dead }

    [Header("Audio")]
    [SerializeField] private AudioSource soundFx;
    [SerializeField] private AudioClip wicketFx;
    [SerializeField] private AudioClip shotFx;

    [Header("Turf Physics")]
    [SerializeField] private float shotBounceDamping = 0.45f;
    [SerializeField] private float turfRollingFriction = 2.2f;

    public BallState State { get; private set; } = BallState.InHand;
    public Rigidbody Rb { get; private set; }
    public float Radius { get; private set; }

    // --- Scoring & Gameplay Tracking Properties ---
    public bool WasHitByBat { get; private set; }
    public bool HasBouncedAfterHit { get; private set; }
    public bool IsBoundary { get; private set; }
    public bool IsSix { get; private set; }
    public string LastHitTag { get; private set; } = "";
    public bool cover; // Preserved if CameraLookAt or external scripts check it

    public FielderBrain CurrentHolder { get; private set; }

    public event Action<CricketBall> OnBallPitched;
    public event Action<CricketBall, Vector3> OnBatHit;
    public event Action<CricketBall> OnBoundaryScored;
    public event Action<CricketBall> OnDeliveryDead;

    private void Awake()
    {
        Rb = GetComponent<Rigidbody>();
        SphereCollider col = GetComponent<SphereCollider>();
        Radius = col.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z);
    }

    public void OnBowledRelease()
    {
        transform.SetParent(null, true);
        Rb.isKinematic = false;
        State = BallState.Bowled;
        WasHitByBat = false;
        HasBouncedAfterHit = false;
        IsBoundary = false;
        IsSix = false;
        LastHitTag = "";
        cover = false;
        CurrentHolder = null;
    }

    private void FixedUpdate()
    {
        if ((State == BallState.HitByBat || State == BallState.Bowled) &&
            HasBouncedAfterHit &&
            Mathf.Abs(Rb.linearVelocity.y) < 0.25f)
        {
            Vector3 horiz = new Vector3(Rb.linearVelocity.x, 0f, Rb.linearVelocity.z);
            if (horiz.sqrMagnitude > 0.01f)
            {
                Vector3 slowed = Vector3.MoveTowards(horiz, Vector3.zero, turfRollingFriction * Time.fixedDeltaTime);
                Rb.linearVelocity = new Vector3(slowed.x, Rb.linearVelocity.y, slowed.z);
            }
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (State == BallState.Dead || State == BallState.Fielded) return;

        LastHitTag = collision.gameObject.tag;

        switch (collision.gameObject.tag)
        {
            case "Wicket":
                if (Gameplay.instance != null && !Gameplay.instance.deliveryDead)
                {
                    if (soundFx && wicketFx) soundFx.PlayOneShot(wicketFx);
                    Gameplay.instance.Out();
                    MarkDead();
                }
                break;

            case "Bat":
                if (WasHitByBat) break; // Prevent double bat hit
                WasHitByBat = true;
                State = BallState.HitByBat;
                HasBouncedAfterHit = false;

                if (Gameplay.instance != null)
                {
                    Gameplay.instance.broadcastCamComp.readyToDeliver = false;
                    Gameplay.instance.legalDelivery = true;
                }

                if (soundFx && shotFx) soundFx.PlayOneShot(shotFx);

                Vector3 contactPt = collision.contacts[0].point;
                OnBatHit?.Invoke(this, contactPt);
                break;

            case "pitch":
                if (!WasHitByBat)
                {
                    OnBallPitched?.Invoke(this);
                }
                else if (!HasBouncedAfterHit)
                {
                    HasBouncedAfterHit = true;
                    Rb.linearVelocity = new Vector3(
                        Rb.linearVelocity.x,
                        Rb.linearVelocity.y * shotBounceDamping,
                        Rb.linearVelocity.z);
                }
                break;

            case "Ground":
                if (WasHitByBat)
                    HasBouncedAfterHit = true;
                break;

            case "boundary":
                TriggerBoundary(isGallerySix: false);
                break;

            case "gallery":
                TriggerBoundary(isGallerySix: true);
                break;
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (State == BallState.Dead || State == BallState.Fielded) return;

        if (other.CompareTag("boundary"))
        {
            LastHitTag = "boundary";
            TriggerBoundary(isGallerySix: false);
            return;
        }

        if (other.CompareTag("camTrigger"))
        {
            CheckLegalDelivery(transform.position);
            cover = true;
        }
    }

    private void TriggerBoundary(bool isGallerySix)
    {
        IsBoundary = true;
        IsSix = isGallerySix || (WasHitByBat && !HasBouncedAfterHit);
        OnBoundaryScored?.Invoke(this);
        MarkDead();
    }

    private void CheckLegalDelivery(Vector3 enterPos)
    {
        if (Gameplay.instance == null || WasHitByBat) return;

        // Matches your wide/bouncer bounds from BallHit
        if (enterPos.z is <= -4.71f or >= 1.8f || enterPos.y > 2.96f)
        {
            Gameplay.instance.legalDelivery = false;
        }
        else
        {
            Gameplay.instance.legalDelivery = true;
        }
    }

    public bool TryClaimBall(FielderBrain fielder, Transform handAttachPoint)
    {
        if (State == BallState.Fielded || State == BallState.Dead)
            return false;

        State = BallState.Fielded;
        CurrentHolder = fielder;

        Rb.linearVelocity = Vector3.zero;
        Rb.angularVelocity = Vector3.zero;
        Rb.isKinematic = true;

        transform.SetParent(handAttachPoint, true);
        transform.localPosition = Vector3.zero;
        return true;
    }

    public void ThrowBallistic(Vector3 targetWorldPos, float desiredFlightTime)
    {
        Vector3 releasePos = transform.position;
        transform.SetParent(null, true);

        State = BallState.Bowled;
        CurrentHolder = null;

        float t = Mathf.Max(0.25f, desiredFlightTime);
        Vector3 displacement = targetWorldPos - releasePos;
        Vector3 horizDisp = new Vector3(displacement.x, 0f, displacement.z);

        float g = Physics.gravity.y;
        float vy = (displacement.y - 0.5f * g * t * t) / t;

        float dragFactor = 1f + 0.5f * Rb.linearDamping * t;
        Vector3 horizVel = (horizDisp / t) * dragFactor;

        Rb.isKinematic = false;
        Rb.WakeUp();
        Rb.linearVelocity = new Vector3(horizVel.x, vy, horizVel.z);
    }

    public void MarkDead()
    {
        State = BallState.Dead;
        if (Gameplay.instance != null)
            Gameplay.instance.deliveryDead = true;
        OnDeliveryDead?.Invoke(this);
    }

    public void ResetBall()
    {
        State = BallState.InHand;
        WasHitByBat = false;
        HasBouncedAfterHit = false;
        IsBoundary = false;
        IsSix = false;
        LastHitTag = "";
        cover = false;
        CurrentHolder = null;

        Rb.linearVelocity = Vector3.zero;
        Rb.angularVelocity = Vector3.zero;
        Rb.isKinematic = true;
    }
}