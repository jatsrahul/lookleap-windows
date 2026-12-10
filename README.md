# LookLeap for Windows

**Look at another screen and your cursor is already there.**

LookLeap is a small tray app for PCs with two or more displays. Through a camera you choose it
works out which display you are facing and, when you look at another one, puts the mouse cursor
there, back where you last left it on that display. No dragging the mouse across screens and no
hunting for the pointer.

It is free and open source (MIT). Everything happens on your PC: no picture is saved or sent
anywhere, there is no account, and nothing runs in the cloud.

The Mac version lives at [jatsrahul/lookleap](https://github.com/jatsrahul/lookleap).

<p>
  <img src="docs/images/panel-on-desktop.jpg" alt="The LookLeap panel opened from the tray" width="620">
</p>

> **Status: version 0.2.0, the first Windows build.** It passes 305 automated tests on a Windows
> build machine, and the real app has been driven through a whole session there with recorded
> footage in place of a camera. **It has not yet been used with a live camera or by a person at a
> real desk.** See [What has been tested](#what-has-been-tested-and-what-has-not).

## What it is for

- You work on two or three displays and keep carrying the cursor from one to the other.
- You look at the other screen, start typing or reach for the mouse, and the pointer is still on
  the first one.
- You have a laptop under or beside a monitor and lose the pointer between them.

LookLeap does one thing: when you turn to another display, the cursor is there before your hand is.

## Install

You need Windows 10 (version 2004 or later) or Windows 11, 64-bit, two or more displays, and a
camera (the one in a laptop lid is fine).

1. Open the [Releases page](https://github.com/jatsrahul/lookleap-windows/releases) and download
   `LookLeap-<version>-setup.exe`.
2. Run it. It installs for your user only, into `%LOCALAPPDATA%\Programs\LookLeap`, and needs no
   administrator rights. You can tick "Start when I sign in".
3. The app is not signed with a paid certificate, so Windows shows **"Windows protected your PC"**
   the first time. Choose **More info**, then **Run anyway**.

Prefer no installer? Download `LookLeap-<version>-win-x64.zip`, unzip it anywhere and run
`LookLeap.exe`. The app carries everything it needs; nothing else has to be installed. It is large
for what it does (about 150 MB on disk, 44 MB to download) because it brings its own copy of .NET.

## How to use it

1. **Find the eye** next to the clock (it may be behind the small arrow that shows hidden icons).
   Click it to open the panel.
2. **Calibrate.** Click **Calibrate…**. A dot appears five times on each display. Sit the way you
   normally work and look at each dot the way you naturally would; it takes about ten seconds per
   display. Space starts, Enter saves the result, R repeats, Esc cancels.
3. **Work.** Look at another display for a moment and the cursor follows. A ring closes in on it
   so you see where it landed.

<p>
  <img src="docs/images/panel-following.jpg" alt="The panel while LookLeap is following" width="300">
</p>

### The panel

| Part | What it does |
| --- | --- |
| Switch at the top | Turns following on and off. The same as the shortcut **Ctrl+Alt+Shift+F9**. |
| Calibration | Shows how well the displays can be told apart. **Recalibrate…** when you move a display, change your seat for good, or switch cameras. One calibration is kept per arrangement of displays and per camera. |
| Camera | Which camera to use. **Live Preview** shows what the app sees and what it makes of it. |
| Speed | How long a look must last before the cursor follows: Instant (0.1 s), Fast (0.2 s), Balanced (0.35 s), Relaxed (0.6 s). |
| Near the screen edge | How readily it jumps when you look near the border between two displays: Eager, Normal, Careful. |
| Return to where the cursor was | On: the cursor lands where you left it on that display. Off: always in the middle. |
| Show a ring where the cursor lands | The ring after a jump. |
| Ignore looks away from the screens | Looking down at a phone or across the room moves nothing. |
| More options | Keep the camera off on battery; Start when I sign in; the shortcut; Learn from how I use the mouse; Check for updates automatically. |
| Permissions | Whether Windows lets the app use the camera, with a link to the right settings page. |
| Footer | How many jumps were made and how many you undid, the version, **Check for Updates**, **Exit**. |

### Rules it follows

- **Your hand always wins.** For a second after you move the mouse, and for as long as a button is
  held down, nothing jumps.
- **A glance is not a look.** The look has to last as long as the Speed setting says.
- **Looking away is ignored**: a phone, a colleague, the window.
- **The gap between displays is nobody's.** A look that falls between two displays moves nothing.
- **No ping-pong.** Straight after a jump it will not jump straight back.

### Learn from how I use the mouse

Calibration fits the way you sat when you did it. Lean back, or roll the chair along, and the fit
is off. When a look is not followed and you carry the cursor across by hand, LookLeap takes that
as a hint about how you sit now. After two hints that agree it shifts its picture of the desk a
little, within limits. One correction that fits the original calibration undoes the shift, and
Calibrate always starts clean. This has been measured in simulation only (it roughly halves wrong
jumps after a change of posture and changes nothing when you sit still); it can be switched off
under More options.

## Permissions on Windows

LookLeap needs **one** thing from Windows: the camera.

- Open **Settings > Privacy & security > Camera**. **Camera access** must be on, and so must
  **Let desktop apps access your camera**. The panel's Permissions card says which one is off and
  opens that page for you.
- On a work PC the camera can be switched off by the organisation; the panel says so, and only
  your IT department can change it.

It asks for nothing else, and it does not need:

- **Administrator rights.** It installs and runs as you.
- **Keyboard or mouse hooks.** It never sees what you type or click. To know that your hand is on
  the mouse it reads two things Windows offers to every program: the time of the last input and
  the cursor's position.
- **The microphone, your files, or the network** (apart from the update check below).

The camera is opened shared and read-only, so a video call can start or carry on while LookLeap
watches. The camera's own light is on while it watches; it goes off whenever LookLeap is switched
off or paused.

## Everything stays on your PC

- Camera pictures are analysed in memory, a few times a second, and then dropped. No picture is
  ever written to disk or sent anywhere. What is kept is a handful of numbers from calibration
  (head angles), in `%APPDATA%\LookLeap\state.json`.
- No account, no analytics, no usage reports.
- **One network request exists:** once a day, and when you click Check for Updates, the app asks
  GitHub whether a newer release exists. It sends no identifier. You can switch it off.
- The face analysis runs on two small models that are shipped inside the app and checked against
  their fingerprints at start-up:

  | Model | What it does | Licence |
  | --- | --- | --- |
  | YuNet (OpenCV Zoo) | Finds the face in the picture | MIT |
  | MediaPipe Face Mesh with iris (Google) | Places points on the face, from which head turn and eye position are worked out | Apache 2.0 |

  They run on Microsoft's ONNX Runtime 1.26.0 (MIT). That runtime is able to report usage events to
  Windows' own diagnostics channel; LookLeap tells it not to when it starts, and the version used
  has no uploader of its own (a test fails the build if one ever appears). How the models were
  prepared, and their licence texts, are in [`models-src`](models-src).
- No model was trained on you, and nothing about your face leaves the app.

## Battery, memory and speed

Measured on a Windows build machine (a modest virtual PC): one analysis takes about 13 ms; the app
looks about ten times a second at rest and faster only for the fraction of a second in which a look
is being confirmed; moving the cursor takes under a millisecond; memory in use just after launch is
about 81 MB. The app never spends more than a fifth of one processor core on analysis at rest.

The camera is switched off, not just ignored, when following is off, when only one display is
connected, while the PC is locked or asleep, in a remote-desktop session, while a full-screen game
or presentation is in front, on battery if you choose so, and when nobody has been in view for a
minute. It comes back at your next key press or mouse move.

## Updates

When a newer release exists the panel shows **Update to x.y.z**. One click downloads it from this
repository's Releases page, checks its SHA-256 fingerprint, swaps the program and restarts it.
This works only while the repository is public, and it has not yet been tried against a real
release.

## What has been tested, and what has not

Tested on a GitHub Windows build machine (Windows build 26100, .NET 10), 11 December 2026:

- 305 automated tests pass: the decision engine (210), the face analysis (44), the app's own logic
  with recorded head-turn footage (30) and the parts that talk to Windows (21: displays, cursor,
  input counters, settings file, update rules, reading camera frames in the two forms webcams
  deliver).
- The published app starts, passes its self-test, stays up, shows its panel, installs and
  uninstalls silently.
- **A whole session with the real app:** recorded footage in place of the camera, the two halves
  of one display standing in for two displays, the real calibration windows and the real cursor.
  Calibration came out "Excellent"; all nine judged steps passed (turn to the other screen, turn
  back, look down at a phone, a one-frame glance); the cursor landed exactly where it was sent.

Not tested yet:

- **A live camera.** Build machines have none. Reading a frame and starting Windows' camera system
  are tested; a real camera delivering pictures is not.
- A person at a real desk, two or more physical displays, displays with different scaling.
- Pausing on the lock screen and in full-screen apps; the panel closing when you click elsewhere.
- The one-click updater.

The footage used in tests shows computer-generated people, not real ones.

If something goes wrong the app writes what happened to `%LOCALAPPDATA%\LookLeap\last-error.txt`.
Nothing is sent; the file is there for you to read or pass on.

## Troubleshooting

- **No eye next to the clock:** click the small arrow for hidden icons and drag the eye out.
- **"Needs permission to use the camera":** see [Permissions](#permissions-on-windows).
- **It jumps when I only glance:** choose a slower Speed, or Careful near the screen edge.
- **It does not follow:** open Live Preview and check that your face is seen; recalibrate sitting
  the way you actually work; make sure both displays were connected when you calibrated.
- **It was right in the morning and is off now:** you sit differently. Recalibrate, or leave
  "Learn from how I use the mouse" on and carry the cursor across by hand a couple of times.

## Remove it

**Settings > Apps > Installed apps > LookLeap > Uninstall.** To forget your calibration and
settings as well, delete the folder `%APPDATA%\LookLeap`.

## Build it yourself

With the .NET 10 SDK on Windows:

```
dotnet test
dotnet publish src/LookLeap.App/LookLeap.App.csproj -p:PublishProfile=win-x64
```

The app appears in `publish\win-x64`. What the tests cover is described in
[docs/TESTING.md](docs/TESTING.md).

## Not in this version

- "Also bring that window to the front" (Windows restricts it).
- A shortcut you can change.
- Landing where you look inside a screen, and scrolling by blinking: being built for the next version.

## Licence

MIT; see [LICENSE](LICENSE). The two models keep their own licences (MIT and Apache 2.0).
