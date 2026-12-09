using System.IO.Pipes;
using System.Text.Json;

namespace FiFM.Core;

/// <summary>
/// Единственный экземпляр приложения (CMD-08): именованный мьютекс
/// определяет основной экземпляр; вторичный экземпляр передаёт
/// аргументы командной строки основному через именованный канал
/// (одна JSON-строка на подключение) и завершается.
/// </summary>
public sealed class SingleInstanceGate : IDisposable
{
    private readonly string _pipeName;
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _listener;
    private NamedPipeServerStream? _server;

    /// <summary>True, если этот экземпляр основной (первый запущенный).</summary>
    public bool IsPrimary { get; }

    /// <summary>
    /// Срабатывает на основном экземпляре при получении аргументов
    /// от вторичного (в фоновом потоке — подписчик сам маршалирует в UI).
    /// </summary>
    public event Action<IReadOnlyList<string>>? ArgumentsReceived;

    /// <summary>Создаёт шлюз: захват мьютекса и запуск прослушивания (если основной).</summary>
    public SingleInstanceGate(string appName = "FiFM")
    {
        _pipeName = $"{appName}.cli-pipe";
        _mutex = new Mutex(true, $"Local\\{appName}-single-instance", out var createdNew);
        IsPrimary = createdNew;
        _listener = IsPrimary ? Task.Run(ListenAsync) : Task.CompletedTask;
    }

    /// <summary>
    /// Отправляет аргументы основному экземпляру (вызывается вторичным).
    /// False, если основной экземпляр недоступен (таймаут/ошибка канала).
    /// </summary>
    public bool TrySendArguments(IReadOnlyList<string> args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(2000);
            using var writer = new StreamWriter(client);
            writer.WriteLine(JsonSerializer.Serialize(args));
            return true;
        }
        catch (Exception)
        {
            return false; // основной экземпляр не отвечает — запускаемся сами
        }
    }

    /// <summary>Цикл приёма подключений: одно подключение — одна JSON-строка аргументов.</summary>
    private async Task ListenAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            _server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            try
            {
                await _server.WaitForConnectionAsync(_cts.Token);
                using var reader = new StreamReader(_server);
                var line = await reader.ReadLineAsync(_cts.Token);
                if (line is not null && JsonSerializer.Deserialize<string[]>(line) is { } args)
                    ArgumentsReceived?.Invoke(args);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                // Неверное/прерванное подключение — ждём следующее
            }
            finally
            {
                _server.Dispose();
                _server = null;
            }
        }
    }

    /// <summary>Останавливает прослушивание и освобождаает мьютекс.</summary>
    public void Dispose()
    {
        _cts.Cancel();
        try { _server?.Dispose(); } catch (Exception) { /* уже закрыт */ }
        try { _listener.Wait(500); } catch (Exception) { /* не критично */ }
        _mutex.Dispose();
        _cts.Dispose();
    }
}