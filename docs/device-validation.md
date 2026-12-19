# Device validation (SOOMFON Stream Controller SE)

The code was written from published protocol notes and first ran against fakes. This file records what the real
device does, and the checks still to do. Plug in only the controller and do not run the vendor app.

Safety: the code opens only an exact allow-listed vendor:product pair (today 1500:3001) and nothing else. To find the
controller, list hardware ids without opening anything
(`Get-PnpDevice -PresentOnly | Where-Object InstanceId -like 'HID*'`).

## 1. Identity (done)

- Hardware ids `USB\VID_1500&PID_3001`, firmware revision 0002. No driver install: it is a HID composite device.
- Manufacturer "HOTSPOTEKUSB", product "HOTSPOTEKUSB HID DEMO", and a serial number.
- Interface `MI_00` is vendor-defined (usage page 0xFFA0): 513-byte input reports, 1025-byte output reports. This is the
  one the library uses. Interface `MI_01` is a keyboard (9-byte input, 2-byte output) that Windows owns.
- Both interfaces share the serial, so the library picks the collection whose output report takes a whole packet
  (`MacroDeckHid.Open`); the first version picked neither.
- Protocol 3: 1024-byte packets, and a state byte in input reports. The vendor SDK (MiraboxSpace StreamDock-Device-SDK,
  MIT) calls 1500:3001 `StreamDockN3V25`.
- Opening is shared, not exclusive: a second open succeeds while the first is held.

## 2. Opt-in live tests

Close any vendor app. From the repository root:

```powershell
$env:MACRODECK_LIVE = "1"
dotnet test --project PanoramicData.MacroDeck.Test --filter-class "*LiveTests"
Remove-Item Env:MACRODECK_LIVE
```

They skip without the variable, and never run in CI. `MACRODECK_LIVE_LOG` names a file each line is also written
to. `Runs_the_guided_session` holds each step until a file `next-N` appears in the folder named by
`MACRODECK_LIVE_STEPS`, so a person can check each step without a timer. `MACRODECK_LIVE_PLAN=calibrate`
runs the panel calibration instead (two flash writes: see section 5).

## 3. Input (done)

Every report is 513 bytes: the report id 00, then `41 43 4B 00 00 4F 4B 00 00` ("ACK" 00 00 "OK" 00 00), the code and
the state. Without the report id, the code is at index 9 and the state at index 10. Keys, buttons and knob presses
report a down (state 01) and an up (state 00). A knob turn is one report per detent.

| Control | Code | Notes |
| --- | --- | --- |
| LCD keys 1 to 6 | 0x01 to 0x06 | Left to right, then top to bottom |
| Round buttons left, middle, right | 0x25, 0x30, 0x31 | |
| Big knob (top right): press, left, right | 0x35, 0x50, 0x51 | Knob 0 |
| Bottom-left knob: press, left, right | 0x33, 0x90, 0x91 | Knob 1 |
| Bottom-right knob: press, left, right | 0x34, 0x60, 0x61 | Knob 2 |

Left is anticlockwise. The knob order is the vendor SDK's physical order. Every code is marked `Verified` in
`MacroDeckProfiles.cs`, and the reports captured from the device are regression tests in `InputTests.cs`.

The device reports no input until it has been sent the wake command (DIS). Without it, a key press sends no report and
blanks the display until the device is replugged. So DIS is sent once each time the device is opened (section 4).

Open question: Caps Lock was seen to change during one session. The keyboard interface `MI_01` may send key strokes;
check with Notepad open while pressing each control.

## 4. Display (done)

### The panel

One 320x240 LCD sits behind all six key windows. Key images go into fixed 64x64 slots, one per key, that the firmware
places; the rest of the panel shows the background. Key images are 64x64 JPEG turned 270 degrees anticlockwise (90 was
upside down).

### Commands

| Command | What it does on this device |
| --- | --- |
| `BAT` (key image) | Draws a 64x64 JPEG in the key's slot, on top of the background. No flash write. |
| `LOG` (boot logo) | Writes a 320x240 JPEG (turned like the keys) to flash as the power-on image. It shows at once, fills the whole panel, and survives power cycles. Key images draw on top of it. |
| `BGPIC` (runtime background) | Ignored. The vendor SDK does not enable it for this model either. |
| `DIS` (wake) | Needed before the device reports input. Blanks the whole panel, background included, until it is powered again. |
| `CLE` (clear one key, or all) | Blanks the whole panel, background included, even for one key. |
| `LIG` (brightness) | Graduated, but 100 is full and 0 is about half, never black. 100 against 75 is barely visible; against 10 or 0 it is clear. Leaves the panel as it is. |
| `HAN` (sleep) | Goes fully dark and stays dark while keep-alives continue; it does not wake by itself. |
| `DIS` after `HAN` | Brings back the key images shown before the sleep, with no redraw; drawing after it works. |
| `CONNECT` (keep-alive) | Leaves the panel as it is. |

So there is no "off" through brightness: dark is a sleep (HAN) or black key images.

### Watchdog

Once started, the device drops off USB and comes back about 30 to 35 seconds after the last command it was sent (reads
do not count). This happens too when a program stops driving it. A keep-alive (`CONNECT`) every 8 seconds stops it;
`MacroDeckDevice` sends it on a timer while the device is open.

### How the library drives it

1. `Start`: DIS, then LIG. Once per open or reopen.
2. `SetPanelBackground`: LOG of the whole panel, for the key borders and frames (`MacroDeckImage.Frames` and
   `EncodePanel`). It is skipped when the same background is already on show (a SHA-256 of the JPEG); the wake in
   `Start` forgets it, so it is written again after each start.
3. `SetKeyImage`, `Blank` and `BlankAll`: BAT only. Blank draws a black (or chosen) key image; it never clears.
   Animation goes through `SetKeyImage`, so only the 64x64 centre of each key changes.
4. Never DIS or CLE after the start. `Wake` and `ClearDisplay` remain as documented low-level calls; nothing else uses
   them.

On a replug the device comes back showing the flash image but needs DIS for input, so a reopen is DIS, LOG and a full
redraw of the keys.

### Flash budget

Each LOG wears the flash. The accepted budget is one LOG each time the device is opened or reopened, plus one each time
the layout (the background) changes. Animation never writes flash. Whether the firmware skips the write for identical
content is not known, and was not tested, to save flash. A device that reconnects often (a bad cable, or missed
keep-alives) spends more; if that shows up, raise it. A calibration costs two (section 5).

A program that uses a black background writes none: the wake (DIS) already leaves one, so it passes no panel
background and never sends LOG. That is the zero-flash default; a program that wants its own background pays the budget
above.

The host going to sleep stops the keep-alives, so the device resets and comes back when the host wakes: a reconnect,
with its flash write, after every sleep of the computer it is plugged into.

## 5. Panel geometry and calibration

The windows sit in front of the LCD, so where each one falls on the panel depends on where you sit. The offsets suit a
right-handed user, with the device to the left of the mouse: from there the slots look centred. From a left-handed
position they look a little off. So the windows are stored from three viewpoints (`MacroDeckViewpoint`: right-handed,
the default, front and left-handed; `MacroDeckPanel.Windows` and `For`).

### Measured

A first calibration ruler was written as the background straight after a wake, and showed at once: so a background
written after DIS shows, as the start sequence needs. Its small digits in 2-pixel steps were hard to read; but since
the keys sit on an even pitch, only the outer edges of the 3x2 block are needed. The knob calibration (below) then read
them on one unit, from each viewpoint (in panel pixels, x across and y down as you read the device; the
answers in brackets):

| Viewpoint | Left | Top | Right | Bottom | Window x |
| --- | --- | --- | --- | --- | --- |
| Right-handed (default) | 20 (Left5) | 22 (Top5) | 306 (Right5) | 202 (Bottom5) | 20, 124, 228 |
| Front | 14 (Left3) | 22 (Top5) | 304 (Right6) | 202 (Bottom5) | 14, 120, 226 |
| Left-handed | 10 (Left2) | 22 (Top5) | 298 (Right8) | 202 (Bottom5) | 10, 115, 220 |

Viewing angle moves the windows only sideways. The windows are 78x70, spread evenly over that block
(`MacroDeckCalibration.EvenWindows`): y 22 and 132 from every viewpoint. The 64x64 slots are from a photo of magenta
slot markers over the first ruler: x 21, 126, 231 and y 25, 134.

These are the built-in defaults of the SOOMFON SE profile, `Calibrated: true`, for every device of this model: units
are expected to match, or nearly, so no one needs to calibrate. Starting a device never asks for a calibration, and
the defaults cost no flash beyond the program's normal background write. The calibration is an optional override: a
program can save `MacroDeckCalibrator.Windows()` per device (by serial number, say) and apply it with
`MacroDeckPanel.WithWindows`; with nothing saved, it uses the defaults.

### Borders bleed

Anything outside a window is hidden by the bezel. So `MacroDeckImage.Frames` paints each key's border over its window
from every viewpoint and its slot together, grown by a bleed (6 pixels by default), and stops short of the next key.
The border then fills the visible margin wherever the user sits, without exact calibration. Calibration matters only
for fine detail placed exactly on a window edge.

### Key icons

A key image fills its 64x64 slot, but the window in front of it is offset differently from each viewpoint, so a full
icon looks off-centre and its edges can be hidden. `MacroDeckIconFit` picks how an icon is placed
(`MacroDeckIcon.Place`, or `MacroDeckDevice.SetKeyIcon` with the device's `IconFit` and `Viewpoint`):

- `Centred`, the default: the icon is drawn smaller than the slot and moved by the key's offset for the viewpoint (the
  window's centre less the slot's, `MacroDeckIcon.Offset`), so it looks centred from where the unit sits. Its side
  (`MacroDeckIcon.CentredSize`) is the slot's less twice the largest offset of any key from any viewpoint, so at every
  offset it stays in the slot and in the part of the window every viewpoint sees. For the SOOMFON SE the offsets are
  about +6 pixels across for right-handed, 0 for front and -4 for left-handed, and 0 or 1 down, so the icon is 52x52.
- `FullSlot`: the icon fills the whole slot, as before.

The viewpoint is where the unit sits for the user: right-handed (to the left of the mouse, the default), front, or
left-handed (to the right of the mouse). Draw keys `Centred` on black and take the viewpoint from your own
setting (`RightHanded`, `Front` or `LeftHanded`).

### Calibration on the device

`MacroDeckCalibration` draws the ruler: black, with four markers only, one on each outer edge of the block. Top is the
top edge of key 1, Right the right edge of key 3 (top right), Left the left edge of key 4 (bottom left) and Bottom the
bottom edge of key 6. Each marker is the edge's name in yellow and the white digits 0 to 9, each 3 pixels further in
(0 is 14 pixels outside the estimated edge, 9 is 13 inside). Each digit has its own short white tick on the side facing
the edge it measures (its left side for Left, its top for Top, and so on); the tick's position is what the digit
measures. Steps of 3 pixels let the digits be about twice the size 2-pixel steps allowed. The lowest digit whose tick is
seen whole pins that edge to 3 pixels.

`MacroDeckCalibrator` lets any program run the calibration on the device itself. It writes the ruler as the
background, and a key with no marker (key 2) shows the question: the edge's name with a question mark ("Left?"), and a
digit, large. The user turns the big knob until the digit matches the lowest one whose tick they can see whole, and
presses the knob; the first round button goes back. A press within 600 ms of the last is ignored. It asks Left, Top,
Right and Bottom, then shows DONE with the four answers and ignores input; `Windows()` spreads the windows evenly over
the block they give, and `Apply` stores them for a viewpoint (`MacroDeckPanel.WithWindows`). `Begin()` again restarts the questions without writing
the ruler again.

The live test `Runs_the_knob_calibration` holds before the ruler until a trigger file appears, and starts each round
(right-handed, front, left-handed) only on its own trigger, so a knob press can never run on into the next round. Before
each round key 5 shows where to put the device (`MacroDeckCalibrator.PlacementKey`): a small top-down diagram of a
keyboard bar, a mouse dot and the device, left of the mouse for right-handed, centred for front and right of the mouse
for left-handed, under R-HAND, FRONT or L-HAND. During a round it shows "Turn: digit / Press: OK / Left: back".
A redo trigger repeats a round; the white background is written back only on an explicit restore trigger.

Flash cost: the ruler is one write, and further rounds on the same open device (another viewpoint, a retry) cost none,
because the ruler is already on show. Answers are drawn on key images, which do not touch the flash. Writing the
program's own background back afterwards is a second write. A reconnect during calibration wakes the device, which
blanks the ruler, so it costs one more.

## 6. Still to check

- [ ] Does the background dim with the keys under `LIG`?
- [ ] After `HAN` then `DIS`, does the background come back too, or only the key images?
- [ ] Does Caps Lock or any key stroke come from the keyboard interface (section 3)?
- [ ] The slot positions to 2 pixels (the windows are measured; the slots are from a photo).
- [ ] Unplug and replug while a program holds the device: does it report a problem, reopen, write the background and
  redraw? (The live guided session reopens after a replug.)
- [ ] What happens if the vendor app starts while this library holds the device? It has not been tried.

## 7. Other models

Other models (Ajazz AKP03 family, Mirabox N3, TreasLin N3, Redragon SS-551, Mars Gaming MSD-TWO) stay disabled until
each is checked on its own hardware. No source gives a Basicolor product ID: check its ID in Device Manager.
