---
title: "RTSP Streamer"
description: "RTSP Streamer plugin for Milestone XProtect Smart Client: stream a Smart Client window, an area of it or one part of a view as RTSP, picked with a hotkey, with its own RTSP server."
head:
  - tag: title
    content: "RTSP Streamer Plugin for Milestone XProtect"
---
<div class="show-title">

A Smart Client plugin that streams what the operator sees as RTSP: a whole Smart Client window, an area of it,
or one part of it (a view, a camera tile in a large layout, a map, a plugin). The part is picked with a hotkey,
and any RTSP player or recorder (VLC, ffmpeg, another VMS) can open the stream.

<video controls width="100%">
  <source src="../vids/rtsp_streamer_usage.mp4" type="video/mp4">
</video>

## Quick Start

1. Open **Settings > RTSP Streamer** and switch to **Configuration**
2. Set a **Username** and a **Password** and click **Save and restart stream**
3. Press **Ctrl+S** in any Smart Client window and pick what to stream (see below)
4. Open `rtsp://<this PC>:8554/stream` in a player and log in with the username and password

The **Status** tab lists the addresses of this PC, each with a **Copy** button.

## Picking what to stream

The hotkey opens a selection over the window with three modes:

| Mode | How |
|---|---|
| **Component** | Point at a part of the window, use the mouse wheel for a larger or smaller part, click to pick it. Only parts that cover at least 30 % of the window can be picked, so buttons and small controls are left out. |
| **Area** | Drag a rectangle. |
| **Window** | Click to stream the whole window. |

**Esc** or **Cancel** closes the selection without a change. While a stream runs, **Stop streaming** clears the selection.

The selection is saved and picked again when the Smart Client starts. When it is not visible (window minimized,
another workspace, screen locked), viewers see a "source not visible" picture until it is back.

## Settings

The page has a **Status** tab (server state, viewers, source, encoder, capture, frame rate, addresses) and a
**Configuration** tab. **Save and restart stream** applies the changes; **Undo changes** discards them.

| Setting | Description | Default |
|---|---|---|
| Run the RTSP server | Turns the server off and on | On |
| Port | RTSP port (TCP) | `8554` |
| UDP ports | Range for RTP over UDP | `50000` to `50999` |
| Username / Password | Login for viewers; the password is stored encrypted for the Windows user | - |
| Also allow Basic authentication | Digest is always offered; Basic too when ticked (some older players and devices only know Basic) | On |
| Size | Fixed output size: Full HD or 4K | Full HD |
| Quality | Low / Medium / High: Full HD 3 / 6 / 10 Mbit/s, 4K 8 / 15 / 25 Mbit/s | Medium |
| Frame rate | 5 to 30 frames per second | 15 |
| Fit | How the selection fills the picture: black bars, stretch or crop | Black bars |
| Hotkey | Click the field and press the new key combination | `Ctrl+S` |

The output size never changes, so the stream does not restart when a window or a layout changes size.

## How it works

- Own RTSP server: one stream, Basic and Digest authentication, RTP over TCP (interleaved) and UDP, up to 10 viewers.
  Repeated wrong logins block the address for a minute.
- H.264 on the graphics card (NVIDIA NVENC, Intel Quick Sync, AMD AMF) when there is one, x264 on the CPU otherwise.
- Capture with DXGI Desktop Duplication of the selected rectangle only; GDI when DXGI is not available (e.g. RDP).
- Captures and encodes only while someone is watching.

## Security

- The stream is not checked against XProtect permissions: whoever has the RTSP username and password sees what
  the operator sees.
- Every viewer that connects or fails to log in is written to the Smart Client log.
- The stream shows exactly what is on the screen at that place: a dialog or tooltip over the selection is in the stream too.

## Troubleshooting

| Problem | Fix |
|---|---|
| Plugin not showing | Check the DLLs in `MIPPlugins\SmartClientToRTSP\`. Unblock the ZIP if you copied it manually. |
| Player cannot connect from another PC | Open the RTSP port (TCP) and the UDP port range in the Windows firewall, or use RTP over TCP in the player. |
| Player asks for the login again | Check the username and password in **Configuration**. After repeated wrong logins the address is blocked for a minute. |
| "Source not visible" picture | The selected part is hidden: bring the window back, switch to its workspace or unlock the screen. |
| A part cannot be picked | It covers less than 30 % of the window. Use **Area** instead. |

</div>
