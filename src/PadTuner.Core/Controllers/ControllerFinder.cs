namespace PadTuner.Core.Controllers;

/// <summary>Finds and opens controllers of one kind, e.g. through one driver or library.</summary>
public interface IControllerSource
{
    /// <summary>Raised on any thread when a device was plugged in or removed.</summary>
    event Action? Changed;

    /// <summary>Opens every controller that isn't open yet and can be opened.</summary>
    /// <param name="open">All controllers that are open already, also those of other sources.</param>
    IReadOnlyList<IController> OpenNew(IReadOnlyCollection<IController> open);

    /// <summary>Whether a controller opened by this source is still plugged in.</summary>
    bool IsPresent(IController controller);
}

/// <summary>
/// Looks for controllers in several sources and keeps track of the open ones. The order matters: the
/// first source that knows a controller gets it, so special drivers go before general ones.
/// Use it from one thread; only <see cref="Changed"/> comes from others.
/// </summary>
public sealed class ControllerFinder : IDisposable
{
    private readonly IControllerSource[] _sources;
    private readonly Dictionary<IController, IControllerSource> _open = [];

    public ControllerFinder(params IControllerSource[] sources)
    {
        _sources = sources;
        foreach (var source in sources)
            source.Changed += () => Changed?.Invoke();
    }

    /// <summary>Raised on any thread when a device was plugged in or removed.</summary>
    public event Action? Changed;

    /// <summary>Opens the controllers that were connected since the last call.</summary>
    public IReadOnlyList<IController> OpenNew()
    {
        var opened = new List<IController>();
        foreach (var source in _sources)
        {
            foreach (var controller in source.OpenNew(_open.Keys))
            {
                _open.Add(controller, source);
                opened.Add(controller);
            }
        }
        return opened;
    }

    /// <summary>Whether an open controller is still plugged in.</summary>
    public bool IsPresent(IController controller) =>
        _open.TryGetValue(controller, out var source) && source.IsPresent(controller);

    /// <summary>Lets go of a controller. If it is still plugged in, the next <see cref="OpenNew"/> opens it again.</summary>
    public void Close(IController controller)
    {
        _open.Remove(controller);
        controller.Dispose();
    }

    public void Dispose()
    {
        foreach (var controller in _open.Keys.ToList())
            Close(controller);
        foreach (var source in _sources)
            (source as IDisposable)?.Dispose();
    }
}
