# Harp Regulator

A cross-platform launcher for Harp device apps. It identifies the Harp device on a serial port, installs and launches the app registered for that device, and updates its firmware.

## Installation

Download the package for Windows, Linux, or macOS from the [Releases](https://github.com/harp-tech/regulator/releases) page. Every package includes the .NET runtime that Regulator and its device apps use, so no other installation is required.

## Documentation

For usage and further details, refer to the [Harp Regulator documentation](https://harp-tech.org/regulator).

## Building from source

The repository follows the standard Harp software layout, with the app project under `src/Harp.Regulator/` and shared build infrastructure under `build/`.

```sh
dotnet restore
dotnet build --configuration Release
```

To produce a per-platform build:

```sh
dotnet publish src/Harp.Regulator --configuration Release --runtime <RID>
```

where `<RID>` is one of `win-x64`, `linux-x64`, `osx-x64`, or `osx-arm64`. The published app runs on the .NET runtime in a `dotnet` folder next to its executable, so install the runtime there with the [dotnet-install scripts](https://learn.microsoft.com/dotnet/core/tools/dotnet-install-script) before running it.

## License

`Harp.Regulator` is released as open source under the [MIT license](https://licenses.nuget.org/MIT).
