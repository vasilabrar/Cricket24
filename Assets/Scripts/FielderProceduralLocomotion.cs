
using UnityEngine;
using RootMotion.FinalIK;

public class FielderProceduralLocomotion : MonoBehaviour
{
    [Header("References")]
    [SerializeField] FullBodyBipedIK fbbik;
    [SerializeField] Animator animator;

    [Header("Gait")]
    [Min(0.1f)] public float strideLength = 1.8f;
    [Range(0.1f, 0.9f)] public float stanceRatio = 0.62f;
    [Min(0f)] public float stepHeight = 0.22f;
    [Min(0f)] public float footSpacing = 0.12f;
    [Min(0f)] public float minimumRunSpeed = 0.15f;

    [Header("Blending")]
    [Min(0.01f)] public float blendSpeed = 8f;

    private IKEffector leftFoot;
    private IKEffector rightFoot;

    private float leftBaseWeight;
    private float rightBaseWeight;

    private Vector3 leftBasePosition;
    private Vector3 rightBasePosition;

    private Vector3 leftBaseOffset;
    private Vector3 rightBaseOffset;

    private Vector3 movementVelocity;
    private bool running;

    private Vector3 targetMovementVelocity;

    [Header("Movement Response")]
    [SerializeField] float acceleration = 8f;
    [SerializeField] float deceleration = 12f;

    private float gaitPhase;
    private float blend;

    public float MovementSpeed => movementVelocity.magnitude;
    public bool IsRunning => blend > 0.01f;

    [SerializeField, Range(0.7f, 1f)] float legReachLimit = 0.92f;


    [Header("Test Mode")]
    [SerializeField] bool testMode;
    [SerializeField] float testSpeed = 2f;
    [SerializeField] float testDistance = 3f;

    [SerializeField] bool testMoving = true;

    private Transform leftThigh;

    private Transform rightThigh;
    private Transform rightCalf;
    private Transform rightFootBone;

    private Transform leftCalf;

    private Transform leftKneeBendGoal;
    private Transform rightKneeBendGoal;

    private Transform leftOriginalBendGoal;
    private Transform rightOriginalBendGoal;

    private float leftOriginalBendGoalWeight;
    private float rightOriginalBendGoalWeight;

    [Header("Knee Bend Goals")]
    [SerializeField] float bendGoalForwardDistance = 0.5f;
    [SerializeField] float bendGoalSideOffset = 0.06f;
    [SerializeField, Range(0f, 1f)] float bendGoalWeight = 0.8f;

    private Transform leftUpperArm;
    private Transform rightUpperArm;

    private Quaternion leftArmBaseRotation;
    private Quaternion rightArmBaseRotation;

    [Header("Arm Swing")]
    [SerializeField] float armSwingAngle = 25f;
    [Header("Forearm and Hands")]
    [SerializeField] float forearmBendAngle = 65f;
    [SerializeField] float forearmSwingAngle = 8f;
    [SerializeField] float wristBendAngle = 5f;
    [SerializeField] float fingerCurlAngle = 35f;
    [SerializeField] float thumbCurlAngle = 22f;

    private Transform leftLowerArm;
    private Transform rightLowerArm;
    private Transform leftHand;
    private Transform rightHand;

    private Quaternion leftLowerArmBaseRotation;
    private Quaternion rightLowerArmBaseRotation;
    private Quaternion leftHandBaseRotation;
    private Quaternion rightHandBaseRotation;

    private Transform[] leftFingerBones;
    private Transform[] rightFingerBones;
    private Quaternion[] leftFingerBaseRotations;
    private Quaternion[] rightFingerBaseRotations;

    private readonly float[] fingerCurlWeights =
    {
        0.65f, 0.75f, 0.85f,
        1f, 1f, 0.85f,
        1f, 1f, 0.85f,
        1f, 1f, 0.85f,
        1f, 1f, 0.85f
    };



    [Header("Pelvis Movement")]
    private Transform pelvis;
    [SerializeField] float pelvisBounce = 0.045f;
    [SerializeField] float pelvisSway = 0.018f;

    private Vector3 pelvisBaseLocalPosition;

    [Header("Ground Detection")]
    [SerializeField] LayerMask groundMask;
    [SerializeField] float groundRayHeight = 0.5f;

    private float leftFootGroundOffset;
    private float rightFootGroundOffset;

    private Vector3 testStartPosition;
    private float testDirection = 1f;

    private Transform CreateBendGoal(string objectName)
    {
        GameObject goal = new GameObject(objectName);
        goal.transform.SetParent(transform, true);
        return goal.transform;
    }

    private void UpdateKneeBendGoals()
    {
        if (leftCalf == null || rightCalf == null)
            return;

        leftKneeBendGoal.position =
            leftCalf.position +
            transform.forward * bendGoalForwardDistance -
            transform.right * bendGoalSideOffset;

        rightKneeBendGoal.position =
            rightCalf.position +
            transform.forward * bendGoalForwardDistance +
            transform.right * bendGoalSideOffset;
    }


    private void Awake()
    {
        if (fbbik == null)
            fbbik = GetComponent<FullBodyBipedIK>();

        if (animator == null)
            animator = GetComponent<Animator>();

        if (fbbik == null)
        {
            Debug.LogError("FielderProceduralLocomotion: FullBodyBipedIK missing.", this);
            enabled = false;
            return;
        }

        leftCalf = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);

        //leftOriginalBendGoal = fbbik.solver.leftLeg.bendGoal;
        //rightOriginalBendGoal = fbbik.solver.rightLeg.bendGoal;

        //leftOriginalBendGoalWeight = fbbik.solver.leftLeg.bendGoalWeight;
        //rightOriginalBendGoalWeight = fbbik.solver.rightLeg.bendGoalWeight;

        leftKneeBendGoal = CreateBendGoal("LeftKneeBendGoal");
        rightKneeBendGoal = CreateBendGoal("RightKneeBendGoal");

        //fbbik.solver.leftLeg.bendGoal = leftKneeBendGoal;
        //fbbik.solver.rightLeg.bendGoal = rightKneeBendGoal;

        //fbbik.solver.leftLeg.bendGoalWeight = bendGoalWeight;
        //fbbik.solver.rightLeg.bendGoalWeight = bendGoalWeight;

        leftFoot = fbbik.solver.leftFootEffector;
        rightFoot = fbbik.solver.rightFootEffector;

        leftBaseWeight = leftFoot.positionWeight;
        rightBaseWeight = rightFoot.positionWeight;

        leftBasePosition = leftFoot.position;
        rightBasePosition = rightFoot.position;

        leftBaseOffset = leftFoot.positionOffset;
        rightBaseOffset = rightFoot.positionOffset;

        pelvis = animator.GetBoneTransform(HumanBodyBones.Hips);
        if (pelvis != null)
            pelvisBaseLocalPosition = pelvis.localPosition;

        leftFootGroundOffset = CalculateFootGroundOffset(HumanBodyBones.LeftFoot);
        rightFootGroundOffset = CalculateFootGroundOffset(HumanBodyBones.RightFoot);

        leftThigh = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);

        rightThigh = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        rightCalf = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        rightFootBone = animator.GetBoneTransform(HumanBodyBones.RightFoot);

        leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);

        leftLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        rightLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);

        leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);

        leftFingerBones = new Transform[]
        {
            animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal),
            animator.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate),
            animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal),
            animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal),
            animator.GetBoneTransform(HumanBodyBones.LeftIndexIntermediate),
            animator.GetBoneTransform(HumanBodyBones.LeftIndexDistal),
            animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal),
            animator.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate),
            animator.GetBoneTransform(HumanBodyBones.LeftMiddleDistal),
            animator.GetBoneTransform(HumanBodyBones.LeftRingProximal),
            animator.GetBoneTransform(HumanBodyBones.LeftRingIntermediate),
            animator.GetBoneTransform(HumanBodyBones.LeftRingDistal),
            animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal),
            animator.GetBoneTransform(HumanBodyBones.LeftLittleIntermediate),
            animator.GetBoneTransform(HumanBodyBones.LeftLittleDistal)
        };

        rightFingerBones = new Transform[]
        {
            animator.GetBoneTransform(HumanBodyBones.RightThumbProximal),
            animator.GetBoneTransform(HumanBodyBones.RightThumbIntermediate),
            animator.GetBoneTransform(HumanBodyBones.RightThumbDistal),
            animator.GetBoneTransform(HumanBodyBones.RightIndexProximal),
            animator.GetBoneTransform(HumanBodyBones.RightIndexIntermediate),
            animator.GetBoneTransform(HumanBodyBones.RightIndexDistal),
            animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal),
            animator.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate),
            animator.GetBoneTransform(HumanBodyBones.RightMiddleDistal),
            animator.GetBoneTransform(HumanBodyBones.RightRingProximal),
            animator.GetBoneTransform(HumanBodyBones.RightRingIntermediate),
            animator.GetBoneTransform(HumanBodyBones.RightRingDistal),
            animator.GetBoneTransform(HumanBodyBones.RightLittleProximal),
            animator.GetBoneTransform(HumanBodyBones.RightLittleIntermediate),
            animator.GetBoneTransform(HumanBodyBones.RightLittleDistal)
        };

        testStartPosition = transform.position;
    }

    private void Start()
    {
        animator.Update(0f);

        if (leftUpperArm != null)
            leftArmBaseRotation = leftUpperArm.rotation;

        if (rightUpperArm != null)
            rightArmBaseRotation = rightUpperArm.rotation;

        if (leftLowerArm != null)
            leftLowerArmBaseRotation = leftLowerArm.localRotation;

        if (rightLowerArm != null)
            rightLowerArmBaseRotation = rightLowerArm.localRotation;

        if (leftHand != null)
            leftHandBaseRotation = leftHand.localRotation;

        if (rightHand != null)
            rightHandBaseRotation = rightHand.localRotation;

        leftFingerBaseRotations = CacheFingerRotations(leftFingerBones);
        rightFingerBaseRotations = CacheFingerRotations(rightFingerBones);
    }

    private Quaternion[] CacheFingerRotations(Transform[] bones)
    {
        Quaternion[] rotations = new Quaternion[bones.Length];

        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] != null)
                rotations[i] = bones[i].localRotation;
        }

        return rotations;
    }

    private void ApplyArmSwing()
    {
        float direction = Vector3.Dot(movementVelocity.normalized, transform.forward) >= 0f ? 1f : -1f;

        float swing = Mathf.Cos(gaitPhase * Mathf.PI * 2f) * armSwingAngle * blend * direction;

        if (leftUpperArm != null)
            leftUpperArm.rotation = Quaternion.AngleAxis(swing, transform.right) * leftArmBaseRotation;

        if (rightUpperArm != null)
            rightUpperArm.rotation = Quaternion.AngleAxis(-swing, transform.right) * rightArmBaseRotation;

        float forearmSwing = Mathf.Cos(gaitPhase * Mathf.PI * 2f) * forearmSwingAngle * blend * direction;

        if (leftLowerArm != null)
            leftLowerArm.localRotation = leftLowerArmBaseRotation;

        if (rightLowerArm != null)
            rightLowerArm.localRotation = rightLowerArmBaseRotation;

        if (leftHand != null)
            leftHand.localRotation = leftHandBaseRotation * Quaternion.AngleAxis(wristBendAngle * blend, Vector3.right);

        if (rightHand != null)
            rightHand.localRotation = rightHandBaseRotation * Quaternion.AngleAxis(wristBendAngle * blend, Vector3.right);

        ApplyFingerCurl(leftFingerBones, leftFingerBaseRotations);
        ApplyFingerCurl(rightFingerBones, rightFingerBaseRotations);
    }

    private void ApplyFingerCurl(Transform[] bones, Quaternion[] baseRotations)
    {
        if (bones == null || baseRotations == null)
            return;

        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == null)
                continue;

            float curl = i < 3 ? thumbCurlAngle : fingerCurlAngle;
            curl *= fingerCurlWeights[i] * blend;

            bones[i].localRotation = baseRotations[i] * Quaternion.AngleAxis(curl, Vector3.right);
        }
    }

    private void ApplyPelvisMotion()
    {
        if (pelvis == null)
            return;

        float cycle = gaitPhase * Mathf.PI * 2f;

        float bounce = Mathf.Abs(Mathf.Sin(cycle)) * pelvisBounce * blend;
        float sway = Mathf.Sin(cycle) * pelvisSway * blend;

        pelvis.localPosition = pelvisBaseLocalPosition + new Vector3(sway, bounce, 0f);
    }

    private Vector3 ClampLegTarget(Transform thigh, Transform calf, Transform foot, Vector3 target)
    {
        float upperLength = Vector3.Distance(thigh.position, calf.position);
        float lowerLength = Vector3.Distance(calf.position, foot.position);

        float maxReach = (upperLength + lowerLength) * legReachLimit;

        Vector3 direction = target - thigh.position;

        if (direction.magnitude > maxReach)
            target = thigh.position + direction.normalized * maxReach;

        return target;
    }


    public void SetMovement(Vector3 velocity, bool isMoving)
    {
        velocity.y = 0f;

        targetMovementVelocity = isMoving && velocity.magnitude > minimumRunSpeed ? velocity : Vector3.zero;
        running = targetMovementVelocity.sqrMagnitude > minimumRunSpeed * minimumRunSpeed;
    }

    private void UpdateTestMovement()
    {
        if (!testMoving)
        {
            targetMovementVelocity = Vector3.zero;
            running = false;
            return;
        }

        float distance = Vector3.Dot(transform.position - testStartPosition, transform.forward);

        if (distance >= testDistance)
            testDirection = -1f;
        else if (distance <= 0f)
            testDirection = 1f;

        targetMovementVelocity = transform.forward * testSpeed * testDirection;
        running = targetMovementVelocity.magnitude > minimumRunSpeed;
    }

    private float CalculateFootGroundOffset(HumanBodyBones bone)
    {
        Transform foot = animator.GetBoneTransform(bone);

        if (foot == null)
            return 0f;

        Vector3 origin = foot.position + Vector3.up * groundRayHeight;

        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, groundRayHeight + 1f, groundMask, QueryTriggerInteraction.Ignore))
            return foot.position.y - hit.point.y;

        return 0f;
    }


    private void Update()
    {

        if (testMode)
            UpdateTestMovement();

        float response = running ? acceleration : deceleration;

        movementVelocity = Vector3.MoveTowards(
            movementVelocity,
            targetMovementVelocity,
            response * Time.deltaTime
        );

        if (testMode)
        {
            transform.position += movementVelocity * Time.deltaTime;

            float distance = Vector3.Dot(transform.position - testStartPosition, transform.forward);

            if (distance > testDistance)
                transform.position -= transform.forward * (distance - testDistance);
            else if (distance < 0f)
                transform.position += transform.forward * -distance;
        }

        float currentSpeed = movementVelocity.magnitude;
        bool hasMovement = currentSpeed > minimumRunSpeed;

        float targetBlend = hasMovement ? 1f : 0f;

        blend = Mathf.MoveTowards(
            blend,
            targetBlend,
            blendSpeed * Time.deltaTime
        );


        if (blend <= 0.001f && !hasMovement)
        {
            RestoreEffectors();
            return;
        }

        Vector3 direction = movementVelocity.normalized;
        float speed = currentSpeed;

        if (hasMovement)
            gaitPhase += speed * Time.deltaTime / Mathf.Max(strideLength, 0.1f);

        gaitPhase %= 1f;

        Vector3 lateral = Vector3.Cross(Vector3.up, direction).normalized;

        if (Vector3.Dot(lateral, transform.right) < 0f)
            lateral = -lateral;

        Vector3 leftTarget = CalculateFootPosition(
            gaitPhase,
            direction,
            lateral,
            -1f
        );

        Vector3 rightTarget = CalculateFootPosition(
            (gaitPhase + 0.5f) % 1f,
            direction,
            lateral,
            1f
        );

        leftTarget = ClampLegTarget(
            animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
            animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
            animator.GetBoneTransform(HumanBodyBones.LeftFoot),
            leftTarget
        );

        rightTarget = ClampLegTarget(
            rightThigh,
            rightCalf,
            rightFootBone,
            rightTarget
        );

        ApplyFootTarget(leftFoot, leftTarget, leftBaseWeight);
        ApplyFootTarget(rightFoot, rightTarget, rightBaseWeight);
    }

    private void LateUpdate()
    {
        ApplyPelvisMotion();
        ApplyArmSwing();
    }


    private Vector3 CalculateFootPosition(
        float phase,
        Vector3 direction,
        Vector3 lateral,
        float side
    )
    {
        float stanceDistance = strideLength * stanceRatio;
        float along;
        float height = 0f;

        if (phase < stanceRatio)
        {
            // STANCE: Foot travels backwards relative to the body.
            float t = phase / stanceRatio;

            along = Mathf.Lerp(
                stanceDistance * 0.5f,
                -stanceDistance * 0.5f,
                t
            );
        }
        else
        {
            // SWING: Foot lifts and moves forward for the next landing.
            float t = (phase - stanceRatio) / (1f - stanceRatio);

            float smoothT = t * t * (3f - 2f * t);

            along = Mathf.Lerp(
                -stanceDistance * 0.5f,
                stanceDistance * 0.5f,
                smoothT
            );

            height = Mathf.Sin(t * Mathf.PI) * stepHeight;
        }

        Vector3 target = transform.position;

        target += direction * along;
        target += lateral * (footSpacing * side * 0.5f);

        // Preserve the initial foot-to-root ground height.
        Vector3 rayOrigin = target + Vector3.up * groundRayHeight;

        float footOffset = side < 0f ? leftFootGroundOffset : rightFootGroundOffset;

        if (Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit hit, groundRayHeight + 2f, groundMask, QueryTriggerInteraction.Ignore))
            target.y = hit.point.y + footOffset + height;


        return target;
    }

    private void ApplyFootTarget(
        IKEffector effector,
        Vector3 target,
        float baseWeight
    )
    {
        effector.position = target;

        effector.positionWeight = Mathf.Lerp(
            baseWeight,
            1f,
            blend
        );

        effector.positionOffset = Vector3.zero;
    }

    private void RestoreEffectors()
    {
        leftFoot.positionWeight = leftBaseWeight;
        rightFoot.positionWeight = rightBaseWeight;

        leftFoot.position = leftBasePosition;
        rightFoot.position = rightBasePosition;

        leftFoot.positionOffset = leftBaseOffset;
        rightFoot.positionOffset = rightBaseOffset;

        if (leftUpperArm != null)
            leftUpperArm.rotation = leftArmBaseRotation;

        if (rightUpperArm != null)
            rightUpperArm.rotation = rightArmBaseRotation;

        if (leftLowerArm != null)
            leftLowerArm.localRotation = leftLowerArmBaseRotation;

        if (rightLowerArm != null)
            rightLowerArm.localRotation = rightLowerArmBaseRotation;

        if (leftHand != null)
            leftHand.localRotation = leftHandBaseRotation;

        if (rightHand != null)
            rightHand.localRotation = rightHandBaseRotation;

        RestoreFingerRotations(leftFingerBones, leftFingerBaseRotations);
        RestoreFingerRotations(rightFingerBones, rightFingerBaseRotations);
    }

    private void RestoreFingerRotations(Transform[] bones, Quaternion[] baseRotations)
    {
        if (bones == null || baseRotations == null)
            return;

        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] != null)
                bones[i].localRotation = baseRotations[i];
        }
    }

    public void StopMovement()
    {
        running = false;
        targetMovementVelocity = Vector3.zero;
    }

    private void OnDisable()
    {
        if (leftFoot != null && rightFoot != null)
            RestoreEffectors();
    }
}
