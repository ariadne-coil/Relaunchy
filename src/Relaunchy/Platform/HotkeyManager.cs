// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using Relaunchy.Core;
using static Relaunchy.Platform.Native;

namespace Relaunchy.Platform;

/// <summary>
/// Watches for the global hotkeys on a thread of its own, so that a busy UI can never delay the user's typing.
/// </summary>
/// <remarks>
/// Ordinary combinations use RegisterHotKey. Caps Lock, Num Lock and Scroll Lock need a low-level keyboard hook as
/// well, because Windows flips the lock before it reports a registered hotkey and the user would end up typing in
/// capitals. The hook swallows the key instead. With any modifier held the key is passed on untouched, which leaves
/// Shift+Caps Lock as the way to really switch capitals on. Windows does not call the hook while an elevated window
/// has the focus; there the registered hotkey still arrives and the lock is put back afterwards.
/// </remarks>
internal sealed class HotkeyManager : IDisposable
{
    private const int WM_REFRESH = WM_APP + 1, WM_RESTORE = WM_APP + 2;
    private const int UnassignedKey = 0xE8;
    private static readonly UIntPtr OwnInput = new(0x52454C41); // marks key presses this class generates

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly HookProc _hookProc; // kept in a field so that the garbage collector leaves it alone
    private readonly Lock _lock = new();
    private uint _threadId;
    private Hotkey[] _wanted = [];
    private bool _hookOnly;
    private Hotkey[] _hooked = [];
    private readonly List<int> _registered = [];
    private IntPtr _hook;
    private int _heldKey;
    private TaskCompletionSource<Hotkey[]>? _applied;

    /// <summary>A hotkey was pressed. Raised on the hotkey thread, so handlers must return at once.</summary>
    public event Action? Pressed;

    /// <summary>Lets the application veto a press, for instance while a game is running.</summary>
    public Func<bool> ShouldIgnore { get; set; } = () => false;

    /// <summary>
    /// While this is set, the hotkeys are off and every key combination goes here instead of to any program. Called on
    /// the hotkey thread. Tab, Escape and Enter without modifiers keep working.
    /// </summary>
    public Action<Hotkey>? Capture
    {
        get => _capture;
        set { _capture = value; PostThreadMessageW(_threadId, WM_REFRESH, IntPtr.Zero, IntPtr.Zero); }
    }
    private volatile Action<Hotkey>? _capture;

    public HotkeyManager()
    {
        _hookProc = OnKey;
        _thread = new Thread(Run) { IsBackground = true, Name = "Hotkeys", Priority = ThreadPriority.Highest };
        _thread.Start();
        _ready.Wait();
    }

    /// <summary>Replaces all hotkeys.</summary>
    /// <param name="hookOnly">
    /// Use the keyboard hook for everything. A registered hotkey never reaches the program in front, not even when
    /// <see cref="ShouldIgnore"/> says to leave it alone; a hook can let it through.
    /// </param>
    /// <param name="hotkeys">Invalid and duplicate ones are skipped.</param>
    /// <returns>Those that could not be had because another program owns them.</returns>
    public Hotkey[] Set(bool hookOnly, params Hotkey[] hotkeys)
    {
        var applied = new TaskCompletionSource<Hotkey[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            _wanted = hotkeys.Where(h => h.IsValid).Distinct().ToArray();
            _hookOnly = hookOnly;
            _applied = applied;
        }
        PostThreadMessageW(_threadId, WM_REFRESH, IntPtr.Zero, IntPtr.Zero);
        return applied.Task.Wait(2000) ? applied.Task.Result : [];
    }

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        PeekMessageW(out _, IntPtr.Zero, 0, 0, 0); // creates the message queue before anybody posts to it
        _ready.Set();
        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            try
            {
                switch (msg.message)
                {
                    case WM_REFRESH: Apply(); break;
                    case WM_RESTORE: PressAgain((int)msg.wParam); break;
                    case WM_HOTKEY: OnRegisteredHotkey((int)((long)msg.lParam >> 16 & 0xFFFF)); break;
                }
            }
            catch (Exception e) { Log.Error("Hotkey thread", e); }
        }
        Release();
    }

    private void Apply()
    {
        Hotkey[] wanted;
        bool hookOnly;
        TaskCompletionSource<Hotkey[]>? applied;
        lock (_lock) { wanted = _wanted; hookOnly = _hookOnly; applied = _applied; _applied = null; }
        Release();
        var failed = new List<Hotkey>();
        var hooked = new List<Hotkey>();
        for (int i = 0; i < wanted.Length && _capture is null; i++)
        {
            bool ok = !hookOnly && Register(i + 1, wanted[i]);
            if (hookOnly || wanted[i].IsToggleKey) hooked.Add(wanted[i]);
            else if (!ok) failed.Add(wanted[i]);
        }
        if (hooked.Count > 0 || _capture is not null)
        {
            _hooked = [.. hooked];
            _hook = SetWindowsHookExW(WH_KEYBOARD_LL, _hookProc, GetModuleHandleW(null), 0);
            if (_hook == IntPtr.Zero)
            {
                Log.Error($"Keyboard hook failed, error {Marshal.GetLastWin32Error()}");
                failed.AddRange(hooked.Where(h => !_registered.Contains(Array.IndexOf(wanted, h) + 1)));
            }
        }
        Log.Info($"Hotkeys: {string.Join(", ", wanted)}; hook {(_hook != IntPtr.Zero ? "on" : "off")}; taken by others: {string.Join(", ", failed)}");
        applied?.TrySetResult([.. failed]);
    }

    private bool Register(int id, Hotkey hotkey)
    {
        const uint NOREPEAT = 0x4000;
        if (!RegisterHotKey(IntPtr.Zero, id, (uint)hotkey.Modifiers | NOREPEAT, (uint)hotkey.Key)) return false;
        _registered.Add(id);
        return true;
    }

    private void Release()
    {
        foreach (int id in _registered) UnregisterHotKey(IntPtr.Zero, id);
        _registered.Clear();
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _hooked = [];
        _heldKey = 0;
    }

    private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code == 0)
        {
            var key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (key.dwExtraInfo != OwnInput && HandleKey((int)key.vkCode, (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN)) return 1;
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    /// <returns>True to keep the key from everybody else.</returns>
    private bool HandleKey(int vk, bool down)
    {
        if (!down)
        {
            if (vk != _heldKey) return false;
            _heldKey = 0;
            return true;
        }
        if (vk == _heldKey) return true; // auto-repeat
        if (_capture is { } capture)
        {
            var modifiers = Hotkey.CurrentModifiers();
            if (Hotkey.IsModifierKey(vk) || (modifiers & ~KeyModifiers.Shift) == 0 && vk is 0x09 or 0x0D or 0x1B) return false;
            _heldKey = vk;
            if ((modifiers & (KeyModifiers.Win | KeyModifiers.Alt)) != 0) SendKey(UnassignedKey);
            capture(new Hotkey(modifiers, vk));
            return true;
        }
        foreach (var hotkey in _hooked)
        {
            if (hotkey.Key != vk || hotkey.Modifiers != Hotkey.CurrentModifiers()) continue;
            if (ShouldIgnore()) return false;
            _heldKey = vk;
            // Windows never sees the key, so letting go of Win or Alt would look like a tap that opens a menu.
            if ((hotkey.Modifiers & (KeyModifiers.Win | KeyModifiers.Alt)) != 0) SendKey(UnassignedKey);
            Pressed?.Invoke();
            return true;
        }
        return false;
    }

    private void OnRegisteredHotkey(int vk)
    {
        if (ShouldIgnore()) return;
        Pressed?.Invoke();
        // Getting here with a lock key means that the hook was bypassed and the lock has been flipped. Put it back once
        // our own window has the focus, as input cannot be sent to an elevated one.
        if (new Hotkey(KeyModifiers.None, vk).IsToggleKey && _hook != IntPtr.Zero)
        {
            uint thread = _threadId;
            _ = Task.Delay(150).ContinueWith(_ => PostThreadMessageW(thread, WM_RESTORE, vk, IntPtr.Zero));
        }
    }

    private void PressAgain(int vk)
    {
        // Without this our own key press would come back as another hotkey.
        foreach (int id in _registered) UnregisterHotKey(IntPtr.Zero, id);
        SendKey(vk);
        _registered.Clear();
        _ = Task.Delay(50).ContinueWith(_ => PostThreadMessageW(_threadId, WM_REFRESH, IntPtr.Zero, IntPtr.Zero));
    }

    private static unsafe void SendKey(int vk)
    {
        var inputs = stackalloc INPUT[2];
        for (int i = 0; i < 2; i++)
            inputs[i] = new INPUT { type = 1, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = (ushort)vk, dwFlags = i == 0 ? 0u : 2u, dwExtraInfo = OwnInput } } };
        SendInput(2, inputs, sizeof(INPUT));
    }

    public void Dispose()
    {
        PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
    }
}
