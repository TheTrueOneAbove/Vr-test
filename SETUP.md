# Beta quickstart

Everything (arena, rig, menu, avatar, Photon wiring) is built at runtime by `Assets/Scripts/Beta/BetaBootstrap.cs`. You only need a project with the packages, Photon, and OpenXR enabled.

> **Status:** this code has NOT been compiled or run on a headset. Expect to fix a few compile errors on first import.

## 1. One-time project setup (Unity 2022.3 LTS, Android module installed)
1. Open the repo folder in Unity Hub (Packages/manifest.json restores XR, OpenXR, Input helpers, uGUI).
2. Import **PUN 2 - FREE** and **Photon Voice 2** from the Asset Store (or the Photon site). Not in this repo: licence/size.
3. Run the Photon wizard, paste your **PUN AppId** and **Voice AppId** (they are different), or enter them later in the in-game SERVER tab.
4. Edit > Project Settings > XR Plug-in Management > Android tab: tick **OpenXR**, add the **Meta Quest Support** feature. Commit the generated `ProjectSettings/` + `Assets/XR/`.
5. Menu **Beta > 1. Configure project for Quest**, then **Beta > 2. Build Quest APK** (output `Builds/VRHorrorBeta.apk`).

Layers (by index): 8 Environment, 9 Player, 11 RemotePlayer, 12 Interactable. Name them in Project Settings > Tags and Layers; the physics matrix is set at runtime.

## 2. Avatar notes
Single SkinnedMeshRenderer, 24 bones, 2 weights/vertex, ~1,460 tris. Keep Quality > Skin Weights = 2 Bones and GPU Skinning on (the Configure step does it). Mouth lip-sync of your own avatar lags up to 0.5 s on release (Photon's level meter window); remote players use playback loudness.

## 3. Playing with friends
- In game: left-hand menu button (or Y) opens the panel. PLAY tab: pick a room code, JOIN/CREATE. Friends use the same code and the same AppIds/region.
- Everyone has the **CHEATS** tab (speed, low gravity, bounce, god mode, start/solo round, become monster, collect all, +60 s, teleport to exit, tongue, dent test). Disable with `allowCheats` on `AsymmetricGameManager`.
- **SERVER** tab: region, custom host/port, AppIds. Saved in PlayerPrefs. Hosting your own needs Photon Server SDK (separate product); this tab only points the client at it.
- Solo test: CHEATS > Solo start.

## 4. GitHub download
See `INSTALL_QUEST.md`.
