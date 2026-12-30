namespace Shabpa.Core;

/// <summary>Bounded, in-memory history of routes that really became visible. Back is committed only after the target is shown.</summary>
public sealed class RouteHistory
{
    private readonly List<string> _past = [];
    private string? _current, _pending;
    public string? Current => _current;
    public void Record(string route)
    {
        if (string.IsNullOrWhiteSpace(route) || route == "none") return;
        if (_pending == route) { _current = route; _pending = null; return; }
        _pending = null;
        if (_current == route) return;
        if (_current is not null) _past.Add(_current);
        if (_past.Count > 64) _past.RemoveAt(0);
        _current = route;
    }
    public string? Back(Func<string,bool> available)
    {
        if (_pending is not null) return null;
        while (_past.Count > 0)
        {
            var route = _past[^1];
            _past.RemoveAt(_past.Count - 1);
            if (route == _current || !available(route)) continue;
            return _pending = route;
        }
        return null;
    }
    public void CancelBack() => _pending = null;
    public void Reset(string route) { _past.Clear(); _current = null; _pending = null; Record(route); }
}
