using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds a complete little racing game when you press Play - no imported assets needed:
///   - grass ground and a closed race track (road + red/white kerbs) generated from a spline
///   - a car made of simple shapes with a Rigidbody and 4 real WheelColliders
///   - PlayerCarController (keyboard + touch driving) and AIDriver (autopilot) added to the car
///   - a follow camera, lap counting, lap times, best lap and a finish screen with "Play again"
///
/// Use: create an empty GameObject in your scene (e.g. "Game"), add this component, press Play.
/// Needs PlayerCarController.cs and AIDriver.cs in the project as well.
/// </summary>
public class GameBuilder : MonoBehaviour
{
    [Header("Track")]
    public float roadWidth = 12f;
    public float kerbWidth = 1.2f;
    public float sampleSpacing = 2f;   // metres between generated track points
    public int totalLaps = 3;

    [Header("Driving")]
    public bool startInAutoMode = true;   // the car drives itself; press T / AUTO to take over

    [Header("Colours")]
    public Color grassColour = new Color(0.25f, 0.55f, 0.2f);
    public Color roadColour = new Color(0.18f, 0.18f, 0.2f);
    public Color carColour = new Color(1f, 0.45f, 0.1f);

    // Shape of the circuit (x, z in metres). Edit these points to design your own track!
    public Vector2[] trackPoints =
    {
        new Vector2(0, 0),     new Vector2(60, 0),   new Vector2(100, 10),  new Vector2(120, 45),
        new Vector2(105, 80),  new Vector2(70, 90),  new Vector2(50, 120),  new Vector2(10, 130),
        new Vector2(-30, 110), new Vector2(-45, 70), new Vector2(-35, 30)
    };

    private readonly List<Vector3> centre = new List<Vector3>();
    private Material baseMaterial;
    private Transform car;
    private Rigidbody carBody;
    private Camera cam;

    // lap state
    private int lapsDone;
    private int lastIndex;
    private bool passedHalfway;
    private float lapTimer, bestLap = -1f, totalTime;
    private bool racing, finished;

    private void Start()
    {
        // Grab the render pipeline's default material (works in Built-in, URP and HDRP)
        GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        baseMaterial = tmp.GetComponent<Renderer>().sharedMaterial;
        Destroy(tmp);

        BuildCentreLine();
        BuildGround();
        BuildRoadAndKerbs();
        BuildCar();
        SetupCamera();
    }

    // ---------------- Track ----------------

    private void BuildCentreLine()
    {
        int n = trackPoints.Length;
        for (int i = 0; i < n; i++)
        {
            Vector3 p0 = V(trackPoints[(i - 1 + n) % n]), p1 = V(trackPoints[i]);
            Vector3 p2 = V(trackPoints[(i + 1) % n]), p3 = V(trackPoints[(i + 2) % n]);
            int steps = Mathf.Max(2, Mathf.CeilToInt(Vector3.Distance(p1, p2) / sampleSpacing));
            for (int s = 0; s < steps; s++)
                centre.Add(CatmullRom(p0, p1, p2, p3, s / (float)steps));
        }
    }

    private void BuildGround()
    {
        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.name = "Ground";
        ground.transform.position = new Vector3(40f, -0.5f, 65f);
        ground.transform.localScale = new Vector3(400f, 1f, 400f);
        ground.GetComponent<Renderer>().material = Mat(grassColour);
    }

    private void BuildRoadAndKerbs()
    {
        float half = roadWidth * 0.5f;
        MakeStripMesh("Road", -half, half, 0.02f, roadColour, -1);
        MakeStripMesh("Kerb Red", -half - kerbWidth, -half, 0.04f, new Color(0.8f, 0.1f, 0.1f), 0);
        MakeStripMesh("Kerb White", -half - kerbWidth, -half, 0.04f, Color.white, 1);
        MakeStripMesh("Kerb Red R", half, half + kerbWidth, 0.04f, new Color(0.8f, 0.1f, 0.1f), 0);
        MakeStripMesh("Kerb White R", half, half + kerbWidth, 0.04f, Color.white, 1);

        // start / finish line
        Vector3 t = Tangent(0);
        GameObject line = GameObject.CreatePrimitive(PrimitiveType.Cube);
        line.name = "Start Line";
        Destroy(line.GetComponent<Collider>());
        line.transform.position = centre[0] + Vector3.up * 0.03f;
        line.transform.rotation = Quaternion.LookRotation(t);
        line.transform.localScale = new Vector3(roadWidth, 0.02f, 1f);
        line.GetComponent<Renderer>().material = Mat(Color.white);
    }

    /// Builds a strip along the track between two sideways offsets.
    /// colourPhase -1 = every segment, 0/1 = alternate segments (for striped kerbs).
    private void MakeStripMesh(string name, float leftOffset, float rightOffset, float height, Color colour, int colourPhase)
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        int n = centre.Count;
        for (int i = 0; i < n; i++)
        {
            if (colourPhase >= 0 && (i / 2) % 2 != colourPhase) continue;
            int j = (i + 1) % n;
            Vector3 ri = Right(i), rj = Right(j);
            Vector3 up = Vector3.up * height;
            int b = verts.Count;
            verts.Add(centre[i] + ri * leftOffset + up);   // a: left, this point
            verts.Add(centre[i] + ri * rightOffset + up);  // b: right, this point
            verts.Add(centre[j] + rj * leftOffset + up);   // c: left, next point
            verts.Add(centre[j] + rj * rightOffset + up);  // d: right, next point
            tris.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
        }

        Mesh mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        GameObject go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().material = Mat(colour);
        go.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    // ---------------- Car ----------------

    private void BuildCar()
    {
        Vector3 start = centre[0] - Tangent(0) * 6f + Vector3.up * 1.2f;
        GameObject carGo = new GameObject("Car");
        carGo.transform.SetPositionAndRotation(start, Quaternion.LookRotation(Tangent(0)));
        car = carGo.transform;

        carBody = carGo.AddComponent<Rigidbody>();
        carBody.mass = 1200f;
        carBody.linearDamping = 0.05f;
        carBody.angularDamping = 0.5f;
        carBody.interpolation = RigidbodyInterpolation.Interpolate;
        carBody.collisionDetectionMode = CollisionDetectionMode.Continuous;

        // body + cabin
        AddBox(car, "Body", new Vector3(0, 0.55f, 0), new Vector3(1.9f, 0.5f, 4f), carColour, true);
        AddBox(car, "Cabin", new Vector3(0, 1.05f, -0.3f), new Vector3(1.5f, 0.5f, 2f), new Color(0.15f, 0.15f, 0.2f), false);
        carBody.centerOfMass = new Vector3(0, 0.2f, 0);   // low = stable

        // wheels: names match PlayerCarController's auto-find
        AddWheel("Front-Left", new Vector3(-0.95f, 0.45f, 1.35f));
        AddWheel("Front-Right", new Vector3(0.95f, 0.45f, 1.35f));
        AddWheel("Back-Left", new Vector3(-0.95f, 0.45f, -1.35f));
        AddWheel("Back-Right", new Vector3(0.95f, 0.45f, -1.35f));

        PlayerCarController pc = carGo.AddComponent<PlayerCarController>();
        pc.autoMode = startInAutoMode;
        AIDriver ai = carGo.AddComponent<AIDriver>();
        ai.path = centre;
    }

    private void AddWheel(string side, Vector3 localPos)
    {
        GameObject wcGo = new GameObject("WC-" + side);
        wcGo.transform.SetParent(car, false);
        wcGo.transform.localPosition = localPos;
        WheelCollider wc = wcGo.AddComponent<WheelCollider>();
        wc.mass = 20f;
        wc.radius = 0.42f;
        wc.suspensionDistance = 0.25f;
        wc.forceAppPointDistance = 0.1f;
        wc.suspensionSpring = new JointSpring { spring = 35000f, damper = 4500f, targetPosition = 0.5f };

        WheelFrictionCurve side_f = wc.sidewaysFriction; side_f.stiffness = 1.5f; wc.sidewaysFriction = side_f;
        WheelFrictionCurve fwd_f = wc.forwardFriction; fwd_f.stiffness = 1.5f; wc.forwardFriction = fwd_f;

        // visual wheel: empty pivot (moved by the controller) with a rotated cylinder inside
        GameObject pivot = new GameObject("WT-" + side);
        pivot.transform.SetParent(car, false);
        pivot.transform.localPosition = localPos;
        GameObject tyre = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(tyre.GetComponent<Collider>());
        tyre.transform.SetParent(pivot.transform, false);
        tyre.transform.localRotation = Quaternion.Euler(0, 0, 90);
        tyre.transform.localScale = new Vector3(0.84f, 0.15f, 0.84f);
        tyre.GetComponent<Renderer>().material = Mat(new Color(0.08f, 0.08f, 0.08f));
    }

    private void AddBox(Transform parent, string name, Vector3 pos, Vector3 size, Color colour, bool keepCollider)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        if (!keepCollider) Destroy(box.GetComponent<Collider>());
        box.transform.SetParent(parent, false);
        box.transform.localPosition = pos;
        box.transform.localScale = size;
        box.GetComponent<Renderer>().material = Mat(colour);
    }

    // ---------------- Camera ----------------

    private void SetupCamera()
    {
        cam = Camera.main;
        if (cam == null) cam = new GameObject("Main Camera").AddComponent<Camera>();
        cam.transform.position = car.position - car.forward * 9f + Vector3.up * 4f;
        cam.farClipPlane = 1000f;
    }

    private void LateUpdate()
    {
        if (car == null || cam == null) return;
        Vector3 flatForward = Vector3.ProjectOnPlane(car.forward, Vector3.up).normalized;
        Vector3 wanted = car.position - flatForward * 9f + Vector3.up * 4f;
        cam.transform.position = Vector3.Lerp(cam.transform.position, wanted, 1f - Mathf.Exp(-5f * Time.deltaTime));
        cam.transform.LookAt(car.position + Vector3.up * 1f);
    }

    // ---------------- Laps ----------------

    private void FixedUpdate()
    {
        if (car == null || finished) return;

        int idx = NearestIndex(car.position);
        int n = centre.Count;

        if (!racing && carBody.linearVelocity.magnitude > 0.5f) racing = true;
        if (racing) { lapTimer += Time.fixedDeltaTime; totalTime += Time.fixedDeltaTime; }

        if (idx > n * 0.4f && idx < n * 0.6f) passedHalfway = true;

        // crossed the start line going forwards (end of the loop -> start of the loop)
        if (passedHalfway && lastIndex > n * 0.85f && idx < n * 0.15f)
        {
            lapsDone++;
            if (bestLap < 0f || lapTimer < bestLap) bestLap = lapTimer;
            lapTimer = 0f;
            passedHalfway = false;
            if (lapsDone >= totalLaps) Finish();
        }
        lastIndex = idx;
    }

    private void Finish()
    {
        finished = true;
        PlayerCarController pc = car.GetComponent<PlayerCarController>();
        if (pc != null) pc.enabled = false;
        foreach (WheelCollider w in car.GetComponentsInChildren<WheelCollider>())
        {
            w.motorTorque = 0f;
            w.brakeTorque = 5000f;
        }
    }

    private void OnGUI()
    {
        GUIStyle style = new GUIStyle(GUI.skin.label)
        {
            fontSize = Mathf.RoundToInt(Screen.height * 0.035f),
            alignment = TextAnchor.UpperCenter
        };
        style.normal.textColor = Color.white;

        string best = bestLap < 0f ? "--" : bestLap.ToString("0.00") + " s";
        string text = finished
            ? $"FINISHED!  Total {totalTime:0.00} s   Best lap {best}"
            : $"Lap {Mathf.Min(lapsDone + 1, totalLaps)}/{totalLaps}   Lap time {lapTimer:0.0} s   Best {best}";
        GUI.Label(new Rect(0, 15, Screen.width, Screen.height * 0.08f), text, style);

        if (finished)
        {
            float w = Screen.width * 0.3f, h = Screen.height * 0.12f;
            GUIStyle btn = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(Screen.height * 0.04f) };
            if (GUI.Button(new Rect((Screen.width - w) / 2, Screen.height * 0.4f, w, h), "PLAY AGAIN", btn))
                SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

    // ---------------- Helpers ----------------

    private Material Mat(Color c) => new Material(baseMaterial) { color = c };

    private static Vector3 V(Vector2 p) => new Vector3(p.x, 0f, p.y);

    private Vector3 Tangent(int i)
    {
        int n = centre.Count;
        return (centre[(i + 1) % n] - centre[(i - 1 + n) % n]).normalized;
    }

    private Vector3 Right(int i) => Vector3.Cross(Vector3.up, Tangent(i)).normalized;

    private int NearestIndex(Vector3 pos)
    {
        int best = 0; float bestD = float.MaxValue;
        for (int i = 0; i < centre.Count; i++)
        {
            float d = (centre[i] - pos).sqrMagnitude;
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }
}
