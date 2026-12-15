using System.Net;
using System.Net.Sockets;
using System.Text;
using FiFM.Core;
using FiFM.Core.Remote;

namespace FiFM.Core.Tests;

/// <summary>
/// QA-02 «Интеграционные тесты провайдеров»: минимальный FTP-сервер in-process
/// (подмножество протокола: USER/PASS/SYST/TYPE/PWD/CWD/MKD/RMD/DELE/SIZE/
/// MDTM/LIST/MLSD/RETR/STOR/PASV/QUIT) поверх виртуальной файловой системы.
/// </summary>
internal sealed class MiniFtpServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Thread _acceptThread;
    private readonly InMemoryFileSystem _memFs = new();
    private readonly IFileSystem _fs;
    private NetworkStream? _pendingData;
    private volatile bool _running;
    private string _root = "/";

    public MiniFtpServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        _running = true;
        _acceptThread = new Thread(AcceptLoop) { IsBackground = true };
        _acceptThread.Start();
        _fs = _memFs;
        // Стартовое содержимое
        _memFs.SeedFile("/readme.txt", "привет FTP");
        _memFs.SeedDirectory("/docs");
        _memFs.SeedFile("/docs/plan.txt", "план");
    }

    /// <summary>Порт, который выбрал сервер (0 — до запуска не определён).</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Остановить сервер (для теста обрыва соединения).</summary>
    public void Stop()
    {
        _running = false;
        try { _listener.Stop(); } catch { /* уже остановлен */ }
    }

    private void AcceptLoop()
    {
        while (_running)
        {
            TcpClient client;
            try { client = _listener.AcceptTcpClient(); }
            catch { return; } // слушатель остановлен
            var thread = new Thread(() => HandleClient(client)) { IsBackground = true };
            thread.Start();
        }
    }

    private void HandleClient(TcpClient client)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\r\n" };
                var reader = new StreamReader(stream, Encoding.UTF8);

                Send(writer, 220, "MiniFtp ready");
                string? command;
                while ((command = reader.ReadLine()) is not null)
                {
                    var (cmd, arg) = SplitCommand(command);
                    switch (cmd.ToUpperInvariant())
                    {
                        case "USER":
                        case "PASS":
                            Send(writer, 230, "Anonymous access allowed");
                            break;
                        case "SYST":
                            Send(writer, 215, "UNIX Type: L8");
                            break;
                        case "TYPE":
                            Send(writer, 200, "TYPE set");
                            break;
                        case "NOOP":
                            Send(writer, 200, "NOOP ok");
                            break;
                        case "PWD":
                        case "XPWD":
                            Send(writer, 257, $"\"{_root}\" is current directory");
                            break;
                        case "CWD":
                            if (_fs.Exists(Normalize(arg))) { _root = NormalizeDir(arg); Send(writer, 250, "CWD ok"); }
                            else Send(writer, 550, "CWD failed");
                            break;
                        case "MKD":
                            try { _fs.CreateDirectory(Normalize(arg)); Send(writer, 257, $"\"{Normalize(arg)}\" created"); }
                            catch (Exception ex) { Send(writer, 550, ex.Message); }
                            break;
                        case "RMD":
                            try { _fs.DeleteDirectory(Normalize(arg)); Send(writer, 250, "RMD ok"); }
                            catch (Exception ex) { Send(writer, 550, ex.Message); }
                            break;
                        case "DELE":
                            try { _fs.DeleteFile(Normalize(arg)); Send(writer, 250, "DELE ok"); }
                            catch (Exception ex) { Send(writer, 550, ex.Message); }
                            break;
                        case "SIZE":
                            if (_fs.Exists(Normalize(arg)) && !_fs.IsDirectory(Normalize(arg)))
                                Send(writer, 213, _fs.GetFileInfo(Normalize(arg))!.Size.ToString());
                            else Send(writer, 550, "SIZE failed");
                            break;
                        case "MDTM":
                            var info = _fs.GetFileInfo(Normalize(arg));
                            if (info is not null)
                                Send(writer, 213, info.Modified.ToUniversalTime().ToString("yyyyMMddHHmmss"));
                            else Send(writer, 550, "MDTM failed");
                            break;
                        case "LIST":
                        case "NLST":
                            SendList(writer, arg);
                            break;
                        case "MLSD":
                            SendMlsd(writer, arg);
                            break;
                        case "RETR":
                            SendRetr(writer, arg);
                            break;
                        case "STOR":
                            ReceiveStor(arg, writer);
                            break;
                        case "FEAT":
                            writer.WriteLine("211-Extensions supported:");
                            writer.WriteLine(" MDTM");
                            writer.WriteLine(" SIZE");
                            writer.WriteLine(" MLSD");
                            writer.WriteLine("211 End");
                            break;
                        case "OPTS":
                        case "HOST":
                            Send(writer, 200, "OK");
                            break;
                        case "EPSV":
                            // Не поддерживаем расширенный pasv — сервер перейдёт на PASV
                            Send(writer, 500, "EPSV not supported");
                            break;
                        case "PASV":
                            HandlePasv(writer);
                            break;
                        case "QUIT":
                            Send(writer, 221, "Goodbye");
                            return;
                        default:
                            Send(writer, 500, "Неизвестная команда");
                            break;
                    }
                }
            }
        }
        catch
        {
            // Обрыв соединения — нормален в тестах
        }
    }

    private void Send(StreamWriter writer, int code, string message) =>
        writer.WriteLine($"{code} {message}");

    private static (string Cmd, string Arg) SplitCommand(string line)
    {
        var space = line.IndexOf(' ');
        return space < 0 ? (line, string.Empty) : (line[..space], line[(space + 1)..]);
    }

    /// <summary>Нормализует путь: абсолютный или относительно текущего каталога.</summary>
    private string Normalize(string path)
    {
        if (string.IsNullOrEmpty(path)) return _root;
        if (path.StartsWith('/')) return path;
        return _root.EndsWith('/') ? _root + path : _root + "/" + path;
    }

    private string NormalizeDir(string path)
    {
        var full = Normalize(path).TrimEnd('/');
        return full.Length == 0 ? "/" : full;
    }

    private void SendList(StreamWriter writer, string arg)
    {
        var dir = Normalize(arg);
        if (!_fs.Exists(dir) || !_fs.IsDirectory(dir))
        {
            Send(writer, 550, "LIST failed");
            return;
        }

        using var data = TakeDataConnection(writer);
        if (data is null) { Send(writer, 425, "Нет data-соединения"); return; }

        var sb = new StringBuilder();
        foreach (var entry in _fs.ListDirectory(dir, new DirectoryListOptions { ShowHidden = true }))
        {
            var type = entry.IsDirectory ? "d" : "-";
            sb.Append($"{type}rw-r--r-- 1 owner group {entry.Size} Jan  1 00:00 {entry.Name}\r\n");
        }
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        data.Write(bytes);
        Send(writer, 226, "Transfer complete");
    }

    /// <summary>MLSD — машинно-читаемый список (FluentFTP предпочитает его).</summary>
    private void SendMlsd(StreamWriter writer, string arg)
    {
        var dir = Normalize(arg);
        if (!_fs.Exists(dir) || !_fs.IsDirectory(dir))
        {
            Send(writer, 550, "MLSD failed");
            return;
        }

        using var data = TakeDataConnection(writer);
        if (data is null) { Send(writer, 425, "Нет data-соединения"); return; }

        // Формат по RFC 3659 и ожиданиям клиентов (FluentFTP): факты разделяются ';',
        // последний факт завершается ';' и затем ровно один пробел перед именем.
        var sb = new StringBuilder();
        foreach (var entry in _fs.ListDirectory(dir, new DirectoryListOptions { ShowHidden = true }))
        {
            var type = entry.IsDirectory ? "dir" : "file";
            var modified = entry.Modified.ToUniversalTime().ToString("yyyyMMddHHmmss");
            sb.Append($"type={type};modify={modified};size={entry.Size}; {entry.Name}\r\n");
        }
        data.Write(Encoding.UTF8.GetBytes(sb.ToString()));
        Send(writer, 226, "Transfer complete");
    }

    private void SendRetr(StreamWriter writer, string arg)
    {
        var path = Normalize(arg);
        if (!_fs.Exists(path) || _fs.IsDirectory(path))
        {
            Send(writer, 550, "RETR failed");
            return;
        }

        using var data = TakeDataConnection(writer);
        if (data is null) { Send(writer, 425, "Нет data-соединения"); return; }

        data.Write(_fs.ReadAllBytes(path));
        Send(writer, 226, "Transfer complete");
    }

    private void ReceiveStor(string arg, StreamWriter writer)
    {
        var path = Normalize(arg);
        using var data = TakeDataConnection(writer);
        if (data is null) { Send(writer, 425, "Не удалось открыть data-соединение"); return; }

        using var memory = new MemoryStream();
        data.CopyTo(memory);
        _fs.WriteAllBytes(path, memory.ToArray());
        Send(writer, 226, "Transfer complete");
    }

    /// <summary>PASV: сервер отвечает 227 и ждёт подключения клиента к data-порту.</summary>
    private void HandlePasv(StreamWriter writer)
    {
        // Простейший PASV: отдельный слушающий сокет на loopback
        var dataListener = new TcpListener(IPAddress.Loopback, 0);
        dataListener.Start();
        var port = ((IPEndPoint)dataListener.LocalEndpoint).Port;
        var host = ((IPEndPoint)_listener.LocalEndpoint).Address;
        var ipBytes = host.GetAddressBytes();
        writer.WriteLine($"227 Entering Passive Mode ({ipBytes[0]},{ipBytes[1]},{ipBytes[2]},{ipBytes[3]},{port >> 8},{port & 0xFF})");
        writer.Flush();

        try
        {
            var dataClient = dataListener.AcceptTcpClient();
            // Обёртка удерживает клиент и слушатель до disposal
            _pendingData = new OwnedNetworkStream(dataClient, dataListener, dataClient.GetStream());
        }
        catch
        {
            dataListener.Stop();
            _pendingData = null;
        }
    }

    /// <summary>Отправляет 150 и забирает подготовленное PASV data-соединение.</summary>
    private NetworkStream? TakeDataConnection(StreamWriter writer)
    {
        writer.WriteLine("150 Opening data connection");
        writer.Flush();
        var data = _pendingData;
        _pendingData = null;
        return data;
    }

    public void Dispose() => Stop();

    /// <summary>Поток data-соединения, удерживающий TcpClient и слушатель.</summary>
    private sealed class OwnedNetworkStream : NetworkStream
    {
        private readonly TcpClient _client;
        private readonly TcpListener _listener;

        public OwnedNetworkStream(TcpClient client, TcpListener listener, NetworkStream inner)
            : base(inner.Socket)
        {
            _client = client;
            _listener = listener;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _client.Close(); } catch { /* уже закрыт */ }
                try { _listener.Stop(); } catch { /* уже остановлен */ }
            }
            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// QA-02: интеграционные тесты FtpFileSystem поверх MiniFtpServer.
/// </summary>
public class FtpIntegrationTests : IDisposable
{
    private readonly MiniFtpServer _server = new();

    private FtpFileSystem Connect() => new(new FsConnection
    {
        Protocol = FsProtocol.Ftp,
        Host = "127.0.0.1",
        Port = _server.Port,
        User = "anonymous",
        Password = "test@",
    });

    [Fact]
    public void Connect_ListRoot_ContainsSeeded()
    {
        using var ftp = Connect();
        var entries = ftp.ListDirectory("/", new DirectoryListOptions());
        Assert.Contains(entries, e => e.Name == "readme.txt");
        Assert.Contains(entries, e => e.Name == "docs" && e.IsDirectory);
    }

    [Fact]
    public void ReadExistingFile_ReturnsContent()
    {
        using var ftp = Connect();
        Assert.Equal("привет FTP", ftp.ReadAllText("/readme.txt"));
    }

    [Fact]
    public void WriteThenRead_RoundTrip()
    {
        using var ftp = Connect();
        ftp.WriteAllText("/new.txt", " RoundTrip ");
        Assert.Equal(" RoundTrip ", ftp.ReadAllText("/new.txt"));
        Assert.True(ftp.Exists("/new.txt"));
    }

    [Fact]
    public void CreateDirectory_AndList()
    {
        using var ftp = Connect();
        ftp.CreateDirectory("/folder");
        Assert.True(ftp.IsDirectory("/folder"));
    }

    [Fact]
    public void DeleteFile_RemovesFromListing()
    {
        using var ftp = Connect();
        ftp.WriteAllText("/temp.txt", "x");
        ftp.DeleteFile("/temp.txt");
        Assert.False(ftp.Exists("/temp.txt"));
    }

    [Fact]
    public void ServerStopped_ThrowsOnConnect()
    {
        _server.Stop();
        Assert.ThrowsAny<Exception>(() =>
        {
            using var ftp = Connect();
            ftp.Exists("/");
        });
    }

    public void Dispose() => _server.Dispose();
}
