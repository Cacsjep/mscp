# RTSP Streamer (SmartClientToRTSP)

A Smart Client plugin that streams what the operator sees as RTSP: a whole Smart Client window, an area of it,
or one part of it (a view, a camera tile in a large layout, a map, a plugin), picked with a hotkey.

## Installation

Copy the contents of the release ZIP to:
```
C:\Program Files\Milestone\MIPPlugins\SmartClientToRTSP\
```

Restart the Smart Client, open **Settings > RTSP Streamer**, switch to **Configuration**, set a username and a password and click **Save and restart stream**.

## Use

1. Press **Ctrl+S** (changeable) in any Smart Client window.
2. Pick **Component** (point at a part, mouse wheel for a larger or smaller part, click), **Area** (drag a
   rectangle) or **Window** (click). Only parts that cover at least 30 % of the window can be picked, so
   buttons and small controls are left out. Esc cancels.
3. Open `rtsp://<this PC>:8554/stream` in a player or recorder, with the username and password from the settings.

The selection is saved and restored when the Smart Client starts again. When it is not visible (window
minimized, another workspace, screen locked) viewers see a "source not visible" picture until it is back.

## Features

- Own RTSP server: one stream, Basic and Digest authentication, RTP over TCP (interleaved) and UDP,
  up to 10 viewers; repeated wrong logins block the address for a minute
- Fixed output size, Full HD (default) or 4K; the selection is fitted with black bars (default), stretched
  or cropped, so the stream never restarts when a window or layout changes size
- Quality Low / Medium / High (Full HD 3 / 6 / 10 Mbit/s, 4K 8 / 15 / 25 Mbit/s), 5 to 30 frames per second
- H.264 on the graphics card (NVIDIA NVENC, Intel Quick Sync, AMD AMF) when there is one, x264 on the CPU otherwise
- Capture with DXGI Desktop Duplication, only of the selected rectangle; GDI over RDP
- Encodes only while someone is watching

## Notes

- The stream shows exactly what is on the screen at that place: a dialog or tooltip over the selection is
  in the stream too.
- Viewers on other computers need the RTSP port (TCP) and the UDP port range (default 50000-50999) open in
  the Windows firewall.
- The stream is not checked against XProtect permissions: whoever has the RTSP username and password sees
  what the operator sees. Every viewer that connects or fails to log in is written to the Smart Client log.

## Tests

`Tests\SmartClientToRTSP.Tests` covers the RTSP server (with FFmpeg's own RTSP client as an independent viewer,
over TCP and UDP), the encoder, the capture, the fit modes, the 30 % rule, finding a part again after a
restart, and the settings. Run `dotnet test Tests\SmartClientToRTSP.Tests` in a desktop session.
