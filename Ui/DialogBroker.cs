namespace FluxFlow;

/// <summary>Turns dialogs shown by the page into awaitable answers. UI thread only (no locking).</summary>
sealed class DialogBroker
{
    readonly Dictionary<int, (UiDialog Dialog, TaskCompletionSource<string> Tcs)> _open = new();
    int _nextId;

    public (int Id, Task<string> Answer) Open(string title, string text, string[] buttons, string kind)
    {
        int id = ++_nextId;
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _open[id] = (new UiDialog(id, title, text, buttons, kind), tcs);
        return (id, tcs.Task);
    }

    public bool Answer(int id, string button)
    {
        if (!_open.Remove(id, out var entry)) return false;
        entry.Tcs.TrySetResult(button);
        return true;
    }

    public IReadOnlyList<UiDialog> Pending => _open.Values.Select(e => e.Dialog).OrderBy(d => d.Id).ToList();

    /// <summary>Completes every open dialog with "".</summary>
    public void CancelAll()
    {
        var all = _open.Values.ToList();
        _open.Clear();
        foreach (var e in all) e.Tcs.TrySetResult("");
    }
}
