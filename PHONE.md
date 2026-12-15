# Handheld phone | 0.9.5

## Install

Keep the existing SteamVR provider files, multiplayer config and hand bundle. Use the interop assemblies generated for the same game build. From the directory containing the project file, run

```powershell
$game = 'C:\Users\caleb\Downloads\Schedule-I-\Schedule I'
dotnet build .\ScheduleOneVR.csproj -c Release "-p:GameDir=$game"
```

Close the game. Back up your previous mod outside the plugins directory. Replace only BepInEx/plugins/ScheduleOneVR/ScheduleOneVR.dll with bin/Release/net6.0/ScheduleOneVR.dll. Confirm that BepInEx logs version 0.9.5.

## Controls

| Action | Input |
| --- | --- |
| Open or close | Existing game phone control |
| Direct touch | Approach the front of the screen with the right index extended. Pull back about 2 cm to rearm. |
| Point and select | Aim along right controller +Z and squeeze Trigger. The cyan line appears when the ray hits the panel. |
| Scroll | Point at a list or scrollable region and move the right stick. |
| Map pan | Point at the map and move the right stick. Active horizontal and vertical map scrollbars take priority. |

The procedural index uses the end of its last joint. An optional custom RightHand prefab can provide an immediate child named IndexTip at the pointer position. Without it the hand uses a proxy 15 cm along +Z. The laser depends on a compatible included shader. It is hidden during direct touch.

## Behavior

The mod reads ScheduleOne.UI.Phone.Phone.Instance on the owned local session. It follows IsOpen without sending an open or close request. It selects the canvas attached to Phone.raycaster and temporarily moves that canvas under a left-hand dock. The display's longer edge is 18 cm at world scale 1. It keeps its original aspect ratio and follows isHorizontal. The case adds 3.5 mm on each side. At very close distances, the screen is pushed outward to clear the camera near plane.

The phone takes priority over the wrist hotbar, snap/smooth turning, prop grabs and vehicle input overrides. Options take priority over phone pointer events. The existing XR startup and Steam peer protocol are unchanged. Phone contents and pointer events stay local. The existing opt-in pose settings still govern hand/head sharing.

The pointer uses the game's EventSystem, filters raycast results to the mounted hierarchy and sends hover, pointer down, pointer up, click and scroll events. It does not move the desktop cursor. Custom apps that poll desktop mouse input directly, use independent canvases, or require dragging, pinch gestures or text entry may still need separate support.

On close, left tracking loss, owner change or suspension, the mod restores the canvas parent and sibling order, layout, scale, rotation, camera, render mode, sorting, scaler and raycaster settings. It also restores any layers and model renderers that it changed. Right tracking loss stops pointer interaction. If the phone canvas is unavailable, the mod leaves the normal UI in place and keeps the wrist hidden while the phone is open.

## In-headset checks

1. Open and close the phone using the normal game control. Look for "Phone mounted" with the canvas name and dimensions in BepInEx/LogOutput.log. Confirm no second display or wrist hotbar overlaps it.
2. Tap one home-screen icon, keep your finger in place, then withdraw and tap again. Each approach should produce one click. Aim at a different icon and press Trigger once.
3. Try the contacts and messages lists and the map. Check both stick axes and confirm your body does not turn during navigation.
4. Open options over the phone. Verify no phone clicks pass through. Lose and regain controller tracking, close the phone, then check the wrist UI and stick turn again.
5. In a private co-op test, confirm the phone appears only on the local client. Check a scene change with the phone open and make sure the next session has no stale UI.

Only the managed declarations and geometry logic have been checked here. The actual scene hierarchy, shader availability, touch alignment and app behavior need an in-game test. If a screen fails, record the app name, the first related exception and any "Phone mounted" line.
