using System;
using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using Hashtable = ExitGames.Client.Photon.Hashtable;

namespace VRHorror
{
    public enum RoundState { Waiting = 0, Playing = 1, Ended = 2 }
    public enum RoleType { Runner = 0, Monster = 1 }
    public enum RoundResult { None = 0, RunnersWin = 1, MonsterWins = 2 }

    /// <summary>
    /// Authoritative round logic, run by the MasterClient. ALL shared state lives in Photon ROOM custom
    /// properties, so late joiners and master switches just work. Clients never write state directly:
    /// they send RPCs to the master, which validates and then writes the properties.
    ///
    /// Needs a PhotonView on the same GameObject (scene object, auto view ID).
    ///
    /// Flow:  Waiting --(minPlayers present for startDelay s)--> Playing
    ///        Playing --(every runner caught/escaped, timer ends, or monster leaves)--> Ended
    ///        Ended   --(intermission s)--> Waiting
    /// Result: RunnersWin if at least one runner escaped, otherwise MonsterWins
    ///         (monster leaving = RunnersWin).
    /// </summary>
    [RequireComponent(typeof(PhotonView))]
    public class AsymmetricGameManager : MonoBehaviourPunCallbacks
    {
        public static AsymmetricGameManager Instance { get; private set; }

        [Header("Rules")]
        [SerializeField, Min(2)] int minPlayers = 2;
        [SerializeField, Min(0f)] float startDelay = 5f;
        [Tooltip("[X] items runners must collect to unlock the exit. Max 63.")]
        [SerializeField, Range(1, 63)] int itemsRequired = 5;
        [SerializeField, Min(10f)] float roundSeconds = 240f;
        [SerializeField, Min(1f)] float intermission = 10f;
        [Tooltip("Master rejects a tag if monster and victim heads are further apart than this (anti-cheat/lag slack).")]
        [SerializeField] float maxTagDistance = 4f;

        [Header("Beta")]
        [Tooltip("Beta build: everyone can use the cheat menu. Master ignores cheat RPCs when off.")]
        [SerializeField] bool allowCheats = true;

        [Header("Spawns")]
        [SerializeField] Transform[] runnerSpawns;
        [SerializeField] Transform monsterSpawn;

        // ---- room property keys ----
        const string K_STATE = "st", K_MONSTER = "mo", K_NEED = "nd", K_MASK = "mk", K_CAUGHT = "cg",
                     K_ESCAPED = "es", K_PARTS = "pt", K_END = "en", K_ROUND = "rd", K_RESULT = "rs";
        static readonly int[] NoInts = new int[0];

        /// <summary>Anything in the shared state changed (state, monster, items, caught, escaped...).</summary>
        public event Action Changed;
        /// <summary>A new round just began (teleport to spawn).</summary>
        public event Action RoundStarted;
        public event Action<RoundResult> RoundEnded;

        // ---- reads (valid on every client) ----
        public RoundState State => (RoundState)Get(K_STATE, 0);
        public int MonsterActor => Get(K_MONSTER, -1);
        public int ItemsRequired => Get(K_NEED, itemsRequired);
        public long CollectedMask => Get(K_MASK, 0L);
        public int ItemsCollected => PopCount(CollectedMask);
        public bool ExitUnlocked => State == RoundState.Playing && ItemsCollected >= ItemsRequired;
        public RoundResult Result => (RoundResult)Get(K_RESULT, 0);
        public int MinPlayers => minPlayers;
        public double TimeRemaining => State == RoundState.Playing
            ? Math.Max(0.0, Get(K_END, 0.0) - PhotonNetwork.Time) : 0.0;

        int[] Caught => Get(K_CAUGHT, NoInts);
        int[] Escaped => Get(K_ESCAPED, NoInts);
        int[] Participants => Get(K_PARTS, NoInts);

        public int LocalActor => PhotonNetwork.LocalPlayer != null ? PhotonNetwork.LocalPlayer.ActorNumber : -1;
        public bool IsItemCollected(int index) => (CollectedMask & (1L << index)) != 0;
        public bool IsParticipant(int actor) => Array.IndexOf(Participants, actor) >= 0;
        public bool IsCaught(int actor) => Array.IndexOf(Caught, actor) >= 0;
        public bool IsEscaped(int actor) => Array.IndexOf(Escaped, actor) >= 0;
        public int EscapedCount => Escaped.Length;
        public int CaughtCount => Caught.Length;

        public RoleType GetRole(int actor) =>
            State != RoundState.Waiting && actor == MonsterActor ? RoleType.Monster : RoleType.Runner;

        /// <summary>Runner of the current round who is neither caught nor escaped.</summary>
        public bool IsActiveRunner(int actor) =>
            State == RoundState.Playing && IsParticipant(actor) && actor != MonsterActor
            && !IsCaught(actor) && !IsEscaped(actor);

        public bool LocalIsActiveRunner => IsActiveRunner(LocalActor);
        public bool LocalIsMonster =>
            State == RoundState.Playing && IsParticipant(LocalActor) && LocalActor == MonsterActor;

        public bool TryGetSpawn(int actor, out Vector3 position, out float yaw)
        {
            position = Vector3.zero; yaw = 0f;
            Transform t = null;
            if (actor == MonsterActor) t = monsterSpawn;
            else if (runnerSpawns != null && runnerSpawns.Length > 0)
                t = runnerSpawns[Mathf.Max(0, Array.IndexOf(Participants, actor)) % runnerSpawns.Length];
            if (t == null) return false;
            position = t.position; yaw = t.eulerAngles.y;
            return true;
        }

        // ---- client -> master requests ----
        public void RequestCollect(int itemIndex) =>
            photonView.RPC(nameof(RPC_RequestCollect), RpcTarget.MasterClient, itemIndex);
        public void RequestTag(int victimActor) =>
            photonView.RPC(nameof(RPC_RequestTag), RpcTarget.MasterClient, victimActor);
        public void RequestEscape() =>
            photonView.RPC(nameof(RPC_RequestEscape), RpcTarget.MasterClient);

        // ---------------------------------------------------------------- lifecycle
        // poll cache
        int _pState = -1, _pRound = -1, _pMonster = -2, _pItems = -1, _pCaught = -1, _pEscaped = -1, _pResult = -1;
        // master timers
        RoundState? _masterSeen;
        float _stateSeenAt, _waitStart = -1f;

        void Awake() => Instance = this;
        public override void OnDisable() { base.OnDisable(); if (Instance == this) Instance = null; }
        public override void OnEnable() { base.OnEnable(); Instance = this; }

        public override void OnMasterClientSwitched(Player newMasterClient) { _masterSeen = null; _waitStart = -1f; }
        public override void OnLeftRoom() { _pState = _pRound = _pItems = _pCaught = _pEscaped = _pResult = -1; _pMonster = -2; }

        void Update()
        {
            if (!PhotonNetwork.InRoom) return;
            Poll();
            if (PhotonNetwork.IsMasterClient) MasterTick();
        }

        void Poll()
        {
            int st = (int)State, rd = Get(K_ROUND, 0), mo = MonsterActor, it = ItemsCollected,
                cg = Caught.Length, es = Escaped.Length, rs = (int)Result;
            bool changed = st != _pState || rd != _pRound || mo != _pMonster || it != _pItems
                        || cg != _pCaught || es != _pEscaped || rs != _pResult;
            if (!changed) return;

            bool newRound = st == (int)RoundState.Playing && rd != _pRound;
            bool justEnded = st == (int)RoundState.Ended && _pState != st;
            _pState = st; _pRound = rd; _pMonster = mo; _pItems = it; _pCaught = cg; _pEscaped = es; _pResult = rs;

            Changed?.Invoke();
            if (newRound) RoundStarted?.Invoke();
            if (justEnded) RoundEnded?.Invoke((RoundResult)rs);
        }

        // ---------------------------------------------------------------- master logic
        void MasterTick()
        {
            RoundState s = State;
            if (_masterSeen != s) { _masterSeen = s; _stateSeenAt = Time.time; _waitStart = -1f; }

            switch (s)
            {
                case RoundState.Waiting:
                    if (PhotonNetwork.CurrentRoom.PlayerCount >= minPlayers)
                    {
                        if (_waitStart < 0f) _waitStart = Time.time;
                        else if (Time.time - _waitStart >= startDelay) StartRound();
                    }
                    else _waitStart = -1f;
                    break;

                case RoundState.Playing:
                    if (MonsterActor > 0 && !PhotonNetwork.CurrentRoom.Players.ContainsKey(MonsterActor))
                        EndRound(RoundResult.RunnersWin);                       // monster left (0 = solo test, no monster)
                    else if (PhotonNetwork.Time >= Get(K_END, 0.0) || CountActiveRunners() == 0)
                        EndRound(EscapedCount > 0 ? RoundResult.RunnersWin : RoundResult.MonsterWins);
                    break;

                case RoundState.Ended:
                    if (Time.time - _stateSeenAt >= intermission) ResetToWaiting();
                    break;
            }
        }

        int CountActiveRunners()
        {
            int n = 0;
            foreach (int a in Participants)
                if (PhotonNetwork.CurrentRoom.Players.ContainsKey(a) && IsActiveRunner(a)) n++;
            return n;
        }

        // forcedMonster: -1 random, 0 none (solo test), >0 that actor. force skips the minPlayers check.
        void StartRound(int forcedMonster = -1, bool force = false)
        {
            Player[] players = PhotonNetwork.PlayerList;
            if (!force && players.Length < minPlayers) return;

            int[] parts = new int[players.Length];
            for (int i = 0; i < players.Length; i++) parts[i] = players[i].ActorNumber;
            int monster = forcedMonster >= 0 ? forcedMonster : parts[UnityEngine.Random.Range(0, parts.Length)];

            PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable
            {
                { K_STATE, (int)RoundState.Playing },
                { K_MONSTER, monster },
                { K_NEED, itemsRequired },
                { K_MASK, 0L },
                { K_CAUGHT, new int[0] },
                { K_ESCAPED, new int[0] },
                { K_PARTS, parts },
                { K_END, PhotonNetwork.Time + roundSeconds },
                { K_ROUND, Get(K_ROUND, 0) + 1 },
                { K_RESULT, (int)RoundResult.None },
            });
            Debug.Log($"[Game] Round start. Monster = actor {monster}, players = {parts.Length}");
        }

        void EndRound(RoundResult result)
        {
            PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable
            {
                { K_STATE, (int)RoundState.Ended },
                { K_RESULT, (int)result },
            });
            Debug.Log($"[Game] Round end: {result}");
        }

        void ResetToWaiting()
        {
            PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable
            {
                { K_STATE, (int)RoundState.Waiting },
                { K_MONSTER, -1 },
                { K_MASK, 0L },
                { K_CAUGHT, new int[0] },
                { K_ESCAPED, new int[0] },
                { K_PARTS, new int[0] },
                { K_RESULT, (int)RoundResult.None },
            });
        }

        // ---------------------------------------------------------------- RPCs (master validates)
        [PunRPC]
        void RPC_RequestCollect(int itemIndex, PhotonMessageInfo info)
        {
            if (!PhotonNetwork.IsMasterClient || info.Sender == null) return;
            if (State != RoundState.Playing || itemIndex < 0 || itemIndex > 62) return;
            if (!IsActiveRunner(info.Sender.ActorNumber)) return;

            long bit = 1L << itemIndex;
            long mask = CollectedMask;
            if ((mask & bit) != 0) return; // already taken -> no double counting
            PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { K_MASK, mask | bit } });
        }

        [PunRPC]
        void RPC_RequestTag(int victim, PhotonMessageInfo info)
        {
            if (!PhotonNetwork.IsMasterClient || info.Sender == null) return;
            if (State != RoundState.Playing) return;
            if (info.Sender.ActorNumber != MonsterActor) return;
            if (!IsActiveRunner(victim)) return;
            var vp = PhotonNetwork.CurrentRoom.GetPlayer(victim);
            if (vp != null && vp.CustomProperties.TryGetValue("god", out object god) && god is bool g && g) return; // cheat: god mode

            if (NetworkAvatar.TryGet(info.Sender.ActorNumber, out var m) && NetworkAvatar.TryGet(victim, out var v)
                && Vector3.Distance(m.Head.position, v.Head.position) > maxTagDistance) return;

            var list = new List<int>(Caught) { victim };
            PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { K_CAUGHT, list.ToArray() } });
            photonView.RPC(nameof(RPC_CaughtFx), RpcTarget.All, victim);
        }

        [PunRPC]
        void RPC_RequestEscape(PhotonMessageInfo info)
        {
            if (!PhotonNetwork.IsMasterClient || info.Sender == null) return;
            int a = info.Sender.ActorNumber;
            if (!ExitUnlocked || !IsActiveRunner(a)) return;

            var list = new List<int>(Escaped) { a };
            PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { K_ESCAPED, list.ToArray() } });
        }

        // ---- beta cheats: 1 start (random monster)  2 start solo (no monster)  3 make me the monster
        //      4 end round  5 collect all items  6 +60 s
        public bool AllowCheats => allowCheats;
        public void Cheat(int cmd) { if (allowCheats) photonView.RPC(nameof(RPC_Cheat), RpcTarget.MasterClient, cmd); }

        [PunRPC]
        void RPC_Cheat(int cmd, PhotonMessageInfo info)
        {
            if (!PhotonNetwork.IsMasterClient || !allowCheats || info.Sender == null) return;
            bool playing = State == RoundState.Playing;
            switch (cmd)
            {
                case 1: if (!playing) StartRound(-1, true); break;
                case 2: if (!playing) StartRound(0, true); break;
                case 3: StartRound(info.Sender.ActorNumber, true); break;
                case 4: if (playing) EndRound(EscapedCount > 0 ? RoundResult.RunnersWin : RoundResult.MonsterWins); break;
                case 5: if (playing) PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { K_MASK, (1L << ItemsRequired) - 1 } }); break;
                case 6: if (playing) PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { K_END, Get(K_END, 0.0) + 60.0 } }); break;
            }
        }

        [PunRPC]
        void RPC_CaughtFx(int victim)
        {
            if (NetworkAvatar.TryGet(victim, out var a)) a.PlayScream();
        }

        // ---------------------------------------------------------------- helpers
        static T Get<T>(string key, T fallback)
        {
            var room = PhotonNetwork.CurrentRoom;
            if (room == null) return fallback;
            return room.CustomProperties.TryGetValue(key, out object o) && o is T t ? t : fallback;
        }

        static int PopCount(long v)
        {
            int c = 0;
            while (v != 0) { v &= v - 1; c++; }
            return c;
        }
    }
}
