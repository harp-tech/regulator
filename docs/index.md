---
title: Getting started
---

# Harp Regulator

Harp Regulator is a cross-platform launcher for Harp device apps. It lists the serial ports on the machine, identifies the Harp device on a selected port through its `WhoAmI` register, looks up the app registered for that device, installs the matching app version, and launches it. It can also update the firmware of the device.

## Installation

Harp Regulator is published for Windows, Linux, and macOS on the [Releases](https://github.com/harp-tech/regulator/releases) page. Every package includes the .NET runtime used by Regulator and its device apps, so no other installation is required.

# [Windows](#tab/windows)

[Download installer](https://github.com/harp-tech/regulator/releases/latest/download/Harp.Regulator-win-x64.msi){class="btn btn-success"} [Download portable zip](https://github.com/harp-tech/regulator/releases/latest/download/Harp.Regulator-win-x64.zip){class="btn btn-warning"}

Run the installer to install Regulator for the current user without administrator rights and add Harp Regulator to the Start menu. Installing a newer release replaces the previous one.

Alternatively, to run Regulator without installing anything, extract the portable zip to any folder and run `Harp.Regulator.exe` from there.

# [Linux](#tab/linux)

[Download tarball](https://github.com/harp-tech/regulator/releases/latest/download/Harp.Regulator-linux-x64.tar.gz){class="btn btn-success"}

Extract the tarball, then run `Harp.Regulator` from the extracted folder.

```sh
tar xzf Harp.Regulator-linux-x64.tar.gz
cd Harp.Regulator
./Harp.Regulator
```

Opening a serial port needs permission to access its device file. On Ubuntu and Debian, that permission is granted to members of the `dialout` group. If Regulator reports that a port could not be opened, add the current user to the group and log in again.

```sh
sudo usermod -a -G dialout $USER
```

# [macOS](#tab/macos)

[Download for Apple silicon](https://github.com/harp-tech/regulator/releases/latest/download/Harp.Regulator-osx-arm64.zip){class="btn btn-success"} [Download for Intel](https://github.com/harp-tech/regulator/releases/latest/download/Harp.Regulator-osx-x64.zip){class="btn btn-success"}

Extract the zip and move `Harp.Regulator.app` to the Applications folder. Regulator requires macOS 12 or later.

The app is not signed, so macOS blocks it the first time it is opened. To allow it, open the app once, then open System Settings, select Privacy & Security, and select Open Anyway next to the message about `Harp.Regulator`. After a confirmation, macOS opens the app normally from then on.

If macOS instead reports that the app is damaged, remove the quarantine attribute added when the zip was downloaded, then open the app again.

```sh
xattr -dr com.apple.quarantine /Applications/Harp.Regulator.app
```

***

Once installed, [Launching a device app](articles/launch.md) describes how to identify a device and start its app, and [Updating firmware](articles/firmware.md) describes how to update its firmware.

## License

`Harp.Regulator` is released as open source under the [MIT license](https://licenses.nuget.org/MIT).
