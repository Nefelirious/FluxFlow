namespace FluxFlow;

/// <summary>Sends the page a state only when it changed, and only while the window is visible.</summary>
sealed class StatePusher
{
    string? _last;

    public string? Take(string json, bool visible)
    {
        if (!visible || json == _last) return null;
        _last = json;
        return json;
    }

    /// <summary>Forget the last state (the page reloaded and has nothing).</summary>
    public void Reset() => _last = null;
}
