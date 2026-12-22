namespace PadPilot.Core.Controllers;

/// <summary>Finds and opens controllers of one kind, e.g. through one driver or library.</summary>
public interface IControllerSource
{
    /// <summary>Raised on any thread when a device was plugged in or removed.</summary>
    event Action? Changed;

    /// <summary>Opens the first controller that can be opened, or returns null.</summary>
    IController? OpenFirst();

    /// <summary>Whether a controller opened by this source is still plugged in.</summary>
    bool IsPresent(IController controller);
}

/// <summary>
/// Looks for a controller in several sources. The order matters: the first source that knows a
/// controller gets it, so special drivers go before general ones.
/// </summary>
public sealed class ControllerFinder : IDisposable
{
    private readonly IControllerSource[] _sources;
    private IController? _opened;
    private IControllerSource? _openedBy;

    public ControllerFinder(params IControllerSource[] sources)
    {
        _sources = sources;
        foreach (var source in sources)
            source.Changed += () => Changed?.Invoke();
    }

    /// <summary>Raised on any thread when a device was plugged in or removed.</summary>
    public event Action? Changed;

    public IController? OpenFirst()
    {
        foreach (var source in _sources)
        {
            if (source.OpenFirst() is IController controller)
            {
                _opened = controller;
                _openedBy = source;
                return controller;
            }
        }
        return null;
    }

    /// <summary>Whether the controller last returned by <see cref="OpenFirst"/> is still plugged in.</summary>
    public bool IsPresent(IController controller) =>
        ReferenceEquals(controller, _opened) && _openedBy!.IsPresent(controller);

    public void Dispose()
    {
        foreach (var source in _sources)
            (source as IDisposable)?.Dispose();
    }
}
