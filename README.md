# LookLeap for Windows

**Look at another screen and your cursor is already there. Look elsewhere on it and the cursor comes along.**

> This is the **Windows** version. On a Mac? Get **[LookLeap for Mac](https://github.com/jatsrahul/lookleap)**.

LookLeap is a small tray app for PCs with two or more displays. Through a camera you choose it works
out where you are looking, and saves you the trip with the mouse:

- **Jump:** look at another display and the cursor is on it.
- **Follow:** look at another part of the same display and the cursor goes there.
- **Scroll:** double blink or press a shortcut, then look up or down and the page moves.
- **Send:** press a shortcut and the window you are using moves to the display you face.
- **Focus:** the window you look at comes to the front, ready for typing.

Free and open source (MIT). Everything happens on your PC: no picture is saved or sent anywhere,
there is no account, and nothing runs in the cloud.

<p>
  <img src="docs/images/panel-on-desktop.jpg" alt="The LookLeap panel opened from the tray" width="620">
</p>

> **Status: version 0.3.0.** It passes its automated tests on Windows build machines, with recorded footage in place of a camera. **Nobody has reported using it on a real desk with a live
> camera yet.** If you try it, please [say how it went](https://github.com/jatsrahul/lookleap-windows/issues).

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
2. **Calibrate.** Click **Calibrate…**. A dot appears nine times on each display. Sit the way you
   normally work and look at each dot the way you naturally would; it takes about twenty seconds per
   display. Space starts, and a good result is saved by itself. R repeats, Esc cancels.
3. **Work.** Look at another display for a moment and the cursor follows. A ring closes in on it
   so you see where it landed.

<p>
  <img src="docs/images/panel-following.jpg" alt="The panel while LookLeap is following" width="300">
</p>

4. **Turn on the rest.** Click **Turn on all eye features** on the *Eyes (beta)* card.

> **Coming from 0.2?** Calibrations made before 0.3 have five dots per display, which is not enough for
> the eye features. LookLeap tells you and offers to make a new one.

### The eye features

All of them are switches on the **Eyes (beta)** card, off until you turn them on.

| Feature | How to use it |
| --- | --- |
| **Follow my eyes inside a screen** | Take your hands off, look at another part of the screen and keep looking for about half a second. The cursor goes there, once. It never moves while you type or use the mouse. |
| **Bring the cursor to where I look when I touch the mouse** | Look somewhere, then nudge the mouse. The cursor appears where you look. |
| **Scroll with my eyes** | Look at the screen the cursor is on. Press **Ctrl+Alt+Shift+F11**, or blink twice slowly (eyes shut for about a third of a second each time). Look higher or lower to scroll; further is faster. The same again, or any touch of the mouse or keyboard, stops it. |
| **Send window to the screen I'm facing** | Look at the other screen and press **Ctrl+Alt+Shift+F10**. |
| **Also bring that window to the front** | After a jump, the window under the cursor comes forward and takes the keyboard. |
| **Cursor lands: Where I look** | A jump lands in the part of the screen you are looking at, not where the cursor was last. |

<p>
  <img src="docs/images/panel-eyes.png" alt="The panel with every eye feature on" width="280">
</p>

**How exact is it?** A webcam sees roughly which *part* of a screen you look at, not which word. Expect
to land within a few centimetres, more exact across than up and down. Turning your head a little with
your eyes helps a lot.

Windows does not let an ordinary program move or scroll a window that runs **as administrator**.

### The panel

| Part | What it does |
| --- | --- |
| Switch at the top | Turns following on and off. The same as the shortcut **Ctrl+Alt+Shift+F9**. |
| Calibration | Shows how well the displays can be told apart. **Recalibrate…** when you move a display, change your seat for good, or switch cameras. One calibration is kept per arrangement of displays and per camera. |
| Camera | Which camera to use. **Live Preview** shows what the app sees and what it makes of it. |
| Speed | How long a look must last before the cursor follows: Instant (0.1 s), Fast (0.2 s), Balanced (0.35 s), Relaxed (0.6 s). |
| Near the screen edge | How readily it jumps when you look near the border between two displays: Eager, Normal, Careful. |
| Cursor lands | Where you left it on that display, always in the middle, or where you look. |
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
- **Keyboard or mouse hooks.** It never sees what you type or click. While it scrolls for you it checks
  whether *any* key or button is down, so that a touch stops it; which one is not kept. To know that your hand is on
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

On a GitHub Windows build machine (Windows 11 build 26100, .NET 10), 29 December 2026, version 0.3.0:

- **330 automated tests pass**: the decision engine and the eye features, checked number for number
  against the Mac version; the face analysis; the app's own logic; and the parts that talk to Windows.
- **A whole session with the real app** passes, with recorded footage in place of the camera and the two
  halves of one display standing in for two: every judged look was followed, jumps landed by the look, a
  double blink and the shortcut each started scrolling, looking down scrolled the page, and a window was
  sent to the other half.
- The published app starts, passes its self-test, installs and uninstalls silently.

Pictures and logs of the latest run are in [`ci-results`](ci-results).

Not tested yet: a live camera, a person at a real desk, two or more physical displays, displays with
different scaling, and the one-click updater against a real release.

The footage used in tests shows computer-generated people, not real ones. If something goes wrong the
app writes what happened to `%LOCALAPPDATA%\LookLeap\last-error.txt`. Nothing is sent.

## Troubleshooting

- **No eye next to the clock:** click the small arrow for hidden icons and drag the eye out.
- **"Needs permission to use the camera":** see [Permissions](#permissions-on-windows).
- **It jumps when I only glance:** choose a slower Speed, or Careful near the screen edge.
- **It does not follow:** open Live Preview and check that your face is seen; recalibrate sitting
  the way you actually work; make sure both displays were connected when you calibrated.
- **It was right in the morning and is off now:** you sit differently. Recalibrate, or leave
  "Learn from how I use the mouse" on and carry the cursor across by hand a couple of times.

- **"Eye features are waiting for a new calibration":** click Calibrate….
- **Scrolling does not start with a blink:** blink slower, or use Ctrl+Alt+Shift+F11. Live Preview shows
  how open it thinks your eyes are; glare on glasses can hide them.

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

- Shortcuts you can change.

## Licence

MIT; see [LICENSE](LICENSE). The two models keep their own licences (MIT and Apache 2.0).
