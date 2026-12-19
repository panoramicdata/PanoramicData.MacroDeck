# PanoramicData.MacroDeck

Drives Mirabox N3-family macro keyboards (SOOMFON, Ajazz, Mirabox) over plain USB HID, with no vendor software: LCD
key images, the panel background, brightness, and the keys, buttons and knobs as input.

## Supported devices

| Model | USB id | Status |
| --- | --- | --- |
| SOOMFON Stream Controller SE | 1500:3001 | Verified on hardware |

Other N3-family models are listed in `MacroDeckProfiles.All` for research only. They are not verified and are never
opened.

## Safety

Only an exact, allow-listed vendor and product id pair is ever opened (`MacroDeckProfiles.Allowed`). No other HID
device is opened, even to identify it. Each panel background write (`SetPanelBackground`) wears the device's flash, so
write one only when the background changes. With no background the panel stays black and nothing is written to flash.

## Key icons

The key windows stand in front of the LCD, so where a window falls on its 64x64 slot depends on where the user sits.
Set where the unit sits for the user with `MacroDeckDevice.Viewpoint`:

- `RightHanded` (the default): the unit is to the left of the mouse.
- `Front`: the unit is straight in front of the user.
- `LeftHanded`: the unit is to the right of the mouse.

`MacroDeckDevice.SetKeyIcon` draws an icon of any size on black, placed as `MacroDeckDevice.IconFit` says:

- `MacroDeckIconFit.Centred` (the default): the icon is drawn smaller than the slot (52x52 on the SOOMFON SE) and moved
  so that it looks centred in its window from that viewpoint. It always stays inside the part of the window that every
  viewpoint can see.
- `MacroDeckIconFit.FullSlot`: the icon fills the whole 64x64 slot. Its edges may be hidden from some viewpoints.

`MacroDeckIcon.Offset`, `MacroDeckIcon.CentredSize` and `MacroDeckIcon.Area` give the geometry, for drawing your own
key images.

## Licence

MIT. The embedded font, MacroDeck Mono, is a cut of Cascadia Mono under the SIL Open Font License 1.1. See
THIRD-PARTY-NOTICES.txt.
