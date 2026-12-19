# PanoramicData.MacroDeck

[![NuGet](https://img.shields.io/nuget/v/PanoramicData.MacroDeck)](https://www.nuget.org/packages/PanoramicData.MacroDeck/)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

> **Need help with APIs or .NET?** Panoramic Data are experts in APIs and .NET, and we can help with your development. [Contact us](https://www.panoramicdata.com/contact-us) or see our [software services](https://www.panoramicdata.com/services/software).

Drive SOOMFON / Mirabox N3-family macro keyboards (LCD keys, buttons, knobs) over USB HID with no vendor software.

Supports .NET 11.0.

## What It Does

These cheap Stream Deck-style controllers (SOOMFON, Ajazz, Mirabox and others) are plain USB HID devices. This library
opens one directly and gives you:

- **Input**: LCD key, round button, knob press and knob turn events, parsed from the HID reports.
- **Display**: 64x64 key images, a full-panel background (with per-key borders and frames), brightness and sleep.
- **Calibration**: the key windows sit behind a bezel, so where each one falls on the panel depends on where you sit.
  Built-in measured defaults mean most users never calibrate; an on-device, knob-driven calibration is available as an
  optional override.
- **Keep-alive**: the device resets about 30 seconds after the last command, so the library keeps it alive and reopens
  it after a reconnect.

Only an exact allow-listed vendor:product pair is ever opened. Today the SOOMFON Stream Controller SE (1500:3001) is
enabled; other models stay disabled until checked on real hardware.

## Clean room

Written from published protocol facts and measurements on real hardware, not copied from any other implementation.
Facts-only citations: the vendor's [StreamDock Device SDK](https://github.com/MiraboxSpace/StreamDock-Device-SDK) (MIT),
and other open implementations for protocol facts such as packet framing.

## Documentation

- [Device validation](docs/device-validation.md): what the real device does, the display commands, the watchdog,
  panel geometry and calibration.

## Building and testing

```powershell
dotnet build
dotnet test
```

The live tests talk to a real controller and are skipped unless `MACRODECK_LIVE=1`. They never run in CI. See
[Device validation](docs/device-validation.md#2-opt-in-live-tests).

## Contributing and security

See [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md).

## License

MIT. See [LICENSE](LICENSE).
