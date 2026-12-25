# Meta Feature Lab

A mixed reality app for Meta Quest 3 that puts the Meta XR SDK's features in one place: 45 modules you can switch on and off, tune, and look at, including many that games rarely use.

![Mirror, scanned room, passthrough window and body tracking](docs/overview.jpg)

*Captured on the Meta XR Simulator, which has no real camera feed, so the background is plain.*

## Install

1. Download `MetaFeatureLab.apk` from the [latest release](../../releases/latest).
2. Turn on developer mode for the headset, then run `adb install -r MetaFeatureLab.apk` (or drop the file in Meta Quest Developer Hub).
3. Start **Meta Feature Lab** from the *Unknown sources* section of the app library.

Permissions are requested the first time you turn on a module that needs one. Body and face modules also need **Settings > Movement tracking** enabled on the headset.

## Controls

| Action | Controllers | Hands |
|---|---|---|
| Press a button | Point and pull the trigger, or poke it | Point and pinch, or poke it |
| Grab the panel, mirror, windows | Grip | Pinch |
| Use the active module (throw, place, draw, shoot) | Trigger | Pinch |
| Bring the panel back | Menu button | Left-hand menu pinch |

Modules that can't run together are handled for you: turning one on switches off what it conflicts with, and the panel says what was stopped.

## Modules

| Category | What's in it |
|---|---|
| **Passthrough** | Color passthrough; reality filters (edges, thermal, night vision, 3D color LUTs, LUT blending); virtual world; windows to reality with hand bubbles; raw camera access with intrinsics; boundaryless |
| **Room & depth** | Dynamic occlusion; depth sensor view; instant raycast and box placement; room model with labels and mesh; room intelligence (seats, main wall, surface under the pointer); ball physics; robot that path-finds around furniture; space map; breakable walls; room-shaped guardian |
| **Anchors** | Persistent spatial anchors; QR code tracking; physical keyboard tracking; colocation with anchor and room sharing |
| **Hands** | 26-joint skeleton with pinch strength; microgestures; Fast Motion Mode; Wide Motion Mode; hands and controllers together; capsense hands; prediction ghost (see the latency being hidden); Interaction SDK playground |
| **Body & mirror** | Movable mirror; full-body tracking with 84 joints; face expressions and visemes from voice |
| **Controllers** | Live view of every sensor; controller models streamed from the headset; haptics lab (localized, envelope, PCM, parametric); Haptics Studio clips; touchable textures; pressure drawing |
| **Display** | Refresh rate up to 207 Hz, render scale, MSAA, sharpening, color space, tint; foveated rendering; Application SpaceWarp; performance monitor with stress load; compositor layers (quad, cylinder, 360) |
| **Audio & system** | HRTF spatial audio with room acoustics; headset info, tracking origin and system keyboard; support matrix |

### Touch Pro controllers

Quest Pro controllers add separate index and thumb haptic motors, thumb-rest force, trigger curl and slide, and the pressure-sensitive stylus tip. The inspector, haptics lab, touchable textures and drawing modules use them.

### 207 Hz

Horizon OS 2.7 added refresh rates up to 207 Hz on Quest 3, but only lists them for apps that declare OpenXR patch version 63 or later. Unity's OpenXR plugin 1.19.1 declares 1.1.62, so the project includes a small OpenXR feature that raises it to 1.1.63 (`Assets/MetaLab/OpenXR/ExtendedRefreshRateFeature.cs`). Use **Display settings > Maximum refresh rate preset**.

## Known limits

- **Only partly tested on a real headset.** On a Quest 3 (Horizon OS v210) with Touch Pro controllers: startup, menu, hand and controller pointers, controller models, dynamic occlusion, capsense hands, hands + controllers together, MSAA changes and refresh rates up to 207 Hz. All 45 modules were also run on the Meta XR Simulator with controllers, 11 of them with hands. The simulator has no depth sensor, Fast Motion, Wide Motion, prediction data, performance metrics or physical haptics.
- **Render scale and MSAA apply at the next start.** Changing them while the app runs recreates the eye textures, which froze the picture or left old frames on screen (Unity 6000.0.67f1, OpenXR plugin 1.19.1).
- **200 and 207 Hz can show lines or noise**, seen on the test headset. Pick a lower rate if yours does it too.
- **Subsampled Layout is off.** With foveation on, it drew enlarged, misplaced tiles in the right eye.
- Colocation needs two headsets. Sharing anchors or rooms also needs the app to be registered on the Meta developer dashboard.
- "Break my walls" cuts the room mesh in C#. MRUK's own `DestructibleGlobalMeshSpawner` crashed the editor with heap corruption in SDK v210.
- The APK is signed with a debug key: fine for sideloading, not for a store.

**Not included:** eye tracking, camera-based face tracking, eye-tracked foveation and local dimming (Quest Pro headset hardware); Platform SDK, Meta Avatars and Voice SDK (they need an app ID or a Wit.ai token).

## Build it yourself

Requires Unity **6000.0.67f1** with Android Build Support. Packages come from Meta's registry, already set in `Packages/manifest.json` (Meta XR SDK v210).

In the editor, use the **Meta Feature Lab** menu: *Configure project*, then *Build APK*. From a terminal:

```
Unity -batchmode -quit -projectPath . -buildTarget Android -executeMethod ProjectSetup.Configure
Unity -batchmode -projectPath . -buildTarget Android -executeMethod ProjectSetup.BuildApk
```

*Configure project* regenerates the scene, URP asset, OpenXR features and Meta settings from code, so `Assets/MetaLab/Editor/ProjectSetup.cs` is the place to change them.

| Path | Contents |
|---|---|
| `Assets/MetaLab/Scripts/Lab.cs` | App root: module switching, conflicts, permissions |
| `Assets/MetaLab/Scripts/Modules/` | One class per module. Add yours to `ModuleCatalog.cs` |
| `Assets/MetaLab/Scripts/Gfx.cs` | Instanced drawing, including the mirror reflection |
| `Assets/MetaLab/Editor/SmokeTest.cs` | Runs every module and option in play mode, then writes a report and screenshots |
| `Assets/MetaLab/Editor/Checks.cs` | Lists open issues from Meta's and Unity's project validators |

## Licenses

The Meta XR SDK packages are downloaded from Meta's registry under the [Oculus SDK License](https://developer.oculus.com/licenses/oculussdk/). The `.haptic` clips in `Assets/MetaLab/Haptics` are samples from the Meta Haptics SDK. TextMesh Pro ships with the Liberation Sans font (SIL Open Font License).
