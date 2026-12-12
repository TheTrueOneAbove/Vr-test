using System;
using System.Collections.Generic;
using System.Text;
using ExitGames.Client.Photon;
using Photon.Pun;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using Hashtable = ExitGames.Client.Photon.Hashtable;

namespace VRHorror
{
    /// <summary>
    /// The beta menu: PLAY (room code), SERVER (custom host / app ids / region) and CHEATS (open to everyone).
    /// Open/close with the LEFT MENU button (or Y). Point with the right controller, pull the trigger.
    ///
    /// Built to feel instant (Apple "Designing Fluid Interfaces" rules, see SETUP.md):
    ///  - press feedback happens on trigger DOWN, not on release
    ///  - every motion is a critically damped spring that starts from the CURRENT value, so it can be
    ///    interrupted or reversed mid-flight (open/close, hover, press)
    ///  - the panel opens out of the left hand and closes back into it (same path both ways)
    ///  - no EventSystem, no layout groups, no per-frame allocation: one canvas, fixed rects, springs only touch
    ///    transforms; text is rewritten only when it changes.
    /// Font: the OS default sans (Arial / Roboto). Colours: charcoal + orange, no gradients.
    /// </summary>
    public class BetaMenu : MonoBehaviour
    {
        struct Spring
        {
            public float x, v, t;
            public void Step(float dt, float response, float damping = 1f)
            {
                float w = 6.2831853f / response;                   // response = seconds to (mostly) arrive
                v += (-w * w * (x - t) - 2f * damping * w * v) * Mathf.Min(dt, 0.033f);
                x += v * Mathf.Min(dt, 0.033f);
            }
            public bool Settled => Mathf.Abs(x - t) < 0.0005f && Mathf.Abs(v) < 0.005f;
        }

        sealed class Btn
        {
            public int tab; public RectTransform slot, vis; public Image img; public Text txt;
            public Func<string> label; public Action click; public Spring s; public Func<bool> on; public bool accent;
            public string last; public int tabSel = -1;
        }

        static readonly Color Panel = new Color(0.07f, 0.08f, 0.09f, 0.97f);
        static readonly Color Idle = new Color(0.17f, 0.19f, 0.21f), Hot = new Color(0.27f, 0.30f, 0.33f);
        static readonly Color Accent = new Color(0.95f, 0.50f, 0.10f), AccentHot = new Color(1f, 0.62f, 0.25f);
        static readonly Color OnCol = new Color(0.20f, 0.60f, 0.34f);
        static readonly Color Ink = new Color(0.93f, 0.94f, 0.95f), Muted = new Color(0.62f, 0.66f, 0.70f);

        GorillaLocomotion _rig; Vector3 _exitPos;
        Font _font;
        Canvas _canvas; RectTransform _root; CanvasGroup _group;
        readonly GameObject[] _tabRoots = new GameObject[3];
        readonly List<Btn> _btns = new List<Btn>(48);
        Text _status, _hud;
        LineRenderer _laser;
        Spring _open;
        bool _isOpen, _trigPrev, _menuPrev, _hudBuilt;
        int _tab, _hover = -1;
        float _nextText, _nextDev;
        InputDevice _l, _r;
        Vector3 _anchorPos; Quaternion _anchorRot;
        TouchScreenKeyboard _kb; string _kbKey;
        readonly StringBuilder _sb = new StringBuilder(160);
        string _lastStatus = "", _lastHud = "";

        // cheat state
        static readonly float[] Speeds = { 1f, 1.5f, 2f, 3f, 5f };
        int _speedIdx; bool _lowG, _bounce, _god, _tongue; int _dentCycle;

        public void Init(GorillaLocomotion rig, Vector3 exitPos)
        {
            _rig = rig; _exitPos = exitPos;
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Arial", "Helvetica", "Roboto", "sans-serif" }, 48);
            BuildPanel();
            BuildHud();
            _laser = new GameObject("Laser").AddComponent<LineRenderer>();
            _laser.transform.SetParent(transform, false);
            _laser.positionCount = 2; _laser.startWidth = _laser.endWidth = 0.004f;
            _laser.material = new Material(Shader.Find("Unlit/Color")) { color = Accent };
            _laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; _laser.enabled = false;
            _canvas.enabled = false;
            Invoke(nameof(OpenFirst), 2f);
        }

        void OpenFirst() { if (!_isOpen) SetOpen(true); }

        // ================================================================ UI construction
        Text MakeText(Transform parent, string s, int size, TextAnchor a, Color c)
        {
            var go = new GameObject("t", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = _font; t.fontSize = size; t.alignment = a; t.color = c; t.text = s;
            t.raycastTarget = false; t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
            var rt = t.rectTransform; rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            return t;
        }

        RectTransform Rect(string n, Transform parent, float x, float y, float w, float h)
        {
            var rt = new GameObject(n, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = new Vector2(x, y); rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        Btn Add(int tab, float x, float y, float w, float h, Func<string> label, Action click, Func<bool> on = null, bool accent = false)
        {
            var b = new Btn { tab = tab, label = label, click = click, on = on, accent = accent };
            Transform parent = tab < 0 ? _root : _tabRoots[tab].transform;
            b.slot = Rect("slot", parent, x, y, w, h);                          // fixed hit area, never scaled
            b.vis = Rect("vis", b.slot, 0, 0, w, h);                            // visual, springs scale this
            b.img = b.vis.gameObject.AddComponent<Image>(); b.img.raycastTarget = false;
            b.txt = MakeText(b.vis, "", h > 80 ? 34 : 28, TextAnchor.MiddleCenter, Ink);
            b.s = new Spring { x = 1f, t = 1f };
            _btns.Add(b);
            b.txt.text = b.last = label();
            Paint(b, false);
            return b;
        }

        void Paint(Btn b, bool hot)
        {
            bool sel = b.tabSel >= 0 && b.tabSel == _tab;
            Color c = sel || b.accent ? (hot ? AccentHot : Accent) : (b.on != null && b.on()) ? (hot ? OnCol * 1.25f : OnCol) : (hot ? Hot : Idle);
            if (b.img.color != c) b.img.color = c;
            b.txt.color = (sel || b.accent || (b.on != null && b.on())) ? Color.black : Ink;
        }

        void BuildPanel()
        {
            var go = new GameObject("MenuCanvas");
            go.transform.SetParent(transform, false);
            _canvas = go.AddComponent<Canvas>(); _canvas.renderMode = RenderMode.WorldSpace;
            var cs = go.AddComponent<CanvasScaler>(); cs.dynamicPixelsPerUnit = 2.5f;
            _group = go.AddComponent<CanvasGroup>(); _group.blocksRaycasts = false;
            _root = go.GetComponent<RectTransform>(); _root.sizeDelta = new Vector2(880, 600);
            go.transform.localScale = Vector3.one * 0.001f;

            var bg = new GameObject("bg", typeof(RectTransform)).AddComponent<Image>();
            bg.transform.SetParent(_root, false); bg.color = Panel; bg.raycastTarget = false;
            bg.rectTransform.anchorMin = Vector2.zero; bg.rectTransform.anchorMax = Vector2.one; bg.rectTransform.offsetMin = bg.rectTransform.offsetMax = Vector2.zero;
            var bar = new GameObject("bar", typeof(RectTransform)).AddComponent<Image>();   // thin accent line, flat colour
            bar.transform.SetParent(_root, false); bar.color = Accent; bar.raycastTarget = false;
            bar.rectTransform.anchoredPosition = new Vector2(0, 288); bar.rectTransform.sizeDelta = new Vector2(880, 12);

            for (int i = 0; i < 3; i++)
            {
                _tabRoots[i] = new GameObject("tab" + i, typeof(RectTransform));
                _tabRoots[i].transform.SetParent(_root, false);
                var rt = (RectTransform)_tabRoots[i].transform; rt.sizeDelta = Vector2.zero;
            }

            // header + tabs (always visible). The first three buttons MUST be the tabs.
            string[] names = { "PLAY", "SERVER", "CHEATS" };
            for (int i = 0; i < 3; i++) { int ti = i; Add(-1, -290 + i * 290, 218, 270, 64, () => names[ti], () => SetTab(ti)).tabSel = ti; }
            var title = MakeText(_root, "VR HORROR  BETA", 30, TextAnchor.UpperLeft, Ink);
            title.rectTransform.offsetMin = new Vector2(30, 0); title.rectTransform.offsetMax = new Vector2(0, -22);
            _status = MakeText(_root, "", 22, TextAnchor.UpperRight, Muted);
            _status.rectTransform.offsetMin = Vector2.zero; _status.rectTransform.offsetMax = new Vector2(-30, -24);

            BuildPlay(); BuildServer(); BuildCheats();
            SetTab(0);
        }

        void Hint(int tab, string s, float y)
        {
            var t = MakeText(_tabRoots[tab].transform, s, 22, TextAnchor.MiddleCenter, Muted);
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            t.rectTransform.anchoredPosition = new Vector2(0, y); t.rectTransform.sizeDelta = new Vector2(800, 60);
        }

        string Code() => NetworkLauncher.Get("code", "1234");
        void StepCode(int d) { int c; int.TryParse(Code(), out c); NetworkLauncher.Set("code", (((c + d) % 10000 + 10000) % 10000).ToString("0000")); }

        void BuildPlay()
        {
            Add(0, -190, 120, 110, 90, () => "-", () => StepCode(-1));
            Add(0, 0, 120, 250, 90, () => "ROOM " + Code(), () => NetworkLauncher.Set("code", UnityEngine.Random.Range(0, 10000).ToString("0000")));
            Add(0, 190, 120, 110, 90, () => "+", () => StepCode(1));
            Add(0, 0, 10, 600, 100, () => "JOIN / CREATE ROOM", () => NetworkLauncher.Instance.Connect(Code()), null, true);
            Add(0, -150, -100, 290, 80, () => "LEAVE", () => NetworkLauncher.Instance.Leave());
            Add(0, 150, -100, 290, 80, () => "START ROUND", () => Cheat(1));
            Hint(0, "Friends use the same ROOM code.  Tap the code for a random one.\nLeft MENU button (or Y) opens / closes this panel.", -200);
        }

        void BuildServer()
        {
            Add(1, 0, 130, 700, 66, () => "REGION   " + (NetworkLauncher.Get("region") == "" ? "best" : NetworkLauncher.Get("region")), CycleRegion);
            Field(1, 50, "HOST", "host", "Photon Cloud", TouchScreenKeyboardType.URL);
            Field(1, -30, "PORT", "port", "5055", TouchScreenKeyboardType.NumberPad);
            Field(1, -110, "APP ID", "appId", "from PhotonServerSettings", TouchScreenKeyboardType.Default);
            Field(1, -190, "VOICE ID", "voiceId", "from PhotonServerSettings", TouchScreenKeyboardType.Default);
            Add(1, 0, -255, 700, 66, () => "APPLY + RECONNECT", () => NetworkLauncher.Instance.Connect(Code()), null, true);
        }

        void Field(int tab, float y, string name, string key, string empty, TouchScreenKeyboardType type)
        {
            Add(tab, 0, y, 700, 66, () => { string v = NetworkLauncher.Get(key); return name + "   " + (v.Length == 0 ? empty : v.Length > 24 ? v.Substring(0, 24) + "..." : v); },
                () => { _kbKey = key; _kb = TouchScreenKeyboard.Open(NetworkLauncher.Get(key), type); });
        }

        void CycleRegion()
        {
            int i = Array.IndexOf(NetworkLauncher.Regions, NetworkLauncher.Get("region"));
            NetworkLauncher.Set("region", NetworkLauncher.Regions[(i + 1) % NetworkLauncher.Regions.Length]);
        }

        void BuildCheats()
        {
            float[] ys = { 160, 94, 28, -38, -104, -170, -236 };
            const float cx = 215f, w = 410f, h = 58f;
            void L(int row, Func<string> label, Action a, Func<bool> on = null) => Add(2, -cx, ys[row], w, h, label, a, on);
            void R(int row, Func<string> label, Action a, Func<bool> on = null) => Add(2, cx, ys[row], w, h, label, a, on);

            L(0, () => "SPEED  x" + Speeds[_speedIdx], () => { _speedIdx = (_speedIdx + 1) % Speeds.Length; _rig.CheatSpeed = Speeds[_speedIdx]; }, () => _speedIdx > 0);
            R(0, () => "LOW GRAVITY", () => { _lowG = !_lowG; _rig.GravityScale = _lowG ? 0.35f : 1f; }, () => _lowG);
            L(1, () => "SUPER BOUNCE", () => { _bounce = !_bounce; _rig.Bounce = _bounce ? 0.9f : 0.15f; }, () => _bounce);
            R(1, () => "GOD MODE", () => { _god = !_god; if (PhotonNetwork.IsConnected) PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { { "god", _god } }); }, () => _god);
            L(2, () => "START ROUND", () => Cheat(1));
            R(2, () => "SOLO START (no monster)", () => Cheat(2));
            L(3, () => "I AM THE MONSTER", () => Cheat(3));
            R(3, () => "END ROUND", () => Cheat(4));
            L(4, () => "COLLECT ALL ITEMS", () => Cheat(5));
            R(4, () => "+60 SECONDS", () => Cheat(6));
            L(5, () => "TELEPORT TO EXIT", () => _rig.TeleportTo(_exitPos, 0f));
            R(5, () => "GOOFY TONGUE", () => { _tongue = !_tongue; var vms = NetworkAvatar.Local ? NetworkAvatar.Local.GetComponent<VoiceMouthSync>() : null; if (vms) vms.SetGoofyTongue(_tongue); }, () => _tongue);
            L(6, () => "DENT + WOUND TEST", DentTest);
            R(6, () => "CLEAR DAMAGE", () => { var b = Body(); if (b) b.ResetDamage(); });
        }

        BearApeSurvivorBuilder Body() => NetworkAvatar.Local ? NetworkAvatar.Local.GetComponentInChildren<BearApeSurvivorBuilder>() : null;

        void DentTest()
        {
            var b = Body(); if (b == null) return;
            Transform[] pts = { b.HeadSocket, b.ChestSocket, b.BackSocket };
            b.ApplyHit(pts[_dentCycle++ % 3].position, 0.8f);
        }

        void Cheat(int cmd) { var m = AsymmetricGameManager.Instance; if (m != null && PhotonNetwork.InRoom) m.Cheat(cmd); }

        void BuildHud()
        {
            var go = new GameObject("WristHud");
            go.transform.SetParent(_rig.LeftHand, false);
            go.transform.localPosition = new Vector3(0f, 0.05f, 0.02f);
            go.transform.localRotation = Quaternion.Euler(70f, 0f, 0f);
            go.transform.localScale = Vector3.one * 0.0006f;
            var c = go.AddComponent<Canvas>(); c.renderMode = RenderMode.WorldSpace;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            var rt = go.GetComponent<RectTransform>(); rt.sizeDelta = new Vector2(340, 170);
            var bg = new GameObject("bg", typeof(RectTransform)).AddComponent<Image>();
            bg.transform.SetParent(rt, false); bg.color = new Color(0.07f, 0.08f, 0.09f, 0.85f); bg.raycastTarget = false;
            bg.rectTransform.anchorMin = Vector2.zero; bg.rectTransform.anchorMax = Vector2.one; bg.rectTransform.offsetMin = bg.rectTransform.offsetMax = Vector2.zero;
            _hud = MakeText(rt, "", 34, TextAnchor.MiddleCenter, Ink);
            _hudBuilt = true;
        }

        // ================================================================ runtime
        void SetTab(int i)
        {
            _tab = i;
            for (int k = 0; k < 3; k++) _tabRoots[k].SetActive(k == i);
            for (int k = 0; k < 3; k++) Paint(_btns[k], false);
            _nextText = 0f;
        }

        void SetOpen(bool open)
        {
            if (open == _isOpen) return;
            _isOpen = open; _open.t = open ? 1f : 0f;
            if (open)
            {
                _canvas.enabled = true; _laser.enabled = true;
                Transform h = _rig.Head;
                Vector3 f = h.forward; f.y = 0f; f = f.sqrMagnitude < 1e-3f ? Vector3.forward : f.normalized;
                _anchorPos = h.position + f * 1.0f + Vector3.down * 0.12f;
                _anchorRot = Quaternion.LookRotation(f, Vector3.up);        // canvas +Z away from the player
            }
        }

        void Update()
        {
            if (_rig == null) return;
            float dt = Time.unscaledDeltaTime;
            if (Time.unscaledTime > _nextDev)
            {
                _nextDev = Time.unscaledTime + 1f;
                if (!_l.isValid) _l = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                if (!_r.isValid) _r = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            }

            bool menu = false, trig = false, t;
            if (_l.isValid)
            {
                if (_l.TryGetFeatureValue(CommonUsages.menuButton, out t)) menu |= t;
                if (_l.TryGetFeatureValue(CommonUsages.secondaryButton, out t)) menu |= t;
            }
            if (_r.isValid && _r.TryGetFeatureValue(CommonUsages.triggerButton, out t)) trig = t;
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKey(KeyCode.M)) menu = true;
#endif
            if (menu && !_menuPrev) SetOpen(!_isOpen);
            _menuPrev = menu;

            if (_kb != null && _kb.status != TouchScreenKeyboard.Status.Visible)
            {
                if (_kb.status == TouchScreenKeyboard.Status.Done) NetworkLauncher.Set(_kbKey, _kb.text.Trim());
                _kb = null; _nextText = 0f;
            }

            _open.Step(dt, 0.30f);
            if (_canvas.enabled)
            {
                float s = Mathf.Clamp01(_open.x);
                Vector3 from = _rig.LeftHand.position;                      // opens out of / closes into the left hand
                _root.position = Vector3.LerpUnclamped(from, _anchorPos, _open.x);
                _root.rotation = _anchorRot;
                _root.localScale = Vector3.one * (0.001f * Mathf.LerpUnclamped(0.15f, 1f, _open.x));
                _group.alpha = Mathf.Clamp01(s * 1.6f);
                if (!_isOpen && _open.Settled) { _canvas.enabled = false; _laser.enabled = false; }
            }

            if (_isOpen && _canvas.enabled) Interact(dt, trig); else _hover = -1;
            _trigPrev = trig;

            if (Time.unscaledTime >= _nextText) { _nextText = Time.unscaledTime + 0.2f; RefreshText(); }
        }

        void Interact(float dt, bool trig)
        {
            Transform hand = _rig.RightHand;
            Vector3 o = hand.position, d = hand.forward;
            var plane = new Plane(-_root.forward, _root.position);
            var ray = new Ray(o, d);
            Vector3 end = o + d * 2f;
            int hover = -1;
            if (plane.Raycast(ray, out float enter) && enter > 0f && enter < 3f)
            {
                Vector3 hit = ray.GetPoint(enter); end = hit;
                for (int i = 0; i < _btns.Count; i++)
                {
                    Btn b = _btns[i];
                    if (b.tab >= 0 && b.tab != _tab) continue;
                    Vector3 lp = b.slot.InverseTransformPoint(hit);
                    if (b.slot.rect.Contains(new Vector2(lp.x, lp.y))) { hover = i; break; }
                }
            }
            _laser.SetPosition(0, o); _laser.SetPosition(1, end);

            if (hover != _hover)
            {
                if (_hover >= 0) Paint(_btns[_hover], false);
                if (hover >= 0) { Paint(_btns[hover], true); Haptic(0.08f); }
                _hover = hover;
            }
            if (trig && !_trigPrev && hover >= 0)                            // pointer DOWN: feedback + action immediately
            {
                Btn b = _btns[hover];
                b.s.x = Mathf.Min(b.s.x, 0.95f);
                Haptic(0.3f);
                b.click();
                _nextText = 0f;
                for (int i = 0; i < _btns.Count; i++) if (_btns[i].tab < 0 || _btns[i].tab == _tab) Paint(_btns[i], i == hover);
            }

            for (int i = 0; i < _btns.Count; i++)
            {
                Btn b = _btns[i];
                if (b.tab >= 0 && b.tab != _tab) continue;
                b.s.t = i == hover ? (trig ? 0.95f : 1.04f) : 1f;
                if (b.s.Settled && Mathf.Approximately(b.s.x, b.s.t)) continue;
                b.s.Step(dt, 0.12f);
                b.vis.localScale = new Vector3(b.s.x, b.s.x, 1f);
            }
        }

        void Haptic(float amp)
        {
            if (_r.isValid && _r.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse) _r.SendHapticImpulse(0, amp, 0.03f);
        }

        void RefreshText()
        {
            for (int i = 0; i < _btns.Count; i++)
            {
                Btn b = _btns[i];
                if (b.tab >= 0 && b.tab != _tab) continue;
                string s = b.label();
                if (s != b.last) { b.last = s; b.txt.text = s; }
                if (b.tab >= 0 || i < 3) Paint(b, i == _hover);
            }

            var m = AsymmetricGameManager.Instance;
            var nl = NetworkLauncher.Instance;
            _sb.Clear().Append(nl != null ? nl.Status : "Offline");
            if (PhotonNetwork.InRoom) _sb.Append("  |  ").Append(PhotonNetwork.CurrentRoom.PlayerCount).Append(" players");
            if (_status.text != (_lastStatus = _sb.ToString())) _status.text = _lastStatus;

            if (!_hudBuilt) return;
            _sb.Clear();
            if (m == null || !PhotonNetwork.InRoom) _sb.Append("OFFLINE\nopen menu: Y");
            else switch (m.State)
                {
                    case RoundState.Waiting: _sb.Append("WAITING ").Append(PhotonNetwork.CurrentRoom.PlayerCount).Append('/').Append(m.MinPlayers); break;
                    case RoundState.Playing:
                        int me = m.LocalActor;
                        _sb.Append(!m.IsParticipant(me) ? "SPECTATOR" : m.LocalIsMonster ? "<color=#ff4030>MONSTER</color>" : m.IsCaught(me) ? "CAUGHT" : m.IsEscaped(me) ? "ESCAPED" : "RUNNER").Append('\n');
                        if (m.ExitUnlocked) _sb.Append("<color=#60e080>EXIT OPEN</color>"); else _sb.Append("ITEMS ").Append(m.ItemsCollected).Append('/').Append(m.ItemsRequired);
                        int tl = Mathf.CeilToInt((float)m.TimeRemaining);
                        _sb.Append('\n').Append(tl / 60).Append(':').Append((tl % 60).ToString("00"));
                        break;
                    default: _sb.Append(m.Result == RoundResult.RunnersWin ? "RUNNERS ESCAPED" : "MONSTER WINS"); break;
                }
            if (_hud.text != (_lastHud = _sb.ToString())) _hud.text = _lastHud;
        }
    }
}
