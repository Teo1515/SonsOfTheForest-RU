# Установщик `SonsOfTheForestRU_Setup.exe` — модульная архитектура

## 1. Независимые компоненты и система обновлений

Установщик построен на модульной схеме **`package.json` v2** (с полной обратной совместимостью с `v1`). Каждый из трёх пользовательских компонентов устанавливается, обновляется, проверяется по `SHA-256` и удаляется **независимо**:

| ID компонента | Название | Мод RedLoader | Файл манифеста в игре | Конфиг включения |
|---|---|---|---|---|
| `voice` | **Русская озвучка** | `SonsOfTheForestRU` | `Mods/SonsOfTheForestRU/installed_files.json` | `UserData/SonsOfTheForestRU.cfg` |
| `textures` | **Игровые надписи и текстуры** (`189` DDS) | `SonsOfTheForestRU.TexturesPoC` | `Mods/SonsOfTheForestRU.TexturesPoC/installed_textures.json` | `UserData/SonsOfTheForestRU_TexturesPoC.cfg` |
| `videos` | **Надписи в видеороликах** (`7` `.webm`) | `SonsOfTheForestRU.TexturesPoC` | `Mods/SonsOfTheForestRU.TexturesPoC/installed_videos.json` | `UserData/SonsOfTheForestRU_TexturesPoC.cfg` |
| `visual_core` *(авто)* | Ядро визуальной локализации (DLL + `manifest.json`) | `SonsOfTheForestRU.TexturesPoC` | `Mods/SonsOfTheForestRU.TexturesPoC/installed_core.json` | Автоматически (счётчик ссылок `textures` / `videos`) |

### Независимые обновления (без повторной загрузки)
- При выходе новой версии озвучки (например, `v0.5.1 → v0.6.0`) распространяется облегчённый пакет обновления, содержащий только `package/voice/`.
- Установщик обновляет **только `voice`**, полностью не затрагивая уже установленные `189` текстур DDS и `7` видеороликов (`~363 МБ`).
- Аналогично обновление визуальной локализации не затрагивает установленную озвучку.
- Поля `download_url` и `sha256` в `package.json` поддерживают точечную загрузку обновлений отдельных компонентов с официального GitHub Releases (`github.com` / `githubusercontent.com`) с обязательной проверкой `SHA-256`.

---

## 2. Безопасность, откаты и изоляция

1. **Автопоиск Steam:** реестр (`HKCU`/`HKLM`) → `steamapps/libraryfolders.vdf` → все библиотеки Steam.
2. **Автоматическая установка RedLoader 0.8.6 (по согласию):**
   - Проверяет `_Redloader/info.json` и версию `RedLoader.dll`.
   - При отсутствии открывает отдельное окно **«Требуется RedLoader»**, скачивает официальный релиз с `github.com/ToniMacaroni/RedLoader`, проверяет домен, `SHA-256` и структуру архива, устанавливает через staging с транзакционным откатом.
   - Устаревший RedLoader **не обновляется автоматически**, чтобы не повредить сторонние моды.
   - При удалении русификатора **RedLoader не удаляется**.
3. **Транзакционный откат при сбое установки:** перед копированием каждый перезаписываемый файл резервируется во временном каталоге. При любой ошибке (нарушение `SHA-256`, конфликт с чужим файлом, ошибка диска) папка игры возвращается в исходное состояние.
4. **Блокировка отладочных и запрещённых файлов:** установщик автоматически отклоняет любые файлы, содержащие `VoiceDebug`, `_Temp`, `RuVoiceTest`, `.pdb`, `.assets`, `.bank`, `.fsb`, `.resS`.
5. **Чистая Windows без .NET SDK/Runtime:** релизный `SonsOfTheForestRU_Setup.exe` собирается как автономный однофайловый `win-x64` (`--self-contained true -p:PublishSingleFile=true`) с иконкой и метаданными `TEO`.

---

## 3. Консольный режим (CLI)

```powershell
# Установка RedLoader + всех компонентов из ./package
SonsOfTheForestRU_Setup.exe --install-redloader --install --game "D:\SteamLibrary\steamapps\common\Sons Of The Forest"

# Выборочная установка (например, только текстуры и видео)
SonsOfTheForestRU_Setup.exe --install --components textures,videos --game "D:\...\Sons Of The Forest"

# Независимое обновление только озвучки
SonsOfTheForestRU_Setup.exe --install --components voice --game "D:\...\Sons Of The Forest" --package ".\voice_update"

# Проверка целостности SHA-256 всех установленных компонентов
SonsOfTheForestRU_Setup.exe --verify --game "D:\...\Sons Of The Forest"

# Выборочное или полное удаление (RedLoader и чужие моды сохраняются)
SonsOfTheForestRU_Setup.exe --uninstall --components videos --game "D:\...\Sons Of The Forest"
SonsOfTheForestRU_Setup.exe --uninstall --remove-config --game "D:\...\Sons Of The Forest"
```
