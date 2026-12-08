# ADR-001: Миграция на Avalonia 12 (QA-05)

Дата: 2026-12-09
Статус: **принято**
Этап: 18 (Единый VFS-контур и техническая база)

## Контекст

План модернизации (PLAN-18-27.md, задача QA-05) требует зафиксировать решение по версии
Avalonia до любых UI-изменений. Развилка:

- **Avalonia 11.3.x** — текущая мажорная версия на момент начала проекта FiFM.
- **Avalonia 12** — содержитbreaking-изменения:
  - удалены `IDataObject`, `DataFormats`, `DragDrop.DoDragDrop`;
  - DnD переведён на `DataTransfer` / `DataFormat.CreateInProcessFormat` / `DragDrop.DoDragDropAsync`;
  - удалён `Avalonia.Diagnostics` (теперь отдельный NuGet-пакет);
  - удалён Direct2D;
  - compiled bindings включены по умолчанию;
  - headless-тесты переведены на xUnit v3.

## Решение

**Остаёмся на Avalonia 12.x (в проекте — 12.2.1).**

Миграция уже фактически выполнена на момент принятия решения:

1. `src/FiFM.App/FiFM.App.csproj`: `Avalonia.Desktop` и `Avalonia.Themes.Fluent` версии **12.2.1**.
2. DnD (этап 15) переписан на новый API:
   - `DataFormat.CreateInProcessFormat<string[]>("FiFM/Paths")` — свой формат переноса;
   - `DragDrop.DoDragDropAsync(...)` вместо синхронного `DoDragDrop`;
   - `DragDrop.AddDropHandler` + `e.DataTransfer.Items` на приёме.
3. Старые API (`IDataObject`, `DataFormats`, `DragDrop.DoDragDrop`, `Avalonia.Diagnostics`)
   в коде **не используются** — подтверждено поиском по `src/` и `tests/`.
4. `drag&drop` модификаторы и `DropPolicy` (этап 15) сохранены, семантика переноса не изменилась.
5. Compiled bindings выключены явно (`AvaloniaUseCompiledBindingsByDefault=false`) —
   осознанное решение: шаблоны панелей строятся динамически (FuncDataTemplate на каждую
   панель), рефлексивные binding'и снижают риск runtime-ошибок при переиспользовании
   шаблонов между вкладками/темами.

## Проверка (на момент принятия)

- `dotnet build` — 0 ошибок, 0 предупреждений.
- `dotnet test` — 367/367 тестов зелёные (headless-тесты ядра не зависят от версии Avalonia).
- Матрица трёх ОС: Windows проверено; Linux/macOS — по возможности CI (QA-04, этап 27).

## Последствия

- **+** Доступ к новым API DnD (`IStorageItem`, `DataFormat.File`), единая кодовая база без
  обёрток совместимости, актуальные багфиксы и производительность.
- **+** Отсутствует слой совместимости 11↔12 — меньше технического долга.
- **−** Обновления из ветки 11.x не переносятся; при обнаружении регрессии DnD на Linux/macOS
  потребуется фикс в коде, а не откат версии.
- **−** Новые разработчики должны учитывать, что документация 11.x про `DataFormats` устарела.

## Правила на будущее

- Все новые зависимости UI проверять на совместимость с Avalonia 12.
- При импорте примеров/сниппетов из документации — сверять версию (11 vs 12).
- Хедлесс UI-тесты (QA-01) писать на xUnit v3.