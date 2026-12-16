# DAC-70 Setup

A cross-platform app for configuring the [Datavideo DAC-70](https://www.datavideo.com/eu/product/DAC-70)
cross converter over USB. Its settings can be kept as named
configurations and applied to the converter again at any time.

The app is built with .NET MAUI as part of a bachelor's thesis at the Faculty of Informatics,
Masaryk University.


## Features

- Create, rename and delete named configurations, stored locally on the device
- Add settings to the named configurations
- Read the current settings from a connected DAC-70
- Apply a whole configuration, or only selected settings, to a connected DAC-70
- Export a configuration to a YAML or JSON file and import it back
- Reset a connected DAC-70 to its factory settings
- English and Czech user interface
- Light and dark theme


## Supported platforms

| Platform             | Minimum version                    | Status                                                                 |
|----------------------|------------------------------------|------------------------------------------------------------------------|
| Android              | 7.0 (API 24), with USB OTG         | Supported and tested                                                   |
| Windows              | 10 version 1809 (build 17763), x64 | Supported and tested                                                   |
| macOS (Mac Catalyst) | 14 Sonoma                          | Supported and tested                                                   |
| iOS                  | 15.0                               | The app runs, but it cannot connect to the device: iOS does not give apps access to USB HID devices |


## Download

Ready-made builds are attached to every [GitHub release](https://github.com/marekbalota/dac-70-setup/releases):

- **Android**: `DAC70Setup-vX.Y.Z-android.apk`. Open it on the phone or tablet and allow installing
  apps from this source when Android asks.
- **Windows**: `DAC70Setup-vX.Y.Z-windows-x64.zip`. Unpack it anywhere and run `DAC70Setup.exe`;
  nothing else needs to be installed. The app is not code-signed, so Windows SmartScreen may warn on
  the first start (*More info* → *Run anyway*).


## Requirements

### Hardware

- A Datavideo DAC-70
- A USB cable to connect to it
- On Android, a device that supports USB host mode (often called USB OTG)

### Development

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)
- The .NET MAUI workload:
  ```sh
  dotnet workload install maui
  ```
- For Android: the Android SDK and a JDK. Visual Studio installs both with its .NET MAUI workload; without it,
  see [installing the .NET for Android dependencies](https://learn.microsoft.com/dotnet/android/getting-started/installation/dependencies)
- For macOS and iOS: a Mac with the latest Xcode
- Optionally an IDE: Visual Studio 2026 or JetBrains Rider


## Building and running

The solution is [src/DAC70Setup.slnx](src/DAC70Setup.slnx). In an IDE, open it, select the
`DAC70Setup` project, pick the target platform and run it.

From the repository root, build and launch the app project for one platform at a time:

```sh
# Android
dotnet run --project src/DAC70Setup/DAC70Setup.csproj -f net11.0-android

# Windows
dotnet run --project src/DAC70Setup/DAC70Setup.csproj -f net11.0-windows10.0.19041.0

# macOS
dotnet run --project src/DAC70Setup/DAC70Setup.csproj -f net11.0-maccatalyst
```

Release builds are created with `dotnet publish`, also from the repository root:

```sh
dotnet publish src/DAC70Setup/DAC70Setup.csproj -c Release -f net11.0-android
dotnet publish src/DAC70Setup/DAC70Setup.csproj -c Release -f net11.0-windows10.0.19041.0
dotnet publish src/DAC70Setup/DAC70Setup.csproj -c Release -f net11.0-maccatalyst -p:CreatePackage=false
```

The Android build produces an `.apk` for sideloading. The Windows build is an unpackaged,
self-contained x64 app, so it runs without installing .NET or the Windows App SDK. A locally
published APK is signed with the debug key, so it cannot update an app installed from a GitHub
release; uninstall that one first.

The macOS build has to be published on a Mac. It produces `DAC-70 Setup.app` in
`src/DAC70Setup/bin/Release/net11.0-maccatalyst`, for both Intel and Apple silicon Macs. Without
`-p:CreatePackage=false` it produces a `.pkg` installer instead.

The version on the Settings page comes from the latest `vX.Y.Z` git tag ([MinVer](https://github.com/adamralph/minver)),
so build from a clone that includes the tags.

Debug builds also offer a *Virtual* transport next to USB. It emulates two DAC-70s, so the app can
be tried without being connected to the DAC-70.


## Running the tests

The tests are in [src/DAC70Setup.Tests](src/DAC70Setup.Tests) and need no device. From the
repository root:

```sh
dotnet test --project src/DAC70Setup.Tests/DAC70Setup.Tests.csproj
```

GitHub Actions also runs them on every pull request and push to `main`, and before every release.

The hardware tests in [src/DAC70Setup.HardwareTests](src/DAC70Setup.HardwareTests) check the protocol
against a real DAC-70 on Windows. They change every setting except Position and Size and put the original
value back, and they skip themselves when no DAC-70 is attached. Position and Size are left out because the
DAC-70 applies them only with an input signal on the right Input Source. CI never runs them. With the DAC-70
plugged in:

```sh
dotnet test --project src/DAC70Setup.HardwareTests/DAC70Setup.HardwareTests.csproj --output Detailed
```

`--output Detailed` shows what the device reported, such as its firmware version and how long each read took.


## Usage

1. Connect the DAC-70 to the computer, phone or tablet with a USB cable.
   On Android, the system offers to open the app when the converter is plugged in and asks for
   permission to access it.
2. Create a configuration on the *Configurations* page. It can be created empty, as a copy of another
   configuration, from the current state of the converter or from
   a YAML or JSON file.
3. Edit the settings you want to change.
4. Open the configuration's operations page and choose *Send to device* to apply it, or
   *Export to file* to save it. The app reads every sent setting back from the device. If the
   device did not apply some of them, the status bar says so, and *Details* lists each one with the
   value sent and the value the device kept.


## Project structure

| Project                                                  | Purpose                                                                      |
|----------------------------------------------------------|------------------------------------------------------------------------------|
| [DAC70Setup](src/DAC70Setup)                             | The app head: platform entry points, app icon, splash screen                 |
| [DAC70Setup.BL](src/DAC70Setup.BL)                       | Pages, view models, controls, services and localized resources               |
| [DAC70Setup.Core](src/DAC70Setup.Core)                   | Models, the setting catalog and protocol, YAML/JSON import and export        |
| [DAC70Setup.Data](src/DAC70Setup.Data)                   | Local storage of configurations as YAML files                                |
| [DAC70Setup.Transport](src/DAC70Setup.Transport)         | USB communication with the converter, and the virtual DAC-70 of Debug builds |
| [DAC70Setup.Tests](src/DAC70Setup.Tests)                 | Unit and integration tests, run without a device                             |
| [DAC70Setup.HardwareTests](src/DAC70Setup.HardwareTests) | Tests against a real DAC-70 on Windows, run by hand                          |

The DAC-70 communicates as a USB HID device (vendor ID `0x1164`, product ID `0xB246`) using
64-byte reports. On Android the app uses the platform USB host API; on Windows and macOS it uses
[HidSharp](https://www.nuget.org/packages/HidSharp).


## Known limitations

- iOS cannot communicate with the device at all (see [Supported platforms](#supported-platforms)).


## Acknowledgements

- The implementation of the USB protocol is built on the findings of the thesis
  [Setup utility for Datavideo DAC-70 cross-converter](https://is.muni.cz/th/z4oh4/)
  by Martin Janů.
- [IBM Plex](https://github.com/IBM/plex) fonts, under the
  [SIL Open Font License 1.1](https://openfontlicense.org/).
- [Font Awesome Free](https://fontawesome.com/license/free) icons, under
  [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) (the font files under the SIL OFL 1.1).
- [HidSharp](https://software.seekye.com/hidsharp) by James F. Bellinger, used for the USB
  communication on Windows and macOS, under the
  [Apache License 2.0](https://www.apache.org/licenses/LICENSE-2.0).

The other libraries and all the license texts are in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which is also included in the app.


## License

Copyright 2026 Marek Balota. Released under the BSD 3-Clause License, see [LICENSE](LICENSE).

This is an independent project, not affiliated with, endorsed by or sponsored by Datavideo.
Datavideo is a registered trademark of Datavideo Technologies Co., Ltd. The names Datavideo,
DAC-70 and DAC-70 Center are used only to identify the supported device and its official software.
