using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.SceneManagement;

public class Gameplay : MonoBehaviour
{
    public static Gameplay instance;

    [SerializeField] GameObject lostPanel, pauseBtn, mark, bails, ball, groundBounds, bat, bowler, overPanel, nonStrike;
    [SerializeField] RectTransform dragRect;
    [SerializeField] int balls, overs, wickets;
    [SerializeField] Vector3 ballLaunchPos, bound1, bound2, bound3, bound4, ballOriginPoint, ballScale, ballerTrueScale;
    [SerializeField] float speedMult, pitchXOffset, ballStopPoint;
    [SerializeField] public Transform batCenter, currentBall, bb, bowlerPalm, center;
    [SerializeField] Animator machineAnim;
    [SerializeField] List<float> launchSpeeds;
    [SerializeField] List<PitchPoints> pitchPoints;
    [SerializeField] Bat batter;
    public CameraLookAt broadcastCamComp, drawCam;

    [SerializeField] Vector3[] ballDeliverPoint;
    [SerializeField] int ballDeliverType;

    public float miRand, maRand, randomAngle;

    public CameraLookAt[] activeCams;
    public Bounds stadiumBounds;

    private int ballsLaunched = 0, run;

    private Rigidbody rb;
    private CricketBall cricketBall;
    public Camera sideCam;

    public bool isGameOver = false;
    public bool deliveryDead, opp, legalDelivery, readyToBowl;

    public List<Vector3> deliveryPoints;
    public float scc;
    public Vector3 pitchPoint;
    [SerializeField] bool randomBound;
    public MeshRenderer pMap;

    private void Awake()
    {
        instance = this;
        cricketBall = ball.GetComponent<CricketBall>();
        rb = ball.GetComponent<Rigidbody>();
    }

    void Start()
    {
        ballerTrueScale = bowler.transform.localScale;
        stadiumBounds = groundBounds.GetComponent<Renderer>().bounds;
        bowlerPalm = ball.transform.parent;
        ballOriginPoint = ball.transform.localPosition;
        ballScale = ball.transform.localScale;

        if (FieldingCoordinator.Instance != null && cricketBall != null)
        {
            FieldingCoordinator.Instance.BindBall(cricketBall);
        }

        StartCoroutine(LaunchBallsWithDelay());
    }

    IEnumerator LaunchBallsWithDelay()
    {
        while (overs < 5 && !isGameOver)
        {
            yield return new WaitForSeconds(0.2f);

            deliveryDead = false;
            legalDelivery = true; // Default legal unless camTrigger marks it wide

            cricketBall.ResetBall();

            ball.transform.SetParent(bowlerPalm);
            ball.transform.localScale = ballScale;
            ball.transform.localPosition = ballOriginPoint;
            ball.transform.rotation = Quaternion.Euler(-90, 0, 0);

            pitchPoint = BowlingEngine.instance.DecidePoint(false);
            mark.transform.position = pitchPoint;

            batter.batterAnim.SetTrigger("ToStance");

            yield return new WaitForSeconds(7f);

            bowler.GetComponent<Animator>().enabled = true;
            bowler.GetComponent<Animator>().SetBool("DeliveryComplete", false);

            if (ballDeliverType == 0 || ballDeliverType == 2)
            {
                bowler.GetComponent<Animator>().Play("bowl");
            }
            else
            {
                bowler.GetComponent<Animator>().Play("bowlAround");
            }

            yield return new WaitForSeconds(1f);
            broadcastCamComp.startingRunUp = true;

            yield return new WaitForSeconds(.9f);
            yield return new WaitUntil(() => readyToBowl);

            broadcastCamComp.startingRunUp = false;
            broadcastCamComp.readyToDeliver = true;

            currentBall = ball.transform;
            ball.SetActive(true);
            readyToBowl = false;

            // Unparents ball, enables non-kinematic physics, and sets state to Bowled
            cricketBall.OnBowledRelease();

            // Apply bowling velocity/impulse
            BowlingEngine.instance.Release();

            broadcastCamComp.ball = ball;

            foreach (CameraLookAt cam in activeCams)
            {
                if (!cam.enabled)
                    cam.enabled = true;
                cam.ball = ball;
            }

            yield return new WaitForSeconds(.7f);
            yield return new WaitUntil(() => deliveryDead);

            cricketBall.cover = false;
            broadcastCamComp.readyToDeliver = false;
            bowler.GetComponent<Animator>().SetBool("DeliveryComplete", true);

            yield return new WaitForSeconds(4f);

            if (!legalDelivery && cricketBall.WasHitByBat)
            {
                legalDelivery = true;
            }

            if (legalDelivery)
            {
                ballsLaunched++;
            }

            if (ballsLaunched > 0 && ballsLaunched % 6 == 0)
            {
                overs++;
                ballsLaunched = 0;
                //ShiftEnd();
            }

            UpdateScoreBoard(cricketBall);

            sideCam.depth = -2;
            sideCam.enabled = false;

            if (FieldingCoordinator.Instance != null)
            {
                FieldingCoordinator.Instance.ResetAllFielders();
            }

            foreach (CameraLookAt cam in activeCams)
            {
                cam.ball = null;
                cam.CamReset();
            }

            yield return new WaitForSeconds(.5f);
        }
    }

    public void SetBatter()
    {
        batter.batterAnim.Play("trigger");
    }

    void ShiftEnd()
    {
        bowler.GetComponent<Animator>().enabled = false;
        ballLaunchPos = ballDeliverPoint[ballDeliverType];
        Vector3 nonStrikerPos = nonStrike.transform.position;

        switch (ballDeliverType)
        {
            case 0:
                nonStrike.transform.position = new Vector3(nonStrikerPos.x, nonStrikerPos.y, 4.26f);
                bowler.transform.localScale = ballerTrueScale;
                bowler.transform.position = new Vector3(bowler.transform.position.x, bowler.transform.position.y, -4f);
                break;

            case 1:
                nonStrike.transform.position = new Vector3(nonStrikerPos.x, nonStrikerPos.y, -3.7f);
                bowler.transform.localScale = ballerTrueScale;
                bowler.transform.position = new Vector3(bowler.transform.position.x, bowler.transform.position.y, 4.48f);
                break;

            case 2:
                nonStrike.transform.position = new Vector3(nonStrikerPos.x, nonStrikerPos.y, 4.26f);
                bowler.transform.localScale = new Vector3(ballerTrueScale.x * -1, ballerTrueScale.y, ballerTrueScale.z);
                bowler.transform.position = new Vector3(bowler.transform.position.x, bowler.transform.position.y, -4f);
                break;

            case 3:
                nonStrike.transform.position = new Vector3(nonStrikerPos.x, nonStrikerPos.y, -3.7f);
                bowler.transform.localScale = new Vector3(ballerTrueScale.x * -1, ballerTrueScale.y, ballerTrueScale.z);
                bowler.transform.position = new Vector3(bowler.transform.position.x, bowler.transform.position.y, 4.48f);
                break;
        }
    }

    Vector3 shareRand()
    {
        int kd = Random.Range(0, deliveryPoints.Count);
        Debug.Log("index " + kd);
        return deliveryPoints[kd];
    }

    Vector3 GetRandomPointWithinBounds()
    {
        Vector3 max = pMap.bounds.max;
        Vector3 min = pMap.bounds.min;

        float x = Random.Range(min.x, max.x);
        float z = Random.Range(min.z, max.z);

        return new Vector3(x, 0.01f, z);
    }

    void UpdateScoreBoard(CricketBall ballScript)
    {
        run = 0; // Reset run every ball so previous boundaries never carry over!
        Vector3 ballFinal = ballScript.transform.position;

        if (ballScript.WasHitByBat)
        {
            if (ballScript.IsBoundary)
            {
                run = ballScript.IsSix ? 6 : 4;
            }
            else if (!stadiumBounds.Contains(ballFinal))
            {
                run = ballScript.HasBouncedAfterHit ? 4 : 6;
            }
            else
            {
                run = 0; // Fielded inside the ground
            }
        }
        else
        {
            run = legalDelivery ? 0 : 1;
        }

        string detail = legalDelivery ? run.ToString() : "wd";
        Scorer.instance.UpdateScore(run, wickets, overs, ballsLaunched, detail);
        StartCoroutine(ResetBallRoutine(ballScript));
    }

    IEnumerator ResetBallRoutine(CricketBall ballScript)
    {
        ballScript.ResetBall();
        yield return new WaitForSeconds(1f);
    }

    public void Out()
    {
        isGameOver = true;
        lostPanel.SetActive(true);
        pauseBtn.SetActive(false);
    }

    IEnumerator SetOFf(GameObject gg)
    {
        yield return new WaitForSeconds(2f);
        gg.GetComponent<Rigidbody>().isKinematic = true;
        gg.SetActive(false);
    }

    public void PauseFn()
    {
        Time.timeScale = 0;
        gameObject.GetComponent<AudioSource>().Pause();
    }

    public bool loftOn;
    public UnityEngine.UI.Image loftBtn;

    public void Loft()
    {
        loftOn = !loftOn;
        loftBtn.color = loftOn ? Color.blue : Color.white;
    }

    public void ResumeFn()
    {
        Time.timeScale = 1;
        gameObject.GetComponent<AudioSource>().Play();
    }

    public void Restart()
    {
        Time.timeScale = 1;
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }
}

[System.Serializable]
public class PitchPoints
{
    public Vector3[] points;
}