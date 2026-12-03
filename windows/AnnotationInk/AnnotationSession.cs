using System.Windows;
using System.Windows.Threading;

namespace EkranKalem.Annotation;

/// <summary>Owns temporary ink and toolbar windows on one display.</summary>
public sealed class AnnotationSession : IDisposable
{
    private abstract record SessionState
    {
        internal sealed record New : SessionState;
        internal abstract record Dispatchable(Dispatcher Dispatcher) : SessionState;
        internal sealed record Opening(Dispatcher Dispatcher) : Dispatchable(Dispatcher);
        internal sealed record Open(Dispatcher Dispatcher) : Dispatchable(Dispatcher);
        internal sealed record CloseQueued(Dispatcher Dispatcher) : Dispatchable(Dispatcher);
        internal sealed record Closing : SessionState;
        internal sealed record Closed : SessionState;
    }

    private readonly object _lifetime = new();
    private readonly (int X, int Y)? _screenPoint;
    private InkOverlayWindow? _ink;
    private ToolbarWindow? _toolbar;
    private SessionState _state = new SessionState.New();

    /// <summary>Creates a session without opening windows or capturing a dispatcher.</summary>
    public AnnotationSession()
    {
    }

    /// <summary>Targets the display containing a physical desktop pixel, including negative origins.</summary>
    public AnnotationSession(int screenX, int screenY)
    {
        _screenPoint = (screenX, screenY);
    }

    public bool IsOpen
    {
        get { lock (_lifetime) return _state is SessionState.Open; }
    }

    /// <summary>Chooses a temporary eraser for the next remote stroke on this session's UI thread.</summary>
    public void SetRemotePenEraser(bool enabled)
    {
        InkOverlayWindow? ink;
        lock (_lifetime)
        {
            if (_state is not SessionState.Open open)
                return;

            open.Dispatcher.VerifyAccess();
            ink = _ink;
        }
        ink?.SetRemotePenEraser(enabled);
    }

    /// <summary>Opens both layers on the WPF UI thread. A second call leaves them as they are.</summary>
    public void Show()
    {
        Dispatcher dispatcher;
        lock (_lifetime)
        {
            ObjectDisposedException.ThrowIf(
                _state is SessionState.CloseQueued or SessionState.Closing or SessionState.Closed, this);
            if (_state is SessionState.Dispatchable active)
            {
                active.Dispatcher.VerifyAccess();
                return;
            }

            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA ||
                (Application.Current is { } app && !app.Dispatcher.CheckAccess()))
            {
                throw new InvalidOperationException("Çizim oturumunu WPF kullanıcı arabirimi iş parçacığında açın.");
            }

            dispatcher = Dispatcher.CurrentDispatcher;
            if (dispatcher.HasShutdownStarted)
                throw new InvalidOperationException("WPF kullanıcı arabirimi kapanıyor.");

            _state = new SessionState.Opening(dispatcher);
        }

        dispatcher.ShutdownStarted += OnDispatcherShutdown;
        try
        {
            MonitorGeometry? monitor = _screenPoint is { } point
                ? MonitorGeometry.FromPoint(point.X, point.Y)
                : null;
            var ink = new InkOverlayWindow(monitor);
            _ink = ink;
            ink.Closed += OnInkClosed;
            ink.Show();
            if (_ink is null)
                return;
            if (monitor is { } selected)
                selected.Cover(ink);

            var toolbar = new ToolbarWindow(ink, CloseLayers, monitor);
            _toolbar = toolbar;
            toolbar.Closed += OnToolbarClosed;
            toolbar.Owner = ink;
            toolbar.Prepare();
            toolbar.Show();
            toolbar.PlaceOnMonitor();

            lock (_lifetime)
            {
                if (_state is SessionState.Opening opening)
                    _state = new SessionState.Open(opening.Dispatcher);
            }
        }
        catch
        {
            CloseLayers();
            throw;
        }
    }

    /// <summary>Closes both layers. Prefer calling from the WPF UI thread.</summary>
    public void Dispose()
    {
        Dispatcher dispatcher;
        lock (_lifetime)
        {
            if (_state is not SessionState.Dispatchable active)
            {
                if (_state is SessionState.New)
                    _state = new SessionState.Closed();
                return;
            }

            dispatcher = active.Dispatcher;
        }

        if (dispatcher.CheckAccess())
        {
            CloseLayers();
            return;
        }

        if (dispatcher.HasShutdownStarted)
            return;

        try
        {
            dispatcher.Invoke(CloseLayers);
        }
        catch (OperationCanceledException) when (dispatcher.HasShutdownStarted)
        {
            // ShutdownStarted closes the windows on their own dispatcher.
        }
    }

    private void OnInkClosed(object? sender, EventArgs e)
    {
        _ink!.Closed -= OnInkClosed;
        _ink = null;
        CloseLayers();
    }

    private void OnToolbarClosed(object? sender, EventArgs e)
    {
        ToolbarWindow toolbar = _toolbar!;
        toolbar.Closed -= OnToolbarClosed;
        _toolbar = null;
        lock (_lifetime)
        {
            if (_state is not (SessionState.Opening or SessionState.Open))
                return;
            _state = new SessionState.CloseQueued(toolbar.Dispatcher);
        }

        // Defer owner cleanup: it may already be closing this owned window.
        _ = toolbar.Dispatcher.InvokeAsync(CloseLayers, DispatcherPriority.Send);
    }

    private void OnDispatcherShutdown(object? sender, EventArgs e) => CloseLayers();

    private void CloseLayers()
    {
        Dispatcher dispatcher;
        lock (_lifetime)
        {
            if (_state is not SessionState.Dispatchable active)
                return;

            dispatcher = active.Dispatcher;
            _state = new SessionState.Closing();
        }

        dispatcher.ShutdownStarted -= OnDispatcherShutdown;
        ToolbarWindow? toolbar = _toolbar;
        InkOverlayWindow? ink = _ink;
        _toolbar = null;
        _ink = null;

        if (toolbar is not null)
            toolbar.Closed -= OnToolbarClosed;
        if (ink is not null)
            ink.Closed -= OnInkClosed;

        try
        {
            toolbar?.Close();
        }
        finally
        {
            try { ink?.Close(); }
            finally
            {
                lock (_lifetime)
                    _state = new SessionState.Closed();
            }
        }
    }
}
