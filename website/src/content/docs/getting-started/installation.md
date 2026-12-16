---
title: "Download"
description: "Download and install free community plugins for Milestone XProtect. System requirements, setup instructions, and MSI installer."
head:
  - tag: title
    content: "Download and Install Milestone XProtect Plugins"
template: splash
---

<div class="download-grid">
  <div class="download-card">
    <h3>Installer <span class="ms-badge added">Recommended</span></h3>
    <small>Single installer with component selection.</small>
    <a id="installer-download" href="https://github.com/Cacsjep/mscp/releases/latest" class="md-button md-button--primary"><svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 15V3" /><path d="m7 10 5 5 5-5" /><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4" /></svg><span class="label">Download MSCPlugins-Setup.msi</span></a>
    <small>Minimum Version: Milestone XProtect 2023 R3. Smart Client plugins, and the Smart Client parts of Certificate Watchdog and Colored Timeline, need 2024 R1.</small>
  </div>
  <div class="download-card">
    <h3>Plugins ZIPs</h3>
    <small>A la carte plugin downloads, please read below Manual Installation info.</small>
    <a href="https://github.com/Cacsjep/mscp/releases/latest" class="md-button">Browse Releases</a>
    <small>Minimum Version: Milestone XProtect 2023 R3. Smart Client plugins, and the Smart Client parts of Certificate Watchdog and Colored Timeline, need 2024 R1.</small>
  </div>
</div>

<div class="download-card">
  <h3>Auto Exporter <span class="ms-badge accent">Standalone App</span></h3>
  <small>Scheduled and rule-triggered video exports. A separate standalone application with its own installer and release feed.</small>
  <a id="autoexp-download" href="https://github.com/Cacsjep/mscp-auto-exporter/releases/latest" class="md-button"><svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 15V3" /><path d="m7 10 5 5 5-5" /><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4" /></svg><span class="label">Download MSCPAutoExport-Setup.msi</span></a>
  <small>Minimum Version: Milestone XProtect&trade; 2023 R3 &middot; <a href="../../standalone-applications/auto-exporter/">Documentation &amp; setup</a></small>
</div>

:::note[Windows SmartScreen]
The installer is not code-signed, so Windows SmartScreen may show a **"Windows protected your PC"** dialog when you run it. This is normal for unsigned open-source software. Click **More info** and then **Run anyway** to proceed with the installation.
:::

## Installation Video
**Since V3.4.16 you need to enable what you want to install.**
<video controls width="100%">
  <source src="../vids/installation.mp4" type="video/mp4">
</video>

---

## Installer

1. Download `MSCPlugins-vX.X-Setup.msi` from the [Releases](https://github.com/Cacsjep/mscp/releases) page
2. Run as **Administrator**
3. Select the plugins and drivers you want to install, **since V3.4.16 you need to enable what you want to install.**

To install without dialogs (scripts, Intune, SCCM, PDQ), pick plugins from the command line and list what the MSI offers, see [Silent Install](/getting-started/silent-install/).

:::note
The installer handles stopping/starting the required Milestone services automatically. It only stops the Recording Server when device drivers are being installed or removed, and only stops the Event Server when admin plugins are being installed or removed. Smart Client-only or driver-only installs leave the other service untouched.
:::

---

## Plugins ZIPs - Manual Installation

Individual ZIPs for each plugin/driver are available on the [Releases](https://github.com/Cacsjep/mscp/releases) page.

:::caution[Unblock ZIPs first]
Always **unblock** downloaded ZIP files before extracting: right-click the `.zip` → Properties → Unblock → OK. Windows marks downloaded files as untrusted and will prevent the DLLs from loading.
:::

### Services 

After manual installation, restart the relevant service, if you update, you need to stop the services before.

| Plugin Type | Restart |
|---|---|
| Smart Client Plugins | Restart the **Smart Client** |
| Device Drivers | Restart the **Recording Server** service |
| Admin Plugins | Restart the **Event Server** service, then the **Management Client** and **Smart Client** |

## Local Download Page

When you install on a machine that has IIS (Management Server), the installer offers an optional feature called **Local download page on this server** that publishes the MSI, every per-plugin ZIP, the PKI Cert Installer, and an admin-managed extras folder to `http://<this-server>/mscp/`. The feature is off by default and hidden on machines without IIS.

See [Local Download Page](/getting-started/local-download-page/) for the full reference: what gets published, the extras drop folder, security notes, and troubleshooting.
<script>
fetch("https://api.github.com/repos/Cacsjep/mscp/releases/latest")
  .then(function(r) { return r.json(); })
  .then(function(data) {
    var btn = document.getElementById("installer-download");
    if (!btn) return;
    var asset = data.assets.find(function(a) {
      return a.name.match(/MSCPlugins.*\.msi$/i);
    });
    if (asset) {
      btn.href = asset.browser_download_url;
      (btn.querySelector(".label") || btn).textContent = "Download " + asset.name;
    } else {
      btn.href = data.html_url;
      (btn.querySelector(".label") || btn).textContent = "Go to " + data.tag_name + " Release";
    }
  });

fetch("https://api.github.com/repos/Cacsjep/mscp-auto-exporter/releases/latest")
  .then(function(r) { return r.json(); })
  .then(function(data) {
    var btn = document.getElementById("autoexp-download");
    if (!btn || !data) return;
    var asset = (data.assets || []).find(function(a) {
      return /MSCPAutoExport.*\.msi$/i.test(a.name);
    });
    if (asset) {
      btn.href = asset.browser_download_url;
      (btn.querySelector(".label") || btn).textContent = "Download " + asset.name;
    } else if (data.html_url) {
      btn.href = data.html_url;
      (btn.querySelector(".label") || btn).textContent = data.tag_name ? ("Go to " + data.tag_name + " Release") : "Browse Releases";
    }
  })
  .catch(function() {});
</script>
