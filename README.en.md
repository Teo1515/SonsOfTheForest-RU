<p align="right"><a href="README.md">Русский</a> · <b>English</b></p>

<p align="center">
  <img src="assets/logo.png" width="112" alt="Sons of the Forest RU logo">
</p>

<h1 align="center">Sons of the Forest — Russian localization</h1>

<p align="center">
  <b>A free, unofficial, fan-made Russian localization of Sons of the Forest with AI voice-over.<br>
  Modular setup program; voice and text language selectable right in the game's settings.</b>
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-0.6.0--beta.1-d4241e?style=flat-square">
  <img alt="platform" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-2b4c3f?style=flat-square">
  <img alt="loader" src="https://img.shields.io/badge/RedLoader-0.8.6-555555?style=flat-square">
  <img alt="code license" src="https://img.shields.io/badge/code-MIT-568e4a?style=flat-square">
  <img alt="author" src="https://img.shields.io/badge/author-TEO-111914?style=flat-square">
</p>

<p align="center">
  <a href="../../releases/download/v0.6.0-beta.1/SonsOfTheForestRU_Setup.exe"><img src="docs/assets/download_en.svg" width="420" alt="DOWNLOAD the setup program v0.6.0-beta.1"></a>
  &nbsp;
  <a href="../../releases/tag/v0.6.0-beta.1"><img src="docs/assets/release_en.svg" width="420" alt="All files of the release"></a>
</p>

<h4 align="center">
  <a href="#-whats-in-the-public-beta">Contents</a> •
  <a href="#-installation">Installation</a> •
  <a href="#-language-in-the-game-settings">Language in game</a> •
  <a href="#-update-and-uninstall">Update</a> •
  <a href="#-screenshots">Screenshots</a> •
  <a href="#-faq">FAQ</a> •
  <a href="#-rights-and-ai-voice-over">Rights</a> •
  <a href="CHANGELOG.md">Changelog</a> •
  <a href="README.md">Русский</a>
</h4>

> [!IMPORTANT]
> **Unofficial fan project.** Not affiliated with or endorsed by Endnight Games or Newnight. Free and non-commercial.
> The Russian voice-over is AI-generated. Details: [DISCLAIMER.md](DISCLAIMER.md).

---

## 📦 What's in the public beta

| Component | Status | What it is |
|---|---|---|
| **Setup program** `SonsOfTheForestRU_Setup.exe` | ✅ published | Finds the game in Steam, installs RedLoader, installs/verifies/updates/removes the components |
| **Core mods** (`SonsOfTheForestRU`, `SonsOfTheForestRU.TexturesPoC`) | ✅ published | Voice-line replacement through FMOD, loading of localized textures and videos, language switches in the game menu |
| **Russian AI voice-over** | ⏳ not published yet | AI voices modeled on the game characters' voices — distribution rights not confirmed yet |
| **Signs and textures** (189) · **video captions** (7) | ⏳ not published yet | Translated signs are derived from the game's material — distribution rights not confirmed yet |

Content packs will be added to the releases only after their distribution rights are confirmed. The setup program can already
install them as separate, independent components.

## ✨ Features

- **Language in the game:** separate *Voice language* (Options → Audio) and *Text language* (Options → Gameplay) settings — no
  restart, no effect on the UI or subtitle language.
- **Modular:** voice, textures and videos are separate components; updating one never touches the others.
- **Safe:** original game files and saves are never modified; every file is checked by SHA-256; downloads only from official
  GitHub releases with host and checksum checks.
- **Multiplayer:** client-side — every player chooses their own language; the host does not need the mod.

---

## 📥 Installation

**You need:** Windows 10/11 64-bit · Sons of the Forest (Steam) · internet for the first installation (RedLoader).

1. **Download** [`SonsOfTheForestRU_Setup.exe`](../../releases/download/v0.5.5/SonsOfTheForestRU_Setup.exe) from the
   [release page](../../releases/tag/v0.5.5). No .NET installation needed.
2. **Close the game** and run the setup program. If Windows shows *"Windows protected your PC"*, click *More info → Run anyway*
   (the beta is not code-signed). Compare the file with `SHA256SUMS.txt` from the release.
3. The setup **finds the game** in Steam (or pick the folder with `SonsOfTheForest.exe`).
4. If **RedLoader 0.8.6** is missing, a window offers to install its official release (SHA-256 checked).
5. Tick the available components and click **«Установить»** (install). Start the game through Steam as usual.

The setup program's interface is in Russian (the product is a Russian localization).

Offline: extract `SonsOfTheForestRU_CoreOffline_v0.5.5.zip` into a `package` folder next to the setup program.

## 🎮 Language in the game settings

| Setting | Where | Values |
|---|---|---|
| **«Язык озвучки»** (voice language) | Options → Audio | Russian / English |
| **«Язык надписей»** (text language) | Options → Gameplay | Russian / English |

Switching takes effect immediately. English is always one click away — no need to uninstall.

## 🔄 Update and uninstall

- **Update:** run the new setup program — only changed components are updated.
- **Verify:** *«Проверить SHA-256»* (check SHA-256) compares every installed file with its manifest.
- **Uninstall:** *«Удалить…»* (remove) deletes selected components or the whole localization. RedLoader, other mods, settings and saves stay.

---

## 🖼️ Screenshots

<p align="center">
  <img src="assets/screenshots/installer_main.png" width="820" alt="Setup program main screen">
</p>

<details>
<summary><b>More: RedLoader, installation, done, in-game settings</b></summary>
<p align="center">
  <img src="assets/screenshots/installer_redloader.png" width="49%" alt="RedLoader installation">
  <img src="assets/screenshots/installer_progress.png" width="49%" alt="Installation progress">
</p>
<p align="center">
  <img src="assets/screenshots/installer_success.png" width="60%" alt="Installation complete">
</p>
<p align="center">
  <img src="assets/showcase/ingame_settings.png" width="820" alt="Voice language and text language settings in the game menu">
</p>
</details>

---

## ❓ FAQ

<details>
<summary><b>Why does the release not contain the voice-over, textures and videos?</b></summary>

The voice-over is AI-generated from samples of the game characters' voices, and translated signs and videos are derived from
Endnight Games' material. Until their distribution rights are confirmed, only the setup program and the project's own code are
published.
</details>

<details>
<summary><b>Does the host need the mod in multiplayer? Can I get banned?</b></summary>

No. The mod is client-side: every player picks their own language and the game's network data is not changed. Follow the rules
of other people's online sessions.
</details>

<details>
<summary><b>Can the setup damage my saves or other mods?</b></summary>

No. Original game files and saves are never modified; the setup only installs its own files and checks them by SHA-256.
</details>

<details>
<summary><b>Windows or my antivirus warns about the setup program.</b></summary>

The beta is not code-signed. Download it only from this repository's releases and compare it with `SHA256SUMS.txt`.
</details>

Bug or idea? — [Issues](../../issues/new/choose) · community on [Discord](https://discord.gg/8x7QMm8gEN) · vulnerabilities —
privately, see [SECURITY.md](SECURITY.md).

---

## ⚖️ Rights and AI voice-over

- The setup program and the mods' code — [MIT](LICENSE) © 2026 TEO. The license does not cover game material, translated game
  texts, the AI voice-over or third-party components.
- *Sons of the Forest* is the property of Endnight Games. This project contains no game files.
- The Russian voice-over is generated by an AI model (Fish Audio S2-Pro) from samples of the game characters' voices. It is not
  published until its distribution rights are confirmed.
- Third-party components and their licenses: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

<p align="center">
  Author: <b>TEO</b> · free unofficial fan-made localization · <a href="DISCLAIMER.md">Disclaimer</a> ·
  <a href="SECURITY.md">Security</a> · <a href="THIRD_PARTY_NOTICES.md">Third-party notices</a>
</p>
