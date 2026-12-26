using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Autopilot for the RobotRacer car.
/// Follows the track's centre line with "pure pursuit" steering (aims at a point a little way
/// ahead on the line) and plans its speed from the sharpest bend coming up, braking early enough
/// to take it safely. Works through PlayerCarController, so the same wheels/physics are used.
/// Switch between AUTO and MANUAL with the AUTO button or the T key.
/// </summary>
public class AIDriver : MonoBehaviour
{
    [Tooltip("Centre line of the track (filled in by GameBuilder).")]
    public List<Vector3> path;

    [Header("Driving style")]
    public float cruiseSpeed = 13f;       // m/s on straights
    public float minSpeed = 5f;           // m/s in the tightest bends
    public float lateralAccel = 5f;       // m/s^2 allowed sideways in bends (higher = braver)
    public float brakeDecel = 6f;         // m/s^2 assumed when planning braking
    public float planningDistance = 45f;  // metres of track looked at for speed planning

    private PlayerCarController car;
    private Rigidbody rb;
    private float wheelBase = 2.7f;
    private int lastIndex;

    private void Start()
    {
        car = GetComponent<PlayerCarController>();
        rb = GetComponent<Rigidbody>();

        // wheelbase from the wheel colliders (front-left to back-left)
        Transform fl = null, bl = null;
        foreach (Transform t in GetComponentsInChildren<Transform>())
        {
            if (t.name == "WC-Front-Left") fl = t;
            if (t.name == "WC-Back-Left") bl = t;
        }
        if (fl != null && bl != null) wheelBase = Vector3.Distance(fl.position, bl.position);
    }

    private void FixedUpdate()
    {
        if (car == null || rb == null || path == null || path.Count < 3 || !car.autoMode) return;

        int n = path.Count;
        float speed = Vector3.Dot(rb.linearVelocity, transform.forward);
        int idx = NearestIndex();

        // ---------- steering: pure pursuit ----------
        float lookAhead = Mathf.Clamp(5f + 0.5f * Mathf.Abs(speed), 5f, 14f);
        Vector3 target = PointAhead(idx, lookAhead);
        Vector3 local = transform.InverseTransformPoint(target);
        float dist2 = local.x * local.x + local.z * local.z;
        float curvature = 2f * local.x / Mathf.Max(dist2, 0.01f);
        float steerDeg = Mathf.Atan(wheelBase * curvature) * Mathf.Rad2Deg;

        // PlayerCarController scales steering down at speed; undo that so we get the angle we want
        float factor = Mathf.Lerp(1f, car.highSpeedSteerFactor, Mathf.Clamp01(Mathf.Abs(speed) / car.maxSpeed));
        car.autoSteer = Mathf.Clamp(steerDeg / (car.maxSteerAngle * factor), -1f, 1f);

        // ---------- speed: brake in time for the sharpest bend ahead ----------
        float vTarget = cruiseSpeed;
        float travelled = 0f;
        int i = idx;
        while (travelled < planningDistance)
        {
            int a = i, b = (i + 1) % n, c = (i + 2) % n;
            Vector3 d1 = path[b] - path[a], d2 = path[c] - path[b];
            float seg = Mathf.Max(d1.magnitude, 0.1f);
            float bendCurvature = Vector3.Angle(d1, d2) * Mathf.Deg2Rad / seg;        // 1 / radius
            float vBend = Mathf.Sqrt(lateralAccel / Mathf.Max(bendCurvature, 0.0005f));
            // fastest speed now that still lets us slow to vBend by the time we get there
            float vNow = Mathf.Sqrt(vBend * vBend + 2f * brakeDecel * travelled);
            vTarget = Mathf.Min(vTarget, vNow);
            travelled += seg;
            i = b;
        }
        vTarget = Mathf.Max(vTarget, minSpeed);

        car.autoThrottle = Mathf.Clamp((vTarget - speed) * 0.4f, -1f, 1f);
    }

    private int NearestIndex()
    {
        // search near the last known position first (fast), fall back to the whole track
        int n = path.Count, best = lastIndex;
        float bestD = float.MaxValue;
        for (int k = -15; k <= 40; k++)
        {
            int j = ((lastIndex + k) % n + n) % n;
            float d = (path[j] - transform.position).sqrMagnitude;
            if (d < bestD) { bestD = d; best = j; }
        }
        if (bestD > 400f)   // more than 20 m away (e.g. after a reset) - full search
        {
            for (int j = 0; j < n; j++)
            {
                float d = (path[j] - transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = j; }
            }
        }
        lastIndex = best;
        return best;
    }

    private Vector3 PointAhead(int idx, float distance)
    {
        int n = path.Count;
        float travelled = 0f;
        int i = idx;
        while (travelled < distance)
        {
            int j = (i + 1) % n;
            travelled += Vector3.Distance(path[i], path[j]);
            i = j;
            if (i == idx) break;
        }
        return path[i];
    }
}
