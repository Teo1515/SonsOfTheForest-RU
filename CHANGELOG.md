# Changelog — Sons of the Forest RU

Автор / author: **TEO**. Обозначения / legend: 🟢 Добавлено / Added · 🟡 Исправлено, изменено / Fixed, changed · 🔴 Удалено / Removed

## v0.6.0-beta.2 — единый All-in-One EXE (озвучка + 193 текстуры + 7 видео) / All-in-One single EXE (2026-12-10)
**Русский**
🟢 **Единый автономный установщик `SonsOfTheForestRU_Setup.exe` (`~126 МБ`):** все три компонента (русская озвучка `v0.5.1` — 55 сцен, `TextureOverlays v0.4.4` — 193 текстуры, `VideoRecipes v0.4.3` — 7 видеороликов) теперь вшиты внутрь одного `.exe` и работают на любом ПК без папки `package/`.
🟡 Исправлено наложение длинных заголовков компонентов на правые бейджи статуса в главном окне установщика.

**English**
🟢 **All-in-One standalone `SonsOfTheForestRU_Setup.exe` (`~126 MB`):** all three components (Russian voiceover `v0.5.1` — 55 scenes, `TextureOverlays v0.4.4` — 193 textures, `VideoRecipes v0.4.3` — 7 videos) are now embedded inside a single `.exe` and work on any PC without a `package/` folder.
🟡 Fixed long component titles overlapping the right-side status badges in the main installer window.

## v0.6.0-beta.1 — онлайн-установщик одним EXE / single-EXE online installer (2026-12-09)
**Русский**
🟢 Полностью автономный онлайн-установщик: работает без локальной папки `package/`, автоматически загружает манифест `components-manifest.json`, зависимости (`visual_core`) и доступные компоненты с проверкой SHA-256.
🟢 Независимая установка, обновление и удаление модулей: озвучка (`voice` необязательна), текстуры (`textures`) и видео (`videos`), с локальной генерацией DDS/WebM из ресурсов установленной игры.
🟢 Подготовлен обновлённый пакет `TextureOverlays v0.4.4` (193 текстуры: +4 новых документа/знака, исправлены вырезы фото и заголовки писем, проверены мипмапы) и `VideoRecipes v0.4.3` (хранятся локально до подтверждения прав).
🟡 Исправлена поддержка онлайн-режима в GUI, CLI (`--install`, `--manifest-url`, `--allow-localhost`), а также корректная обработка отсутствия интернета и повреждённых загрузок.

**English**
🟢 Fully standalone online installer: runs without a local `package/` directory, automatically fetches `components-manifest.json`, dependencies (`visual_core`), and available components with SHA-256 verification.
🟢 Independent install, update, and uninstall for modules: `voice` (optional), `textures`, and `videos`, with local DDS/WebM generation from installed game assets.
🟢 Prepared updated `TextureOverlays v0.4.4` (193 textures: +4 new documents/signs, fixed photo cutouts and email headers, verified mipmaps) and `VideoRecipes v0.4.3` (kept local pending distribution clearance).
🟡 Fixed online mode support in GUI and CLI (`--install`, `--manifest-url`, `--allow-localhost`), plus graceful handling of offline errors and corrupted downloads.

## v0.5.5 — первая публичная бета / first public beta (2026-12-09)
**Русский**
🟢 Публичный репозиторий: исходный код установщика и модов, лицензия MIT, DISCLAIMER, политика безопасности, формы Issues.
🟢 В релизе — установщик и ядро модов (озвучка через FMOD, загрузчик текстур и видео, переключатели языка в меню игры).
🟡 Генерация текстур: исправлены затемнённые мипмапы и чёрные области при прозрачности (HDRP), версионирование кеша.
🟡 Контентные пакеты (AI-озвучка, 189 текстур, 7 видео) не входят в публичный релиз, пока права на их распространение не подтверждены.
🔴 Из публичной истории исключены внутренние заметки разработки и служебные инструменты.

**English**
🟢 Public repository: setup program and mods source code, MIT license, DISCLAIMER, security policy, issue forms.
🟢 The release contains the setup program and the core mods (FMOD voice-line replacement, texture and video loader, in-game language switches).
🟡 Texture generation: darkened mipmaps and black areas on transparent HDRP textures fixed; cache versioning.
🟡 Content packs (AI voice-over, 189 textures, 7 videos) are not part of the public release until their distribution rights are confirmed.
🔴 Internal development notes and tooling are excluded from the public history.

## Предыдущие версии / earlier versions (private betas)
- **0.5.4** — 🟡 усилена безопасность загрузок (проверка адресов и редиректов, защита от zip-slip и zip-bomb, проверка места на диске) /
  hardened downloads (host and redirect pinning, zip-slip / zip-bomb guards, disk-space check).
- **0.5.3** — 🟢 режим одного EXE без локальных пакетов, восстановление фона видео собственным алгоритмом / single-EXE mode, own
  video background reconstruction.
- **0.5.2** — 🟢 локальная сборка текстур (189) и видео (7) из файлов игры пользователя по наложениям и рецептам / local build of
  textures and videos from the user's own game files.
- **0.5.1** — 🟢 модульный установщик: озвучка, текстуры и видео как независимые компоненты; RedLoader с проверкой SHA-256 /
  modular setup program with independent components; RedLoader with SHA-256 check.
