using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRHorror
{
    public enum DentRegion { Head = 0, Chest = 1, Stomach = 2, Back = 3, ArmL = 4, ArmR = 5 }
    public enum WoundSite { HeadL = 0, HeadR = 1, Chest = 2, Stomach = 3, Back = 4, ArmL = 5, ArmR = 6 }

    /// <summary>
    /// Procedural legless Bear-Ape (about 1,450 triangles, ONE SkinnedMeshRenderer, 3 materials, 24 bones).
    /// No primitives: every part is a welded superellipsoid or swept tube, normals are recalculated so it
    /// shades smooth. The mesh is built once and shared by every avatar.
    ///
    /// Runtime: body hangs under the head (yaw only), 2-bone analytic arm IK reaches the controllers,
    /// 3-finger hands curl from 6 values (0..1), blendshapes drive the mouth and dents, sockets and wound
    /// quads are plain Transforms (+Z points out of the body).
    /// Add as a child of the NetworkAvatar root. Needs no Inspector setup except the 3 tracking targets.
    /// </summary>
    [DisallowMultipleComponent]
    public class BearApeSurvivorBuilder : MonoBehaviour
    {
        [Header("Tracking (NetworkAvatar Head / LeftHand / RightHand)")]
        [SerializeField] Transform headTarget, leftHandTarget, rightHandTarget;

        [Header("Look")]
        [SerializeField] Color furColor = new Color(0.36f, 0.24f, 0.15f);
        [SerializeField] Color lightColor = new Color(0.80f, 0.64f, 0.46f);
        [SerializeField] Color darkColor = new Color(0.04f, 0.035f, 0.035f);
        [SerializeField] Color tongueColor = new Color(0.92f, 0.36f, 0.46f);
        [Tooltip("How much the role colour (monster red / caught grey) shows on the fur.")]
        [SerializeField, Range(0f, 1f)] float roleTint = 0.5f;

        [Header("Rig")]
        [Tooltip("Hand bone offset in controller space (metres).")]
        [SerializeField] Vector3 handPosOffset = Vector3.zero;
        [Tooltip("Hand rotation offset in controller space (euler degrees).")]
        [SerializeField] Vector3 handRotOffset = Vector3.zero;
        [SerializeField] float yawSharpness = 6f;
        [SerializeField] float fingerSharpness = 22f;
        [Tooltip("Arms stretch up to this factor when the controller is out of reach (1 = never).")]
        [SerializeField, Range(1f, 1.6f)] float maxArmStretch = 1.3f;

        [Header("Damage")]
        [SerializeField] float dentPerImpact = 0.6f;
        [SerializeField] float woundThreshold = 0.35f;

        // ---------------- public API ----------------
        public Transform HeadSocket { get; private set; }   // between the ears, +Z up, +Y toward the face
        public Transform BackSocket { get; private set; }   // +Z backwards, +Y up
        public Transform ChestSocket { get; private set; }  // on the chest patch, +Z forwards, +Y up
        public GameObject GoofyTongueMesh { get; private set; }
        public SkinnedMeshRenderer Renderer => _smr;
        public int WoundMask { get; private set; }
        public int TriangleCount { get; private set; }

        public void SetTargets(Transform head, Transform left, Transform right)
        { headTarget = head; leftHandTarget = left; rightHandTarget = right; }

        public void SetMouthOpen01(float v)
        {
            v = Mathf.Clamp01(v);
            if (Mathf.Abs(v - _mouth) < 0.004f) return;
            _mouth = v;
            _smr.SetBlendShapeWeight(_iMouth, v * 100f);
            if (GoofyTongueMesh != null) _tongueMouthDrop = v;
        }

        /// <summary>0..1 curl. index = [thumbL, indexL, gripL, thumbR, indexR, gripR].</summary>
        public void SetFingerTarget(int index, float v) { _fingers[index].target = Mathf.Clamp01(v); }

        public void SetTongueVisible(bool on) { if (GoofyTongueMesh != null) GoofyTongueMesh.SetActive(on); }
        public bool TongueVisible => GoofyTongueMesh != null && GoofyTongueMesh.activeSelf;

        /// <summary>The owner never sees the inside of their own head. Turn it back on for mirrors.</summary>
        public void SetHeadVisible(bool on) { _bones[B_HEAD].localScale = on ? Vector3.one : Vector3.one * 0.0001f; }

        public void SetFurTint(Color c)
        {
            if (_smr == null) return;
            Color col = Color.Lerp(furColor, c, roleTint);
            _smr.GetPropertyBlock(_mpb, 0);
            _mpb.SetColor("_Color", col); _mpb.SetColor("_BaseColor", col);
            _smr.SetPropertyBlock(_mpb, 0);
        }

        public float GetDent(int region) => _dent[region];
        public void SetDent(int region, float v01)
        {
            v01 = Mathf.Clamp01(v01);
            if (Mathf.Approximately(_dent[region], v01)) return;
            _dent[region] = v01;
            _smr.SetBlendShapeWeight(_iDent[region], v01 * 100f);
        }

        public void SetWound(WoundSite site, bool on)
        {
            _woundQuads[(int)site].SetActive(on);
            WoundMask = on ? WoundMask | (1 << (int)site) : WoundMask & ~(1 << (int)site);
        }

        public void SetWoundMask(int mask)
        {
            if (mask == WoundMask) return;
            for (int i = 0; i < 7; i++) SetWound((WoundSite)i, (mask & (1 << i)) != 0);
        }

        /// <summary>Monster wall-slam / throw hit at a world point. impact01 = 0..1.</summary>
        public void ApplyHit(Vector3 worldPoint, float impact01)
        {
            int best = 0; float bd = float.MaxValue;
            for (int i = 0; i < 7; i++)
            {
                float d = (_woundAnchors[i].position - worldPoint).sqrMagnitude;
                if (d < bd) { bd = d; best = i; }
            }
            int r = SiteRegion[best];
            SetDent(r, _dent[r] + impact01 * dentPerImpact);
            if (impact01 >= woundThreshold) SetWound((WoundSite)best, true);
        }

        public void ResetDamage()
        {
            for (int i = 0; i < 6; i++) SetDent(i, 0f);
            SetWoundMask(0);
        }

        // ---------------- constants ----------------
        const int B_SPINE = 0, B_HEAD = 1, ARM0 = 2, ARM_STRIDE = 11;
        const int UP = 0, FORE = 1, HAND = 2, TH1 = 3, TH2 = 4, IX1 = 5, IX2 = 6, IX3 = 7, GR1 = 8, GR2 = 9, GR3 = 10;
        const int SUB_FUR = 0, SUB_LIGHT = 1, SUB_DARK = 2;
        static int Bi(int side, int part) => ARM0 + (side > 0 ? 0 : ARM_STRIDE) + part;

        static readonly Vector3 SpinePos = new Vector3(0f, -0.41f, -0.10f);
        static readonly Vector3 NeckPos = new Vector3(0f, -0.10f, -0.09f);
        static readonly Vector3 HeadC = new Vector3(0f, 0f, -0.12f), HeadR = new Vector3(0.225f, 0.175f, 0.19f);
        const float HE1 = 0.88f, HE2 = 0.85f;
        static readonly Vector3 TorsoR = new Vector3(0.29f, 0.28f, 0.21f);
        const float TE1 = 0.72f, TE2 = 0.55f;
        static readonly Vector3 SnoutC = new Vector3(0f, -0.05f, 0.015f), SnoutR = new Vector3(0.11f, 0.078f, 0.08f);
        const float MouthY = -0.085f, MouthHalf = 0.06f, MouthDepth = 0.05f;
        const float ArmL1 = 0.34f, ArmL2 = 0.34f;
        static Vector3 Shoulder(int s) => new Vector3(s * 0.30f, -0.27f, -0.10f);

        static readonly Vector3[] DentC =
        {
            new Vector3(0f, 0.07f, -0.01f), new Vector3(0f, -0.33f, 0.09f), new Vector3(0f, -0.52f, 0.09f),
            new Vector3(0f, -0.38f, -0.29f), new Vector3(-0.68f, -0.27f, -0.10f), new Vector3(0.68f, -0.27f, -0.10f),
        };
        static readonly float[] DentRad = { 0.13f, 0.17f, 0.16f, 0.20f, 0.16f, 0.16f };
        static readonly float[] DentDepth = { 0.045f, 0.07f, 0.07f, 0.07f, 0.035f, 0.035f };
        static readonly string[] DentName = { "Dent_Head", "Dent_Chest", "Dent_Stomach", "Dent_Back", "Dent_ArmL", "Dent_ArmR" };
        static readonly int[] SiteRegion = { 0, 0, 1, 2, 3, 4, 5 };

        sealed class ChainDef
        {
            public Vector3 basePos, dir; public float[] len, rU, rV; public int segs; public int[] parts; public float[] maxDeg;
        }
        // right-hand local coords (x = toward the palm side is negative); mirrored for the left hand.
        static readonly ChainDef[] Chains =
        {
            new ChainDef { basePos = new Vector3(-0.022f, 0.042f, 0.006f), dir = new Vector3(-0.1f, 0.55f, 0.83f).normalized,
                len = new[] { 0.040f, 0.034f }, rU = new[] { 0.024f, 0.021f, 0.016f }, rV = new[] { 0.024f, 0.021f, 0.016f },
                segs = 5, parts = new[] { TH1, TH2 }, maxDeg = new[] { 35f, 45f } },
            new ChainDef { basePos = new Vector3(-0.014f, 0.032f, 0.050f), dir = Vector3.forward,
                len = new[] { 0.042f, 0.035f, 0.030f }, rU = new[] { 0.021f, 0.020f, 0.019f, 0.014f }, rV = new[] { 0.021f, 0.020f, 0.019f, 0.014f },
                segs = 5, parts = new[] { IX1, IX2, IX3 }, maxDeg = new[] { 65f, 75f, 55f } },
            new ChainDef { basePos = new Vector3(-0.016f, -0.030f, 0.050f), dir = Vector3.forward,
                len = new[] { 0.045f, 0.038f, 0.032f }, rU = new[] { 0.026f, 0.025f, 0.023f, 0.017f }, rV = new[] { 0.042f, 0.040f, 0.037f, 0.029f },
                segs = 6, parts = new[] { GR1, GR2, GR3 }, maxDeg = new[] { 75f, 85f, 60f } },
        };

        // ---------------- state ----------------
        sealed class Finger { public Transform[] bones; public Vector3 axis; public float[] maxDeg; public float curl, target; }
        sealed class Arm { public int side; public Transform up, fore, hand; }

        static Mesh _mesh, _quad;
        static Texture2D _bloodTex;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { _mesh = null; _quad = null; _bloodTex = null; }

        Transform[] _bones;
        SkinnedMeshRenderer _smr;
        MaterialPropertyBlock _mpb;
        readonly Finger[] _fingers = new Finger[6];
        readonly Arm[] _arms = new Arm[2];
        readonly Transform[] _woundAnchors = new Transform[7];
        readonly GameObject[] _woundQuads = new GameObject[7];
        readonly float[] _dent = new float[6];
        readonly int[] _iDent = new int[6];
        int _iMouth;
        float _mouth, _yaw, _tongueMouthDrop;
        Vector3 _tongueBase;
        Transform _tongue;
        bool _built;

        void Awake() { _mpb = new MaterialPropertyBlock(); Build(); }

        // =============================================================== BUILD
        void Build()
        {
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); // bind pose is authored at identity
            transform.localScale = Vector3.one;

            _bones = new Transform[ARM0 + 2 * ARM_STRIDE];
            Bone(B_SPINE, "Spine", transform, SpinePos, Quaternion.identity);
            Bone(B_HEAD, "Head", transform, NeckPos, Quaternion.identity);
            for (int a = 0; a < 2; a++)
            {
                int s = a == 0 ? -1 : 1;
                Vector3 sh = Shoulder(s);
                Quaternion armRot = Quaternion.LookRotation(new Vector3(s, 0f, 0f), Vector3.up);
                Transform sp = _bones[B_SPINE];
                Bone(Bi(s, UP), "Upper" + s, sp, sh, armRot);
                Bone(Bi(s, FORE), "Fore" + s, sp, sh + new Vector3(s * ArmL1, 0f, 0f), armRot);
                Vector3 hp = sh + new Vector3(s * (ArmL1 + ArmL2), 0f, 0f);
                Bone(Bi(s, HAND), "Hand" + s, sp, hp, Quaternion.identity);
                _arms[a] = new Arm { side = s, up = _bones[Bi(s, UP)], fore = _bones[Bi(s, FORE)], hand = _bones[Bi(s, HAND)] };

                for (int c = 0; c < 3; c++)
                {
                    ChainDef d = Chains[c];
                    var f = new Finger { bones = new Transform[d.parts.Length], maxDeg = d.maxDeg };
                    Vector3 dirW = new Vector3(s * d.dir.x, d.dir.y, d.dir.z);
                    f.axis = Vector3.Cross(dirW, new Vector3(-s, 0f, 0f)).normalized; // curl toward the palm
                    float run = 0f;
                    for (int k = 0; k < d.parts.Length; k++)
                    {
                        Vector3 p = hp + new Vector3(s * (d.basePos.x + d.dir.x * run), d.basePos.y + d.dir.y * run, d.basePos.z + d.dir.z * run);
                        Bone(Bi(s, d.parts[k]), "F" + c + "_" + k + "_" + s, k == 0 ? _bones[Bi(s, HAND)] : f.bones[k - 1], p, Quaternion.identity);
                        f.bones[k] = _bones[Bi(s, d.parts[k])];
                        run += d.len[k];
                    }
                    _fingers[(s < 0 ? 0 : 3) + c] = f;
                }
            }

            if (_mesh == null) _mesh = BuildMesh();
            if (_mesh.bindposes.Length != _bones.Length) _mesh.bindposes = Bind(_bones, transform);
            TriangleCount = _mesh.triangles.Length / 3;

            var go = new GameObject("BearApeMesh");
            go.transform.SetParent(transform, false);
            _smr = go.AddComponent<SkinnedMeshRenderer>();
            _smr.sharedMesh = _mesh;
            _smr.bones = _bones;
            _smr.rootBone = transform;
            _smr.sharedMaterials = new[] { Mat(furColor), Mat(lightColor), Mat(darkColor) };
            _smr.localBounds = new Bounds(new Vector3(0f, -0.3f, 0.25f), new Vector3(2.4f, 2f, 2.4f));
            _smr.updateWhenOffscreen = false;
            _smr.quality = SkinQuality.Bone2;
            _smr.shadowCastingMode = ShadowCastingMode.Off;
            _smr.receiveShadows = false;
            _smr.skinnedMotionVectors = false;

            _iMouth = _mesh.GetBlendShapeIndex("MouthOpen");
            for (int i = 0; i < 6; i++) _iDent[i] = _mesh.GetBlendShapeIndex(DentName[i]);

            BuildSocketsAndWounds();
            BuildTongue();
            _built = true;
            Debug.Log($"[BearApe] built: {TriangleCount} tris, {_mesh.vertexCount} verts, {_bones.Length} bones");
        }

        void Bone(int idx, string n, Transform parent, Vector3 pos, Quaternion rot)
        {
            var t = new GameObject(n).transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(pos, rot);
            _bones[idx] = t;
        }

        static Matrix4x4[] Bind(Transform[] bones, Transform meshRoot)
        {
            var bp = new Matrix4x4[bones.Length];
            for (int i = 0; i < bp.Length; i++) bp[i] = bones[i].worldToLocalMatrix * meshRoot.localToWorldMatrix;
            return bp;
        }

        static Material Mat(Color c)
        {
            Shader sh = GraphicsSettings.currentRenderPipeline != null ? Shader.Find("Universal Render Pipeline/Simple Lit") : null;
            if (sh == null) sh = Shader.Find("Mobile/Diffuse");   // cheap + added to Always Included by the beta build script
            if (sh == null) sh = Shader.Find("Standard");
            var m = new Material(sh) { color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            return m;
        }

        // =============================================================== GEOMETRY
        sealed class MeshData
        {
            public readonly List<Vector3> v = new List<Vector3>(1024);
            public readonly List<BoneWeight> w = new List<BoneWeight>(1024);
            public readonly List<float> jaw = new List<float>(1024);   // <0 = derive from position
            public readonly List<int>[] t = { new List<int>(2600), new List<int>(900), new List<int>(400) };
            public int Add(Vector3 p, BoneWeight bw, float jawW = -1f) { v.Add(p); w.Add(bw); jaw.Add(jawW); return v.Count - 1; }
            public void Tri(int sub, int a, int b, int c) { t[sub].Add(a); t[sub].Add(b); t[sub].Add(c); }
        }

        static BoneWeight BW(int a) => new BoneWeight { boneIndex0 = a, weight0 = 1f };
        static BoneWeight BW(int a, int b) => new BoneWeight { boneIndex0 = a, weight0 = 0.5f, boneIndex1 = b, weight1 = 0.5f };
        static float SgnPow(float a, float e) => Mathf.Sign(a) * Mathf.Pow(Mathf.Abs(a), e);

        /// <summary>Distance from the centre to the +Z surface of a superellipsoid at (x,y).</summary>
        static float SurfaceZ(Vector3 r, float e1, float e2, float x, float y)
        {
            float ay = Mathf.Pow(Mathf.Abs(y / r.y), 2f / e1);
            if (ay >= 1f) return 0f;
            float lo = 0f, hi = r.z * 1.2f;
            for (int i = 0; i < 24; i++)
            {
                float mid = (lo + hi) * 0.5f;
                float f = Mathf.Pow(Mathf.Pow(Mathf.Abs(x / r.x), 2f / e2) + Mathf.Pow(Mathf.Abs(mid / r.z), 2f / e2), e2 / e1) + ay;
                if (f < 1f) lo = mid; else hi = mid;
            }
            return lo;
        }
        static float HeadZ(float x, float y) => HeadC.z + SurfaceZ(HeadR, HE1, HE2, x - HeadC.x, y - HeadC.y);
        static float SnoutZ(float x, float y) => SnoutC.z + SurfaceZ(SnoutR, 1f, 1f, x - SnoutC.x, y - SnoutC.y);
        static float TorsoFrontZ(float y) => SpinePos.z + SurfaceZ(TorsoR, TE1, TE2, 0f, y - SpinePos.y);

        static void SuperEllipsoid(MeshData m, int sub, Vector3 c, Vector3 r, float e1, float e2, int segs, int rings, Quaternion rot, BoneWeight bw)
        {
            int top = m.Add(c + rot * new Vector3(0f, r.y, 0f), bw);
            int first = m.v.Count;
            for (int i = 1; i < rings; i++)
            {
                float va = Mathf.PI * 0.5f - Mathf.PI * i / rings;
                float cv = SgnPow(Mathf.Cos(va), e1), sv = SgnPow(Mathf.Sin(va), e1);
                for (int j = 0; j < segs; j++)
                {
                    float ua = 2f * Mathf.PI * j / segs;
                    m.Add(c + rot * new Vector3(r.x * cv * SgnPow(Mathf.Cos(ua), e2), r.y * sv, r.z * cv * SgnPow(Mathf.Sin(ua), e2)), bw);
                }
            }
            int bottom = m.Add(c + rot * new Vector3(0f, -r.y, 0f), bw);
            for (int j = 0; j < segs; j++) m.Tri(sub, top, first + (j + 1) % segs, first + j);
            for (int i = 0; i < rings - 2; i++)
                for (int j = 0; j < segs; j++)
                {
                    int ul = first + i * segs + j, ur = first + i * segs + (j + 1) % segs;
                    int ll = ul + segs, lr = ur + segs;
                    m.Tri(sub, ll, ul, lr); m.Tri(sub, ul, ur, lr);
                }
            int last = first + (rings - 2) * segs;
            for (int j = 0; j < segs; j++) m.Tri(sub, bottom, last + j, last + (j + 1) % segs);
        }

        /// <summary>Swept tube. Open start (hidden inside another part) unless capStart. Rounded end cap.</summary>
        static void Tube(MeshData m, int sub, Vector3[] c, float[] rU, float[] rV, int segs, BoneWeight[] bw, bool capStart, bool capEnd)
        {
            int n = c.Length, first = m.v.Count;
            Vector3 tFirst = Vector3.zero, tLast = Vector3.zero;
            for (int k = 0; k < n; k++)
            {
                Vector3 t = (k == 0 ? c[1] - c[0] : k == n - 1 ? c[k] - c[k - 1] : c[k + 1] - c[k - 1]).normalized;
                if (k == 0) tFirst = t; if (k == n - 1) tLast = t;
                Vector3 u = Vector3.Cross(Vector3.up, t);
                if (u.sqrMagnitude < 1e-6f) u = Vector3.Cross(Vector3.right, t);
                u.Normalize();
                Vector3 vv = Vector3.Cross(u, t);
                for (int j = 0; j < segs; j++)
                {
                    float a = 2f * Mathf.PI * j / segs;
                    m.Add(c[k] + u * (Mathf.Cos(a) * rU[k]) + vv * (Mathf.Sin(a) * rV[k]), bw[k]);
                }
            }
            for (int k = 0; k < n - 1; k++)
                for (int j = 0; j < segs; j++)
                {
                    int a = first + k * segs + j, ar = first + k * segs + (j + 1) % segs;
                    int tn = a + segs, d = ar + segs;
                    m.Tri(sub, a, tn, ar); m.Tri(sub, tn, d, ar);
                }
            if (capEnd)
            {
                int p = m.Add(c[n - 1] + tLast * (0.8f * rU[n - 1]), bw[n - 1]);
                int ring = first + (n - 1) * segs;
                for (int j = 0; j < segs; j++) m.Tri(sub, p, ring + (j + 1) % segs, ring + j);
            }
            if (capStart)
            {
                int p = m.Add(c[0] - tFirst * (0.8f * rU[0]), bw[0]);
                for (int j = 0; j < segs; j++) m.Tri(sub, p, first + j, first + (j + 1) % segs);
            }
        }

        static float JawWeight(Vector3 p)
        {
            float below = Mathf.Clamp01((MouthY - p.y) / 0.05f);
            float front = Mathf.Clamp01((p.z + 0.02f) / 0.07f);
            float side = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Mathf.Abs(p.x) - 0.08f) / 0.08f));
            return Mathf.SmoothStep(0f, 1f, below) * Mathf.SmoothStep(0f, 1f, front) * side;
        }

        static Mesh BuildMesh()
        {
            var m = new MeshData();
            BoneWeight head = BW(B_HEAD), spine = BW(B_SPINE);

            // --- head, snout, nose
            SuperEllipsoid(m, SUB_FUR, HeadC, HeadR, HE1, HE2, 16, 9, Quaternion.identity, head);
            SuperEllipsoid(m, SUB_LIGHT, new Vector3(0f, SnoutC.y, SnoutC.z), SnoutR, 1f, 1f, 12, 6, Quaternion.identity, head);
            SuperEllipsoid(m, SUB_DARK, new Vector3(0f, -0.012f, SnoutZ(0f, -0.012f) - 0.004f), new Vector3(0.030f, 0.020f, 0.018f), 1f, 1f, 8, 4, Quaternion.identity, head);

            // --- brow ridge (menacing, gorilla-like)
            SuperEllipsoid(m, SUB_FUR, new Vector3(0f, 0.075f, HeadZ(0f, 0.075f) - 0.012f), new Vector3(0.15f, 0.028f, 0.045f), 1f, 1f, 10, 4, Quaternion.identity, head);

            // --- ears (bear: round, on the upper corners), eyes (wide-set, with a highlight)
            for (int a = 0; a < 2; a++)
            {
                int s = a == 0 ? -1 : 1;
                Vector3 ec = new Vector3(s * 0.165f, 0.125f, -0.14f);
                Quaternion er = Quaternion.LookRotation(new Vector3(s * 0.45f, 0.45f, 0.75f), Vector3.up);
                SuperEllipsoid(m, SUB_FUR, ec, new Vector3(0.075f, 0.075f, 0.032f), 1f, 1f, 10, 5, er, head);
                SuperEllipsoid(m, SUB_LIGHT, ec + er * new Vector3(0f, 0f, 0.016f), new Vector3(0.048f, 0.048f, 0.022f), 1f, 1f, 8, 4, er, head);

                float ex = s * 0.088f, ey = 0.028f, ez = HeadZ(ex, ey) - 0.004f;
                SuperEllipsoid(m, SUB_DARK, new Vector3(ex, ey, ez), new Vector3(0.027f, 0.033f, 0.013f), 1f, 1f, 8, 4, Quaternion.identity, head);
                SuperEllipsoid(m, SUB_LIGHT, new Vector3(ex + s * 0.007f, ey + 0.013f, ez + 0.009f), new Vector3(0.008f, 0.010f, 0.006f), 1f, 1f, 6, 3, Quaternion.identity, head);
            }

            // --- mouth line: 3-row ribbon on the snout; the lower rows follow the jaw blendshape
            const int cols = 11;
            int rib = m.v.Count;
            for (int r = 0; r < 3; r++)
                for (int cI = 0; cI < cols; cI++)
                {
                    float x = Mathf.Lerp(-MouthHalf, MouthHalf, cI / (float)(cols - 1));
                    float e = Mathf.Abs(x) / MouthHalf;
                    float hf = 1f - 0.7f * e * e * e;
                    float y = MouthY + (1 - r) * 0.0035f * hf;
                    float cw = 1f - e * e;
                    m.Add(new Vector3(x, y, SnoutZ(x, y) + 0.0015f), head, r == 0 ? 0f : r == 1 ? 0.5f * cw : cw);
                }
            for (int r = 0; r < 2; r++)
                for (int cI = 0; cI < cols - 1; cI++)
                {
                    int ul = rib + r * cols + cI, ur = ul + 1, ll = ul + cols, lr = ll + 1;
                    m.Tri(SUB_DARK, ul, ll, ur); m.Tri(SUB_DARK, ur, ll, lr);
                }

            // --- torso (rounded square, legless) + chest patch
            SuperEllipsoid(m, SUB_FUR, SpinePos, TorsoR, TE1, TE2, 16, 7, Quaternion.identity, spine);
            float py = SpinePos.y + 0.05f;
            SuperEllipsoid(m, SUB_LIGHT, new Vector3(0f, py, TorsoFrontZ(py) - 0.018f), new Vector3(0.165f, 0.16f, 0.034f), 0.8f, 0.8f, 12, 5, Quaternion.identity, spine);

            // --- arms (muscular, tapered) and 3-finger hands
            for (int a = 0; a < 2; a++)
            {
                int s = a == 0 ? -1 : 1;
                Vector3 sh = Shoulder(s);
                float[] xs = { 0.25f, 0.30f, 0.47f, 0.64f, 0.81f, 0.98f };
                float[] rad = { 0.095f, 0.118f, 0.108f, 0.082f, 0.088f, 0.062f };
                var cs = new Vector3[6]; var bws = new BoneWeight[6];
                int up = Bi(s, UP), fo = Bi(s, FORE), ha = Bi(s, HAND);
                for (int k = 0; k < 6; k++) cs[k] = new Vector3(s * xs[k], sh.y, sh.z);
                bws[0] = bws[1] = bws[2] = BW(up); bws[3] = BW(up, fo); bws[4] = BW(fo); bws[5] = BW(fo, ha);
                SuperEllipsoid(m, SUB_FUR, sh + new Vector3(-s * 0.03f, 0f, 0f), new Vector3(0.125f, 0.12f, 0.12f), 1f, 1f, 8, 4, Quaternion.identity, spine); // deltoid on the torso bone: arm slides into it
                Tube(m, SUB_FUR, cs, rad, rad, 8, bws, false, false);

                Vector3 hp = sh + new Vector3(s * (ArmL1 + ArmL2), 0f, 0f);
                SuperEllipsoid(m, SUB_FUR, hp + new Vector3(0f, 0f, 0.005f), new Vector3(0.050f, 0.062f, 0.066f), 1f, 1f, 8, 4, Quaternion.identity, BW(ha));
                foreach (ChainDef d in Chains)
                {
                    int n = d.parts.Length;
                    var fc = new Vector3[n + 1]; var fw = new BoneWeight[n + 1];
                    float run = 0f;
                    for (int k = 0; k <= n; k++)
                    {
                        fc[k] = hp + new Vector3(s * (d.basePos.x + d.dir.x * run), d.basePos.y + d.dir.y * run, d.basePos.z + d.dir.z * run);
                        fw[k] = k == 0 ? BW(Bi(s, d.parts[0])) : k == n ? BW(Bi(s, d.parts[n - 1])) : BW(Bi(s, d.parts[k - 1]), Bi(s, d.parts[k]));
                        if (k < n) run += d.len[k];
                    }
                    Tube(m, SUB_FUR, fc, d.rU, d.rV, d.segs, fw, false, true);
                }
            }

            // --- assemble
            var mesh = new Mesh { name = "BearApeSurvivor" };
            mesh.SetVertices(m.v);
            mesh.subMeshCount = 3;
            for (int i = 0; i < 3; i++) mesh.SetTriangles(m.t[i], i);
            mesh.boneWeights = m.w.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            int vc = m.v.Count;
            var zero = new Vector3[vc];
            var dv = new Vector3[vc];
            for (int i = 0; i < vc; i++)
            {
                float jw = m.jaw[i] >= 0f ? m.jaw[i] : (m.w[i].boneIndex0 == B_HEAD ? JawWeight(m.v[i]) : 0f);
                dv[i] = new Vector3(0f, -MouthDepth * jw, -MouthDepth * 0.15f * jw);
            }
            mesh.AddBlendShapeFrame("MouthOpen", 100f, dv, zero, zero);

            Vector3[] nrm = mesh.normals;
            for (int d = 0; d < 6; d++)
            {
                var dd = new Vector3[vc];
                for (int i = 0; i < vc; i++)
                {
                    float t = Mathf.Clamp01(1f - Vector3.Distance(m.v[i], DentC[d]) / DentRad[d]);
                    dd[i] = -nrm[i] * (DentDepth[d] * Mathf.SmoothStep(0f, 1f, t));
                }
                mesh.AddBlendShapeFrame(DentName[d], 100f, dd, zero, zero);
            }
            return mesh;
        }

        // =============================================================== SOCKETS / WOUNDS / TONGUE
        Transform Anchor(string n, Transform parent, Vector3 pos, Vector3 outward, Vector3 upHint)
        {
            var t = new GameObject(n).transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(pos, Quaternion.LookRotation(outward, upHint));
            return t;
        }

        void BuildSocketsAndWounds()
        {
            Transform head = _bones[B_HEAD], spine = _bones[B_SPINE];
            HeadSocket = Anchor("Socket_Head", head, new Vector3(0f, HeadC.y + HeadR.y * 0.97f, HeadC.z), Vector3.up, Vector3.forward);
            BackSocket = Anchor("Socket_Back", spine, new Vector3(0f, SpinePos.y + 0.06f, SpinePos.z - TorsoR.z * 0.97f), Vector3.back, Vector3.up);
            float cpY = SpinePos.y + 0.05f;
            ChestSocket = Anchor("Socket_Chest", spine, new Vector3(0f, cpY, TorsoFrontZ(cpY) + 0.016f), Vector3.forward, Vector3.up);

            for (int a = 0; a < 2; a++)
            {
                int s = a == 0 ? -1 : 1;
                Vector3 d = new Vector3(s * 0.8f, 0.35f, 0.35f).normalized;
                Vector3 p = HeadC + new Vector3(HeadR.x * d.x, HeadR.y * d.y, HeadR.z * d.z);
                Vector3 nrm = new Vector3(d.x / HeadR.x, d.y / HeadR.y, d.z / HeadR.z).normalized;
                _woundAnchors[a == 0 ? (int)WoundSite.HeadL : (int)WoundSite.HeadR] = Anchor("Wound_Head" + (s < 0 ? "L" : "R"), head, p, nrm, Vector3.up);
                Vector3 sh = Shoulder(s);
                _woundAnchors[s < 0 ? (int)WoundSite.ArmL : (int)WoundSite.ArmR] =
                    Anchor("Wound_Arm" + (s < 0 ? "L" : "R"), _bones[Bi(s, FORE)], new Vector3(s * 0.80f, sh.y + 0.08f, sh.z), Vector3.up, Vector3.forward);
            }
            _woundAnchors[(int)WoundSite.Chest] = Anchor("Wound_Chest", spine, new Vector3(0f, SpinePos.y + 0.08f, TorsoFrontZ(0.08f) + 0.002f), Vector3.forward, Vector3.up);
            _woundAnchors[(int)WoundSite.Stomach] = Anchor("Wound_Stomach", spine, new Vector3(0f, SpinePos.y - 0.12f, TorsoFrontZ(-0.12f) + 0.002f), Vector3.forward, Vector3.up);
            _woundAnchors[(int)WoundSite.Back] = Anchor("Wound_Back", spine, new Vector3(0f, SpinePos.y + 0.05f, SpinePos.z - TorsoR.z - 0.002f), Vector3.back, Vector3.up);

            if (_quad == null)
            {
                _quad = new Mesh { name = "WoundQuad" };
                _quad.vertices = new[] { new Vector3(-.5f, -.5f, 0), new Vector3(.5f, -.5f, 0), new Vector3(.5f, .5f, 0), new Vector3(-.5f, .5f, 0) };
                _quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
                _quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                _quad.RecalculateNormals();
                _bloodTex = new Texture2D(32, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                var px = new Color32[32 * 32];
                for (int y = 0; y < 32; y++)
                    for (int x = 0; x < 32; x++)
                    {
                        float dx = (x - 15.5f) / 15.5f, dy = (y - 15.5f) / 15.5f;
                        float r = Mathf.Sqrt(dx * dx + dy * dy) * (1f + 0.25f * Mathf.Sin(Mathf.Atan2(dy, dx) * 5f));
                        px[y * 32 + x] = new Color32(120, 6, 8, (byte)(255 * Mathf.SmoothStep(1f, 0.55f, r)));
                    }
                _bloodTex.SetPixels32(px); _bloodTex.Apply(false, true);
            }
            var wm = new Material(Shader.Find("Sprites/Default")) { mainTexture = _bloodTex };
            for (int i = 0; i < 7; i++)
            {
                var q = new GameObject("BloodWound");
                q.transform.SetParent(_woundAnchors[i], false);
                q.transform.localPosition = new Vector3(0f, 0f, 0.003f);
                q.transform.localScale = Vector3.one * 0.09f;
                q.AddComponent<MeshFilter>().sharedMesh = _quad;
                var mr = q.AddComponent<MeshRenderer>();
                mr.sharedMaterial = wm; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
                q.SetActive(false);
                _woundQuads[i] = q;
            }
        }

        void BuildTongue()
        {
            var m = new MeshData();
            var c = new[] { new Vector3(0.015f, -0.090f, 0.066f), new Vector3(0.030f, -0.097f, 0.092f), new Vector3(0.046f, -0.111f, 0.106f), new Vector3(0.056f, -0.130f, 0.108f) };
            for (int i = 0; i < c.Length; i++) c[i] -= NeckPos;   // head-bone local space
            var r = new[] { 0.016f, 0.015f, 0.014f, 0.011f };
            var bw = new BoneWeight[4];
            Tube(m, 0, c, r, r, 6, bw, false, true);
            var mesh = new Mesh { name = "GoofyTongue" };
            mesh.SetVertices(m.v); mesh.SetTriangles(m.t[0], 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            GoofyTongueMesh = new GameObject("GoofyTongueMesh");
            GoofyTongueMesh.transform.SetParent(_bones[B_HEAD], false);
            GoofyTongueMesh.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = GoofyTongueMesh.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Mat(tongueColor); mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
            GoofyTongueMesh.SetActive(false);
            _tongue = GoofyTongueMesh.transform;
            _tongueBase = _tongue.localPosition;
        }

        // =============================================================== RUNTIME
        void LateUpdate()
        {
            if (!_built || headTarget == null) return;
            float dt = Time.deltaTime;

            // body hangs from the head, yaw only, smoothed so it does not whip around with your neck
            Vector3 f = headTarget.forward; f.y = 0f;
            if (f.sqrMagnitude < 0.04f) { f = headTarget.up; f.y = 0f; if (headTarget.forward.y > 0f) f = -f; }
            if (f.sqrMagnitude > 1e-4f)
                _yaw = Mathf.LerpAngle(_yaw, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 1f - Mathf.Exp(-yawSharpness * dt));
            transform.SetPositionAndRotation(headTarget.position, Quaternion.Euler(0f, _yaw, 0f));

            // head bone pivots at the neck so the head mesh stays glued to the HMD pose
            _bones[B_HEAD].SetPositionAndRotation(headTarget.position + headTarget.rotation * NeckPos, headTarget.rotation);

            SolveArm(_arms[0], leftHandTarget);
            SolveArm(_arms[1], rightHandTarget);

            float k = 1f - Mathf.Exp(-fingerSharpness * dt);
            for (int i = 0; i < 6; i++)
            {
                Finger fg = _fingers[i];
                fg.curl += (fg.target - fg.curl) * k;
                for (int b = 0; b < fg.bones.Length; b++)
                    fg.bones[b].localRotation = Quaternion.AngleAxis(fg.maxDeg[b] * fg.curl, fg.axis);
            }

            if (_tongue != null && _tongue.gameObject.activeSelf)
                _tongue.localPosition = _tongueBase + new Vector3(0f, -0.03f * _tongueMouthDrop, 0f);
        }

        void SolveArm(Arm a, Transform target)
        {
            if (target == null) return;
            Transform sp = _bones[B_SPINE];
            Vector3 shoulder = sp.TransformPoint(Shoulder(a.side) - SpinePos);
            Vector3 to = target.TransformPoint(handPosOffset) - shoulder;
            float dist = Mathf.Max(to.magnitude, 1e-4f);
            Vector3 dir = to / dist;

            float reach = ArmL1 + ArmL2, k = 1f;
            if (dist > reach * 0.999f) k = Mathf.Min(dist / (reach * 0.999f), maxArmStretch);
            float l1 = ArmL1 * k, l2 = ArmL2 * k;
            dist = Mathf.Clamp(dist, Mathf.Abs(l1 - l2) + 0.01f, (l1 + l2) * 0.999f);

            // law of cosines: elbow bends down / back / outward
            float cosA = Mathf.Clamp((l1 * l1 + dist * dist - l2 * l2) / (2f * l1 * dist), -1f, 1f);
            float ang = Mathf.Acos(cosA);
            Vector3 pole = transform.TransformDirection(new Vector3(a.side * 0.55f, -1f, -0.8f));
            Vector3 perp = Vector3.ProjectOnPlane(pole, dir);
            perp = perp.sqrMagnitude < 1e-6f ? Vector3.Cross(dir, Vector3.right) : perp.normalized;
            Vector3 elbow = shoulder + dir * (Mathf.Cos(ang) * l1) + perp * (Mathf.Sin(ang) * l1);
            Vector3 wrist = shoulder + dir * dist;

            Vector3 d1 = (elbow - shoulder) / l1, d2 = (wrist - elbow) / l2;
            Vector3 hint = transform.up;
            a.up.SetPositionAndRotation(shoulder, Quaternion.LookRotation(d1, hint));
            a.fore.SetPositionAndRotation(elbow, Quaternion.LookRotation(d2, hint));
            a.up.localScale = new Vector3(1f, 1f, k);
            a.fore.localScale = new Vector3(1f, 1f, k);
            a.hand.SetPositionAndRotation(wrist, target.rotation * Quaternion.Euler(handRotOffset));
        }
    }
}
