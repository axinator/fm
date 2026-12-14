namespace FiFM.Core;

/// <summary>Направление синхронизации каталогов.</summary>
public enum SyncDirection
{
    /// <summary>Копировать из левого каталога в правый.</summary>
    LeftToRight,

    /// <summary>Копировать из правого каталога в левый.</summary>
    RightToLeft,

    /// <summary>Синхронизировать в обе стороны (новее — в более старую сторону).</summary>
    Both,

    /// <summary>Зеркало: правый каталог становится точной копией левого —
    /// лишние справа элементы удаляются (SYNC-01).</summary>
    MirrorLeftToRight,

    /// <summary>Зеркало: левый каталог становится точной копией правого —
    /// лишние слева элементы удаляются (SYNC-01).</summary>
    MirrorRightToLeft,
}

/// <summary>Действие плана синхронизации для одного элемента.</summary>
public enum SyncAction
{
    /// <summary>Пропустить элемент.</summary>
    Skip,

    /// <summary>Скопировать из левого каталога в правый.</summary>
    CopyLeftToRight,

    /// <summary>Скопировать из правого каталога в левый.</summary>
    CopyRightToLeft,

    /// <summary>Удалить лишний справа элемент (зеркало слева направо, SYNC-01).</summary>
    DeleteFromRight,

    /// <summary>Удалить лишний слева элемент (зеркало справа налево, SYNC-01).</summary>
    DeleteFromLeft,
}

/// <summary>Элемент плана синхронизации.</summary>
public sealed record SyncPlanEntry(SyncDiffItem Item, SyncAction Action);

/// <summary>
/// Построение плана синхронизации из результатов сравнения
/// (аналог TC Sync dirs: направление и правила копирования).
/// </summary>
public static class FileSyncPlanner
{
    /// <summary>
    /// Строит план: для каждого элемента сравнения выбирает действие
    /// в зависимости от направления и состояния.
    /// </summary>
    public static IReadOnlyList<SyncPlanEntry> Plan(
        IReadOnlyList<SyncDiffItem> items, SyncDirection direction)
    {
        var plan = new List<SyncPlanEntry>(items.Count);
        foreach (var item in items)
        {
            var action = ActionFor(item, direction);
            if (action != SyncAction.Skip)
                plan.Add(new SyncPlanEntry(item, action));
        }
        return plan;
    }

    /// <summary>Выбирает действие для одного элемента согласно направлению.</summary>
    private static SyncAction ActionFor(SyncDiffItem item, SyncDirection direction)
        => (item.State, direction) switch
        {
            // Идентичные элементы никогда не копируем
            (SyncItemState.Identical, _) => SyncAction.Skip,

            // Только слева: копируем вправо (L→R или обе стороны)
            (SyncItemState.OnlyLeft, SyncDirection.LeftToRight) => SyncAction.CopyLeftToRight,
            (SyncItemState.OnlyLeft, SyncDirection.Both) => SyncAction.CopyLeftToRight,
            (SyncItemState.OnlyLeft, SyncDirection.RightToLeft) => SyncAction.Skip,

            // Только справа: копируем влево (R→L или обе стороны)
            (SyncItemState.OnlyRight, SyncDirection.RightToLeft) => SyncAction.CopyRightToLeft,
            (SyncItemState.OnlyRight, SyncDirection.Both) => SyncAction.CopyRightToLeft,
            (SyncItemState.OnlyRight, SyncDirection.LeftToRight) => SyncAction.Skip,

            // Отличаются: в одну сторону — копируем по направлению;
            // в обе стороны — новее выигрывает; при равенстве времени побеждает левый
            (SyncItemState.Differs, SyncDirection.LeftToRight) => SyncAction.CopyLeftToRight,
            (SyncItemState.Differs, SyncDirection.RightToLeft) => SyncAction.CopyRightToLeft,
            (SyncItemState.Differs, SyncDirection.Both) =>
                item.RightModified > item.LeftModified
                    ? SyncAction.CopyRightToLeft
                    : SyncAction.CopyLeftToRight,

            // Зеркало (SYNC-01): источник копируется, лишние на приёмнике удаляются
            (SyncItemState.OnlyLeft, SyncDirection.MirrorLeftToRight) => SyncAction.CopyLeftToRight,
            (SyncItemState.OnlyRight, SyncDirection.MirrorLeftToRight) => SyncAction.DeleteFromRight,
            (SyncItemState.OnlyRight, SyncDirection.MirrorRightToLeft) => SyncAction.CopyRightToLeft,
            (SyncItemState.OnlyLeft, SyncDirection.MirrorRightToLeft) => SyncAction.DeleteFromLeft,
            (SyncItemState.Differs, SyncDirection.MirrorLeftToRight) => SyncAction.CopyLeftToRight,
            (SyncItemState.Differs, SyncDirection.MirrorRightToLeft) => SyncAction.CopyRightToLeft,

            _ => SyncAction.Skip,
        };
}

/// <summary>
/// Выполнение плана синхронизации через <see cref="IFileSystem"/>:
/// создаёт каталоги, копирует файлы с перезаписью.
/// </summary>
public sealed class FileSyncExecutor
{
    /// <summary>ФС левого каталога (SYNC-04: может отличаться от правой).</summary>
    private readonly IFileSystem _leftFs;

    /// <summary>ФС правого каталога (SYNC-04: может отличаться от левой).</summary>
    private readonly IFileSystem _rightFs;

    /// <summary>Создаёт исполнитель для двух каталогов одной ФС.</summary>
    public FileSyncExecutor(IFileSystem fs) : this(fs, fs) { }

    /// <summary>
    /// Создаёт исполнитель для двух каталогов на разных ФС (SYNC-04):
    /// чтение — из своей ФС, запись и удаление — в ФС приёмника;
    /// копирование между ФС потоковое.
    /// </summary>
    public FileSyncExecutor(IFileSystem leftFs, IFileSystem rightFs)
    {
        _leftFs = leftFs;
        _rightFs = rightFs;
    }

    /// <summary>
    /// Выполняет план: для каждой записи копирует источник в приёмник
    /// или (зеркало, SYNC-01) удаляет лишний элемент приёмника.
    /// Возвращает результат с количеством выполненных действий и ошибками.
    /// </summary>
    public OperationResult Execute(
        string leftDir, string rightDir, IReadOnlyList<SyncPlanEntry> plan,
        Action<FileOperationProgress>? progress = null)
    {
        var errors = new List<string>();
        int done = 0;

        for (int i = 0; i < plan.Count; i++)
        {
            var entry = plan[i];
            progress?.Invoke(new FileOperationProgress(i, plan.Count, entry.Item.RelativePath));

            try
            {
                switch (entry.Action)
                {
                    case SyncAction.DeleteFromRight:
                    case SyncAction.DeleteFromLeft:
                        DeleteExtra(entry, leftDir, rightDir);
                        break;
                    default:
                        CopyEntry(entry, leftDir, rightDir);
                        break;
                }
                done++;
            }
            catch (Exception ex)
            {
                errors.Add($"{entry.Item.RelativePath}: {ex.Message}");
            }
        }

        progress?.Invoke(new FileOperationProgress(plan.Count, plan.Count, string.Empty));
        return errors.Count == 0 ? OperationResult.Ok(done) : OperationResult.Fail(done, errors);
    }

    /// <summary>Копирует элемент плана из источника в приёмник.</summary>
    private void CopyEntry(SyncPlanEntry entry, string leftDir, string rightDir)
    {
        var leftToRight = entry.Action == SyncAction.CopyLeftToRight;
        var sourceFs = leftToRight ? _leftFs : _rightFs;
        var destFs = leftToRight ? _rightFs : _leftFs;
        var source = Path.Combine(leftToRight ? leftDir : rightDir, entry.Item.RelativePath);
        var dest = Path.Combine(leftToRight ? rightDir : leftDir, entry.Item.RelativePath);

        if (entry.Item.IsDirectory)
        {
            destFs.CreateDirectory(dest);
        }
        else
        {
            // Создаём промежуточные каталоги приёмника
            var destDir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destDir)) destFs.CreateDirectory(destDir);

            if (ReferenceEquals(sourceFs, destFs))
            {
                // Одна ФС — обычное копирование (даты переносит сам провайдер)
                sourceFs.CopyFile(source, dest, overwrite: true);
            }
            else
            {
                // Разные ФС (SYNC-04) — потоковое копирование без буферизации всего файла
                // OPS-10: дату читаем ДО записи, применяем ПОСЛЕ (приёмник
                // должен уже содержать файл для SetFileTimes)
                var write = sourceFs.Capabilities.Has(FsCapabilityKind.FileTimes)
                    ? sourceFs.GetFileTimes(source).LastWrite
                    : DateTime.MinValue;
                using (var src = sourceFs.OpenRead(source))
                using (var dst = destFs.OpenWrite(dest))
                {
                    src.CopyTo(dst);
                }
                if (write != DateTime.MinValue &&
                    destFs.Capabilities.Has(FsCapabilityKind.FileTimes))
                {
                    try
                    {
                        destFs.SetFileTimes(dest, null, null, write);
                    }
                    catch (NotSupportedException)
                    {
                        // Дата не переносится — не считаем синхронизацию ошибкой
                    }
                }
            }
        }
    }

    /// <summary>
    /// Удаляет лишний элемент приёмника (зеркало, SYNC-01). Если элемент
    /// уже удалён вместе с родительским каталогом (рекурсивное удаление),
    /// пропускаем молча.
    /// </summary>
    private void DeleteExtra(SyncPlanEntry entry, string leftDir, string rightDir)
    {
        var destFs = entry.Action == SyncAction.DeleteFromRight ? _rightFs : _leftFs;
        var dest = Path.Combine(
            entry.Action == SyncAction.DeleteFromRight ? rightDir : leftDir,
            entry.Item.RelativePath);
        if (!destFs.Exists(dest)) return; // уже удалён вместе с родителем

        if (entry.Item.IsDirectory)
            destFs.DeleteDirectory(dest);
        else
            destFs.DeleteFile(dest);
    }
}