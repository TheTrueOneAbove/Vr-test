using System.Collections;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace VRHorror
{
    /// <summary>
    /// Connect / join / leave, driven by the in-game menu. Settings live in PlayerPrefs ("srv.*"):
    ///  host/port  -> your own Photon Server (blank = Photon Cloud)     appId / voiceId -> your Photon apps
    ///  region     -> fixed Photon Cloud region (blank = best)           room code      -> "BETA-&lt;code&gt;"
    /// </summary>
    public class NetworkLauncher : MonoBehaviourPunCallbacks
    {
        public static NetworkLauncher Instance { get; private set; }
        public static readonly string[] Regions = { "", "us", "usw", "eu", "asia", "jp", "au", "sa", "kr", "in", "cae", "ru", "rue", "za" };

        [SerializeField] byte maxPlayers = 8;
        [SerializeField] string avatarPrefabName = "BearApeAvatar";

        public string Status { get; private set; } = "Offline";
        string _room = "BETA-1234";
        bool _connecting;

        void Awake() { Instance = this; }

        public static string Get(string k, string d = "") => PlayerPrefs.GetString("srv." + k, d);
        public static void Set(string k, string v) { PlayerPrefs.SetString("srv." + k, v); PlayerPrefs.Save(); }

        /// <summary>Join or create "BETA-code". Reconnects if the server settings changed.</summary>
        public void Connect(string code)
        {
            _room = "BETA-" + code;
            if (_connecting) return;
            StartCoroutine(Run());
        }

        public void Leave() { if (PhotonNetwork.IsConnected) PhotonNetwork.Disconnect(); Status = "Offline"; }

        IEnumerator Run()
        {
            _connecting = true;
            Status = "Starting...";
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Microphone))
            {
                Permission.RequestUserPermission(Permission.Microphone);
                for (float w = 0f; !Permission.HasUserAuthorizedPermission(Permission.Microphone) && w < 20f; w += Time.unscaledDeltaTime) yield return null;
            }
#endif
            if (PhotonNetwork.IsConnected) { PhotonNetwork.Disconnect(); while (PhotonNetwork.IsConnected) yield return null; }

            var s = PhotonNetwork.PhotonServerSettings.AppSettings;
            string host = Get("host");
            if (host.Length > 0)
            {
                s.UseNameServer = false; s.Server = host;
                int.TryParse(Get("port", "5055"), out int port); s.Port = port > 0 ? port : 5055;
            }
            else { s.UseNameServer = true; s.Server = null; s.Port = 0; }
            if (Get("appId").Length > 0) s.AppIdRealtime = Get("appId");
            if (Get("voiceId").Length > 0) s.AppIdVoice = Get("voiceId");
            s.FixedRegion = Get("region");

            PhotonNetwork.AutomaticallySyncScene = false;
            PhotonNetwork.GameVersion = Application.version;
            PhotonNetwork.SendRate = 30;
            PhotonNetwork.SerializationRate = 20;
            Status = "Connecting...";
            if (!PhotonNetwork.ConnectUsingSettings()) Status = "Connect failed (check App Id)";
            _connecting = false;
        }

        public override void OnConnectedToMaster()
        {
            Status = "Joining " + _room;
            PhotonNetwork.JoinOrCreateRoom(_room, new RoomOptions { MaxPlayers = maxPlayers }, TypedLobby.Default);
        }

        public override void OnJoinedRoom()
        {
            Status = "In " + _room;
            PhotonNetwork.Instantiate(avatarPrefabName, Vector3.zero, Quaternion.identity);
        }

        public override void OnJoinRoomFailed(short code, string msg) { Status = "Join failed: " + msg; }
        public override void OnDisconnected(DisconnectCause cause) { Status = "Offline (" + cause + ")"; }
    }
}
