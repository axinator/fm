using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FiFM.Core;
using FiFM.Core.Plugins;

namespace FiFM.App;

/// <summary>
/// Внутренний просмотрщик 2.0 (аналог TC F3 / mcview): вкладки «Текст», «Hex»
/// и «Картинка». Большие файлы читаются чанками, кодировка и бинарность
/// определяются автоматически.
/// </summary>
public sealed class ViewerDialog : Window
{
    private static readonly FontFamily MonoFont =
        new("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");

    /// <summary>Поддерживаемые расширения изображений.</summary>
    private static readonly string[] ImageExtensions =
        [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"];

    // Лимиты чтения
    private const int TextLimit = 1024 * 1024;   // текст: стартовый лимит (VIEW-07)
    private const int HexLimit = 256 * 1024;     // hex: 256 КБ
    private const long PluginLimit = 4 * 1024 * 1024; // плагин: 4 МБ (VIEW-09)

    /// <summary>Создаёт просмотрщик файла.</summary>
    /// <param name="path">Путь просматриваемого файла.</param>
    /// <param name="fileSystem">Провайдер ФС панели (VFS-01: просмотр работает через IFileSystem).</param>
    public ViewerDialog(string path, IFileSystem? fileSystem = null)
    {
        _fs = fileSystem ?? new RealFileSystem();

        Title = $"Просмотр — {Path.GetFileName(path)}";
        Width = 900;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Текст", Content = BuildTextTab(_fs, path) });
        tabs.Items.Add(new TabItem { Header = "Hex", Content = BuildHexTab(_fs, path) });
        tabs.Items.Add(new TabItem { Header = "Картинка", Content = BuildImageTab(_fs, path) });
        if (Path.GetExtension(path).ToLowerInvariant() == ".pdf")
            tabs.Items.Add(new TabItem { Header = "PDF", Content = BuildPdfTab(_fs, path) });
        if (MediaExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
            tabs.Items.Add(new TabItem { Header = "Аудио", Content = BuildAudioTab(_fs, path) });

        // VIEW-09: вкладка плагина просмотра, если есть подходящий IListerPlugin
        var plugin = PluginRegistry.Resolve(path);
        if (plugin != null)
            tabs.Items.Add(new TabItem { Header = $"Плагин: {plugin.Name}", Content = BuildPluginTab(plugin, path) });

        Content = tabs;
    }

    /// <summary>Реестр плагинов просмотра (VIEW-09): заполняется при старте приложения.</summary>
    public static ViewerPluginRegistry PluginRegistry { get; } = new();

    /// <summary>
    /// Вкладка плагина просмотра (VIEW-09): показывает текст, полученный
    /// от IListerPlugin; ошибки и таймауты обёрнуты в PluginSafety.ShowSafely.
    /// </summary>
    private static Control BuildPluginTab(IListerPlugin plugin, string path)
    {
        var text = PluginSafety.ShowSafely(plugin, path, PluginLimit);
        return new TextBox
        {
            Text = text,
            IsReadOnly = true,
            FontFamily = MonoFont,
            AcceptsReturn = true,
        };
    }

    /// <summary>Поток источника текстовой вкладки (VIEW-07) — закрываем с окном.</summary>
    private PagedTextSource? _textSource;

    /// <summary>Закрывает источник при закрытии окна.</summary>
    protected override void OnClosed(EventArgs e)
    {
        _textSource?.Dispose();
        base.OnClosed(e);
    }

    /// <summary>Провайдер ФС источника (панель, из которой открыт просмотрщик).</summary>
    private readonly IFileSystem _fs;

    /// <summary>
    /// Вкладка «Текст» (VIEW-07): постраничное чтение больших файлов —
    /// стартовая загрузка до 1 МБ, затем догрузка страниц по кнопке.
    /// </summary>
    private Control BuildTextTab(IFileSystem fs, string path)
    {
        PagedTextSource source;
        try
        {
            source = new PagedTextSource(fs, path);
        }
        catch (Exception ex)
        {
            return Message($"Не удалось прочитать файл: {ex.Message}");
        }
        _textSource = source;

        if (source.IsBinary)
            return Message("Файл похож на бинарный — смотрите вкладку «Hex».");

        var box = MakeReadOnlyBox(string.Empty);
        var highlight = MakeHighlightedBox();
        highlight.IsVisible = false;
        var highlightScroll = new ScrollViewer
        {
            Content = highlight,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var status = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.Gray,
        };
        var more = new Button { Content = "Загрузить ещё", MinWidth = 130 };

        // VIEW-01: переключатель подсветки синтаксиса (текст перерисовывается)
        var syntax = new CheckBox
        {
            Content = "Подсветка синтаксиса",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };
        var lastText = string.Empty;
        syntax.IsCheckedChanged += (_, _) =>
        {
            if (syntax.IsChecked == true)
            {
                RenderHighlighted(highlight, box.Text ?? string.Empty);
                box.IsVisible = false;
                highlightScroll.IsVisible = true;
            }
            else
            {
                highlightScroll.IsVisible = false;
                box.IsVisible = true;
            }
        };

        // Стартовая загрузка: до TextLimit байт (или весь файл)
        LoadChunk(box, source, status, more, initial: true);

        // VIEW-01: после догрузки обновляем и подсвеченную копию
        more.Click += (_, _) =>
        {
            LoadChunk(box, source, status, more, initial: false);
            lastText = box.Text ?? string.Empty;
            if (syntax.IsChecked == true) RenderHighlighted(highlight, lastText);
        };

        var bottom = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(more, Dock.Right);
        DockPanel.SetDock(syntax, Dock.Right);
        bottom.Children.Add(more);
        bottom.Children.Add(syntax);
        bottom.Children.Add(status);

        var root = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(box);
        root.Children.Add(highlightScroll);
        return root;
    }

    /// <summary>
    /// Догружает страницы источника в текстовое поле: при старте — до
    /// TextLimit байт, по кнопке — следующую порцию до конца файла.
    /// </summary>
    private static void LoadChunk(TextBox box, PagedTextSource source, TextBlock status, Button more, bool initial)
    {
        var target = initial
            ? Math.Min(TextLimit, source.FileSize)
            : source.FileSize; // по кнопке — остаток файла
        var sb = new StringBuilder();
        while (source.HasMore && source.ReadBytes < target)
            sb.Append(source.ReadNextPage());

        if (sb.Length > 0)
            box.Text = box.Text + sb.ToString();
        else if (source.ReadBytes == 0 && source.FileSize > 0)
            box.Text = "Файл пуст или не читается.";

        // Статус и доступность кнопки
        status.Text = source.HasMore
            ? $"Загружено {FormatSize(source.ReadBytes)} из {FormatSize(source.FileSize)}"
            : $"Файл показан полностью ({FormatSize(source.FileSize)})";
        more.IsVisible = source.HasMore;
        more.IsEnabled = source.HasMore;
    }

    /// <summary>Создаёт подсвеченное поле просмотра (VIEW-01): только чтение, моноширинный.</summary>
    private static TextBlock MakeHighlightedBox() => new()
    {
        FontFamily = MonoFont,
        Margin = new Thickness(0),
        TextWrapping = TextWrapping.NoWrap,
    };

    /// <summary>
    /// Перерисовывает текст с подсветкой синтаксиса (VIEW-01) в поле
    /// highlight: токены SyntaxHighlighter раскрашиваются Inlines-ом.
    /// </summary>
    private static void RenderHighlighted(TextBlock highlight, string text)
    {
        highlight.Inlines.Clear();
        foreach (var token in SyntaxHighlighter.Tokenize(text))
        {
            var run = new Avalonia.Controls.Documents.Run(text.Substring(token.Start, token.Length))
            {
                FontFamily = MonoFont,
            };
            switch (token.Type)
            {
                case TokenType.Keyword: run.Foreground = Brushes.Blue; break;
                case TokenType.String: run.Foreground = Brushes.Firebrick; break;
                case TokenType.Comment: run.Foreground = Brushes.SeaGreen; break;
                case TokenType.Number: run.Foreground = Brushes.DarkMagenta; break;
            }
            highlight.Inlines.Add(run);
        }
    }

    /// <summary>Читаемый размер в байтах: «КБ»/«МБ».</summary>
    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Б",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} КБ",
        _ => $"{bytes / (1024.0 * 1024.0):0.#} МБ",
    };

    /// <summary>Вкладка «Hex»: шестнадцатеричный дамп первых байтов.</summary>
    private static Control BuildHexTab(IFileSystem fs, string path)
    {
        try
        {
            var bytes = ChunkedTextReader.ReadBytes(fs, path, HexLimit);
            var lines = HexDump.Format(bytes, HexLimit);
            return MakeReadOnlyBox(string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            return Message($"Не удалось прочитать файл: {ex.Message}");
        }
    }

    /// <summary>Вкладка «Картинка»: изображение с масштабом и поворотом (VIEW-04).</summary>
    private static Control BuildImageTab(IFileSystem fs, string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!ImageExtensions.Contains(ext))
            return Message("Файл не является поддерживаемым изображением.");

        try
        {
            // Чтение через IFileSystem.OpenRead: работает с любой ФС панели (VFS-01)
            using var stream = fs.OpenRead(path);
            var memory = new MemoryStream();
            stream.CopyTo(memory);
            memory.Position = 0;
            var bitmap = new Bitmap(memory);

            var image = new Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(8),
            };

            // VIEW-04: состояние просмотра (масштаб/поворот)
            var state = ImageViewState.Initial;
            var status = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.Gray,
                Margin = new Thickness(12, 0, 0, 0),
            };

            void Apply()
            {
                image.RenderTransform = new TransformGroup
                {
                    Children =
                    [
                        new RotateTransform { Angle = state.RotationDegrees },
                        new ScaleTransform { ScaleX = state.Zoom, ScaleY = state.Zoom },
                    ],
                };
                status.Text = $"Масштаб: {state.Zoom * 100:0.#}% · Поворот: {state.RotationDegrees}°";
            }

            var zoomIn = new Button { Content = "Увеличить (+)", MinWidth = 110 };
            var zoomOut = new Button { Content = "Уменьшить (−)", MinWidth = 110 };
            var rotate = new Button { Content = "Повернуть (R)", MinWidth = 110 };
            var fit = new Button { Content = "Вписать в окно", MinWidth = 120 };
            var reset = new Button { Content = "Сбросить", MinWidth = 100 };

            zoomIn.Click += (_, _) => { state = state with { Zoom = ImageViewer.ZoomIn(state.Zoom), Fit = false }; Apply(); };
            zoomOut.Click += (_, _) => { state = state with { Zoom = ImageViewer.ZoomOut(state.Zoom), Fit = false }; Apply(); };
            rotate.Click += (_, _) => { state = state with { RotationDegrees = ImageViewer.RotateClockwise(state.RotationDegrees) }; Apply(); };
            fit.Click += (_, _) =>
            {
                if (bitmap.Size.Width > 0 && bitmap.Size.Height > 0)
                {
                    state = state with { Zoom = ImageViewer.ComputeFitZoom(bitmap.Size.Width, bitmap.Size.Height, image.Bounds.Width, image.Bounds.Height), Fit = true };
                    Apply();
                }
            };
            reset.Click += (_, _) => { state = ImageViewState.Initial; Apply(); };

            var bottom = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            bottom.Children.Add(reset);
            bottom.Children.Add(fit);
            bottom.Children.Add(rotate);
            bottom.Children.Add(zoomOut);
            bottom.Children.Add(zoomIn);
            bottom.Children.Add(status);

            var root = new DockPanel { Margin = new Thickness(8) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
            root.Children.Add(image);
            Apply();
            return root;
        }
        catch (Exception ex)
        {
            return Message($"Не удалось загрузить изображение: {ex.Message}");
        }
    }

    private static readonly string[] MediaExtensions = [".mp3", ".wav", ".flac", ".ogg", ".mp4", ".mkv", ".avi", ".webm"];

    /// <summary>Вкладка «Аудио» (VIEW-06): сведения о формате и параметрах.</summary>
    private static Control BuildAudioTab(IFileSystem fs, string path)
    {
        try
        {
            var data = fs.ReadAllBytes(path);
            var info = AudioMetaParser.Parse(data);
            if (info.Format == AudioFormat.Unknown)
                return Message("Формат не распознан — воспроизведение пока не поддерживается.\nОткрыть файл во внешнем проигрывателе можно двойным щелчком.");

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Формат: {info.Format}");
            if (info.SampleRateHz > 0) sb.AppendLine($"Частота дискретизации: {info.SampleRateHz} Гц");
            if (info.Channels > 0) sb.AppendLine($"Каналов: {info.Channels}");
            if (info.BitDepth > 0) sb.AppendLine($"Разрядность: {info.BitDepth} бит");
            if (info.DurationSeconds > 0) sb.AppendLine($"Длительность: {info.DurationSeconds:F1} с");
            sb.AppendLine();
            sb.AppendLine("Встраиваемое воспроизведение пока не поддерживается.");
            return MakeReadOnlyBox(sb.ToString());
        }
        catch (Exception ex)
        {
            return Message($"Не удалось разобрать аудио: {ex.Message}");
        }
    }

    /// <summary>Вкладка «PDF» (VIEW-05): сводка документа и текстовый фрагмент.</summary>
    private static Control BuildPdfTab(IFileSystem fs, string path)
    {
        try
        {
            var data = fs.ReadAllBytes(path);
            var info = PdfReader.Analyze(data);
            if (!info.HeaderOk)
                return Message("Файл не похож на PDF (нет заголовка %PDF-).\nПолноценный рендеринг PDF пока не поддерживается.");

            var preview = info.TextPreview.Length > 0
                ? info.TextPreview
                : "Текстовый фрагмент не извлечён (потоки, вероятно, сжаты).";
            var box = MakeReadOnlyBox(
                $"Заголовок: %PDF-{info.VersionText}\n"
                + $"Страниц (оценка): {info.PageCount}\n"
                + "\n--- текстовый фрагмент ---\n"
                + preview);
            return box;
        }
        catch (Exception ex)
        {
            return Message($"Не удалось разобрать PDF: {ex.Message}");
        }
    }

    /// <summary>Создаёт только-для-чтения поле с моноширинным шрифтом и скроллами.</summary>
    private static TextBox MakeReadOnlyBox(string text)
    {
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = MonoFont,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        return box;
    }

    /// <summary>Сообщение об ошибке/отсутствии данных.</summary>
    private static TextBlock Message(string text) => new()
    {
        Text = text,
        Margin = new Thickness(16),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
    };
}