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
///
/// A game that is left alone gets the key itself, which flips the lock as well. Once the key is released, the lock is
/// put back in a way that the game does not take for another press: see <see cref="Flip"/>.
/// </remarks>
internal sealed class HotkeyManager : IDisposable
{
    private const int WM_REFRESH = WM_APP + 1, WM_RESTORE = WM_APP + 2, WM_PUT_BACK = WM_APP + 3;
    private const int UnassignedKey = 0xE8, UnknownScanCode = 0xFF;
    private const int VK_SHIFT = 0x10, VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;
    private const int HidingId = 100; // the first of the hotkeys that keep a key press from the program in front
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
    private readonly Dictionary<int, (bool WasOn, bool Held)> _lent = []; // lock keys that went to a game, with what the lock was before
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
                    case WM_PUT_BACK: PutBack((int)msg.wParam); break;
                    case WM_HOTKEY when msg.wParam >= HidingId: break;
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
            // Windows makes up a press of Caps Lock when Shift ends it. Nobody has touched that key.
            bool madeUp = key.dwExtraInfo == OwnInput || (key.scanCode & 0x200) != 0;
            if (!madeUp && HandleKey((int)key.vkCode, (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN)) return 1;
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    /// <returns>True to keep the key from everybody else.</returns>
    private bool HandleKey(int vk, bool down)
    {
        if (!down)
        {
            if (_lent.TryGetValue(vk, out var lent)) _lent[vk] = lent with { Held = false };
            if (_lent.Count > 0) PostThreadMessageW(_threadId, WM_PUT_BACK, vk, IntPtr.Zero);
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
        // With any modifiers, as players often hold Shift or Ctrl for something else.
        if (IsLockKey(vk) && Array.Exists(_hooked, h => h.Key == vk) && ShouldIgnore())
        {
            _lent[vk] = (_lent.TryGetValue(vk, out var lent) ? lent.WasOn : IsLocked(vk), Held: true);
            return false;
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
        if (IsLockKey(vk) && _hook != IntPtr.Zero)
        {
            uint thread = _threadId;
            _ = Task.Delay(150).ContinueWith(_ => PostThreadMessageW(thread, WM_RESTORE, vk, IntPtr.Zero));
        }
    }

    private void PressAgain(int vk)
    {
        // Without this our own key press would come back as another hotkey.
        foreach (int id in _registered) UnregisterHotKey(IntPtr.Zero, id);
        _registered.Clear();
        Flip(vk);
        _ = Task.Delay(50).ContinueWith(_ => PostThreadMessageW(_threadId, WM_REFRESH, IntPtr.Zero, IntPtr.Zero));
    }

    /// <summary>Puts the locks back to what they were before a game got their keys.</summary>
    /// <param name="released">The key whose release leads here. Windows may still be busy passing that on.</param>
    private void PutBack(int released)
    {
        SpinWait.SpinUntil(() => !IsDown(released), 20);
        foreach (var (vk, lent) in _lent.ToArray())
        {
            if (lent.Held) continue;
            if (IsLocked(vk) != lent.WasOn)
            {
                // Together with these Shift can switch the keyboard language. Letting go of them leads here again.
                if (NeedsShift(vk) && (Hotkey.CurrentModifiers() & ~KeyModifiers.Shift) != 0) continue;
                if (Flip(vk)) RenewKeyState(GetForegroundWindow());
            }
            _lent.Remove(vk);
        }
    }

    /// <summary>
    /// Every window has a copy of the locks for typing, which misses key presses that are kept from it. Attaching to its
    /// thread for a moment makes Windows renew the copy.
    /// </summary>
    private void RenewKeyState(IntPtr window)
    {
        uint thread = GetWindowThreadProcessId(window, out _);
        if (thread != 0 && AttachThreadInput(_threadId, thread, true)) AttachThreadInput(_threadId, thread, false);
    }

    /// <summary>Switches a lock on or off without the program in front acting on it.</summary>
    /// <remarks>
    /// Only a key press can do that. Hotkeys, registered just for this moment, keep it out of window messages, raw input
    /// and DirectInput. All that gets through is the release of a key that is not down, with a scan code that stands for
    /// no key.
    /// </remarks>
    /// <returns>False when another program owns one of these hotkeys. Better a wrong light than a second key press.</returns>
    private static bool Flip(int vk)
    {
        bool byShift = NeedsShift(vk);
        bool shiftHeld = IsDown(VK_SHIFT);
        int shift = IsDown(VK_RSHIFT) ? VK_RSHIFT : VK_LSHIFT, id = HidingId;
        var modifiers = Hotkey.CurrentModifiers();
        bool hidden = true;
        foreach (int key in byShift ? [vk, VK_SHIFT, shift] : (int[])[vk])
        {
            hidden &= RegisterHotKey(IntPtr.Zero, id++, (uint)modifiers, (uint)key);
            if (byShift) hidden &= RegisterHotKey(IntPtr.Zero, id++, (uint)(modifiers ^ KeyModifiers.Shift), (uint)key);
        }
        // Letting go of a Shift that the user holds would stop whatever it does in the game. Pressing it once more is enough.
        if (hidden) SendKey(byShift ? shift : vk, UnknownScanCode, release: !(byShift && shiftHeld));
        while (id > HidingId) UnregisterHotKey(IntPtr.Zero, --id);
        return hidden;
    }

    /// <summary>With "Press the Shift key to turn off Caps Lock" Windows drops Caps Lock while capitals are on, and only Shift helps.</summary>
    private static bool NeedsShift(int vk) => vk == Hotkey.CapsLock && IsLocked(vk) &&
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Keyboard Layout", "Attributes", 0) is int attributes && (attributes & 0x10000) != 0; // KLF_SHIFTLOCK

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    private static bool IsLockKey(int vk) => new Hotkey(KeyModifiers.None, vk).IsToggleKey;
    private static bool IsLocked(int vk) => (GetKeyState(vk) & 1) != 0;

    private static unsafe void SendKey(int vk, int scanCode = 0, bool release = true)
    {
        var inputs = stackalloc INPUT[2];
        for (int i = 0; i < 2; i++)
            inputs[i] = new INPUT { type = 1, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)scanCode, dwFlags = i == 0 ? 0u : 2u, dwExtraInfo = OwnInput } } };
        SendInput(release ? 2u : 1u, inputs, sizeof(INPUT));
    }

    public void Dispose()
    {
        PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
    }
}
