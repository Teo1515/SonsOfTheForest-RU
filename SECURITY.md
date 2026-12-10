# Security Policy / Безопасность

## Reporting a vulnerability / Сообщить об уязвимости
**Please do not open a public issue for security problems.** Use GitHub's private reporting: **Security → Report a vulnerability**.
Describe what is affected, how to reproduce it and the impact. You will get an answer within 14 days.
**Не публикуйте уязвимости в открытых Issues** — сообщите приватно: **Security → Report a vulnerability**. Ответ — в течение 14 дней.

## How the project protects you / Как проект защищает пользователя
- No administrator rights, no services, no drivers; only the game folder is written. / Без прав администратора; запись только в папку игры.
- Downloads only from official GitHub releases over HTTPS, with host / redirect pinning and pinned SHA-256: RedLoader 0.8.6,
  DirectXTex `texconv` (MIT), FFmpeg LGPL build — only when a component needs them. / Загрузки — только официальные релизы GitHub с
  проверкой адреса и SHA-256.
- Zip-slip and zip-bomb guards, free-space check, SHA-256 verification of every installed file, rollback on failure.
- No telemetry. / Телеметрии нет.

## Known limitations / Известные ограничения
- The setup program is not code-signed (SmartScreen may warn). Verify downloads with `SHA256SUMS.txt`.
- The current setup build (0.5.5) is a self-contained .NET 6 application; .NET 6 is out of Microsoft support — a move to a supported
  .NET LTS is planned. / Текущая сборка установщика (0.5.5) на .NET 6 (поддержка Microsoft закончилась) — переход на поддерживаемую
  версию .NET запланирован.
