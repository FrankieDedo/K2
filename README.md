K2 is an unofficial, full recreation of Base Camp, the management software for every device made by the now defunct company, Mountain. 

First of all, i have to send a massive "thank you" to ramisotti, because their own project (https://github.com/ramisotti13-eng/BaseCamp-Linux) helped me in building some of the communication protocol for K2. This was very important and it would have been a mess to build it from scratch. Also, a really big "thank you" to the guys over at the Mountain Discord Server, that helped us and have done what was in their possibilities and even more in order to support the community and this project as well.

This was more of a learning project for me and... it's working! I wanted to learn more about Claude Code, C# and USB protocols, and in the meantime, i tried to build something useful for me and everybody else that use these pieces of hardware!

<a href='https://ko-fi.com/Q6J7237TZX' target='_blank'><img height='36' style='border:0px;height:36px;' src='https://storage.ko-fi.com/cdn/kofi6.png?v=6' border='0' alt='Buy Me a Coffee at ko-fi.com' /></a>

The project of recreating Bae Camp is kinda complete, and most of the stuff should work alright. I'll focus on new features and solidifying those that are already implemented. I think that there is still some streamlining and optimization to do, but i should manage to iron out everything soon. Anyway, here are the features implemented as of now:
<h1>How to use</h1>
  Install or use the portable version, it should work just like Base Camp. If you don't want to start from scratch, when you start, you should be able to import every profile from Base Camp and if something goes wrong, you can still reimport later, manually or automatically. I still need to test if every setting is imported, but mappings and similar stuff should work.

Start as admin and keep in mind that it should close all Base Camp process automatically (you can avoid this behaviour disabling it in the settings). If it does, you can restart them manually or just reboot the pc and you're back as before.

If you need a more detailed guide, check this out: <a href='https://github.com/FrankieDedo/K2/blob/master/docs/Installation.md'>K2 - Installation</a>

<h1>Screenshots</summary></h1>
<details>
<summary><strong>Check it out</strong></summary>
<br>
  <img src="images/k2_a.jpg?v=3" width="800" alt="K2 screenshot" />
  <img src="images/k2_b.jpg?v=3" width="800" alt="K2 screenshot" />
  <img src="images/k2_c.jpg?v=3" width="800" alt="K2 screenshot" />
  <img src="images/k2_d.jpg?v=3" width="800" alt="K2 screenshot" />
  <img src="images/k2_e.jpg?v=3" width="800" alt="K2 screenshot" />
  <img src="images/k2_f.jpg?v=3" width="800" alt="K2 screenshot" />
<br>

</details>

<h1>K2 — Feature Overview</h1>

<details open>
<summary><strong>General/shared settings</strong></summary>
<ul>
  <li><strong>Home tab</strong>: tile grid, one card per connected device, always the first tab</li>
  <li><strong>Macro</strong>: recording (keyboard+mouse), library, playback (once/repeat/while-held/toggle), assignable as an action on any key of any device</li>
  <li><strong>Assignable action types</strong>: keyboard shortcut, launch program (with icon), open folder, open browser (detects installed Chrome/Edge/Firefox/Opera/Brave), OS command, media keys, mouse actions, play macro, cross-device profile switch, Python script (with an HTTP bridge to K2)</li>
  <li><strong>Profile import</strong> from Base Camp's database/XML</li>
  <li><strong>Shared dark theme</strong> with a selectable accent color, <strong>selectable font</strong> (8 options including OpenDyslexic for accessibility) with adjustable size</li>
  <li><strong>Backlight auto-off</strong> after N idle seconds (Everest Max/60, MacroPad)</li>
  <li><strong>Drag &amp; drop</strong> to swap action+icon between two keys (even across different devices)</li>
  <li><strong>Windows installer</strong> Setup + portable ZIP package</li>
  <li><strong>Profiles</strong> Supports Base Camp XMLs and direct import from Base Camp database</li>
  <li><strong>Macros</strong> Full mapping interface and supports importing from Base Camp</li>
  <li><strong>Macros</strong> Rename devices</li>
  <li><strong>Per-section Guide</strong> — a Guide button on every device panel and inside the action picker, plus a Highlights guide on the Home tab</li>
  <li><strong>Profile-to-app link</strong> — show a profile only while its linked app is focused, and return to the previous profile when that app closes</li>
  <li><strong>Persistent logs</strong> — keep every session's log with its date and time in the name instead of resetting it on the next start</li>
  <li><strong>Macro step editing</strong> — set the delay before any step (or apply one delay to every line), re-record a single key, and insert recorded steps or K2 actions above or below any step</li>
  <li><strong>Device order</strong> — choose the order the connected devices appear in</li>
  <li><strong>K2 Camping Tent</strong> — use an Android phone or tablet as a virtual DisplayPad / Display Dial and a mini K2 remote. The app is in its own repository: <a href="https://github.com/FrankieDedo/K2-Camping-Tent/releases/latest">download the latest K2 Camping Tent APK</a></li>
</ul>
</details>

<details open>
<summary><strong>Mappable key actions</strong></summary>
<ul>
  <li><strong>Keyboard shortcut</strong> — any combo of modifiers (Ctrl/Shift/Alt/Win) + key</li>
  <li><strong>Launch program</strong> — path to an .exe, with icon and a recent-items list</li>
  <li><strong>Open folder</strong> — path to a folder, with a recent-items list</li>
  <li><strong>Open browser</strong> — pick from the browsers detected on the system (Chrome/Edge/Firefox/Opera/Brave)</li>
  <li><strong>OS command</strong> — built-in system actions (e.g. lock, sleep, volume)</li>
  <li><strong>Media keys</strong> — play/pause, next/previous track, volume up/down/mute</li>
  <li><strong>Mouse action</strong> — click, scroll, and other mouse-emulated inputs</li>
  <li><strong>Switch profile</strong> — change profile on this device or target a different connected device</li>
  <li><strong>Play macro</strong> — trigger any recorded macro (keyboard+mouse) from the shared library</li>
  <li><strong>Python script</strong> — run a pasted script or a .py file</li>
  <li><strong>Emojis</strong> — map any emoji to a key, display keys show the mapped emoji</li>
  <li><strong>Google Home integration</strong> — Switch on and off lights and switches</li>
  <li><strong>Discord integration</strong> — mute/deafen, push-to-talk toggle, mic/output volume, join/leave a voice channel, per-user volume/mute, send a message; mute/deafen keys show your live status</li>
  <li><strong>Switch audio output device</strong> — send sound to a different speaker/headset with one key</li>
  <li><strong>Third party application commands</strong> — Same as Base Camp, support Adobe Suite, DaVinci Resolve, Zoom, OBS, Twitch, Youtube, Spotify</li>
  <li><strong>Screen reading</strong> — capture a frame of any program's window, draw a rectangle over a bar, gauge or indicator, and the key shows that value live</li>
  <li><strong>Speed test</strong> — configurable server (Cloudflare, LibreSpeed, an Ookla-compatible server, a plain test file or a custom endpoint), transfer sizes and timeout, with a test button in the settings</li>
  <li><strong>Lighting</strong> — change brightness (cycle, up, down) or lighting effect (next, previous, specific) of any of your devices from a key</li>
</ul>
</details>

<details open>
<summary><strong>Everest Core/Max</strong></summary>
<ul>
  <li>Key action assignment</li>
  <li>Keycap and keyboard customization: You can put in the UI the actual style of your keyboard, with Normal/Pudding/ReversePudding keycaps, including translucent legends and you can choose between silver and black frames. Also, you can put any image on there, to emulate custom keycaps.</li>
  <li>RGB lighting: 8 presets (Static/Breath/Wave/Reactive A-B-C/Yeti/Tornado/Matrix/Off), speed, direction CW/CCW, brightness, 3 color pickers, cross-profile sync, backlight on/off, reset</li>
  <li>Custom per-key lighting (paint mode)</li>
  <li>Numpad display keys: upload a custom image to each of the 4 keys + assignable action</li>
  <li>Media Dock: clock, CPU/RAM monitoring, LED bar effects, screensaver, reset</li>
  <li>Display Dial: 8 pages (12h/24h format, analog/digital style, screensaver/auto-off)</li>
  <li>Dynamic layout (dock/numpad reposition based on what's attached)</li>
  <li>USB Recorder (diagnostic tool for comparing captures)</li>
  <li>Game Mode: dedicated master on/off toggle (Fn+Pause / Fn+Win) next to the per-key disable selection</li>
</ul>
</details>

<details open>
<summary><strong>Everest 60</strong></summary>
<ul>
  <li>Key action assignment</li>
  <li>Connection detection + accessory numpad with auto-detected side (left/right)</li>
  <li>RGB lighting (same presets as Everest Max) + 44-LED side ring + per-key Key Lighting with live preview</li>
  <li>Keycap and keyboard customization: You can put in the UI the actual style of your keyboard, with Normal/Pudding/ReversePudding keycaps, including translucent legends. Also, you can put any image on there, to emulate custom keycaps.</li>
</ul>
</details>

<details open>
<summary><strong>Makalu 67/Max</strong></summary>
<ul>
  <li>RGB lighting</li>
  <li>DPI management</li>
  <li>Button remap including sniper button</li>
  <li>Device settings: polling rate, debounce, lift-off, angle snapping</li>
  <li>Device image with clickable hotspots for selecting the button to remap</li>
  <li>Buttons can also run any K2 action (shortcuts, apps, macros…), and a battery indicator shows the charge level (Max)</li>
</ul>
</details>

<details open>
<summary><strong>DisplayPad</strong></summary>
<ul>
  <li>Key action assignment</li>
  <li>Set a device rotation 90°/270° (if you keep them vertical, the software will behave accordingly)</li>
  <li>More than two DisplayPads at once are supported (Base Camp goes crazy with three or more)</li>
  <li>Fullscreen images are supported (only as a still background picture for now) and GIFs as well, but performance is abysmal and only works good with low framerate GIFs, because of Displaypad's hardware specifications, probably unfixable</li>
  <li>Screensaver — the fullscreen image/GIF can kick in after an idle delay instead of always showing, and any key press brings the icons back</li>
  <li>Emoji browser — a key can turn the whole panel into an emoji picker for quick access to any emoji</li>
  <li>Backlight auto-off after N idle seconds</li>
  <li>Spotify profile — a dedicated profile whose 2×2 block shows the live album cover (or cover plus scrolling Song/Artist/Album text), with play/pause, shuffle and repeat keys that follow the real playback state, a configurable block position, an auto-return timer and a "show only while Spotify is in front" option</li>
  <li>PC Monitor key — pick any hardware sensor (live HWiNFO-style list with current/min/max/average) to display on a key</li>
  <li>Game profiles — ready-made per-game profiles (Elite Dangerous, Deadside, Zero Company, Kerbal Space Program) that take over while the game is running, with keys that follow the live in-game state, multiple pages, an auto-return timer and a "show only while the game is in front" option</li>
  <li>Default key background — one background image reused by every key that has no picture of its own</li>
  <li>Fender Studio Pro profile — transport keys (record, play, stop, loop…) that light up with what Studio Pro is doing, via loopMIDI</li>
</ul>
</details>

<details open>
<summary><strong>MacroPad</strong></summary>
<ul>
  <li>Key action assignment</li>
  <li>LED lighting panel: effect preset, speed, direction, 3 color pickers, brightness, cross-profile sync, backlight on/off, reset, save to flash</li>
  <li>Set a device rotation 90°/270° (if you keep them vertical, the software will behave accordingly)</li>
  <li>Keycap and keyboard customization: You can put in the UI the actual style of your keyboard, with Normal/Pudding/ReversePudding keycaps, including translucent legends. Also, you can put any image on there, to emulate custom keycaps.</li>
</ul>
</details>

<h1>What's missing</h1>

<strong>I still got something to port from Base Camp</strong>

<ul>
  <li>Tested Makalu Max support (i don't have one, if you want to sell yours, tell me lol)</li>
  <li>Please, tell me if you find that something else wasn't ported from Base Camp!</li>
</ul>


<h1>What's coming</h1>
<ul>
  <li>More accessibility options (and functions, maybe)</li>
  <li>Driving wheel mode for DisplayPad — turning it into an interactive display for racing sims, and possibly other sims down the line (flight sims?)</li>
  <li>Tray icon quick UI</li>
  <li>Game profiles with functions for every device</li>
  <li>Desk layout feature — for users with multiple Mountain accessories, track where each device sits on your desk and drive multi-device LED effects across them (similar to Razer-style software)</li>
  <li>More DisplayPad shenanigans</li>
</ul>


<h1>Building the app</h1>
<ul>
  <li>If you want to build yourself the app, just download all of the source code and then run "build-check.bat", same for the installer: if you want to build your own, apart from those in release section, just launch "build-installer.bat" inside the Installer folder.</li>
</ul>


Powered by <a href="https://nerdando.com" target="_blank"><img src="https://nerdando.com/wp-content/uploads/2024/11/logo-orizzontale-1.png" height="36" align="absmiddle" alt="Nerdando" /></a>  


