using UnityEngine;

public class CameraLookAt : MonoBehaviour
{
    public GameObject ball;
    public Vector3 defRotation;
    public bool readyToDeliver, startingRunUp;
    public float refWidth = 2280, activeScreenWidth, refSensorSize;
    float dampFact = 0f;
    [SerializeField] float distanceThreshold, defFOV, currentDist, adjustedSensorX, runUpTargetFov, deliverTargetFov;
    [SerializeField] Vector2 activeCamSize;

    Camera cam;
    private GameObject lastBallObj;
    private CricketBall cachedBallScript;

    public bool cover;
    public float runUpTargetRotation, deliverTargetRotaion;

    private void OnEnable()
    {
        defRotation = transform.eulerAngles;
        TryGetComponent<Camera>(out cam);
    }

    void Start()
    {
        transform.rotation = Quaternion.Euler(defRotation);
        cover = false;
        if (cam)
        {
            defFOV = cam.fieldOfView;
            activeCamSize = cam.sensorSize;

            float screenAspect = (float)Screen.width / (float)Screen.height;
            float virtualScreenWidth = screenAspect * Screen.height;

            adjustedSensorX = activeCamSize.x / (virtualScreenWidth / refWidth);
            cam.sensorSize = new Vector2(adjustedSensorX, activeCamSize.y);
        }
    }

    private CricketBall GetBallScript()
    {
        if (ball == null)
        {
            lastBallObj = null;
            cachedBallScript = null;
            return null;
        }

        if (ball != lastBallObj)
        {
            lastBallObj = ball;
            cachedBallScript = ball.GetComponent<CricketBall>();
        }

        return cachedBallScript;
    }

    void LateUpdate()
    {
        if (this.gameObject.name == "draw1")
        {
            if (startingRunUp && cam != null)
            {
                cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, 3.8f, ref dampFact, 1f);
            }
            return;
        }

        CricketBall cBall = GetBallScript();

        if (MainGame.instance != null && MainGame.instance.camIndex == 1)
        {
            if (startingRunUp)
            {
                CamRunUpAnim();
            }
            else if (readyToDeliver)
            {
                CamZoomIn();
            }

            if (cBall != null && cBall.cover && !cBall.WasHitByBat)
            {
                cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, .7f, ref dampFact, .5f);
                Vector3 direction = (ball.transform.position - transform.position).normalized;
                Vector3 currentEuler = transform.eulerAngles;
                float targetPitch = Quaternion.LookRotation(direction, Vector3.right).eulerAngles.x;
                float smoothPitch = Mathf.LerpAngle(currentEuler.x, targetPitch, Time.deltaTime * 3f);
                transform.eulerAngles = new Vector3(smoothPitch, currentEuler.y, currentEuler.z);
            }
        }

        if (ball != null && cBall != null)
        {
            currentDist = Vector3.Distance(transform.position, ball.transform.position);

            if (MainGame.instance != null && MainGame.instance.camIndex == 1)
            {
                if (cBall.WasHitByBat)
                {
                    if (currentDist > distanceThreshold)
                    {
                        cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, 7f, ref dampFact, 0.7f);
                    }
                    else if (currentDist < 160f)
                    {
                        cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, 7f, ref dampFact, 0.2f);
                    }
                    else
                    {
                        cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, 6f, ref dampFact, 0.2f);
                    }
                    LookAt();
                }
            }
            else if (MainGame.instance != null && MainGame.instance.camIndex == 3)
            {
                transform.LookAt(ball.transform);
            }
            else
            {
                LookAt();
            }
        }
    }

    public void CamRunUpAnim()
    {
        transform.localRotation = Quaternion.Euler(Mathf.Lerp(transform.eulerAngles.x, runUpTargetRotation, Time.deltaTime * .61f), 0, 0);
        if (cam) cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, runUpTargetFov, ref dampFact, 3f);
    }

    public void CamZoomIn()
    {
        transform.rotation = Quaternion.Euler(Mathf.Lerp(transform.eulerAngles.x, deliverTargetRotaion, Time.deltaTime * 1.8f), 0, 0);
        if (cam) cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, deliverTargetFov, ref dampFact, .25f);
    }

    public void CamReset()
    {
        startingRunUp = false;
        readyToDeliver = false;
        ball = null;
        lastBallObj = null;
        cachedBallScript = null;
        transform.eulerAngles = defRotation;
        if (!cam) return;
        cam.fieldOfView = defFOV;
    }

    public void LookAt()
    {
        if (cam && ball)
            cam.transform.LookAt(ball.transform);
    }
}