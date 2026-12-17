# gcp-recover

Opens an Extron GCP (Global Configurator Pro) project file and pulls out the devices, their settings, and any saved passwords, for when the only copy left is on the processor.

![Version](https://img.shields.io/badge/version-1.0.0-blue)
![Platform](https://img.shields.io/badge/platform-Windows%20%C2%B7%20.NET%204.7.2-informational)
[![License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/how-it-works-dark.svg">
  <img alt="GCPRecover takes a project file, encrypted or not, drives GCP to build an unencrypted .gcp, and reads out a project dump, a device summary, and credentials" src="docs/images/how-it-works-light.svg" width="760">
</picture>

## What it does

- Gets the processor's admin and user passwords back when a project file is all you have, along with touch panel and device logins, each with its device's address and port.
- Reads the whole project tree, including entries that never show in GCP's own UI.
- Opens the encrypted `.gcpro` and `.gcplus` files too. It drives your installed GCP to build an unencrypted `.gcp`, then reads that, so one Recover does the whole run.
- Shows the saved logins in a window, masked with a reveal toggle, alongside the full project dump. Both go to text files next to the file you opened, with a device-and-settings summary.
- Decodes with the GCP assemblies already on the machine, so it stays correct across GCP versions.

## Requirements

- Windows, with GCP installed. GCPRecover loads `Extron.Configuration.Core.dll` and its siblings from the install folder, and launches GCP to open the encrypted formats.
- For `.gcpro` and `.gcplus`: GCP's build-files-only option has to be available on the machine. GCPRecover drives that option; it can't turn it on for you.
- If a privilege-management tool (BeyondTrust Privilege Management, for one) runs GCP as administrator on your machine, GCPRecover has to run as administrator too. It checks when it starts GCP and offers to restart that way. Windows won't take a file dragged from Explorer onto an elevated window, so pick the file with Browse instead.
- .NET Framework 4.7.2 and the .NET SDK, to build. Built for x86, because the GCP assemblies are 32-bit.

## Install

```bash
git clone https://github.com/rob-paprocki/gcp-recover.git
cd gcp-recover
dotnet build src/GcpRecover/GcpRecover.csproj -c Release -o src/GcpRecover/out
```

```text
src/GcpRecover/out/GCPRecover.exe   <- the app
```

## Quick start

1. Run `GCPRecover.exe`.
2. Pick a `.gcp`, `.gcpro`, or `.gcplus` file, or drag one onto the window.
3. Hit Recover.

The saved logins and the full project dump show up in tabs. They also go to a `recovered/` folder next to the file you opened, with a device-and-settings summary. For an encrypted file, GCPRecover opens it in GCP, builds it out, and reads the result. That part runs on its own and takes a little longer; the Log tab shows each step as it happens.

If GCP is installed somewhere other than the usual folder, point at it under Advanced.

> [!WARNING]
> The `*.credentials.txt` file holds passwords in the clear. GCPRecover masks them on screen; the file has the real values.

## How encrypted recovery works

GCP holds the key to `.gcpro` and `.gcplus`, and only releases it inside its own process, so the file has to pass through a running GCP to come out readable. GCPRecover opens the file in GCP, runs a build-files-only build (which writes an unencrypted `.gcp` to the Public Documents build folder), waits for that file, and reads it. The GCP window sits off-screen for the drive, so it stays out of your way. It ships none of Extron's code and defeats no protection. It runs GCP's own build, the same one you would run by hand.

A fully manual run works too, if you would rather do the GCP step yourself: open the `.gcpro`/`.gcplus` in GCP, build it to a `.gcp`, then point GCPRecover at that `.gcp`.

## How it decodes a `.gcp`

A `.gcp` is a gzip stream wrapping a .NET `BinaryFormatter` graph of GCP's own asset classes. GCPRecover loads those classes from the GCP install, deserializes the graph, and walks it: scalar settings off anything that looks like a device, and the `DecryptedPassword` property off every stored credential. Each login's device, address, and port come from the assets above it in the tree: the driver and its protocol settings, or the processor or touch panel it belongs to. Saved passwords are Base64-wrapped UTF-8, not encrypted, so they come back as plain text.

## Changelog

See [CHANGELOG.md](CHANGELOG.md).

## License

[MIT](LICENSE) © 2026 Rob Paprocki.

GCPRecover talks to Extron's proprietary GCP software, which you must have licensed and installed. It ships none of Extron's code; it loads the assemblies already on your machine at runtime.
