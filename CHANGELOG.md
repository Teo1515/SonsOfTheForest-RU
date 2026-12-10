# Changelog — Sons of the Forest RU

Автор / author: **TEO**. Обозначения / legend: 🟢 Добавлено / Added · 🟡 Исправлено, изменено / Fixed, changed · 🔴 Удалено / Removed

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
