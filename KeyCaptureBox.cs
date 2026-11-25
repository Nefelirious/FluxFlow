namespace FluxFlow;

/// <summary>
/// A read-only box: click it, then press any key and it remembers that key.
/// It only listens right after a click (and gives up after a few seconds), so it never grabs
/// keystrokes you press for other reasons. Handles keys that normally move focus (Tab, Enter, Esc) too.
/// Meant to be placed inside a FieldBox, which provides the dark border.
/// </summary>
sealed class KeyCaptureBox : TextBox
{
    bool _listening;
    readonly System.Windows.Forms.Timer _giveUp = new() { Interval = 6000 };

    public Keys Key { get; private set; } = Keys.Space;

    /// <summary>Raised when the person presses a key while the box is listening.</summary>
    public event Action<Keys>? KeyChanged;

    public KeyCaptureBox()
    {
        ReadOnly = true;
        ShortcutsEnabled = false;
        TextAlign = HorizontalAlignment.Center;
        Cursor = Cursors.Hand;

        _giveUp.Tick += (_, _) => StopListening();
        ShowText();
    }

    /// <summary>Sets the key without raising KeyChanged (used when loading saved settings).</summary>
    public void SetKey(Keys key)
    {
        Key = key;
        ShowText();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        _listening = true;
        _giveUp.Stop();
        _giveUp.Start();
        ShowText();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_listening) return base.ProcessCmdKey(ref msg, keyData);

        Keys key = keyData & Keys.KeyCode;   // drop Shift/Ctrl/Alt flags, keep the key itself
        if (key == Keys.None) return true;

        Key = key;
        KeyChanged?.Invoke(key);
        StopListening();
        return true;
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        StopListening();
    }

    void StopListening()
    {
        _listening = false;
        _giveUp.Stop();
        ShowText();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _giveUp.Dispose();
        base.Dispose(disposing);
    }

    void ShowText() => Text = _listening ? "Press a key..." : "Key: " + Describe(Key);

    static string Describe(Keys key)
    {
        if (key >= Keys.D0 && key <= Keys.D9) return ((int)key - (int)Keys.D0).ToString();

        return key switch
        {
            Keys.Return => "Enter",
            Keys.Back => "Backspace",
            Keys.Prior => "Page Up",
            Keys.Next => "Page Down",
            Keys.ShiftKey => "Shift",
            Keys.ControlKey => "Ctrl",
            Keys.Menu => "Alt",
            _ => key.ToString()
        };
    }
}
