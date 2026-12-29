# Testing LookLeap for Windows

This page says what the tests cover, how to run them, and, plainly, what has
not been run yet.

**Everything below runs on GitHub's Windows build machines; nobody has reported a run on a real desk
yet.** Version 0.3.0 (29 December 2026): 330 tests pass and so does the end-to-end run of the real app
with recorded footage, the eye features included. See `ci-results/summary.txt`.

## The test projects

| Project | Runs on | What it covers |
| --- | --- | --- |
| `tests/LookLeap.Core.Tests` | Linux, Windows | The decision engine (not part of this page; see that project). |
| `tests/LookLeap.Vision.Tests` | Linux, Windows | The face analysis (not part of this page; see that project). |
| `tests/LookLeap.Scenario.Tests` | Linux, Windows | The recorded head-turn footage through the real face analysis and the real engine, and every part of the app that has no Windows call in it. |
| `tests/LookLeap.Windows.Tests` | Windows only | Displays, cursor, input counters, settings file, self-test, update rules. On Linux the project compiles and `dotnet test` leaves it out. |

Run them with `dotnet test tests/<project>`. On Linux or macOS the Windows
projects compile because they set `EnableWindowsTargeting` themselves.

### `LookLeap.Scenario.Tests`

The app's own source files that contain no Windows call (`src/LookLeap.App/Shared`)
are compiled into this test program as they stand, so these tests exercise the
very code the app runs.

- **The scenario** (`ScenarioTests`): `tests/Fixtures/clips/scenario.json` played
  frame by frame, 0.1 s apart, through `FaceAnalyzer` and `LookLeapEngine` with a
  two-screen layout and a made-up cursor that goes where the engine sends it.
  Calibration uses the footage the script names for each screen. One
  `SCENARIO ...` line is printed per step and every judged step is asserted.
  A second test plays the same journey down the app's own frame path
  (`FramePipeline`: rate limit, still-frame reuse, scaling) steered the way the
  app steers it.
- The script itself: reading, frame numbering, `repeatLast`, judging, refusing a
  script with mistakes, the split test layout.
- The frame path: a frame is analysed once and answered from the still-frame
  check when the same picture comes again; early frames are dropped unread; a
  large frame is scaled to 640 wide and still shows the face; the rule that
  keeps analysis within a fifth (resting) or half (confirming a look) of one
  processor core.
- Hand activity without hooks (`HandTracker`): mouse movement against typing,
  the app's own jump not counting as the hand, a cursor moved by a program.
- Camera privacy switches against recorded registry states, including "blocked
  by the organisation".
- Developer switches, the panel's wording, the report writer.
- The update script: plain ASCII with Windows line endings, its four jobs in
  order, every label present, folders passed as arguments, odd folder names refused.
- The built-in sample picture shows a face looking ahead; an empty frame shows none.

### `LookLeap.Windows.Tests`

- The display arrangement is readable; ids carry place and size; the split
  layout is the two halves of the primary display.
- The cursor is moved to two points on the primary display, read back within
  2 pixels, and put back.
- The input counters are readable; a jump made by the app is not taken for the hand.
- Settings and a calibration survive a round trip through a file in a
  temporary folder; a file cut short gives the defaults.
- The self-test passes; the sample picture and the icon can be read; the eye is
  drawn in its three states.
- Update rules: the one address that is asked, which download addresses are
  accepted, the checksum, reading a release, "the download must be LookLeap at
  the claimed version", one check a day.

## What the app tests about itself

- `LookLeap.exe --selftest` prints a JSON report (displays, cursor move and
  read-back with timing, face analysis on an empty frame and on the built-in
  sample picture with milliseconds per frame, cameras, camera permission) and
  exits 0 or 1.
- `LookLeap.exe --test-layout split --replay tests\Fixtures\clips --autotest <folder>`
  drives the real app through the whole journey with recorded footage: panel,
  calibration, the scenario's steps with the real cursor, live preview, panel
  again. The two halves of the primary display stand in for two displays. It writes
  PNGs of its own windows, `report.json` and `summary.txt`, and exits 0, 1 or 2.
  One extra picture, `panel-whole.png`, shows the whole panel with "More
  options" open, also where the real panel has to scroll.

## What the build workflow does

`.github/workflows/ci.yml` runs on `windows-latest` when `.ci-trigger` changes
or by hand: tool versions, all four test projects, publish, `--selftest`, a
launch smoke test with a whole-screen screenshot, the end-to-end run with a
180 s watchdog, a `--show-panel` run with a screenshot, the installer (built,
installed silently, checked, uninstalled) when Inno Setup is on the machine.
Everything is written to `ci-results/`, which is committed back; the run fails
at the end if any step failed. The workflow itself has never run. Its script
blocks were checked for syntax errors with PowerShell 7 on Linux, and the
summary, commit-back, archive and release-notes steps were tried against a
scratch repository there.

## Results so far (Linux, 11 December 2026)

`dotnet test tests/LookLeap.Scenario.Tests`: **30 tests, 30 pass**, with
`scenario.json` as its owner re-cut it at 03:38 that night. Both scenario runs
(the plain one and the one down the app's frame path) give the same answers:

| # | Step | Expect | Result |
| --- | --- | --- | --- |
| 1 | look at screen 1 and stay | 1 | PASS (jump to 1 after 0.2 s) |
| 2 | turn to screen 2 | 2 | PASS (jump to 2 after 0.5 s) |
| 3 | turn back to screen 1 | 1 | PASS (jump to 1 after 0.8 s) |
| 4 | look down at a phone | stay | PASS (no jump) |
| 5 | up from the phone to screen 2 | 2 | PASS (jump to 2 after 0.7 s) |
| 6 | to screen 1 again | 1 | PASS (jump to 1 after 0.4 s) |
| 7 | one-frame glance at screen 2 | stay | PASS (no jump) |
| 8 | still on screen 1 | stay | PASS (no jump) |
| 9 | straight at the camera (not judged) | any | no jump |
| 10 | a smaller turn to the left than calibrated (not judged) | any | no jump |
| 11 | a smaller turn to the right than calibrated (not judged) | any | no jump |
| 12 | finish on screen 2 | 2 | PASS (jump to 2 after 0.5 s) |

Calibration from the footage: grade Excellent, accuracy 1.000, features
"head"; a face in 37 of 37 frames for screen 1 and in 13 of 13 for screen 2.

### How it got there: the first script failed three steps

With the script as it first stood (and again after a first change at 03:11)
the same tests gave 28 of 30: "turn back to screen 1" and "to screen 1 again"
made no jump, and "still on screen 1" then made the jump that was overdue.
That script was not altered from this side to make it pass. The footage was
measured frame by frame instead, and this was found and passed on:

1. **The face analysis cannot read a head that is turned far (vision
   library).** The landmark network's "this is a face" score falls to about
   zero once the head is turned more than roughly 50 to 55 degrees (yaw beyond
   about 0.9 to 1.0 radians), although the detector still finds one face in
   the frame. Clip C frames 48 to 70 and clip B frames 26 to 43, where the man
   turns almost into profile, give "no face". Near the limit a face is read
   only when it was followed there from a more frontal view. This is still
   so; the new script leaves those stretches out.
2. **One fixed pose per screen in calibration, other poses in the steps
   (footage and script).** A screen calibrated from one stretch in which the
   man holds one pose is a point, not an area, and a look counts as "on" it
   within three units of measurement noise (small here: 0.04 radians of yaw).
   The old steps used poses up to 0.3 radians away from the calibrated ones.
   Steps 10 and 11 of the new script show exactly this, on purpose and unjudged.
3. **The engine did what its rules say** with those readings: no face or an
   uncertain look means no jump. Nothing wrong was found in the engine.

The owner of the footage then re-cut the script so that every judged step
uses a pose its screen was calibrated with, and changed the one test here
that pins the script's content (`TheScriptIsReadAsWritten`) to match. The
judging rules and the tests that run the scenario are unchanged.

What this means for a person at a desk: a real calibration has five dots per
display and so covers an area, not a point; but a head turned more than about
50 degrees from the camera is not read at all on Windows. A display placed
far to the side of the camera is the case to try first on a real PC.

One thing was changed in the app because of this: for the first three seconds
after a face is lost, frames are still analysed even when nothing seems to
have moved (`RestingRule`). Coming back from a far turn changes so little of
the picture that it passed for "nothing moved", and the face went unread for
up to a second.

The same build of the app was also tried under Wine 11 (a layer that runs
Windows programs on Linux) on a virtual 1280 x 800 display. **This is not
Windows.** It says nothing about the camera, the real tray, displays with
different scaling or Windows' own behaviour. But it did run the real,
published `LookLeap.exe`:

- `--version` and `--selftest`: exit 0; cursor read back 0 pixels from where
  it was sent; sample face yaw 0 degrees; about 22 ms per analysed frame.
- The full `--autotest` with the re-cut script: calibration "Excellent, 100%",
  all eight pictures written, `report.json` and `summary.txt` written, every
  judged step passed, 6 jumps, exit code 0, in 62 s. (With the first script it
  failed the same three steps as the unit test and exited with 1.)
- The panel driven with synthetic mouse clicks and keys: the header switch,
  option switches, both segmented controls, "More options", Esc, Exit, the
  tray icon and its tooltip; settings written to `state.json` as clicked.
- Calibration started from the panel's button and steered with Space and
  Enter; the profile saved; "Following your eyes" and jump totals afterwards;
  the ring caught on screen after a jump.
- The panel at 150% scaling and with the dark theme.
- A plain start: the welcome window appears; starting the program a second
  time ends at once and leaves the first copy running.
- The 18 Windows tests through a small stand-in runner: all pass there.
- The update script in Wine's command interpreter: it waits while the lock
  file is held, swaps the files, starts the app again and deletes itself.

Two things were changed after watching it: the header's switch now acts when
the mouse button is let go on it, not when it goes down, and a click on the
eye brings a question window that is waiting for an answer to the front
instead of opening the panel over it.

## Not run yet, and what to look at first on Windows

- **The camera.** `MediaCapture` shared and read-only, the frame reader, access
  to the frame's pixels, the device watcher and the access-denied path have
  never executed. No camera was available anywhere.
- **Whether Teams, Zoom and the Camera app start normally** while LookLeap
  reads the camera, and what picture size and rate a camera delivers in shared mode.
- **The tray icon and the panel under Windows' own window manager**: opening
  above the tray, closing when the focus goes elsewhere, rounded corners on
  Windows 11, the look with Segoe UI.
- **Displays with different scaling** (100% beside 150%): the calibration
  windows, the ring and the cursor read-back with its second attempt.
- **Pausing**: lock screen, security prompt, sleep, Remote Desktop, a
  full-screen game or presentation, battery and battery saver.
- **The shortcut** Ctrl+Alt+Shift+F9, **"Start when I sign in"**, the welcome
  window on a first start.
- **The update**: no release exists, so check, download, checksum, unpack and
  swap have not been run end to end on Windows.
- **The installer** and the two workflows.
- **A person at a camera** with two and three displays: the acceptance list of
  the product requirements.

If something goes wrong that nobody expected, LookLeap writes the details to
`%LOCALAPPDATA%\LookLeap\last-error.txt` (nothing is sent anywhere); an
`--autotest` run writes them to `crash.txt` in its results folder instead.
