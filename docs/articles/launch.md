# Launching a device app

The Devices tab identifies the Harp device on the selected port, then downloads and launches the app registered for that device.

## Identifying a device

Select a port in the list on the left. Regulator reads the identity of the device on that port and shows its name, its `WhoAmI` identifier, its firmware version, and its hardware version. A device is identified only when its port is selected, and the list keeps the name of each device identified so far. Select Refresh after connecting or disconnecting a device.

![Regulator listing a serial port](../images/regulator.png){width=600}

When the port does not answer as a Harp device, the pane shows the reason instead.

- **No response.** Nothing answered on the port. The device may not be a Harp device, or it may still be starting up.
- **Port could not be opened, and another application may be using it.** Close any other app connected to the device, or check that the current user has permission to open the port.
- **Port could not be opened, and it may have been disconnected.** Reconnect the device and select Refresh.
- **No device app is registered.** The device was identified, but no app is published for it.
- **No app is published for the firmware of the device.** An app is registered, but none of its releases matches the firmware the device runs. When a newer firmware release is available, the pane also shows an Update firmware button, which opens that release on the Firmware tab, as described in [Updating firmware](firmware.md).

## Downloading the app

When an app is registered for the device and has not been downloaded yet, the pane shows who publishes it, its license, its project website, and the package source it comes from. The package and version to be downloaded are shown at the bottom of the pane.

![Regulator showing the app for an identified device](../images/regulator-download.png){width=600}

Device apps are published by their authors, not by Regulator, and run on the computer with the permissions of the person who starts them. Download is enabled once the checkbox below the app details is selected, which accepts the license of the app and its use on this computer.

Regulator downloads the latest patch of the firmware version reported by the device. For a device that reports firmware 3.4, it downloads the latest 3.4 release. Each version is downloaded once and kept in the NuGet package folder of the current user for later use.

## Launching the app

Select Launch to start the app on the selected port. The app opens connected to that port, and the port shows Running until the app is closed, so only one app is started for each port. Regulator keeps track of the apps it started itself, so an app left open after Regulator was closed does not show as running.

## Device registry

Regulator finds the app for each device in the Harp device registry, published at [harp-tech.org/whoami](https://harp-tech.org/whoami/). The registry is read when Regulator starts and whenever the port list is refreshed. A copy is saved after each successful read, so Regulator can still find apps when the registry cannot be reached. The status bar at the bottom of the window shows where the registry was read from.
