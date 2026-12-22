using System.Collections.Concurrent;
using SDL;
using static SDL.SDL3;

namespace PadPilot.Core.Controllers;

/// <summary>
/// Controllers of other brands (Xbox, Nintendo, Steam, 8BitDo …) through the SDL library. SDL isn't
/// thread-safe, so everything it does happens on one worker thread, started when a controller is first
/// looked for. DualSense controllers are left to PadPilot's own driver, virtual pads are ignored.
/// </summary>
public sealed class SdlControllerSource : IControllerSource, IDisposable
{
    // DualSense and DualSense Edge (own driver), and the virtual pad Steam Input creates.
    private const string IgnoredDevices = "0x054c/0x0ce6,0x054c/0x0df2,0x28de/0x11ff";
    private const ulong ActiveInterval = 2_000_000;  // ns between updates while a controller is open
    private const ulong IdleInterval = 100_000_000;  // ns while only waiting for one
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMilliseconds(500);

    private readonly bool _includeVirtual;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly object _startLock = new();
    private Thread? _thread;
    private volatile bool _stop;
    private volatile bool _wanted;
    private volatile SdlController? _ready;
    private SdlController? _open; // worker thread only
    private DateTime? _retryAt;   // worker thread only

    /// <param name="includeVirtual">Also accept virtual pads; only for tests, which have no other controller.</param>
    public SdlControllerSource(bool includeVirtual = false) => _includeVirtual = includeVirtual;

    public event Action? Changed;

    /// <summary>
    /// Opening takes a moment, so it happens in the background: the first call returns null, and
    /// <see cref="Changed"/> is raised once a controller is ready to be picked up here.
    /// </summary>
    public IController? OpenFirst()
    {
        if (Interlocked.Exchange(ref _ready, null) is SdlController controller && !controller.IsGone)
            return controller;
        _wanted = true;
        lock (_startLock)
        {
            if (_thread == null && !_stop)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "SDL controllers" };
                _thread.Start();
            }
        }
        return null;
    }

    public bool IsPresent(IController controller) => controller is SdlController { IsGone: false };

    /// <summary>Runs something on the SDL thread, e.g. closing a controller. False if that thread isn't running.</summary>
    internal bool Post(Action action)
    {
        if (_stop || _thread is not { IsAlive: true })
            return false;
        _work.Enqueue(action);
        return true;
    }

    internal bool IsWorkerThread => Thread.CurrentThread == _thread;

    private void Run()
    {
        try
        {
            SDL_SetHint("SDL_GAMECONTROLLER_IGNORE_DEVICES", IgnoredDevices);
            SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            SDL_SetHint("SDL_JOYSTICK_THREAD", "1");
            // Xbox controllers through XInput: raw input sometimes misses the last change, so inputs get stuck or lost.
            SDL_SetHint("SDL_JOYSTICK_GAMEINPUT", "0");
            SDL_SetHint("SDL_JOYSTICK_RAWINPUT", "0");
            SDL_SetHint("SDL_XINPUT_ENABLED", "1");
            SDL_SetHint("SDL_JOYSTICK_HIDAPI_STEAM", "1");
            if (!SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD))
                return;
        }
        catch (DllNotFoundException)
        {
            return; // without SDL only DualSense controllers work
        }

        while (!_stop)
        {
            while (_work.TryDequeue(out var action))
                action();
            PumpEvents();
            if (_wanted || DateTime.UtcNow >= _retryAt)
            {
                _wanted = false;
                OpenAny();
            }
            _open?.Update();
            SDL_DelayNS(_open != null ? ActiveInterval : IdleInterval);
        }
        CloseCurrent();
        SDL_Quit();
    }

    private unsafe void PumpEvents()
    {
        SDL_Event e;
        while (SDL_PollEvent(&e))
        {
            switch (e.Type)
            {
                case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED when _open == null:
                    Changed?.Invoke();
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED when _open != null && e.gdevice.which == _open.Id:
                    var gone = _open;
                    CloseCurrent();
                    gone.ReportGone();
                    Changed?.Invoke();
                    break;
            }
        }
    }

    private unsafe void OpenAny()
    {
        _retryAt = null;
        if (_open != null)
            return;
        using var ids = SDL_GetGamepads();
        for (int i = 0; i < (ids?.Count ?? 0); i++)
        {
            var id = ids![i];
            string path = SDL_GetGamepadPathForID(id) ?? "";
            if (!IsUsable(id, ref path))
                continue;
            var pad = SDL_OpenGamepad(id);
            if (pad == null)
                continue;
            _open = new SdlController(this, pad, id, path);
            _ready = _open;
            Changed?.Invoke();
            return;
        }
    }

    /// <summary>False for virtual pads. For Xbox-style controllers, <paramref name="path"/> becomes the real device path if it can be found.</summary>
    private bool IsUsable(SDL_JoystickID id, ref string path)
    {
        if (!XInputPads.IsSlot(path))
            return _includeVirtual || !VirtualPadCheck.IsVirtual(path);

        var pads = XInputPads.FindAll();
        if (_includeVirtual)
            pads = pads.ConvertAll(p => p with { IsVirtual = false });
        var match = XInputPads.Find(pads, SDL_GetGamepadVendorForID(id), SDL_GetGamepadProductForID(id), out string? devicePath);
        path = devicePath ?? path;
        if (match == XInputPads.Match.Unclear)
            _retryAt = DateTime.UtcNow + RetryInterval;
        return match == XInputPads.Match.Real;
    }

    /// <summary>Closes a controller the app no longer uses. SDL thread only.</summary>
    internal void Close(SdlController controller)
    {
        if (_open == controller)
            CloseCurrent();
    }

    private void CloseCurrent()
    {
        _open?.CloseHandle();
        _open = null;
        _ready = null;
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_startLock)
        {
            _stop = true;
            thread = _thread;
        }
        if (thread != null && Thread.CurrentThread != thread)
            thread.Join(TimeSpan.FromSeconds(3));
    }
}
