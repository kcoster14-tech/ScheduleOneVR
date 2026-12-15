ScheduleOneVR (v0.1.0 Alpha)

A 6DOF PCVR motion-control mod for Schedule I (Steam default IL2CPP branch) built with BepInEx 6 (Unity.IL2CPP), HarmonyX, and SteamVR / OpenVR. Supports Meta Quest 3 / 3S (via Virtual Desktop, Steam Link, or Quest Link) and Valve Index.
⚠️ WARNING: THIS IS A VERY EARLY ALPHA BUILD — EXPECT TONS OF BUGS & UNFINISHED FEATURES!
• Some Features Might Not Work Yet: Several systems (such as the left-hand VR phone, wrist hotbar, physical gestures, right-eye rendering, or multiplayer hand sync) are experimental and may not work properly or at all in this early alpha.
• Main Menu Workaround: The main menu is currently very buggy in VR—use your regular computer mouse on your desktop monitor to click Continue / load into your save. Once you load into the game world, core VR movement and controls should work well!
• AI-Assisted Development Note: Most of the C# source code and IL2CPP/OpenVR architecture was generated with AI assistance (ChatGPT / GPT-6.3 Astra) and configured/tested by me. It is being released early so players can try it out and fellow Unity/BepInEx VR modders can contribute fixes!

Experimental Features Included (v0.1.0)

(Note: Because this is an early alpha, some of these features may be buggy or non-functional depending on your headset and setup.)
• SteamVR / OpenVR Integration: Boots into SteamVR on Quest 3, Quest 3S, and Valve Index.
• 6DOF Head & Hand Tracking: Visible 3D VR hands with Grip, Trigger, and Thumbstick bindings.
• Thumbstick Locomotion: Walk, strafe, sprint, and snap/smooth turn in-game.
• Left-Wrist Hotbar & Handheld VR Phone (Experimental): Switch items on your left wrist and open your phone as a 3D handheld screen.
• VR Driving Camera (Experimental): Horizon-leveled third-person follow camera inside vehicles with thumbstick steering, throttle, and handbrake.
• Physical Interactions & Co-Op Support (Experimental): Trash grabber tilt-to-dump, physics prop grabbing/throwing, and Steam peer-to-peer multiplayer hand/head pose sync.

Known Issues (v0.1.0)

• Main Menu Requires Desktop Mouse: VR laser clicking on the title screen is buggy—use your PC mouse to click Continue and load your save.
• Some Features May Not Work: Wrist UI, handheld phone tapping, right-eye URP rendering, hand rotation offsets, and co-op pose sync are still early prototypes and may glitch or fail to trigger.

Installation Guide


1. Install BepInEx 6 (Unity.IL2CPP x64)

1. Ensure Schedule I is on the default Steam branch (do not switch to the alternate Mono branch).
2. Download the latest BepInEx 6 Bleeding Edge (Unity.IL2CPP-win-x64, build #793 or newer) from BepisBuilds.
3. Extract the files directly into your Schedule I root folder (where Schedule I.exe is located).
4. Launch Schedule I once to the main menu, wait ~30 seconds for BepInEx\interop to generate, and close the game.

2. Install ScheduleOneVR

1. Download ScheduleOneVR-v0.1.0-alpha.zip from the Releases page.
2. Extract it directly into your Schedule I root folder (merge folders when prompted) so ScheduleOneVR.dll is inside BepInEx\plugins\ScheduleOneVR\ and XRSDKOpenVR.dll / openvr_api.dll are in both the root folder and Schedule I_Data\Plugins\x86_64\.

3. Launch & Play

1. Connect your headset and start SteamVR first.
2. Launch Schedule I.exe.
3. Use your computer mouse on the title screen to click Continue and load your save—once loaded in, play in VR!

Controls

• Move / Strafe: Left Thumbstick (Click Left Stick to Sprint)
• Snap / Smooth Turn: Right Thumbstick (Left / Right)
• Grab / Hold Item / Harvest: Grip Button
• Interact / Select UI: Trigger
• Switch Items: Look at the inside of your left wrist
• VR Options Menu: Press either controller Menu Button (or click both thumbsticks simultaneously)
• Driving: Left Thumbstick to steer, Right Thumbstick Up for throttle, Right Thumbstick Down for handbrake
Pull requests and bug fixes from Unity IL2CPP / URP modders are very welcome!
