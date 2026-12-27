<p align="center">
<picture>
  <source media="(prefers-reduced-motion: reduce) and (max-width: 640px)" srcset="docs/images/hero-phone.png">
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/hero.png">
  <source media="(max-width: 640px)" srcset="docs/images/hero-phone.webp">
  <img src="docs/images/hero.webp" alt="Tracker Flasher puts new firmware on six trackers at the same time. Each one shows its own progress and ends with: Done. The tracker runs the new version." width="100%">
</picture>
</p>

<p align="center">
<a href="https://github.com/Hemiize/slimevr-tracker-flasher/raw/main/TrackerFlasher.exe"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/button-download-dark.svg"><img src="docs/images/button-download-light.svg" alt="Download" height="40"></picture></a>
<a href="#how-to-use-it"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/button-use-dark.svg"><img src="docs/images/button-use-light.svg" alt="How to use it" height="40"></picture></a>
<a href="#does-it-fit-my-trackers"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/button-fits-dark.svg"><img src="docs/images/button-fits-light.svg" alt="Does it fit mine?" height="40"></picture></a>
</p>

A small Windows program that updates the firmware of **NekoNya SlimeVR trackers** (the nRF kind with a USB receiver, also called Smol Slimes). Without it, you put every tracker into flash mode by hand and copy a file onto a drive that vanishes with a Windows error, even when everything went well.

> [!NOTE]
> **How far it is tested:** its flashing engine has updated eight real trackers, one after another. After that it learned to leave other kinds of trackers alone. That newest version, the window and flashing several at once have only run with made-up trackers so far. Start with one tracker, then do the rest.

## Does it fit my trackers?

| Yours | |
|---|---|
| ✅ **NekoNya trackers** | firmware file `nekonya_tracker_uf2.uf2` |
| ❌ **Other nRF / Smol Slime trackers** | recognized and left alone |
| ❌ **Wi-Fi SlimeVR trackers** (ESP) | use the SlimeVR app |
| ❌ **The receiver** | refused, [update it by hand](#the-receiver) |

You need Windows 10 or 11 (64-bit) and a USB cable that carries data, not only power.

## How to use it

1. **Get the firmware.** Download `nekonya_tracker_uf2.uf2` from the [firmware releases](https://github.com/jitingcn/SlimeVR-Tracker-nRF/releases). This program does not come with any.
2. **Get the program.** Download [`TrackerFlasher.exe`](https://github.com/Hemiize/slimevr-tracker-flasher/raw/main/TrackerFlasher.exe) and put it into the same folder. It then finds the firmware by itself. You can also pick the file or drop it onto the window.
3. **Close SlimeVR** and plug your trackers in. A hub is fine. They show up within a few seconds.
4. **Press Flash.** Trackers with a different version are already ticked. Leave them plugged in until each one says *Done*.
5. **Lay them flat and still** for a minute afterwards.

Pairing and calibration stay on the tracker.

> [!TIP]
> Windows may warn about an unknown publisher, because the program is not signed. If you would rather not trust a stranger's `.exe`, [build it yourself](#build-it-yourself). It takes one double-click and nothing to install.

### The receiver

Trackers and receiver need matching firmware, so update both. For the receiver, take `SlimeNRF_NekoNya_Receiver.uf2` from the [receiver releases](https://github.com/jitingcn/SlimeVR-Tracker-nRF-Receiver/releases). Press its RST button three times quickly and copy the file onto the drive that appears.

## When something goes wrong

Every tracker tells you what happened to it and what to do next.

<p align="center">
<img src="docs/images/messages.png" alt="Eight trackers: five are done, one is up to date, one broke off at 44 percent and can be flashed again, one is in use by another program" width="620">
</p>

<details>
<summary><b>My tracker does not show up</b></summary>

- Is it switched on?
- Many cables and some charging docks only carry power. Try the cable or port of a tracker that does show up.
</details>

<details>
<summary><b>It did not go into flash mode</b></summary>

Press the tracker's button four times quickly. It blinks red, shows up as a drive, and the program can flash it.
</details>

<details>
<summary><b>The copy broke off</b></summary>

The tracker stays in flash mode. Plug it in properly and flash it again.
</details>

## What it checks

**The file, before anything is sent**
- It is complete and undamaged, block by block.
- It is made for this chip and this tracker, not for the receiver.
- It only writes to the firmware's own area. The bootloader, your way back if a firmware is bad, is never touched.

**The tracker, before anything is written**
- It is a NekoNya tracker. Anything else on USB is left alone.

**The result**
- The tracker restarts and is asked for its version. Only if that is the version from the file does it say *Done*.

## Try it without a tracker

```
TrackerFlasher.exe --demo
```

This opens the window with eight made-up trackers, some of them with problems. It touches nothing on USB.

## Build it yourself

Double-click `build.cmd`. It uses the C# compiler that is part of Windows.

| Command | What it does |
|---|---|
| `build.cmd` | builds `TrackerFlasher.exe` |
| `run-tests.cmd` | runs the tests with made-up trackers |
| `run-tests.cmd <folder>` | also checks the `.uf2` files in that folder |
| `run-tests.cmd --list` | lists the real trackers on USB, only reads |

| File | What is in it |
|---|---|
| [`src/Core.cs`](src/Core.cs) | file check, finding trackers, flashing |
| [`src/App.cs`](src/App.cs), [`src/Window.xaml`](src/Window.xaml) | the window |
| [`src/Sim.cs`](src/Sim.cs) | the made-up trackers |
| [`tests/Tests.cs`](tests/Tests.cs) | the tests |
| [`tools`](tools) | makes the icon and the pictures on this page |

**Want it for another tracker?** The tracker's board name is `Firmware.Board` in `src/Core.cs`. The drive check in `InspectDrive` looks for the bootloader's board ID, and `Firmware.AreaEnd` must match the chip's flash layout. Try it on a tracker you can recover.

## License

[MIT](LICENSE). A hobby project, not made by or connected to SlimeVR or NekoNya. Flashing is at your own risk.
