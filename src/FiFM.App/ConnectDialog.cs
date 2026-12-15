using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FiFM.Core;
using FiFM.Core.Remote;

namespace FiFM.App;

/// <summary>
/// Диалог «Подключиться к серверу» (Ctrl+F8): параметры подключения
/// к удалённой файловой системе (FTP/FTPS/SFTP/WebDAV) и выбор панели-цели.
/// Аналог подключения wfx в Total Commander / ftpfs в Midnight Commander.
/// </summary>
public sealed class ConnectDialog : Window
{
    private readonly ComboBox _protocol = new();
    private readonly TextBox _host = new() { PlaceholderText = "ftp.example.com" };
    private readonly TextBox _port = new() { PlaceholderText = "21" };
    private readonly TextBox _user = new() { Text = "anonymous" };
    private readonly TextBox _password = new() { PasswordChar = '•' };
    private readonly TextBox _path = new() { Text = "/" };
    private readonly ComboBox _target = new();
    private readonly CheckBox _savePassword = new() { Content = "Сохранить пароль" };

    /// <summary>Параметры подключения, выбранные пользователем (null при отмене).</summary>
    public FsConnection? Connection { get; private set; }

    /// <summary>Панель-цель: true — левая, false — правая.</summary>
    public bool ToLeftPanel { get; private set; } = true;

    /// <summary>Сохранить пароль в защищённом хранилище (SEC-01).</summary>
    public bool SavePassword => _savePassword.IsChecked == true;

    /// <summary>
    /// Создаёт диалог подключения; <paramref name="saved"/> — сохранённые
    /// подключения из конфигурации (заполняются в комбобокс хоста);
    /// <paramref name="secrets"/> — хранилище секретов (SEC-01): если для
    /// сохранённого подключения есть пароль, поле заполняется автоматически.
    /// </summary>
    public ConnectDialog(IReadOnlyList<RemoteFsConfig>? saved = null,
        FiFM.Core.Security.ISecretStore? secrets = null)
    {
        Title = "Подключиться к серверу";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 420;

        _protocol.Items.Add(new ComboBoxItem { Content = "FTP" });
        _protocol.Items.Add(new ComboBoxItem { Content = "FTPS (TLS)" });
        _protocol.Items.Add(new ComboBoxItem { Content = "SFTP (SSH)" });
        _protocol.Items.Add(new ComboBoxItem { Content = "WebDAV" });
        _protocol.Items.Add(new ComboBoxItem { Content = "WebDAVS (HTTPS)" });
        _protocol.Items.Add(new ComboBoxItem { Content = "SMB (Windows)" });
        _protocol.SelectedIndex = 0;

        // Сохранённое подключение — заполняем форму последним соединением
        if (saved is { Count: > 0 })
        {
            _host.Text = saved[0].Host;
            _path.Text = saved[0].Path;
            _user.Text = saved[0].User;
            _protocol.SelectedIndex = saved[0].Protocol switch
            {
                FsProtocol.Ftps => 1,
                FsProtocol.Sftp => 2,
                FsProtocol.WebDav => 3,
                FsProtocol.WebDavs => 4,
                FsProtocol.Smb => 5,
                _ => 0,
            };

            // SEC-01: подставляем сохранённый пароль, если он есть в хранилище
            if (secrets is not null)
            {
                var key = FiFM.Core.Security.SecretKey.For(new FsConnection
                {
                    Protocol = saved[0].Protocol,
                    Host = saved[0].Host,
                    User = saved[0].User,
                });
                if (secrets.TryGet(key, out var stored) && stored.Length > 0)
                    _password.Text = stored;
            }
        }

        _target.Items.Add(new ComboBoxItem { Content = "Левая панель" });
        _target.Items.Add(new ComboBoxItem { Content = "Правая панель" });
        _target.SelectedIndex = 0;

        var ok = new Button { Content = "Подключить", MinWidth = 120, IsDefault = true };
        ok.Click += (_, _) => Confirm();
        var cancel = new Button { Content = "Отмена", MinWidth = 100, IsCancel = true };

        Content = new StackPanel { Margin = new Thickness(12), Spacing = 8, Children =
        {
            Row("Протокол:", _protocol),
            Row("Хост:", _host),
            Row("Порт:", _port),
            Row("Пользователь:", _user),
            Row("Пароль:", _password),
            Row("Каталог:", _path),
            Row("Панель:", _target),
            _savePassword,
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { ok, cancel },
            },
        } };
    }

    /// <summary>Строка формы: подпись + поле управления.</summary>
    private static StackPanel Row(string label, Control control) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 8,
        Children =
        {
            new TextBlock { Text = label, MinWidth = 110, VerticalAlignment = VerticalAlignment.Center },
            control,
        },
    };

    /// <summary>Проверяет поля и закрывает диалог с параметрами подключения.</summary>
    private void Confirm()
    {
        var hostText = _host.Text?.Trim() ?? string.Empty;
        // Хост может быть введён как «ftp://host» — отбрасываем схему
        if (hostText.Contains("://", StringComparison.Ordinal))
            hostText = hostText[(hostText.IndexOf("://", StringComparison.Ordinal) + 3)..];
        if (string.IsNullOrEmpty(hostText))
        {
            _host.Focus();
            return;
        }

        var protocol = _protocol.SelectedIndex switch
        {
            1 => FsProtocol.Ftps,
            2 => FsProtocol.Sftp,
            3 => FsProtocol.WebDav,
            4 => FsProtocol.WebDavs,
            5 => FsProtocol.Smb,
            _ => FsProtocol.Ftp,
        };

        var portText = _port.Text?.Trim();
        var port = int.TryParse(portText, out var p) ? p : 0;

        Connection = new FsConnection
        {
            Protocol = protocol,
            Host = hostText,
            Port = port,
            User = string.IsNullOrWhiteSpace(_user.Text) ? "anonymous" : _user.Text.Trim(),
            Password = _password.Text ?? string.Empty,
            RemotePath = string.IsNullOrWhiteSpace(_path.Text) ? "/" : _path.Text.Trim(),
        };
        ToLeftPanel = _target.SelectedIndex == 0;
        Close();
    }
}