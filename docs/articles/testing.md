# Testing unpublished releases

Three environment variables change where Regulator looks for apps and firmware, and select the release to download. They are meant for testing an app, a firmware package, or a registry change before it is published, and for computers that cannot reach nuget.org. Set them before starting Regulator.

## Package feed

`HARP_REGULATOR_FEED` sets the package source used to download apps and firmware, either a folder that contains `.nupkg` files or the URL of a NuGet feed. It replaces nuget.org, so only the packages in that feed can be downloaded.

```powershell
$env:HARP_REGULATOR_FEED = 'C:\Packages'
```

A version already in the package folder is not downloaded again, whatever its source. A test package should therefore use a new version number.

## Device registry

`HARP_REGULATOR_REGISTRY` sets a folder or a web address that contains a `whoami.yml` file, which is read instead of the published registry. The saved copy of the published registry is neither read nor updated while it is set.

```powershell
$env:HARP_REGULATOR_REGISTRY = 'C:\Packages'
```

## Release version

`HARP_REGULATOR_RELEASE_VERSION` sets which release of the app and firmware to download. Set it to an exact version, or to a NuGet version range to get the latest version in that range.

```powershell
$env:HARP_REGULATOR_RELEASE_VERSION = '3.4.1-dev.1'
```

On Linux and macOS, set the variables with `export` in the shell that starts Regulator.

```sh
export HARP_REGULATOR_FEED=~/packages
```
