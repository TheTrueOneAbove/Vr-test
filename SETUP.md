# Setup guide (Unity 2022.3 LTS or Unity 6, Quest 2/3/Pro)

Stack: **Photon PUN 2** + **Photon Voice 2 (PUN integration)** + **XR Interaction Toolkit / OpenXR** (the scripts only need
plain Transforms, so an `OVRCameraRig` works too). Chosen PUN 2 over Fusion 2 because the Voice wiring is a handful of
components and there is no network-simulation setup to debug on test day.

## 0. Packages / project
1. Platform **Android**, Scripting Backend **IL2CPP**, Architecture **ARM64**, Min API **29+**, Graphics API Vulkan or GLES3.
2. Package Manager: *XR Plugin Management* -> **OpenXR** + **Meta Quest Support** feature group, interaction profile
   **Oculus Touch Controller**. Install *XR Interaction Toolkit* (for the XR Origin + tracked controllers), *TextMeshPro* (import essentials).
3. Import **PUN 2 - FREE**, then **Photon Voice 2** (import PUN first so the PUN integration compiles).
4. `Window > Photon Unity Networking > PUN Wizard`: create a **Realtime/PUN AppId**. In `PhotonServerSettings` also fill the
   **App Id Voice** (a *separate* Photon *Voice* app from the dashboard). Set a fixed Region (e.g. `us`/`eu`) on all test devices.
5. `Project Settings > Time > Fixed Timestep = 0.0138889` (72 Hz; use 0.0111 for 90 Hz). Locomotion runs in FixedUpdate.
6. Copy `Assets/Scripts` into your project.

## 1. Layers & collision matrix
Create layers: `Environment`, `Player`, `Hands`, `RemotePlayer`, `Interactable`.

`Project Settings > Physics > Layer Collision Matrix` - keep **only** these ticked, untick everything else for these 5 layers:

| | Environment | Player | Hands | RemotePlayer | Interactable |
|---|:-:|:-:|:-:|:-:|:-:|
| **Environment** | ✔ | ✔ | | | |
| **Player** | ✔ | | | | ✔ |
| **Hands** | | | | | ✔ |
| **RemotePlayer** | | | | | |
| **Interactable** | | | | | |

Why: Player vs RemotePlayer **off** (remote proxies can't shove your Rigidbody), Hands never collide physically (they push via
sphere-casts on the `Environment` mask), Hands/Player vs Interactable **on** (item/exit triggers). The monster's tag check uses
overlap *queries* on `RemotePlayer`, which ignore the matrix, so RemotePlayer needs no ticks.

All floors/walls/ceilings: layer `Environment`, **Box or Mesh colliders** (not triggers). Items & exit zone: layer `Interactable`.

## 2. The local rig (scene object, one per client)
1. `GameObject > XR > XR Origin (VR)`. **Delete** the CharacterController, Locomotion System, Continuous/Snap Move/Turn providers,
   Teleportation and ray interactors (they fight the physics). `XR Origin > Tracking Origin Mode = Floor`; Camera Y Offset 0.
2. On the **XR Origin root**: layer `Player`; add **Rigidbody** (mass 1, Drag 0, Use Gravity ✔, Interpolate, Continuous Dynamic,
   freeze rotation XYZ - the script also forces these); add **GorillaLocomotion**, **LocalRoleController**, **MonsterAttack**.
   (A CapsuleCollider is auto-added and resized every physics step.)
3. GorillaLocomotion: `Head` = Main Camera, `Left/Right Hand` = the LeftHand/RightHand Controller objects,
   `Surface Mask` = **Environment only**. Defaults: Push 1.15, Max Speed 9, Bounce 0.15, Contact Drag 2.5, Air Drag 0.1.
   - *Hand Visual* (optional): a hand mesh that is **not** a child of the controller; it is held on the surface instead of sinking in.
   - Hand trigger spheres are auto-created on layer `Hands` (used for item/exit pickup).
4. MonsterAttack: Head/Hands same transforms, `Remote Player Mask` = **RemotePlayer**.
5. LocalRoleController: assign Locomotion + MonsterAttack. Runner speed 1, Monster speed 1.35 (raise for "much faster").
6. The **only** AudioListener in the scene must be on the Main Camera of this rig (remote avatars have none).
7. Optional HUD: world-space Canvas ~1.2 m in front of the camera with a TMP text, add **RoundHud**.

Tune live: stand in headset, swing arms; raise `Push Strength`/`Max Speed` for faster, `Bounce` for springy walls, `Contact Drag` for grippier.
Per-surface tuning: add **PhysicsSurface** to a collider (ice = friction 0, trampoline = extraBounce 0.6).

## 3. Network objects
**Scene `Systems` object**: add **NetworkLauncher** (room name, max players) and, on a second object, **AsymmetricGameManager**
(adds its own PhotonView - leave it, no observed components). Rules: Min Players 2, Items Required **X**, Round Seconds, etc.
Assign `Runner Spawns[]` (one per player) and `Monster Spawn` transforms.

**Avatar prefab** `Assets/Resources/NetworkAvatar.prefab` (name must match `NetworkLauncher.avatarPrefabName`), root at (0,0,0):
```
NetworkAvatar (root)  PhotonView [Observed: NetworkAvatar], NetworkAvatar, PhotonVoiceView
 ├─ Head   (sphere mesh)  + Rigidbody(Is Kinematic)
 │   ├─ HitSphere  SphereCollider r=0.35 Is Trigger, layer RemotePlayer
 │   └─ VoiceSource  AudioSource + Speaker + ProximityVoice (+ auto LowPass/HighPass/Distortion filters)
 ├─ LeftHand   (mesh)
 └─ RightHand  (mesh)
```
* PhotonView: Ownership **Fixed**, Observed Components = `NetworkAvatar`, Synchronization Unreliable.
* `VoiceSource` AudioSource: Play On Awake off, Spatial Blend 1, Linear rolloff (the script sets these). Add `Speaker`
  (Photon Voice). **Order matters: ProximityVoice directly under AudioSource**, above the filters.
* NetworkAvatar: assign Head/LeftHand/RightHand, `Hide For Owner` = Head, LeftHand, RightHand meshes, `Hit Colliders` = HitSphere,
  `Tint Renderers` = the meshes, `Scream Source` (AudioSource on Head, 3D, linear, max 40) + `Scream Clip`.
* ProximityVoice: `Occlusion Mask` = Environment. Defaults give 14 m hearing, 40 m when screaming.
* PhotonVoiceView: tick **Use Primary Recorder** (the avatar has no Recorder of its own).

## 4. Photon Voice scene objects
1. Empty `VoiceNetwork` with **PunVoiceClient**: `Use Primary Recorder` **OFF** (docs: untick it when using PhotonVoiceView prefabs),
   `Primary Recorder` = the Mic object below. Leave Speaker Prefab empty (the avatar has its own Speaker).
2. Empty `Mic` with **Recorder**: Transmit Enabled ✔, Voice Detection ✔ (threshold ~0.01), Microphone Type **Unity** (not Photon native),
   Sampling Rate 24000, Bitrate ~30000, Frame Duration 20 ms, Interest Group 0, Debug Echo Mode off.
3. Android mic permission: `NetworkLauncher` requests `RECORD_AUDIO` at runtime and waits up to 20 s before connecting. Check the built
   manifest has `RECORD_AUDIO` (Unity adds it when `Microphone` is used by Photon Voice).

Gameplay voice rules: normal speech 14 m; shouting/screaming extends range up to 40 m (+distortion); behind walls it's muffled.
**Radio**: hold **X (left primary button)** - other *runners* hear you anywhere, band-passed with static; the monster never hears radio.
A caught/escaped runner loses the radio. Caught runners also trigger `Scream Clip` at their position for everyone.

## 5. Items & exit
* Items: sphere **trigger** collider, layer `Interactable`, `CollectibleItem` with a **unique Item Index (0..62)**, `Visual` = child mesh.
  Place more than `Items Required`.
* Exit: a **trigger** on `Interactable` (the escape zone) with `ExitZone`; `Blockers` = solid door objects (layer Environment) that
  vanish when enough items are collected. Use `On Unlocked` for lights/sfx.

## 6. Test checklist (today)
1. Build to Quest (Development Build ✔) and run a **second client**: Editor with a headset/XR Simulator, a 2nd Quest, or ParrelSync/standalone build.
   Both need the same AppId/Region/GameVersion.
2. Both log `[Net] Joined ...`. After `Start Delay` (5 s) the master logs `[Game] Round start. Monster = actor N`; HUD shows MONSTER/RUNNER; everyone teleports to spawns.
3. Locomotion: slap the floor/wall and swing back; release in the air to launch. Monster should feel faster.
4. Monster touches a runner's head/body (or hand) -> runner turns grey, frozen, screams; round ends when all runners are caught/escaped.
5. Runner touches items -> HUD `Items n/X`; at X the blockers disappear; run into the exit zone -> ESCAPED -> `RUNNERS ESCAPED`.
6. Voice: talk at 3 m (heard), 20 m (silent), shout (heard further, distorted), hold X as runner (heard everywhere with radio effect), monster shouldn't hear it.

## Known assumptions / things to check first
* **Not compiled**: these scripts were written without a Unity compiler. Fix typos from the first import.
* Game state relies on `Room.SetCustomProperties` applying locally immediately on the master (PUN 2 does this).
* `NetworkAvatar` uses the left-hand **X** button via `UnityEngine.XR.InputDevices` (works with OpenXR and Oculus XR plugin).
* Scream/radio use the *receiver's* decoded stream (OnAudioFilterRead RMS), so tune `Scream Start/Full Rms` with the `Current Rms` debug field.
* Everyone hears everyone at the network level (fine for ~6 players); for bigger lobbies add Photon Voice interest groups later.
* Physical walking moves the body capsule with your head; walking *into* a wall IRL can push the rig. Add a head-in-wall fade if needed.
