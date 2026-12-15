using System.Collections.Generic;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог поиска файлов (Alt+F7), Поиск 2.0 в стиле TC/MC: три вкладки —
/// «По имени» (маска или регулярное выражение), «По содержимому» (текст в файлах,
/// регистр, кодировки) и «Дубликаты» (размер → частичный хеш → полное сравнение).
/// Результаты можно открыть (Enter/двойной клик) или скопировать в активную панель.
/// </summary>
public sealed class SearchDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly FileOperations _ops;
    private readonly AdvancedSearchService _search;
    private readonly LauncherService _launcher = new(new SystemProcessStarter());
    private readonly SearchProfileStore _profiles;

    public SearchDialog(MainViewModel vm, FileOperations ops)
    {
        _vm = vm;
        _ops = ops;
        // SRCH-01: поиск в файловой системе активной панели —
        // работает и для удалённых (FTP/SFTP), и для архивных панелей
        _search = new AdvancedSearchService(vm.Active.FileSystem);

        // SRCH-02: профили поиска из конфигурации
        _profiles = new SearchProfileStore();
        _profiles.LoadFromJson(vm.Config.SearchProfilesJson);

        Title = "Поиск файлов (Alt+F7)";
        Width = 760;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = vm.Active.CurrentPath;
        var tabs = new TabControl();
        tabs.Items.Add(new SearchPane(this, SearchMode.ByName, vm, ops, _search, _launcher, root, _profiles).Build());
        tabs.Items.Add(new SearchPane(this, SearchMode.ByContent, vm, ops, _search, _launcher, root, _profiles).Build());
        tabs.Items.Add(new SearchPane(this, SearchMode.Duplicates, vm, ops, _search, _launcher, root, _profiles).Build());
        _replacePane = new ReplacePane(this, vm, root);
        tabs.Items.Add(_replacePane.Build());

        Content = tabs;

        // Ctrl+Shift+F: сразу открыть вкладку «Замена»
        tabs.AddHandler(KeyDownEvent, OnDialogKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Панель «Замена» (SRCH-05), создаётся в конструкторе.</summary>
    private readonly ReplacePane _replacePane;

    /// <summary>Глобальный обработчик клавиш диалога (Ctrl+Shift+F → вкладка «Замена»).</summary>
    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.F)
        {
            // переключаем TabControl на вкладку «Замена»
            if (Content is TabControl { } tabs)
            {
                for (int i = 0; i < tabs.Items.Count; i++)
                {
                    if (ReferenceEquals(tabs.Items[i], _replacePane))
                    {
                        tabs.SelectedIndex = i;
                        break;
                    }
                }
            }
            e.Handled = true;
        }
    }

    /// <summary>Сохраняет профили в конфигурацию (вызывается после закрытия поиска).</summary>
    public void PersistProfiles() => _vm.Config.SearchProfilesJson = _profiles.SaveToJson();

    /// <summary>
    /// Панель одного режима поиска: параметры, список результатов,
    /// кнопки «Найти», «Копировать в панель» и обработка открытия.
    /// </summary>
    private sealed class SearchPane
    {
        private readonly SearchMode _mode;
        private readonly Window _parent;
        private readonly MainViewModel _vm;
        private readonly FileOperations _ops;
        private readonly AdvancedSearchService _search;
        private readonly LauncherService _launcher;

        private readonly TextBox _mask = new() { Text = "*", MinWidth = 160 };
        private readonly CheckBox _regex = new() { Content = "Регулярное выражение" };
        private readonly TextBox _content = new() { MinWidth = 160 };
        private readonly CheckBox _caseSensitive = new() { Content = "Учитывать регистр" };
        private readonly ComboBox _encoding = new() { MinWidth = 170 };
        private readonly TextBox _root;
        private readonly CheckBox _subdirs = new() { Content = "В подкаталогах", IsChecked = true };
        private readonly CheckBox _hidden = new() { Content = "Скрытые файлы" };
        private readonly TextBox _minSize = new() { Text = "0", MinWidth = 70 };
        private readonly TextBox _dateFrom = new() { MinWidth = 90, PlaceholderText = "ГГГГ-ММ-ДД" };
        private readonly TextBox _dateTo = new() { MinWidth = 90, PlaceholderText = "ГГГГ-ММ-ДД" };
        private readonly ListBox _results = new() { MinHeight = 240 };
        private readonly List<AdvancedSearchHit> _hits = [];
        private readonly TextBlock _status = new() { Margin = new Thickness(0, 6, 0, 0) };
        private readonly ComboBox _profileBox = new() { MinWidth = 180 };
        private readonly SearchProfileStore _profiles;

        public SearchPane(
            Window parent, SearchMode mode, MainViewModel vm, FileOperations ops,
            AdvancedSearchService search, LauncherService launcher, string rootPath,
            SearchProfileStore profiles)
        {
            _parent = parent;
            _mode = mode;
            _vm = vm;
            _ops = ops;
            _search = search;
            _launcher = launcher;
            _profiles = profiles;
            _root = new TextBox { Text = rootPath, MinWidth = 300 };

            _results.DoubleTapped += (_, _) => OpenSelected();
            _results.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; }
            };

            BuildEncodingOptions();
            _profileBox.SelectionChanged += (_, _) => ApplySelectedProfile();
        }

        /// <summary>Перезаполняет список сохранённых профилей (SRCH-02).</summary>
        private void RefreshProfileBox(string? selectedName = null)
        {
            _profileBox.Items.Clear();
            _profileBox.Items.Add(new ProfileItem(null, "— не выбран —"));
            foreach (var p in _profiles.Profiles)
                _profileBox.Items.Add(new ProfileItem(p, p.Name));
            var index = selectedName is null
                ? 0
                : _profileBox.Items.Cast<ProfileItem>().ToList().FindIndex(i => i.Profile?.Name == selectedName);
            _profileBox.SelectedIndex = index >= 0 ? index : 0;
        }

        /// <summary>Применяет выбранный профиль к полям формы (SRCH-02).</summary>
        private void ApplySelectedProfile()
        {
            var profile = (_profileBox.SelectedItem as ProfileItem)?.Profile;
            if (profile is null) return;

            _mask.Text = profile.Mask;
            _regex.IsChecked = profile.UseRegex;
            _content.Text = profile.ContentText ?? string.Empty;
            _caseSensitive.IsChecked = profile.CaseSensitive;
            _subdirs.IsChecked = profile.Subdirectories;
            _hidden.IsChecked = profile.ShowHidden;
            _minSize.Text = profile.MinSize.ToString();
            if (!string.IsNullOrEmpty(profile.Root))
                _root.Text = profile.Root;
        }

        /// <summary>Сохраняет текущие параметры поиска как профиль (SRCH-02).</summary>
        private void SaveAsProfile()
        {
            var name = $"{HeaderText()} {DateTime.Now:HH:mm:ss}";
            var profile = SearchProfile.FromOptions(name, (_root.Text ?? "").Trim(), CollectOptions());
            var result = _profiles.Add(profile);
            if (!result.Succeeded)
            {
                _status.Text = string.Join("; ", result.Errors);
                return;
            }

            // профиль с именем текущего режима — обновляем список
            RefreshProfileBox(name);
            _status.Text = $"Профиль «{name}» сохранён";
        }

        /// <summary>Собирает параметры поиска из полей формы.</summary>
        private AdvancedSearchOptions CollectOptions() => new()
        {
            Mode = _mode,
            Mask = string.IsNullOrWhiteSpace(_mask.Text) ? "*" : _mask.Text.Trim(),
            UseRegex = _mode == SearchMode.ByName && _regex.IsChecked == true,
            Subdirectories = _subdirs.IsChecked == true,
            ShowHidden = _hidden.IsChecked == true,
            MinSize = ParseMinSize(),
            ModifiedAfter = ParseDate(_dateFrom),
            ModifiedBefore = ParseDate(_dateTo),
            ContentText = _mode == SearchMode.ByContent
                ? (string.IsNullOrWhiteSpace(_content.Text) ? null : _content.Text)
                : null,
            CaseSensitive = _caseSensitive.IsChecked == true,
            Encoding = _mode == SearchMode.ByContent ? SelectedEncoding() : null,
        };

        /// <summary>Экспортирует результаты поиска в текстовый отчёт (SRCH-02).</summary>
        private void ExportReport()
        {
            if (_hits.Count == 0)
            {
                _status.Text = "Нет результатов для экспорта";
                return;
            }

            var text = SearchProfileStore.ExportReport(_hits, $"Отчёт поиска: {HeaderText()} ({_root.Text})");
            _ = ExportReportAsync(text);
        }

        /// <summary>Асинхронный экспорт через системный диалог сохранения.</summary>
        private async System.Threading.Tasks.Task ExportReportAsync(string text)
        {
            var storage = Avalonia.Controls.TopLevel.GetTopLevel(_parent)?.StorageProvider;
            if (storage is null)
            {
                _status.Text = "Диалог сохранения недоступен";
                return;
            }

            try
            {
                var file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
                {
                    Title = "Экспорт результатов поиска",
                    SuggestedFileName = "search-report.txt",
                    DefaultExtension = "txt",
                    FileTypeChoices =
                    [
                        new Avalonia.Platform.Storage.FilePickerFileType("Текстовый отчёт") { Patterns = ["*.txt"] },
                    ],
                });
                if (file is null) return;

                var path = file.TryGetLocalPath() ?? file.Path.LocalPath;
                await System.IO.File.WriteAllTextAsync(path, text, Encoding.UTF8);
                _status.Text = $"Отчёт сохранён: {path}";
            }
            catch (Exception ex)
            {
                _status.Text = $"Не удалось сохранить отчёт: {ex.Message}";
            }
        }

        /// <summary>Собирает параметры кодировки для поиска по содержимому.</summary>
        private void BuildEncodingOptions()
        {
            _encoding.Items.Clear();
            _encoding.Items.Add(new EncodingItem("Определить автоматически", null));
            _encoding.Items.Add(new EncodingItem("UTF-8", Encoding.UTF8));
            _encoding.Items.Add(new EncodingItem("UTF-16 LE", Encoding.Unicode));
            _encoding.Items.Add(new EncodingItem("UTF-16 BE", Encoding.BigEndianUnicode));
            try
            {
                _encoding.Items.Add(new EncodingItem("Windows-1251 (ANSI)", Encoding.GetEncoding(1251)));
            }
            catch (Exception)
            {
                // провайдер кодировок недоступен — пропускаем вариант
            }
            _encoding.SelectedIndex = 0;
        }

        /// <summary>Строит панель (форма + результаты + кнопки).</summary>
        public Control Build()
        {
            var form = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 8) };

            // Ряд 1: имя/маска (+regex) или текст поиска
            var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (_mode == SearchMode.ByContent)
            {
                row1.Children.Add(new TextBlock { Text = "Текст:", VerticalAlignment = VerticalAlignment.Center });
                row1.Children.Add(_content);
                row1.Children.Add(_caseSensitive);
            }
            else
            {
                row1.Children.Add(new TextBlock { Text = "Маска:", VerticalAlignment = VerticalAlignment.Center });
                row1.Children.Add(_mask);
                if (_mode == SearchMode.ByName) row1.Children.Add(_regex);
            }
            form.Children.Add(row1);

            // Ряд 2: кодировка (только для поиска по содержимому)
            if (_mode == SearchMode.ByContent)
            {
                var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row2.Children.Add(new TextBlock { Text = "Кодировка:", VerticalAlignment = VerticalAlignment.Center });
                row2.Children.Add(_encoding);
                form.Children.Add(row2);
            }

            // Ряд 3: базовый каталог
            var row3 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row3.Children.Add(new TextBlock { Text = "Каталог:", VerticalAlignment = VerticalAlignment.Center });
            row3.Children.Add(_root);
            form.Children.Add(row3);

            // Ряд 4: подкаталоги, скрытые, мин. размер
            var row4 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            row4.Children.Add(_subdirs);
            row4.Children.Add(_hidden);
            row4.Children.Add(new TextBlock { Text = "Мин. размер (байт):", VerticalAlignment = VerticalAlignment.Center });
            row4.Children.Add(_minSize);
            form.Children.Add(row4);

            // Ряд 5: фильтры по дате изменения (SRCH-04)
            var row5 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row5.Children.Add(new TextBlock { Text = "Изменён с:", VerticalAlignment = VerticalAlignment.Center });
            row5.Children.Add(_dateFrom);
            row5.Children.Add(new TextBlock { Text = "по:", VerticalAlignment = VerticalAlignment.Center });
            row5.Children.Add(_dateTo);
            form.Children.Add(row5);

            var header = new TextBlock
            {
                Text = _mode switch
                {
                    SearchMode.ByName => "Поиск по имени файла (маска или регулярное выражение)",
                    SearchMode.ByContent => "Поиск по содержимому файлов",
                    _ => "Поиск дубликатов (одинаковое содержимое)",
                },
                FontWeight = Avalonia.Media.FontWeight.Bold,
                Margin = new Thickness(0, 0, 0, 6),
            };

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0),
            };
            buttons.Children.Add(MakeButton("Найти", Run));
            buttons.Children.Add(MakeButton("Копировать в панель", CopyToActive));
            // SRCH-06: на вкладке дубликатов — удаление копий (кроме оригиналов)
            if (_mode == SearchMode.Duplicates)
                buttons.Children.Add(MakeButton("Удалить дубликаты", () => _ = DeleteDuplicates()));
            buttons.Children.Add(MakeButton("Закрыть", () => _parent.Close()));

            // Ряд профилей (SRCH-02): выбор, сохранение и экспорт отчёта
            var profileRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
            profileRow.Children.Add(new TextBlock { Text = "Профиль:", VerticalAlignment = VerticalAlignment.Center });
            profileRow.Children.Add(_profileBox);
            profileRow.Children.Add(MakeButton("Сохранить как…", SaveAsProfile));
            profileRow.Children.Add(MakeButton("Экспорт отчёта", ExportReport));
            RefreshProfileBox();

            var panel = new StackPanel { Margin = new Thickness(14), Spacing = 4 };
            panel.Children.Add(header);
            panel.Children.Add(form);
            panel.Children.Add(profileRow);
            panel.Children.Add(_results);
            panel.Children.Add(_status);
            panel.Children.Add(buttons);
            return new TabItem { Header = HeaderText(), Content = panel };
        }

        /// <summary>Заголовок вкладки.</summary>
        private string HeaderText() => _mode switch
        {
            SearchMode.ByName => "По имени",
            SearchMode.ByContent => "По содержимому",
            _ => "Дубликаты",
        };

        /// <summary>Создаёт кнопку с обработчиком.</summary>
        private static Button MakeButton(string text, Action action)
        {
            var b = new Button { Content = text, MinWidth = 120 };
            b.Click += (_, _) => action();
            return b;
        }

        /// <summary>Запускает поиск и отображает результаты.</summary>
        private void Run()
        {
            _hits.Clear();
            _results.Items.Clear();

            var options = CollectOptions();

            try
            {
                // SRCH-06: режим дубликатов использует групповую сводку
                AdvancedSearchResult result;
                IReadOnlyList<DuplicateGroup> groups = [];
                string statusText;
                if (_mode == SearchMode.Duplicates)
                {
                    var dup = _search.FindDuplicateGroups((_root.Text ?? "").Trim(), options);
                    result = new AdvancedSearchResult(dup.Hits, dup.Errors);
                    groups = dup.Groups;
                    var matchCount = dup.Hits.Count;
                    statusText = BuildStatusText(matchCount, dup.Errors.Count, groups);
                }
                else
                {
                    result = _search.Search((_root.Text ?? "").Trim(), options);
                    statusText = BuildStatusText(result.Hits.Count, result.Errors.Count, groups);
                }

                _hits.AddRange(result.Hits);
                foreach (var hit in result.Hits)
                    _results.Items.Add(new HitView { Hit = hit });

                _status.Text = statusText;
            }
            catch (ArgumentException ex)
            {
                _status.Text = ex.Message;
            }
        }

        /// <summary>Формирует строку статуса результата; дубликаты — с объёмом копий (SRCH-06).</summary>
        private static string BuildStatusText(
            int matchCount, int errorCount, IReadOnlyList<DuplicateGroup> groups)
        {
            var text = $"Найдено: {matchCount}";
            if (groups.Count > 0)
            {
                var wasted = groups.Sum(g => g.WastedBytes);
                text += $"; групп дубликатов: {groups.Count}; копии занимают {FileEntry.FormatSize(wasted)}";
            }
            if (errorCount > 0)
                text += $"; пропущено ошибок доступа: {errorCount}";
            return text;
        }

        /// <summary>
        /// SRCH-06 «Дубликаты 2.0»: удаление копий дубликатов — из каждой группы
        /// удаляются все файлы, кроме первого (рекомендация — ORIGINAL);
        /// перед удалением — подтверждение со сводкой.
        /// </summary>
        private async System.Threading.Tasks.Task DeleteDuplicates()
        {
            if (_hits.Count == 0)
            {
                _status.Text = "Сначала выполните поиск дубликатов";
                return;
            }

            var groups = _hits
                .Where(h => h.GroupId is not null)
                .GroupBy(h => h.GroupId!.Value)
                .OrderBy(g => g.Key)
                .ToList();
            if (groups.Count == 0)
            {
                _status.Text = "Дубликаты не найдены";
                return;
            }

            // копия первого файла каждой группы считается оригиналом и не удаляется
            var copies = groups
                .SelectMany(g => g.Skip(1))
                .ToList();
            var wasted = copies.Sum(h => h.Entry.Size);

            var confirm = await UiHelpers.Confirm("Удаление дубликатов",
                $"Групп дубликатов: {groups.Count}. " +
                $"Будут удалены копии (кроме первого файла каждой группы): {copies.Count} файлов, " +
                $"освобождается {FileEntry.FormatSize(wasted)}. Продолжить?");
            if (!confirm) return;

            var result = _ops.Delete(copies.Select(h => h.Entry).ToList(), toTrash: true);
            _status.Text = result.Succeeded
                ? $"Удалено копий: {result.ProcessedCount}; освобождено {FileEntry.FormatSize(wasted)}"
                : $"Удалено: {result.ProcessedCount}; ошибок: {result.Errors.Count}";

            // синхронизируем список результатов
            var deletedPaths = new HashSet<string>(copies.Select(h => h.FullPath));
            _hits.RemoveAll(h => deletedPaths.Contains(h.FullPath));
            _results.Items.Clear();
            foreach (var hit in _hits)
                _results.Items.Add(new HitView { Hit = hit });
        }

        /// <summary>Читает минимальный размер из поля (0 при ошибке).</summary>
        private long ParseMinSize()
            => long.TryParse(_minSize.Text, out var v) && v >= 0 ? v : 0;

        /// <summary>Читает дату из поля «ГГГГ-ММ-ДД» (null при ошибке/пусто, SRCH-04).</summary>
        private static DateTimeOffset? ParseDate(TextBox box)
            => DateTimeOffset.TryParse(box.Text?.Trim(), out var d) ? d : null;

        /// <summary>Возвращает выбранную кодировку или null (авто).</summary>
        private Encoding? SelectedEncoding()
            => _encoding.SelectedItem is EncodingItem item ? item.Encoding : null;

        /// <summary>Открывает выбранный результат: каталог — навигация, файл — запуск.</summary>
        private void OpenSelected()
        {
            var index = _results.SelectedIndex;
            if (index < 0 || index >= _hits.Count) return;
            var hit = _hits[index];
            if (hit.Entry.IsDirectory)
            {
                try
                {
                    _vm.Active.Model.NavigateTo(hit.Directory);
                    _vm.UpdateAll();
                }
                catch (DirectoryNotFoundException)
                {
                    _status.Text = "Каталог недоступен.";
                }
            }
            else if (hit.FullPath.Contains(":/", StringComparison.Ordinal) ||
                     FiFM.Core.Archives.ArchivePath.IsArchive(hit.FullPath))
            {
                // Элемент внутри архива — внешнее приложение его не откроет
                _status.Text = "Файл внутри архива: извлеките его (F3 — просмотр).";
            }
            else
            {
                _launcher.OpenFile(hit.FullPath);
            }
        }

        /// <summary>Копирует выбранные найденные элементы в активный каталог.</summary>
        private void CopyToActive()
        {
            var entries = (_results.SelectedItems is { } sel
                    ? sel.OfType<HitView>()
                    : Enumerable.Empty<HitView>())
                .Select(v => v.Hit.Entry)
                .ToList();
            if (entries.Count == 0) return;

            var result = _ops.Copy(entries, _vm.Active.CurrentPath, false, null);
            _status.Text = result.Succeeded
                ? $"Скопировано: {result.ProcessedCount}"
                : $"Ошибок: {result.Errors.Count}";
            _vm.UpdateAll();
        }

        /// <summary>Элемент списка кодировок (имя + Encoding).</summary>
        private sealed class EncodingItem
        {
            public string Name { get; }
            public Encoding? Encoding { get; }
            public EncodingItem(string name, Encoding? encoding) => (Name, Encoding) = (name, encoding);
            public override string ToString() => Name;
        }

        /// <summary>Элемент списка профилей (SRCH-02): профиль + отображаемое имя.</summary>
        private sealed class ProfileItem
        {
            public SearchProfile? Profile { get; }
            public string Name { get; }
            public ProfileItem(SearchProfile? profile, string name) => (Profile, Name) = (profile, name);
            public override string ToString() => Name;
        }

        /// <summary>Обёртка результата для отображения в списке.</summary>
        private sealed class HitView
        {
            public AdvancedSearchHit Hit { get; init; } = null!;

            /// <summary>Строка отображения: имя, размер, каталог, доп. информация.</summary>
            public override string ToString()
            {
                var info = Hit.MatchInfo is null ? "" : $"  [{Hit.MatchInfo}]";
                return $"{Hit.Entry.Name,-30} {FileEntry.FormatSize(Hit.Entry.Size),12}  {Hit.Directory}{info}";
            }
        }
    }

    /// <summary>
    /// SRCH-05: панель «Замена» — поиск и замена в содержимом файлов
    /// (режим Ctrl+Shift+F): regex-паттерн, подстановка с группами, учёт
    /// регистра, обход подкаталогов, предварительный просмотр совпадений.
    /// </summary>
    private sealed class ReplacePane
    {
        private readonly Window _parent;
        private readonly MainViewModel _vm;
        private readonly FileSearchReplaceService _service;

        private readonly TextBox _pattern = new() { MinWidth = 220 };
        private readonly TextBox _replacement = new() { MinWidth = 220 };
        private readonly CheckBox _regex = new() { Content = "Регулярное выражение", IsChecked = true };
        private readonly CheckBox _caseSensitive = new() { Content = "Учитывать регистр" };
        private readonly CheckBox _subdirs = new() { Content = "В подкаталогах", IsChecked = true };
        private readonly CheckBox _hidden = new() { Content = "Скрытые файлы" };
        private readonly TextBox _mask = new() { Text = "*", MinWidth = 120 };
        private readonly TextBox _root;
        private readonly ListBox _results = new() { MinHeight = 200 };
        private readonly List<ReplaceMatch> _matches = [];
        private readonly TextBlock _status = new() { Margin = new Thickness(0, 6, 0, 0) };

        public ReplacePane(Window parent, MainViewModel vm, string rootPath)
        {
            _parent = parent;
            _vm = vm;
            _service = new FileSearchReplaceService(vm.Active.FileSystem);
            _root = new TextBox { Text = rootPath, MinWidth = 300 };
        }

        /// <summary>Собирает параметры поиска-замены из полей формы.</summary>
        private FileSearchReplaceOptions CollectOptions() => new()
        {
            Pattern = _pattern.Text ?? string.Empty,
            Replacement = _replacement.Text ?? string.Empty,
            UseRegex = _regex.IsChecked == true,
            CaseSensitive = _caseSensitive.IsChecked == true,
            Subdirectories = _subdirs.IsChecked == true,
            ShowHidden = _hidden.IsChecked == true,
            FileMask = string.IsNullOrWhiteSpace(_mask.Text) ? "*" : _mask.Text.Trim(),
        };

        /// <summary>Проверяет заполненность паттерна; возвращает true, если можно искать.</summary>
        private bool EnsurePattern()
        {
            if (string.IsNullOrWhiteSpace(_pattern.Text))
            {
                _status.Text = "Введите паттерн поиска";
                return false;
            }
            return true;
        }

        /// <summary>Выполняет поиск совпадений и заполняет список.</summary>
        private void Find()
        {
            if (!EnsurePattern()) return;
            _matches.Clear();
            _results.Items.Clear();

            try
            {
                var result = _service.Search(CollectOptions(), (_root.Text ?? "").Trim());
                _matches.AddRange(result.Matches);
                foreach (var m in result.Matches)
                    _results.Items.Add(m);
                _status.Text = result.Errors.Count == 0
                    ? $"Найдено совпадений: {result.Count}"
                    : $"Найдено: {result.Count}; ошибок: {result.Errors.Count}";
            }
            catch (ArgumentException ex)
            {
                _status.Text = $"Некорректный паттерн: {ex.Message}";
            }
        }

        /// <summary>Выполняет замену во всех найденных файлах (с подтверждением).</summary>
        private async void ReplaceAll()
        {
            if (!EnsurePattern()) return;
            if (!await ShowConfirmAsync()) return;

            try
            {
                var result = _service.Replace(CollectOptions(), (_root.Text ?? "").Trim(),
                    progress: file => _status.Text = $"Обработан файл: {file}");
                _status.Text = result.Succeeded
                    ? $"Заменено: {result.Replacements} в {result.FilesChanged} файлах"
                    : $"Заменено: {result.Replacements}; ошибок: {result.Errors.Count}";
                _vm.UpdateAll();
            }
            catch (ArgumentException ex)
            {
                _status.Text = $"Некорректный паттерн: {ex.Message}";
            }
        }

        /// <summary>Показывает модальное подтверждение замены; true — пользователь согласен.</summary>
        private async Task<bool> ShowConfirmAsync()
        {
            Window? dialog = null;
            dialog = new Window
            {
                Title = "Подтверждение замены",
                Width = 420,
                Height = 190,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel
                {
                    Margin = new Thickness(16),
                    Spacing = 12,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = $"Заменить во всех файлах каталога «{_root.Text}»?\nФайлы будут изменены без возможности отмены.",
                            TextWrapping = TextWrapping.Wrap,
                        },
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            HorizontalAlignment = HorizontalAlignment.Right,
                            Children =
                            {
                                MakeButton("Заменить", () => dialog?.Close(true)),
                                MakeButton("Отмена", () => dialog?.Close(false)),
                            },
                        },
                    },
                },
            };
            return await dialog.ShowDialog<bool>(_parent);
        }

        /// <summary>Строит панель вкладки.</summary>
        public Control Build()
        {
            var form = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 8) };

            var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row1.Children.Add(new TextBlock { Text = "Найти:", VerticalAlignment = VerticalAlignment.Center });
            row1.Children.Add(_pattern);
            row1.Children.Add(_regex);
            form.Children.Add(row1);

            var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row2.Children.Add(new TextBlock { Text = "Заменить на:", VerticalAlignment = VerticalAlignment.Center });
            row2.Children.Add(_replacement);
            row2.Children.Add(_caseSensitive);
            form.Children.Add(row2);

            var row3 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row3.Children.Add(new TextBlock { Text = "Каталог:", VerticalAlignment = VerticalAlignment.Center });
            row3.Children.Add(_root);
            form.Children.Add(row3);

            var row4 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            row4.Children.Add(new TextBlock { Text = "Маска:", VerticalAlignment = VerticalAlignment.Center });
            row4.Children.Add(_mask);
            row4.Children.Add(_subdirs);
            row4.Children.Add(_hidden);
            form.Children.Add(row4);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(0, 8, 0, 0),
            };
            buttons.Children.Add(MakeButton("Найти", Find));
            buttons.Children.Add(MakeButton("Заменить всё", ReplaceAll));
            buttons.Children.Add(MakeButton("Закрыть", () => _parent.Close()));

            var panel = new StackPanel { Margin = new Thickness(14), Spacing = 4 };
            panel.Children.Add(new TextBlock
            {
                Text = "Поиск и замена в содержимом файлов (Ctrl+Shift+F)",
                FontWeight = Avalonia.Media.FontWeight.Bold,
                Margin = new Thickness(0, 0, 0, 6),
            });
            panel.Children.Add(form);
            panel.Children.Add(new TextBlock { Text = "Совпадения:" });
            panel.Children.Add(_results);
            panel.Children.Add(_status);
            panel.Children.Add(buttons);
            return new TabItem { Header = "Замена", Content = panel };
        }

        /// <summary>Создаёт кнопку с обработчиком.</summary>
        private static Button MakeButton(string text, Action action)
        {
            var b = new Button { Content = text, MinWidth = 120 };
            b.Click += (_, _) => action();
            return b;
        }
    }
}