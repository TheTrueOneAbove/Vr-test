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
    /// Requests the Quest microphone permission, connects to Photon, joins/creates ONE test room
    /// and spawns this player's networked avatar. Photon Voice (PunVoiceClient) follows PUN's
    /// connection automatically, so no extra voice connect code is needed.
    /// </summary>
    public class NetworkLauncher : MonoBehaviourPunCallbacks
    {
        [SerializeField] string roomName = "HorrorTestRoom";
        [SerializeField] byte maxPlayers = 6;
        [SerializeField] string gameVersion = "0.1";
        [Tooltip("Prefab in a Resources folder, e.g. Assets/Resources/NetworkAvatar.prefab")]
        [SerializeField] string avatarPrefabName = "NetworkAvatar";
        [SerializeField] float reconnectDelay = 3f;

        IEnumerator Start()
        {
            yield return null; // keeps this a valid iterator on every platform

#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Microphone))
            {
                Permission.RequestUserPermission(Permission.Microphone);
                float waited = 0f;
                while (!Permission.HasUserAuthorizedPermission(Permission.Microphone) && waited < 20f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
            }
#endif
            PhotonNetwork.AutomaticallySyncScene = false;
            PhotonNetwork.GameVersion = gameVersion;
            PhotonNetwork.SendRate = 30;
            PhotonNetwork.SerializationRate = 20;
            PhotonNetwork.ConnectUsingSettings();
        }

        public override void OnConnectedToMaster()
        {
            Debug.Log("[Net] Connected to master, joining room.");
            var opts = new RoomOptions { MaxPlayers = maxPlayers, IsVisible = true, IsOpen = true };
            PhotonNetwork.JoinOrCreateRoom(roomName, opts, TypedLobby.Default);
        }

        public override void OnJoinedRoom()
        {
            Debug.Log($"[Net] Joined '{PhotonNetwork.CurrentRoom.Name}' as actor {PhotonNetwork.LocalPlayer.ActorNumber}. " +
                      $"Players: {PhotonNetwork.CurrentRoom.PlayerCount}");
            // The avatar root stays at world origin; its children are written in world space.
            PhotonNetwork.Instantiate(avatarPrefabName, Vector3.zero, Quaternion.identity);
        }

        public override void OnJoinRoomFailed(short returnCode, string message) =>
            Debug.LogError($"[Net] Join failed {returnCode}: {message}");

        public override void OnDisconnected(DisconnectCause cause)
        {
            Debug.LogWarning($"[Net] Disconnected: {cause}");
            StartCoroutine(Reconnect());
        }

        IEnumerator Reconnect()
        {
            yield return new WaitForSeconds(reconnectDelay);
            if (!PhotonNetwork.IsConnected) PhotonNetwork.ConnectUsingSettings();
        }
    }
}
