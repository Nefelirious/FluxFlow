using System.Runtime.InteropServices;

namespace FluxFlow;

/// <summary>
/// Keeps Windows from going to sleep or turning the screen off while a FluxFlow tool is on. A sleeping PC stops every
/// tool, and with the screen off the tools can't see the game. It uses the normal Windows request for this (the same one
/// video players use), so nothing is changed in your power settings: as soon as no tool is on, or FluxFlow closes,
/// Windows behaves as before. Locking the PC yourself (Windows+L) still stops the tools, because Windows ignores
/// keys sent to a locked screen.
/// </summary>
static class KeepAwake
{
    const uint EsContinuous = 0x80000000;
    const uint EsSystemRequired = 0x00000001;
    const uint EsDisplayRequired = 0x00000002;

    static bool _on;

    /// <summary>Call from the window's thread (the request belongs to the thread that makes it).</summary>
    public static void Set(bool on)
    {
        if (on == _on) return;
        SetThreadExecutionState(on ? EsContinuous | EsSystemRequired | EsDisplayRequired : EsContinuous);
        _on = on;
    }

    public static bool IsOn => _on;

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
}
