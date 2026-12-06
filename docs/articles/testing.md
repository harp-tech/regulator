# Testing unpublished apps

Three environment variables change where Regulator looks for apps and which version it downloads. They are meant for testing an app or a registry change before it is published, and for computers that cannot reach nuget.org. Set them before starting Regulator.

## Package feed

`HARP_REGULATOR_FEED` sets the package source that apps are downloaded from, either a folder that contains `.nupkg` files or the URL of a NuGet feed. It replaces nuget.org, so only the apps in that feed can be downloaded.

```powershell
$env:HARP_REGULATOR_FEED = 'C:\Packages'
```

Downloaded packages are kept in the same package folder whichever source they came from, and a version already in that folder is not downloaded again. A test package should therefore have a version that has never been downloaded, such as a prerelease version like `3.4.1-dev.1`, selected as described in [App version](#app-version).

## Device registry

`HARP_REGULATOR_REGISTRY` sets a folder or a web address that contains a `whoami.yml` file, which is read instead of the published registry. The saved copy of the published registry is neither read nor updated while it is set.

```powershell
$env:HARP_REGULATOR_REGISTRY = 'C:\Packages'
```

## App version

`HARP_REGULATOR_APP_VERSION` sets the version of the app to download, instead of the firmware version reported by the device. An exact version selects that version only, and a NuGet version range selects the latest version within it.

```powershell
$env:HARP_REGULATOR_APP_VERSION = '3.4.1-dev.1'
```

On Linux and macOS, set the variables with `export` in the shell that starts Regulator.

```sh
export HARP_REGULATOR_FEED=~/packages
```
