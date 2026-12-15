# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.0] - 2026-12-15

**Upgrading:** nothing to do; this is the first release.

### Added

- GcpRecover, a Windows app that opens an Extron GCP project file and shows what's inside: the project tree, a device-and-settings summary, and any saved logins. Passwords show masked, with a reveal toggle, and the same results go to text files next to the file you opened.
- Encrypted `.gcpro` and `.gcplus` projects. GcpRecover opens one in your installed GCP, builds it out to an unencrypted `.gcp`, and reads that back, so a single Recover does the whole run. The GCP drive runs off-screen, out of your way. It needs GCP installed with the build-files-only option available, and it carries no Extron code of its own.
- Decoding reuses the GCP assemblies already on the machine, so GcpRecover follows whatever version you have installed instead of bundling its own copy of the format.
