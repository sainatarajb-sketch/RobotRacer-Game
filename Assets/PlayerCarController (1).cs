using UnityEngine;

/// <summary>
/// Manual driving for the car: keyboard on PC, touch buttons on phones.
///   PC:     W / Up arrow = accelerate, S / Down arrow = brake / reverse,
///           A D / Left Right arrows = steer, Space = handbrake, R = reset car onto the road.
///   T or the AUTO button = switch between autopilot (AIDriver) and manual driving.
///   Phone:  on-screen buttons (bottom-left: steer left / right, bottom-right: GO / BRAKE),
///           RESET button at the top-right.
/// Also shows speed and a run timer.
///
/// Wheel colliders and wheel models are found automatically by name
/// (WC-Front-Left ... and WT-Front-Left ...); you can also drag them in by hand.
/// </summary>
public class PlayerCarController : MonoBehaviour
{
    [Header("Wheel colliders (auto-found if left empty)")]
    public WheelCollider frontLeft;
    public WheelCollider frontRight;
    public WheelCollider backLeft;
    public WheelCollider backRight;

    [Header("Wheel models (auto-found if left empty)")]
    public Transform frontLeftModel;
    public Transform frontRightModel;
    public Transform backLeftModel;
    public Transform backRightModel;

    [Header("Driving feel")]
    public float motorTorque = 900f;       // per wheel
    public float brakeTorque = 3000f;      // per wheel
    public float maxSteerAngle = 30f;
    public float maxSpeed = 14f;           // m/s (about 50 km/h)
    public float steerSpeed = 3f;          // how quickly the wheels turn
    public float highSpeedSteerFactor = 0.45f; // less steering at top speed = more stable

    [Header("Autopilot")]
    public bool autoMode = true;           // true = AIDriver drives, false = you drive
    [HideInInspector] public float autoSteer;     // set by AIDriver (-1..1)
    [HideInInspector] public float autoThrottle;  // set by AIDriver (-1..1)

    private Rigidbody rb;
    private float steer;          // -1..1 (smoothed)
    private float throttle;       // -1..1
    private bool handbrake;
    private float timer;
    private bool timerRunning;
    private Vector3 startPos;
    private Quaternion startRot;

    // touch button areas (computed from screen size)
    private Rect leftBtn, rightBtn, goBtn, brakeBtn, resetBtn;
    private bool touchLeft, touchRight, touchGo, touchBrake;

    private void Start()
    {
        rb = GetComponent<Rigidbody>();
        startPos = transform.position;
        startRot = transform.rotation;

        if (frontLeft == null) frontLeft = FindChild<WheelCollider>("WC-Front-Left");
        if (frontRight == null) frontRight = FindChild<WheelCollider>("WC-Front-Right");
        if (backLeft == null) backLeft = FindChild<WheelCollider>("WC-Back-Left");
        if (backRight == null) backRight = FindChild<WheelCollider>("WC-Back-Right");
        if (frontLeftModel == null) frontLeftModel = FindChild<Transform>("WT-Front-Left");
        if (frontRightModel == null) frontRightModel = FindChild<Transform>("WT-Front-Right");
        if (backLeftModel == null) backLeftModel = FindChild<Transform>("WT-Back-Left");
        if (backRightModel == null) backRightModel = FindChild<Transform>("WT-Back-Right");

        if (frontLeft == null || frontRight == null || backLeft == null || backRight == null)
            Debug.LogError("PlayerCarController: could not find the 4 WheelColliders - drag them into the Inspector.");
    }

    private void Update()
    {
        ReadTouches();

        // ---- read input (keyboard OR touch) ----
        float steerInput = Input.GetAxisRaw("Horizontal");
        if (touchLeft) steerInput -= 1f;
        if (touchRight) steerInput += 1f;
        steerInput = Mathf.Clamp(steerInput, -1f, 1f);

        float throttleInput = Input.GetAxisRaw("Vertical");
        if (touchGo) throttleInput += 1f;
        if (touchBrake) throttleInput -= 1f;
        throttle = Mathf.Clamp(throttleInput, -1f, 1f);

        if (Input.GetKeyDown(KeyCode.T)) autoMode = !autoMode;
        if (autoMode)
        {
            steerInput = autoSteer;
            throttle = autoThrottle;
        }

        handbrake = !autoMode && Input.GetKey(KeyCode.Space);

        steer = Mathf.MoveTowards(steer, steerInput, steerSpeed * Time.deltaTime);

        if (Input.GetKeyDown(KeyCode.R)) ResetCar();

        // ---- timer: starts on first throttle ----
        if (!timerRunning && throttle > 0.1f) timerRunning = true;
        if (timerRunning) timer += Time.deltaTime;
    }

    private void FixedUpdate()
    {
        if (frontLeft == null) return;

        float speed = rb != null ? Vector3.Dot(rb.linearVelocity, transform.forward) : 0f;

        // steering gets gentler at high speed
        float speedFrac = Mathf.Clamp01(Mathf.Abs(speed) / maxSpeed);
        float steerAngle = steer * maxSteerAngle * Mathf.Lerp(1f, highSpeedSteerFactor, speedFrac);
        frontLeft.steerAngle = steerAngle;
        frontRight.steerAngle = steerAngle;

        float motor = 0f, brake = 0f;
        if (throttle > 0.05f)
        {
            if (speed < -0.5f) brake = brakeTorque * throttle;                 // moving backwards: brake first
            else if (speed < maxSpeed) motor = motorTorque * throttle;
        }
        else if (throttle < -0.05f)
        {
            if (speed > 0.5f) brake = brakeTorque * -throttle;                 // moving forwards: brake
            else if (speed > -maxSpeed * 0.4f) motor = motorTorque * throttle; // then reverse (slower)
        }
        else
        {
            brake = brakeTorque * 0.05f;                                       // gentle rolling resistance
        }
        if (handbrake) brake = brakeTorque;

        SetWheel(frontLeft, motor, brake);
        SetWheel(frontRight, motor, brake);
        SetWheel(backLeft, motor, handbrake ? brakeTorque * 1.5f : brake);
        SetWheel(backRight, motor, handbrake ? brakeTorque * 1.5f : brake);

        UpdateModel(frontLeft, frontLeftModel);
        UpdateModel(frontRight, frontRightModel);
        UpdateModel(backLeft, backLeftModel);
        UpdateModel(backRight, backRightModel);
    }

    public void ResetCar()
    {
        if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        transform.SetPositionAndRotation(startPos + Vector3.up * 0.5f, startRot);
        timer = 0f;
        timerRunning = false;
    }

    // ---------------- touch controls ----------------

    private void ReadTouches()
    {
        float w = Screen.width, h = Screen.height;
        float s = Mathf.Min(w, h) * 0.22f;     // button size
        float m = s * 0.15f;                   // margin
        leftBtn  = new Rect(m,             h - s - m, s, s);
        rightBtn = new Rect(m * 2 + s,     h - s - m, s, s);
        goBtn    = new Rect(w - s - m,     h - s - m, s, s);
        brakeBtn = new Rect(w - 2 * s - 2 * m, h - s - m, s, s);
        resetBtn = new Rect(w - s * 0.8f - m, m, s * 0.8f, s * 0.4f);

        touchLeft = touchRight = touchGo = touchBrake = false;
        for (int i = 0; i < Input.touchCount; i++)
        {
            Touch t = Input.GetTouch(i);
            Vector2 p = new Vector2(t.position.x, h - t.position.y);   // GUI coordinates (y down)
            if (leftBtn.Contains(p)) touchLeft = true;
            if (rightBtn.Contains(p)) touchRight = true;
            if (goBtn.Contains(p)) touchGo = true;
            if (brakeBtn.Contains(p)) touchBrake = true;
            if (resetBtn.Contains(p) && t.phase == TouchPhase.Began) ResetCar();
        }
    }

    private void OnGUI()
    {
        GUIStyle big = new GUIStyle(GUI.skin.box) { fontSize = Mathf.RoundToInt(Screen.height * 0.035f), alignment = TextAnchor.MiddleCenter };
        GUIStyle label = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(Screen.height * 0.035f) };
        label.normal.textColor = Color.white;

        float speedKmh = rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;
        GUI.Label(new Rect(20, 20, 600, 60), $"Speed: {speedKmh:0} km/h", label);
        GUI.Label(new Rect(20, 20 + Screen.height * 0.05f, 600, 60), $"Time: {timer:0.0} s", label);

        // AUTO / MANUAL switch (works with mouse and touch)
        GUIStyle toggle = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(Screen.height * 0.03f) };
        Rect autoBtn = new Rect(20, 20 + Screen.height * 0.11f, Screen.height * 0.28f, Screen.height * 0.07f);
        if (GUI.Button(autoBtn, autoMode ? "AUTO: ON  (T)" : "MANUAL  (T)", toggle)) autoMode = !autoMode;

        // on-screen driving buttons (phones, manual mode)
        if (autoMode) return;
        if (Application.isMobilePlatform || Input.touchSupported)
        {
            GUI.Box(leftBtn, "<", big);
            GUI.Box(rightBtn, ">", big);
            GUI.Box(brakeBtn, "BRAKE", big);
            GUI.Box(goBtn, "GO", big);
            GUI.Box(resetBtn, "RESET", big);
        }
    }

    // ---------------- helpers ----------------

    private static void SetWheel(WheelCollider w, float motor, float brake)
    {
        w.motorTorque = motor;
        w.brakeTorque = brake;
    }

    private static void UpdateModel(WheelCollider col, Transform model)
    {
        if (col == null || model == null) return;
        col.GetWorldPose(out Vector3 pos, out Quaternion rot);
        model.SetPositionAndRotation(pos, rot);
    }

    private T FindChild<T>(string childName) where T : Component
    {
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (t.name == childName) return t.GetComponent<T>();
        return null;
    }
}
