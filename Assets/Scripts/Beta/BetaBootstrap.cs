using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Photon.Pun;
using UnityEngine;
using UnityEngine.SpatialTracking;
using UnityEngine.XR;
#if PHOTON_VOICE_DEFINED
using Photon.Voice.PUN;
using Photon.Voice.Unity;
#endif

namespace VRHorror
{
    /// <summary>
    /// Zero-setup beta: builds the arena, XR rig, game systems, voice objects and the Bear-Ape avatar at runtime,
    /// in ANY scene (an empty one is fine). Skipped automatically if the scene already has a GorillaLocomotion rig,
    /// so you can still hand-build a scene later.
    /// Layers are used by index (no naming needed): 8 Environment, 9 Player, 11 RemotePlayer, 12 Interactable.
    /// </summary>
    public static class BetaBootstrap
    {
        public const int Env = 8, Player = 9, Remote = 11, Interactable = 12;
        const string AvatarId = "BearApeAvatar";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Object.FindObjectOfType<GorillaLocomotion>() != null) return;

            Application.targetFrameRate = 72;
            Time.fixedDeltaTime = 1f / 72f;
            QualitySettings.vSyncCount = 0;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            SetupPhysicsMatrix();
            SetupLighting();

            var arena = BuildArena(out Transform[] spawns, out Transform monsterSpawn, out Vector3 exitPos);
            PhotonNetwork.PrefabPool = new AvatarPool();
            BuildSystems(spawns, monsterSpawn);
            BuildVoice();
            var rig = BuildRig(spawns[0].position);
            new GameObject("BetaMenu").AddComponent<BetaMenu>().Init(rig, exitPos);
            new GameObject("BetaRuntime").AddComponent<BetaRuntime>();
            StaticBatchingUtility.Combine(arena);
        }

        // ------------------------------------------------------------ helpers
        public static void Set(object o, string field, object value)
        {
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var fi = t.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (fi != null) { fi.SetValue(o, value); return; }
            }
            Debug.LogError($"[Beta] no field '{field}' on {o.GetType().Name}");
        }

        static Material Mat(string shader, Color c)
        {
            var m = new Material(Shader.Find(shader) ?? Shader.Find("Standard")) { color = c };
            return m;
        }

        static void SetupPhysicsMatrix()
        {
            int[] ls = { Env, Player, 10, Remote, Interactable };
            foreach (int a in ls) foreach (int b in ls) Physics.IgnoreLayerCollision(a, b, true);
            Physics.IgnoreLayerCollision(Env, Player, false);
            Physics.IgnoreLayerCollision(Player, Interactable, false);
        }

        static void SetupLighting()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.30f, 0.32f, 0.38f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.05f, 0.06f, 0.08f);
            RenderSettings.fogStartDistance = 10f; RenderSettings.fogEndDistance = 45f;
            var l = new GameObject("Sun").AddComponent<Light>();
            l.type = LightType.Directional; l.intensity = 0.7f; l.color = new Color(1f, 0.92f, 0.8f);
            l.shadows = LightShadows.None; l.transform.rotation = Quaternion.Euler(50f, 30f, 0f);
        }

        // ------------------------------------------------------------ arena
        static GameObject BuildArena(out Transform[] runnerSpawns, out Transform monsterSpawn, out Vector3 exitPos)
        {
            var root = new GameObject("Arena");
            Material floor = Mat("Mobile/Diffuse", new Color(0.20f, 0.22f, 0.24f));
            Material wall = Mat("Mobile/Diffuse", new Color(0.34f, 0.28f, 0.24f));
            Material accent = Mat("Mobile/Diffuse", new Color(0.55f, 0.32f, 0.12f));

            GameObject Box(string n, Vector3 pos, Vector3 size, Material m, Quaternion? rot = null)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = n; g.layer = Env; g.transform.SetParent(root.transform, false);
                g.transform.SetPositionAndRotation(pos, rot ?? Quaternion.identity); g.transform.localScale = size;
                g.GetComponent<Renderer>().sharedMaterial = m;
                return g;
            }

            Box("Floor", new Vector3(0, -0.5f, 0), new Vector3(44, 1, 44), floor);
            Box("WallN", new Vector3(0, 5, 22.5f), new Vector3(46, 10, 1), wall);
            Box("WallS", new Vector3(0, 5, -22.5f), new Vector3(46, 10, 1), wall);
            Box("WallE", new Vector3(22.5f, 5, 0), new Vector3(1, 10, 46), wall);
            Box("WallW", new Vector3(-22.5f, 5, 0), new Vector3(1, 10, 46), wall);
            Vector3[] pillars = { new Vector3(-8, 4, -4), new Vector3(8, 4, -4), new Vector3(-8, 4, 6), new Vector3(8, 4, 6),
                                  new Vector3(0, 4, 0), new Vector3(-15, 4, 12), new Vector3(15, 4, 12), new Vector3(0, 4, 14) };
            foreach (var p in pillars) Box("Pillar", p, new Vector3(1.4f, 8, 1.4f), wall);
            Box("Step1", new Vector3(-4, 0.75f, -9), new Vector3(4, 1.5f, 3), accent);
            Box("Step2", new Vector3(-4, 1.5f, -6), new Vector3(4, 3f, 3), accent);
            Box("Step3", new Vector3(-4, 2.25f, -3), new Vector3(4, 4.5f, 3), accent);
            Box("Ramp", new Vector3(10, 1.5f, -12), new Vector3(6, 0.4f, 10), accent, Quaternion.Euler(-18, 0, 0));
            Box("Bridge", new Vector3(0, 5f, 8), new Vector3(16, 0.5f, 2), accent);

            // exit gate at the north wall: solid blocker (vanishes when unlocked) + trigger zone behind it
            Vector3 gate = new Vector3(0, 0, 20);
            Box("GatePostL", gate + new Vector3(-3.2f, 2.5f, 0), new Vector3(1.4f, 5, 1.4f), accent);
            Box("GatePostR", gate + new Vector3(3.2f, 2.5f, 0), new Vector3(1.4f, 5, 1.4f), accent);
            Box("GateTop", gate + new Vector3(0, 5.2f, 0), new Vector3(8, 0.8f, 1.4f), accent);
            var blocker = Box("GateBlocker", gate + new Vector3(0, 2.5f, 0), new Vector3(5, 5, 0.5f), Mat("Unlit/Color", new Color(0.8f, 0.1f, 0.08f)));
            var zone = new GameObject("ExitZone"); zone.layer = Interactable; zone.transform.SetParent(root.transform, false);
            zone.transform.position = gate + new Vector3(0, 2.5f, 1.2f);
            zone.AddComponent<BoxCollider>().isTrigger = true;
            ((BoxCollider)zone.GetComponent<Collider>()).size = new Vector3(5, 5, 1.6f);
            var exit = zone.AddComponent<ExitZone>();
            Set(exit, "blockers", new[] { blocker });
            exitPos = gate + new Vector3(0, 0, -2);

            // 14 collectible orbs
            Vector3[] orbs = { new Vector3(-16,1.2f,-16), new Vector3(16,1.2f,-16), new Vector3(-18,1.2f,0), new Vector3(18,1.2f,0), new Vector3(-12,1.2f,16),
                               new Vector3(12,1.2f,16), new Vector3(0,6.2f,8), new Vector3(-4,5.2f,-3), new Vector3(10,3f,-15), new Vector3(0,1.2f,-18),
                               new Vector3(-8,1.2f,2), new Vector3(8,1.2f,2), new Vector3(-20,1.2f,20), new Vector3(20,1.2f,-20) };
            Material orbMat = Mat("Unlit/Color", new Color(1f, 0.78f, 0.2f));
            for (int i = 0; i < orbs.Length; i++)
            {
                var o = new GameObject("Orb" + i); o.layer = Interactable; o.transform.SetParent(root.transform, false);
                o.transform.position = orbs[i];
                var sc = o.AddComponent<SphereCollider>(); sc.isTrigger = true; sc.radius = 0.5f;
                var v = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.Destroy(v.GetComponent<Collider>());
                v.transform.SetParent(o.transform, false); v.transform.localScale = Vector3.one * 0.35f;
                v.GetComponent<Renderer>().sharedMaterial = orbMat;
                var ci = o.AddComponent<CollectibleItem>();
                Set(ci, "itemIndex", i); Set(ci, "visual", v);
            }

            runnerSpawns = new Transform[8];
            for (int i = 0; i < 8; i++)
            {
                var t = new GameObject("RunnerSpawn" + i).transform; t.SetParent(root.transform, false);
                t.position = new Vector3(-10.5f + i * 3f, 0.05f, -19f); t.rotation = Quaternion.identity;
                runnerSpawns[i] = t;
            }
            monsterSpawn = new GameObject("MonsterSpawn").transform;
            monsterSpawn.SetParent(root.transform, false); monsterSpawn.position = new Vector3(0, 0.05f, 12f);
            monsterSpawn.rotation = Quaternion.Euler(0, 180, 0);
            return root;
        }

        // ------------------------------------------------------------ systems / voice / rig
        static void BuildSystems(Transform[] spawns, Transform monsterSpawn)
        {
            var go = new GameObject("Systems"); go.SetActive(false);
            go.AddComponent<PhotonView>().ViewID = 1;            // scene view id, identical on every client
            var mgr = go.AddComponent<AsymmetricGameManager>();
            Set(mgr, "runnerSpawns", spawns); Set(mgr, "monsterSpawn", monsterSpawn);
            go.AddComponent<NetworkLauncher>();
            go.SetActive(true);
        }

        static void BuildVoice()
        {
#if PHOTON_VOICE_DEFINED
            var go = new GameObject("VoiceNetwork");
            var rec = new GameObject("Mic").AddComponent<Recorder>();
            rec.transform.SetParent(go.transform, false);
            rec.TransmitEnabled = true; rec.VoiceDetection = true;
            var client = go.AddComponent<PunVoiceClient>();
            client.PrimaryRecorder = rec; client.UsePrimaryRecorder = false;   // the avatar's PhotonVoiceView binds it
#endif
        }

        static GorillaLocomotion BuildRig(Vector3 pos)
        {
            var root = new GameObject("XRRig") { layer = Player };
            root.SetActive(false);
            root.transform.position = pos;
            Transform Pose(string n, TrackedPoseDriver.DeviceType dev, TrackedPoseDriver.TrackedPose pose)
            {
                var t = new GameObject(n); t.layer = Player; t.transform.SetParent(root.transform, false);
                t.AddComponent<TrackedPoseDriver>().SetPoseSource(dev, pose);
                return t.transform;
            }
            Transform head = Pose("Head", TrackedPoseDriver.DeviceType.GenericXRDevice, TrackedPoseDriver.TrackedPose.Head);
            Transform left = Pose("LeftHand", TrackedPoseDriver.DeviceType.GenericXRController, TrackedPoseDriver.TrackedPose.LeftPose);
            Transform right = Pose("RightHand", TrackedPoseDriver.DeviceType.GenericXRController, TrackedPoseDriver.TrackedPose.RightPose);
            var cam = head.gameObject.AddComponent<Camera>();
            cam.tag = "MainCamera"; cam.nearClipPlane = 0.05f; cam.farClipPlane = 80f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = RenderSettings.fogColor;
            cam.allowHDR = false; cam.allowMSAA = true;
            head.gameObject.AddComponent<AudioListener>();
            if (!XRSettings.isDeviceActive) head.localPosition = new Vector3(0, 1.6f, 0);   // desktop / editor fallback

            root.AddComponent<Rigidbody>();
            var loco = root.AddComponent<GorillaLocomotion>();
            Set(loco, "head", head); Set(loco, "leftHand", left); Set(loco, "rightHand", right);
            Set(loco, "surfaceMask", (LayerMask)(1 << Env));
            var atk = root.AddComponent<MonsterAttack>();
            Set(atk, "head", head); Set(atk, "leftHand", left); Set(atk, "rightHand", right);
            Set(atk, "remotePlayerMask", (LayerMask)(1 << Remote));
            atk.enabled = false;
            var role = root.AddComponent<LocalRoleController>();
            Set(role, "locomotion", loco); Set(role, "monsterAttack", atk);
            root.SetActive(true);
            return loco;
        }

        // ------------------------------------------------------------ avatar (PUN prefab pool)
        sealed class AvatarPool : IPunPrefabPool
        {
            static AudioClip _scream;
            static AudioClip Scream()
            {
                if (_scream != null) return _scream;
                const int sr = 22050; int n = sr * 12 / 10;
                var d = new float[n]; var rnd = new System.Random(7); float ph = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)n, env = Mathf.Sin(Mathf.PI * Mathf.Min(1f, t * 1.4f)) * (1f - t);
                    ph += 2f * Mathf.PI * Mathf.Lerp(900f, 420f, t) / sr;
                    d[i] = (Mathf.Sign(Mathf.Sin(ph)) * 0.35f + ((float)rnd.NextDouble() - 0.5f) * 0.6f) * env;
                }
                _scream = AudioClip.Create("scream", n, 1, sr, false); _scream.SetData(d, 0);
                return _scream;
            }

            public GameObject Instantiate(string prefabId, Vector3 position, Quaternion rotation)
            {
                var go = new GameObject("BearApeAvatar"); go.SetActive(false);
                var pv = go.AddComponent<PhotonView>();
                Transform Part(string n, Transform parent) { var t = new GameObject(n).transform; t.SetParent(parent, false); return t; }
                Transform head = Part("Head", go.transform), l = Part("LeftHand", go.transform), r = Part("RightHand", go.transform);

                // tag target for the monster: trigger sphere on a kinematic body (cheap to move)
                head.gameObject.AddComponent<Rigidbody>().isKinematic = true;
                var hit = Part("HitSphere", head); hit.gameObject.layer = Remote; hit.localPosition = new Vector3(0, -0.2f, -0.05f);
                var sc = hit.gameObject.AddComponent<SphereCollider>(); sc.isTrigger = true; sc.radius = 0.4f;

                var body = Part("BearApeBody", go.transform).gameObject.AddComponent<BearApeSurvivorBuilder>();
                body.SetTargets(head, l, r);

                var vs = Part("VoiceSource", head);
                var prox = vs.gameObject.AddComponent<ProximityVoice>();   // adds AudioSource + filters
                Set(prox, "occlusionMask", (LayerMask)(1 << Env));
#if PHOTON_VOICE_DEFINED
                vs.gameObject.AddComponent<Speaker>();
#endif
                var scr = Part("Scream", head).gameObject.AddComponent<AudioSource>();
                scr.playOnAwake = false; scr.spatialBlend = 1f; scr.rolloffMode = AudioRolloffMode.Linear; scr.maxDistance = 40f;

                var av = go.AddComponent<NetworkAvatar>();
                av.Init(head, l, r, new Collider[] { sc }, scr, Scream());
                var vms = go.AddComponent<VoiceMouthSync>();
                vms.Init(body, prox);
#if PHOTON_VOICE_DEFINED
                go.AddComponent<PhotonVoiceView>().UsePrimaryRecorder = true;
#endif
                pv.ObservedComponents = new List<Component> { av, vms };
                pv.Synchronization = ViewSynchronization.Unreliable;
                go.transform.SetPositionAndRotation(position, rotation);
                return go;
            }

            public void Destroy(GameObject gameObject) { Object.Destroy(gameObject); }
        }

        /// <summary>Floor tracking origin has to be set after the XR subsystem is up.</summary>
        sealed class BetaRuntime : MonoBehaviour
        {
            IEnumerator Start()
            {
                var subs = new List<XRInputSubsystem>();
                for (int i = 0; i < 5; i++)
                {
                    yield return new WaitForSeconds(0.6f);
                    SubsystemManager.GetSubsystems(subs);
                    foreach (var s in subs) s.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
                }
            }
        }
    }
}
