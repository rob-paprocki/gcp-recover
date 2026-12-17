# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.2.0] - 2026-12-17

**Upgrading:** replace your copy of GCPRecover with this version. Nothing else to carry over.

### Changed

- The app is now GCPRecover, to match GCP. The program file is `GCPRecover.exe` instead of `GcpRecover.exe`.
- The Devices tab is gone. It repeated what the Raw tab shows. The `.devices.txt` file still goes in the `recovered/` folder.
- The Log tab comes to the front while a recovery runs, so you can watch each step. Before, it stayed hidden until the run ended.
- The Passwords tab shows each login's device, address, and port, and the username where the device takes one. These columns replace "Where it's used", which showed the login's path through the project file. `.credentials.txt` lists the same fields.
- The Raw tab and `.dump.txt` leave out GCP's cached driver files. Those are templates for every model a driver supports, separate from the devices in the project.

### Fixed

- Encrypted projects that GCP upgrades on open no longer stall at GCP's "Project Updated" notice. GCPRecover used to click the notice's OK button. On some machines the click didn't land, and the run failed with "GCP's Build menu stayed disabled too long." GCPRecover now closes the notice window instead.
- Some privilege-management tools start GCP as administrator. If GCPRecover isn't running as administrator too, it now stops within seconds and offers to restart that way, with the same file still selected. It used to wait two minutes and fail with "GCP didn't open the project within two minutes."
- Logins for touch panels, Extron Control for Web, and eBUS panels were missing. They show up now.
- The Username column is filled in; it was empty for every login.
- The Raw tab nests each item under the asset it belongs to. Before, an item could land under a sibling, up to 40 levels deep.
- The file picker says GCP instead of GC Pro.

## [1.1.0] - 2026-12-16

**Upgrading:** replace your copy of GcpRecover with this version. Nothing else to carry over.

### Changed

- The results screen no longer shows the project tree on the left. The Passwords, Devices, Raw, and Log tabs use the full width now; the tree only repeated what those tabs already show.

### Fixed

- Encrypted projects saved from an older GCP version now recover. GCP opens them behind two modal prompts in sequence, a "File Upgrade" prompt and then a "Project Updated" notice, and keeps the Build menu disabled until both are answered. GcpRecover now clears both, instead of failing while it waits for the build to start.

## [1.0.0] - 2026-12-15

**Upgrading:** nothing to do; this is the first release.

### Added

- GcpRecover, a Windows app that opens an Extron GCP project file and shows what's inside: the project tree, a device-and-settings summary, and any saved logins. Passwords show masked, with a reveal toggle, and the same results go to text files next to the file you opened.
- Encrypted `.gcpro` and `.gcplus` projects. GcpRecover opens one in your installed GCP, builds it out to an unencrypted `.gcp`, and reads that back, so a single Recover does the whole run. The GCP drive runs off-screen, out of your way. It needs GCP installed with the build-files-only option available, and it carries no Extron code of its own.
- Decoding reuses the GCP assemblies already on the machine, so GcpRecover follows whatever version you have installed instead of bundling its own copy of the format.
