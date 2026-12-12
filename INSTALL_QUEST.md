# Installing the beta on Quest

## Get the APK
- **Release:** Releases tab > latest `beta-*` prerelease > `VRHorrorBeta.apk`.
- **Actions:** run "Build Quest APK" > download the artifact (zip).
Releases appear only once CI is set up (below). Otherwise build locally with **Beta > 2. Build Quest APK**.

## Install
1. Quest phone app > Devices > Headset settings > Developer mode ON (needs a developer org account).
2. USB to PC, accept "Allow USB debugging" in the headset.
3. `adb install -r VRHorrorBeta.apk` (or drag it into SideQuest).
4. Library > Unknown Sources > VR Horror Beta. Allow microphone when asked.

## Play with friends
Everybody installs the same APK, opens the left menu (Y), enters the same room code, JOIN. Cheat menu is the third tab.

## CI one-time setup (maintainer)
1. Repo must be **private** and contain the Photon SDK (its licence forbids public redistribution) and the committed OpenXR settings.
2. Add secrets `UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD` (see game.ci activation docs for a personal licence).
3. `git tag beta-1 && git push origin beta-1` builds and attaches the APK to a release.
The workflow is untested.
