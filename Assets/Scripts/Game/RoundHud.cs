using TMPro;
using UnityEngine;

namespace VRHorror
{
    /// <summary>Tiny debug/gameplay HUD: role, items, timer, result. Put a world-space TMP text in front of the camera.</summary>
    public class RoundHud : MonoBehaviour
    {
        [SerializeField] TMP_Text text;
        float _next;

        void Update()
        {
            if (text == null || Time.time < _next) return;
            _next = Time.time + 0.2f;

            var m = AsymmetricGameManager.Instance;
            if (m == null || !Photon.Pun.PhotonNetwork.InRoom) { text.text = "Connecting..."; return; }

            switch (m.State)
            {
                case RoundState.Waiting:
                    text.text = $"Waiting for players\n{Photon.Pun.PhotonNetwork.CurrentRoom.PlayerCount}/{m.MinPlayers}";
                    break;
                case RoundState.Playing:
                    int me = m.LocalActor;
                    string role = !m.IsParticipant(me) ? "SPECTATOR"
                                : m.LocalIsMonster ? "<color=red>MONSTER</color>"
                                : m.IsCaught(me) ? "CAUGHT"
                                : m.IsEscaped(me) ? "ESCAPED" : "RUNNER";
                    int t = Mathf.CeilToInt((float)m.TimeRemaining);
                    string exit = m.ExitUnlocked ? "<color=green>EXIT OPEN - RUN!</color>" : $"Items {m.ItemsCollected}/{m.ItemsRequired}";
                    text.text = $"{role}\n{exit}\n{t / 60}:{t % 60:00}";
                    break;
                default:
                    text.text = m.Result == RoundResult.RunnersWin ? "RUNNERS ESCAPED" : "THE MONSTER WINS";
                    break;
            }
        }
    }
}
