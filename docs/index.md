---
title: Getting started
---

# Harp Regulator

Harp Regulator is a cross-platform launcher for Harp device apps. It lists the serial ports on the machine, identifies the Harp device on a selected port through its `WhoAmI` register, looks up the app registered for that device, installs the matching app version, and launches it.

## Installation

Download the package for Windows, Linux, or macOS from the [Releases](https://github.com/harp-tech/regulator/releases) page. Every package includes the .NET runtime that Regulator and its device apps use, so no other installation is required. The steps for each platform are described in [Installation](articles/install.md).

Once installed, [Launching a device app](articles/launch.md) describes how to identify a device and start its app.

## License

`Harp.Regulator` is released as open source under the [MIT license](https://licenses.nuget.org/MIT).
