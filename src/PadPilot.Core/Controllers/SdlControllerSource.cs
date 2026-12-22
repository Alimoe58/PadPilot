using System.Collections.Concurrent;
using PadPilot.Core.Emulation;
using SDL;
using static SDL.SDL3;

namespace PadPilot.Core.Controllers;

/// <summary>
/// Controllers of other brands (Xbox, Nintendo, Steam, 8BitDo …) through the SDL library. SDL isn't
/// thread-safe, so everything it does happens on one worker thread, started when controllers are first
/// looked for. DualSense controllers are left to PadPilot's own driver, virtual pads are ignored.
/// </summary>
public sealed class SdlControllerSource : IControllerSource, IDisposable
{
    // DualSense and DualSense Edge (own driver), and the virtual pad Steam Input creates.
    private const string IgnoredDevices = "0x054c/0x0ce6,0x054c/0x0df2,0x28de/0x11ff";
    private const ulong ActiveInterval = 2_000_000;  // ns between updates while a controller is open
    private const ulong IdleInterval = 100_000_000;  // ns while only waiting for one
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMilliseconds(500);
    private const int MaxRetries = 20; // then wait for the next change instead of asking forever

    private readonly bool _includeVirtual;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly ConcurrentQueue<SdlController> _ready = new();
    private readonly object _startLock = new();
    private Thread? _thread;
    private volatile bool _stop;
    private volatile bool _wanted;

    // Worker thread only
    private readonly List<SdlController> _open = [];
    private DateTime? _retryAt;
    private int _retries;

    /// <param name="includeVirtual">Also accept virtual pads other than PadPilot's own; only for tests, which have no other controller.</param>
    public SdlControllerSource(bool includeVirtual = false) => _includeVirtual = includeVirtual;

    public event Action? Changed;

    /// <summary>
    /// Opening takes a moment, so it happens in the background: this returns what is ready by now, and
    /// <see cref="Changed"/> is raised when there is more to pick up.
    /// </summary>
    public IReadOnlyList<IController> OpenNew(IReadOnlyCollection<IController> open)
    {
        var opened = new List<IController>();
        while (_ready.TryDequeue(out var controller))
            if (!controller.IsGone)
                opened.Add(controller);

        _wanted = true;
        lock (_startLock)
        {
            if (_thread == null && !_stop)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "SDL controllers" };
                _thread.Start();
            }
        }
        return opened;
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
            if (_wanted)
            {
                _wanted = false;
                _retries = 0;
                OpenAll();
            }
            else if (DateTime.UtcNow >= _retryAt)
            {
                OpenAll();
            }
            for (int i = 0; i < _open.Count; i++)
                _open[i].Update();
            SDL_DelayNS(_open.Count > 0 ? ActiveInterval : IdleInterval);
        }
        foreach (var controller in _open)
            controller.CloseHandle();
        _open.Clear();
        SDL_Quit();
    }

    private unsafe void PumpEvents()
    {
        SDL_Event e;
        while (SDL_PollEvent(&e))
        {
            switch (e.Type)
            {
                case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
                    _wanted = true;
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                    _wanted = true; // a controller that looked like the removed one may be clear now
                    var id = e.gdevice.which;
                    if (_open.Find(c => c.Id == id) is { } gone)
                    {
                        Close(gone);
                        gone.ReportGone();
                        Changed?.Invoke();
                    }
                    break;
            }
        }
    }

    private unsafe void OpenAll()
    {
        _retryAt = null;
        using var ids = SDL_GetGamepads();
        var all = new List<(SDL_JoystickID Id, string Path)>();
        for (int i = 0; i < (ids?.Count ?? 0); i++)
            all.Add((ids![i], SDL_GetGamepadPathForID(ids[i]) ?? ""));

        bool any = false;
        XboxSlots? slots = null;
        foreach (var (id, sdlPath) in all)
        {
            if (_open.Exists(c => c.Id == id))
                continue;
            string path = sdlPath;
            bool usable = XInputPads.IsSlot(path)
                ? (slots ??= new XboxSlots(this, all)).IsUsable(id, ref path)
                : _includeVirtual || !VirtualPadCheck.IsVirtual(path);
            if (!usable)
                continue;
            var pad = SDL_OpenGamepad(id);
            if (pad == null)
                continue;
            var controller = new SdlController(this, pad, id, path);
            _open.Add(controller);
            _ready.Enqueue(controller);
            any = true;
        }
        if (any)
            Changed?.Invoke();
    }

    /// <summary>Tells real Xbox-style controllers from virtual ones, for one look at all of them.</summary>
    private sealed class XboxSlots
    {
        private readonly SdlControllerSource _source;
        private readonly List<(SDL_JoystickID Id, string Path)> _others; // all slots but those of PadPilot's own pads
        private readonly List<XInputPads.Pad> _pads;
        private readonly bool _ownUnknown;

        public XboxSlots(SdlControllerSource source, List<(SDL_JoystickID Id, string Path)> all)
        {
            _source = source;
            var own = Xbox360Pad.OwnSlots(out _ownUnknown);
            _others = all.FindAll(s => XInputPads.IsSlot(s.Path) && !own.Contains(XInputPads.Slot(s.Path)));
            _pads = XInputPads.WithoutOwn(XInputPads.FindAll(), own.Count);
            if (source._includeVirtual)
                _pads = _pads.ConvertAll(p => p with { IsVirtual = false });
        }

        /// <summary>False for virtual pads. Otherwise <paramref name="path"/> becomes the real device path if it can be found.</summary>
        public bool IsUsable(SDL_JoystickID id, ref string path)
        {
            if (!_others.Exists(s => s.Id == id))
                return false;
            int vendor = SDL_GetGamepadVendorForID(id), product = SDL_GetGamepadProductForID(id);
            int alike = _others.Count(s => SDL_GetGamepadVendorForID(s.Id) == vendor && SDL_GetGamepadProductForID(s.Id) == product);
            string? devicePath = null;
            var match = _ownUnknown ? XInputPads.Match.Unclear : XInputPads.Find(_pads, vendor, product, alike, out devicePath);
            path = devicePath ?? path;
            if (match == XInputPads.Match.Unclear && _source._retryAt == null && _source._retries++ < MaxRetries)
                _source._retryAt = DateTime.UtcNow + RetryInterval;
            return match == XInputPads.Match.Real;
        }
    }

    /// <summary>Closes a controller that is gone or that the app no longer uses. SDL thread only.</summary>
    internal void Close(SdlController controller)
    {
        if (_open.Remove(controller))
            controller.CloseHandle();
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
