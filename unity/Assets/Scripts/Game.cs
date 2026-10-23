using System;
using Autoball.Sim;
using UnityEngine;
using N = System.Numerics;

namespace Autoball.Client
{
    // Todo el cliente del prototipo: arma el mundo voxel, lee el mando, habla con el servidor y
    // pinta la predicción. La escena está vacía: esto se crea solo al arrancar.
    public sealed class Game : MonoBehaviour
    {
        static readonly Color32 Blue = new Color32(40, 110, 230, 255);
        static readonly Color32 Orange = new Color32(240, 120, 30, 255);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<Game>() == null) new GameObject("Autoball").AddComponent<Game>();
        }

        NetClient _net;
        string _address = "127.0.0.1:7777";
        string _connectError;
        Material _mat;
        Camera _cam;
        readonly Transform[] _cars = new Transform[GameState.CarCount];
        Transform _ball;
        Quaternion _ballSpin = Quaternion.identity;
        bool _ballCam = true;

        void Start()
        {
            Application.targetFrameRate = 144;
            QualitySettings.vSyncCount = 0;
            _mat = new Material(Shader.Find("Autoball/VoxelLit"));
            BuildWorld();

            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "--server") { _address = args[i + 1]; Connect(); }
        }

        void Connect()
        {
            _net?.Dispose();
            _net = null;
            _connectError = null;
            string[] parts = _address.Split(':');
            try
            {
                int port = parts.Length > 1 ? int.Parse(parts[1]) : 7777;
                _net = new NetClient(parts[0], port);
            }
            catch (Exception e) { _connectError = e.Message; }
        }

        void OnDestroy() => _net?.Dispose();

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.C) || Input.GetKeyDown(KeyCode.JoystickButton3)) _ballCam = !_ballCam;
            if (_net == null) return;
            _net.Update(Time.unscaledDeltaTime, ReadInput());
        }

        static PlayerInput ReadInput()
        {
            float throttle = Input.GetAxisRaw("Vertical");
            float steer = Input.GetAxisRaw("Horizontal");
            bool jump = Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.JoystickButton0);
            bool boost = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.Mouse0) || Input.GetKey(KeyCode.JoystickButton1);
            return PlayerInput.From(throttle, steer, jump, boost);
        }

        void LateUpdate()
        {
            if (_net == null || !_net.Predictor.HasState) return;
            Predictor p = _net.Predictor;
            float a = Mathf.Clamp01((float)_net.Alpha);
            GameState prev = p.Previous, cur = p.Current;

            for (int i = 0; i < GameState.CarCount; i++)
            {
                _cars[i].position = Vector3.Lerp(V(prev.Cars[i].Pos), V(cur.Cars[i].Pos), a);
                float yaw = Mathf.LerpAngle(prev.Cars[i].Yaw * Mathf.Rad2Deg, cur.Cars[i].Yaw * Mathf.Rad2Deg, a);
                _cars[i].rotation = Quaternion.Euler(0f, yaw, 0f);
            }

            Vector3 ballPos = Vector3.Lerp(V(prev.Ball.Pos), V(cur.Ball.Pos), a);
            Vector3 vel = V(cur.Ball.Vel);
            Vector3 axis = Vector3.Cross(Vector3.up, vel);
            if (axis.sqrMagnitude > 1e-4f)
                _ballSpin = Quaternion.AngleAxis(vel.magnitude / Tuning.BallRadius * Mathf.Rad2Deg * Time.deltaTime, axis.normalized) * _ballSpin;
            _ball.SetPositionAndRotation(ballPos, _ballSpin);

            UpdateCamera(_cars[p.Slot], ballPos);
        }

        void UpdateCamera(Transform car, Vector3 ball)
        {
            Vector3 dir;
            if (_ballCam)
            {
                dir = ball - car.position;
                dir.y = 0f;
                if (dir.sqrMagnitude < 0.01f) dir = car.forward;
                dir.Normalize();
            }
            else dir = car.forward;
            Vector3 want = car.position - dir * 7f + Vector3.up * 2.8f;
            // Que la cámara no atraviese los muros ni la red de la portería.
            want.x = Mathf.Clamp(want.x, -Tuning.HalfWidth + 0.5f, Tuning.HalfWidth - 0.5f);
            want.z = Mathf.Clamp(want.z, -Tuning.HalfLength + 0.5f, Tuning.HalfLength - 0.5f);
            want.y = Mathf.Clamp(want.y, 0.5f, Tuning.Height - 0.5f);
            float k = 1f - Mathf.Exp(-12f * Time.deltaTime);
            _cam.transform.position = Vector3.Lerp(_cam.transform.position, want, k);
            Vector3 look = _ballCam ? Vector3.Lerp(car.position, ball, 0.5f) : car.position + car.forward * 4f;
            _cam.transform.rotation = Quaternion.Slerp(_cam.transform.rotation, Quaternion.LookRotation(look - _cam.transform.position), k);
        }

        static Vector3 V(N.Vector3 v) => new Vector3(v.X, v.Y, v.Z);

        void OnGUI()
        {
            var big = new GUIStyle(GUI.skin.label) { fontSize = 28, alignment = TextAnchor.UpperCenter, fontStyle = FontStyle.Bold };
            var small = new GUIStyle(GUI.skin.label) { fontSize = 14 };

            if (_net == null || _net.Status == NetStatus.Rejected || _net.Status == NetStatus.Unreachable)
            {
                GUILayout.BeginArea(new Rect(20, 20, 360, 200), GUI.skin.box);
                GUILayout.Label("Servidor / Server");
                _address = GUILayout.TextField(_address);
                if (GUILayout.Button("Conectar / Connect")) Connect();
                string err = _connectError ?? _net?.LastError;
                if (_net != null && _net.Status == NetStatus.Unreachable) err = $"No responde / Not answering ({err})";
                if (err != null) GUILayout.Label(err);
                GUILayout.EndArea();
                if (_net == null || _net.Status == NetStatus.Rejected) return;
            }
            if (_net.Status == NetStatus.Connecting) { GUI.Label(new Rect(0, 40, Screen.width, 40), "Conectando… / Connecting…", big); return; }
            if (!_net.Predictor.HasState) return;

            GameState s = _net.Predictor.Current;
            GUI.Label(new Rect(0, 10, Screen.width, 40), $"<color=#4f8cff>{s.ScoreBlue}</color>  -  <color=#ff9a3c>{s.ScoreOrange}</color>", new GUIStyle(big) { richText = true });
            if (s.FreezeTicks > 0)
                GUI.Label(new Rect(0, Screen.height / 2 - 60, Screen.width, 40), Mathf.CeilToInt(s.FreezeTicks * Tuning.Dt).ToString(), big);

            Predictor p = _net.Predictor;
            GUI.Label(new Rect(10, Screen.height - 70, 600, 60),
                $"RTT {_net.RttMs:F0} ms · lead {_net.InputLead} · error coche {p.LastCarError:F2} m · pelota {p.LastBallError:F2} m\n" +
                "W/S acelerar · A/D girar · Espacio saltar · Shift turbo · C cámara", small);

            float boost = s.Cars[p.Slot].Boost;
            GUI.Box(new Rect(Screen.width - 140, Screen.height - 50, 120, 30), $"Turbo {boost:F0}");
        }

        // ---------- mundo voxel ----------

        void BuildWorld()
        {
            _cam = Camera.main;
            if (_cam == null) _cam = new GameObject("Camera").AddComponent<Camera>();
            _cam.fieldOfView = 75f;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.55f, 0.75f, 0.95f);
            _cam.transform.position = new Vector3(0, 20, -50);

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
            RenderSettings.ambientLight = new Color(0.55f, 0.58f, 0.65f);

            Spawn("Arena", BuildArena(), 1f, Vector3.zero);
            _cars[0] = Spawn("Car Blue", BuildCar(Blue), 0.2f, new Vector3(3f, 2f, 5f)).transform;
            _cars[1] = Spawn("Car Orange", BuildCar(Orange), 0.2f, new Vector3(3f, 2f, 5f)).transform;
            _ball = Spawn("Ball", BuildBall(), 0.2f, Vector3.zero).transform;
        }

        GameObject Spawn(string name, VoxelMesh voxels, float size, Vector3 origin)
        {
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = voxels.Build(size, origin);
            go.AddComponent<MeshRenderer>().sharedMaterial = _mat;
            return go;
        }

        static VoxelMesh BuildArena()
        {
            var m = new VoxelMesh();
            int hw = (int)Tuning.HalfWidth, hl = (int)Tuning.HalfLength;
            int gw = (int)Tuning.GoalHalfWidth, gh = (int)Tuning.GoalHeight, gd = (int)Tuning.GoalDepth;
            var grassA = new Color32(70, 160, 70, 255);
            var grassB = new Color32(60, 145, 62, 255);
            var line = new Color32(235, 240, 235, 255);
            var wall = new Color32(120, 130, 150, 255);

            for (int x = -hw; x < hw; x++)
                for (int z = -hl; z < hl; z++)
                {
                    bool stripe = ((z + hl) / 5) % 2 == 0;
                    bool white = z == 0 || z == -1 || Mathf.Abs(Mathf.Sqrt((x + 0.5f) * (x + 0.5f) + (z + 0.5f) * (z + 0.5f)) - 7f) < 0.5f;
                    m.Set(x, -1, z, white ? line : stripe ? grassA : grassB);
                }

            // Muros bajos (los de verdad son invisibles y llegan al techo) y pilares en las esquinas.
            for (int z = -hl - 1; z <= hl; z++) { m.Box(new Vector3Int(hw, -1, z), new Vector3Int(hw, 1, z), wall); m.Box(new Vector3Int(-hw - 1, -1, z), new Vector3Int(-hw - 1, 1, z), wall); }
            for (int x = -hw - 1; x <= hw; x++)
            {
                if (x >= -gw && x < gw) continue;
                m.Box(new Vector3Int(x, -1, hl), new Vector3Int(x, 1, hl), wall);
                m.Box(new Vector3Int(x, -1, -hl - 1), new Vector3Int(x, 1, -hl - 1), wall);
            }
            int top = (int)Tuning.Height;
            foreach (int x in new[] { hw, -hw - 1 })
                foreach (int z in new[] { hl, -hl - 1 })
                    m.Box(new Vector3Int(x, 2, z), new Vector3Int(x, top, z), wall);

            Goal(m, hl, 1, gw, gh, gd, Orange);
            Goal(m, -hl - 1, -1, gw, gh, gd, Blue);
            return m;
        }

        static void Goal(VoxelMesh m, int lineZ, int dir, int gw, int gh, int gd, Color32 c)
        {
            var net = new Color32((byte)(c.r / 2 + 60), (byte)(c.g / 2 + 60), (byte)(c.b / 2 + 60), 255);
            // Postes y travesaño en la línea; red en los lados, el techo y el fondo.
            m.Box(new Vector3Int(-gw - 1, 0, lineZ), new Vector3Int(-gw - 1, gh, lineZ), c);
            m.Box(new Vector3Int(gw, 0, lineZ), new Vector3Int(gw, gh, lineZ), c);
            m.Box(new Vector3Int(-gw - 1, gh, lineZ), new Vector3Int(gw, gh, lineZ), c);
            int back = lineZ + dir * gd;
            int z0 = Mathf.Min(lineZ + dir, back), z1 = Mathf.Max(lineZ + dir, back);
            for (int z = z0; z <= z1; z++)
            {
                m.Box(new Vector3Int(-gw - 1, -1, z), new Vector3Int(-gw - 1, gh, z), net);
                m.Box(new Vector3Int(gw, -1, z), new Vector3Int(gw, gh, z), net);
                m.Box(new Vector3Int(-gw - 1, gh, z), new Vector3Int(gw, gh, z), net);
                for (int x = -gw; x < gw; x++) m.Set(x, -1, z, new Color32(200, 200, 200, 255));
            }
            m.Box(new Vector3Int(-gw - 1, -1, back + dir), new Vector3Int(gw, gh, back + dir), net);
        }

        static VoxelMesh BuildCar(Color32 team)
        {
            var m = new VoxelMesh();
            var dark = new Color32((byte)(team.r * 0.55f), (byte)(team.g * 0.55f), (byte)(team.b * 0.55f), 255);
            var tire = new Color32(30, 30, 35, 255);
            var glass = new Color32(150, 200, 230, 255);
            var light = new Color32(255, 230, 120, 255);
            m.Box(new Vector3Int(0, 1, 0), new Vector3Int(5, 2, 9), team);
            m.Box(new Vector3Int(1, 3, 2), new Vector3Int(4, 3, 6), dark);
            m.Box(new Vector3Int(1, 3, 6), new Vector3Int(4, 3, 6), glass);
            m.Box(new Vector3Int(0, 3, 0), new Vector3Int(5, 3, 0), dark);   // alerón
            foreach (int z in new[] { 1, 7 })
            {
                m.Box(new Vector3Int(-1, 0, z), new Vector3Int(0, 1, z + 1), tire);
                m.Box(new Vector3Int(5, 0, z), new Vector3Int(6, 1, z + 1), tire);
            }
            m.Set(1, 2, 9, light);
            m.Set(4, 2, 9, light);
            return m;
        }

        static VoxelMesh BuildBall()
        {
            var m = new VoxelMesh();
            int r = Mathf.RoundToInt(Tuning.BallRadius / 0.2f);
            var white = new Color32(245, 245, 245, 255);
            var grey = new Color32(90, 95, 110, 255);
            for (int x = -r; x < r; x++)
                for (int y = -r; y < r; y++)
                    for (int z = -r; z < r; z++)
                    {
                        float d = (x + 0.5f) * (x + 0.5f) + (y + 0.5f) * (y + 0.5f) + (z + 0.5f) * (z + 0.5f);
                        if (d > r * r) continue;
                        bool panel = (Mathf.Abs(x) + Mathf.Abs(y) + Mathf.Abs(z)) % 5 == 0;
                        m.Set(x, y, z, panel ? grey : white);
                    }
            return m;
        }
    }
}
