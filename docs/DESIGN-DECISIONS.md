# Design decisions

Why the GCPRecover window looks the way it does. Kept here so a later cleanup pass
(human or model) doesn't swap these back to whatever the current default is.

## What it's for

A one-screen desktop tool someone reaches for on a bad day: a GCP project is the
only copy left, and they need the devices, settings, and saved logins out of it. So the
window has to read as an instrument, not a landing page, and it has to be blunt about the
one genuinely sensitive thing it surfaces: the passwords come out in plain text.

## Palette

Picked for that job, not from a starter theme:

- **Teal `#0E7C86`** for the primary action. It reads as a utility.
  The point was to get off the stock blue (`#1F6FEB`, the GitHub/SaaS default the first
  draft used), not to chase a trendier accent.
- **Slate `#22303C`** for the header bar. Equipment-rack dark, not pure black.
- **Amber `#B45309`** for the credentials warning only. It's the one place the UI raises
  its voice, because it's the one place the data is dangerous.
- Near-white `#F4F5F7` canvas, white panels, `#1B1F24` ink, `#6B7280` for muted labels.

## Layout

Passwords, Raw, and Log tabs across the full width, with a one-line status bar at the
bottom. The project tree and a Devices tab used to sit here too; both repeated what the
other tabs show, so they went. No hero, no cards, no empty-state art. The file picker and
the Recover button are the only things above the content, because they're the only things
you do before you have a result. The Log tab sits in front while a recovery runs, so a slow
encrypted run shows its progress instead of a window that looks frozen. Passwords comes
forward when it finishes.

## Copy

Short, plain, and honest about limits. Encrypted files say what they need (a trip through
GCP) instead of hiding behind a generic error. The passwords tab states outright that
what you're looking at is real and in the clear. Run through the humanizer and
structural-humanizer passes.
