# Updating firmware

The Firmware tab updates the firmware of the device on the selected port, either to the latest release published for it or from a firmware file. A blue dot on the tab shows that a newer release is available for an identified device.

## Updating to the latest release

Select a port and open the Firmware tab. The tab shows the firmware the device runs and, when a newer release is available, which release that is. Firmware releases are published by the authors of each device, not by Regulator.

![Regulator offering a firmware update](../images/regulator-firmware.png){width=600}

Select Write firmware to start the update. Regulator downloads the release if needed and writes it to the device. The tab shows the progress of the update, and Cancel appears only while the update can still be stopped safely. Keep the device connected until the update completes. Once the update completes, the tab shows the firmware the device runs, and Done clears the result.

## Updating from a file

The Load firmware from file button opens a firmware file instead of the latest release, such as a preview build or an earlier release. The button appears on the Firmware tab when no release update is offered, and the same command is available at any time in the menu that opens when a port is right-clicked.

The name of the file must follow the [firmware image naming convention](https://harp-tech.org/toolkit/articles/update.html#firmware-image-names) of the Harp toolkit. Regulator cannot confirm where a file came from, so write only files from a trusted source.

Devices built on the ATxmega core take Intel HEX files, and devices built on the Pico core take UF2 files. A file that does not match the device is refused, and the device keeps its previous firmware.

## When an update fails

When an update fails after the device restarted, the device may be waiting in its bootloader. The tab then says what to do and offers Retry, which writes the same firmware again.

- **The device may be waiting in its bootloader.** Keep the device connected and select Retry.
- **The device ignored the request to restart.** Some Pico 2 boards with older firmware cannot restart in BOOTSEL mode on request. Reconnect the device while holding its BOOTSEL button, then release it and select Retry.
- **Other devices are in BOOTSEL mode.** Disconnect the other devices in BOOTSEL mode, then select Retry.
- **The device is in BOOTSEL mode, but the computer cannot access it.** Set up the computer for updating Pico devices, as described in the [firmware update guide](https://harp-tech.org/toolkit/articles/update.html) of the Harp toolkit, then select Retry.

Retry is offered twice. If the update still fails, disconnect the device and connect it again. A device that does not start then has to be recovered by hand, as described in the firmware update guide.

Regulator remembers which firmware to retry only until it is closed, so keep it open until the update completes. A device that is already in BOOTSEL mode when Regulator starts has no serial port, so it does not appear in the port list.

> [!Note]
> On Linux, updating a device built on the Pico core needs the `libusb-1.0` package of the distribution.
