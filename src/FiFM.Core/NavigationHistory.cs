namespace FiFM.Core;

/// <summary>
/// История навигации по каталогам («назад» / «вперёд») для одной панели.
/// </summary>
public sealed class NavigationHistory
{
    private readonly List<string> _back = [];
    private readonly List<string> _forward = [];
    private string? _current;

    /// <summary>Текущий каталог.</summary>
    public string? Current => _current;

    /// <summary>Доступна ли команда «назад».</summary>
    public bool CanGoBack => _back.Count > 0;

    /// <summary>Доступна ли команда «вперёд».</summary>
    public bool CanGoForward => _forward.Count > 0;

    /// <summary>
    /// Переход к новому каталогу: он становится текущим, старый уходит в «назад»,
    /// а линейка «вперёд» сбрасывается (как в браузерах).
    /// </summary>
    public void Navigate(string path)
    {
        if (_current is not null)
        {
            _back.Add(_current);
            _forward.Clear();
        }
        _current = path;
    }

    /// <summary>Возврат на предыдущий каталог.</summary>
    /// <exception cref="InvalidOperationException">История «назад» пуста.</exception>
    public string GoBack()
    {
        if (_back.Count == 0) throw new InvalidOperationException("Нет истории назад");
        var path = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        if (_current is not null) _forward.Add(_current);
        _current = path;
        return path;
    }

    /// <summary>Переход к следующему (отменённому «назад») каталогу.</summary>
    /// <exception cref="InvalidOperationException">История «вперёд» пуста.</exception>
    public string GoForward()
    {
        if (_forward.Count == 0) throw new InvalidOperationException("Нет истории вперёд");
        var path = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        if (_current is not null) _back.Add(_current);
        _current = path;
        return path;
    }
}
