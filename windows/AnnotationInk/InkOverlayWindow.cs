using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace EkranKalem.Annotation;

internal enum InkTool
{
    Browse,
    Pen,
    StraightLine,
    Highlighter,
    Eraser,
}

internal enum PenWidth
{
    Thin = 2,
    Medium = 3,
    Thick = 6,
    VeryThick = 10,
}

internal sealed class InkOverlayWindow : Window
{
    private const int UndoLimit = 64;
    private const double HighlighterWidth = 16;
    private const double HighlighterHeight = 8;

    // Layered HWNDs pass input through alpha-zero pixels even without WS_EX_TRANSPARENT.
    private static readonly SolidColorBrush InkHitSurface = CreateInkHitSurface();

    private readonly InkCanvas _canvas;
    private readonly LinkedList<Stroke[]> _undo = new();
    private Stroke[] _previous = [];
    private InkTool _tool;
    private PenWidth _penWidth = PenWidth.Medium;
    private Color _color;
    private bool _restoring;
    private bool _remoteEraser;
    private Line? _linePreview;
    private Point _lineStart;
    private DrawingAttributes? _lineAttributes;
    private StylusDevice? _lineStylus;
    private bool _lineUsesMouse;

    internal InkOverlayWindow(MonitorGeometry? monitor = null)
    {
        Title = "EkranKalem çizim katmanı";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (monitor is { } target)
        {
            Left = target.Bounds.Left;
            Top = target.Bounds.Top;
            Width = target.Bounds.Width;
            Height = target.Bounds.Height;
        }
        else
        {
            Left = 0;
            Top = 0;
            SetResourceReference(WidthProperty, SystemParameters.PrimaryScreenWidthKey);
            SetResourceReference(HeightProperty, SystemParameters.PrimaryScreenHeightKey);
        }

        _canvas = new InkCanvas
        {
            Background = Brushes.Transparent,
            EditingMode = InkCanvasEditingMode.None,
            EditingModeInverted = InkCanvasEditingMode.None,
            IsHitTestVisible = false,
            Focusable = false,
            ClipToBounds = true,
        };
        Content = _canvas;
        _canvas.Strokes.StrokesChanged += OnStrokesChanged;
        _canvas.AddHandler(Stylus.StylusUpEvent, new StylusEventHandler((_, _) => SetRemotePenEraser(false)), true);
        _canvas.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, _) => SetRemotePenEraser(false)), true);
        _canvas.PreviewStylusDown += OnLineStylusDown;
        _canvas.PreviewStylusMove += OnLineStylusMove;
        _canvas.PreviewStylusUp += OnLineStylusUp;
        _canvas.PreviewMouseLeftButtonDown += OnLineMouseDown;
        _canvas.PreviewMouseMove += OnLineMouseMove;
        _canvas.PreviewMouseLeftButtonUp += OnLineMouseUp;
        _canvas.LostStylusCapture += (_, _) => CancelLine();
        _canvas.LostMouseCapture += (_, _) => CancelLine();
    }

    internal bool HasInk => _canvas.Strokes.Count > 0;
    internal bool CanUndo => _undo.Count > 0;
    internal bool IsInkVisible { get; private set; } = true;
    internal event EventHandler? InkChanged;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        InkWindowStyle.SetClickThrough(new WindowInteropHelper(this).Handle, true);
    }

    internal void SelectTool(InkTool tool) => SetMode(tool, IsInkVisible);

    internal void SetInkVisible(bool visible) => SetMode(_tool, visible);

    internal void SetRemotePenEraser(bool enabled)
    {
        if (_remoteEraser == enabled) return;
        if (enabled) CancelLine();
        _remoteEraser = enabled;
        UpdateEditingMode(IsInkVisible ? _tool : InkTool.Browse);
    }

    internal void SelectColor(Color color)
    {
        _color = color;
        UpdateDrawingAttributes();
    }

    internal void SelectPenWidth(PenWidth width)
    {
        _penWidth = width;
        if (_tool != InkTool.Highlighter)
            UpdateDrawingAttributes();
    }

    internal void Clear() => _canvas.Strokes.Clear();

    internal void Undo()
    {
        if (_undo.Last is not { } last)
            return;

        _undo.RemoveLast();
        _restoring = true;
        try
        {
            _canvas.Strokes.Clear();
            if (last.Value.Length > 0)
                _canvas.Strokes.Add(new StrokeCollection(last.Value));

            _previous = last.Value;
        }
        finally
        {
            _restoring = false;
        }

        InkChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClosed(EventArgs e)
    {
        CancelLine();
        _canvas.Strokes.StrokesChanged -= OnStrokesChanged;
        _canvas.Strokes.Clear();
        _undo.Clear();
        _previous = [];
        base.OnClosed(e);
    }

    private void SetMode(InkTool tool, bool inkVisible)
    {
        if (tool == _tool && inkVisible == IsInkVisible)
            return;

        CancelLine();
        InkTool activeTool = inkVisible ? tool : InkTool.Browse;
        bool capturesInk = activeTool != InkTool.Browse;
        if (capturesInk != (IsInkVisible && _tool != InkTool.Browse))
            InkWindowStyle.SetClickThrough(new WindowInteropHelper(this).Handle, !capturesInk);

        if (tool != _tool)
        {
            _tool = tool;
            UpdateDrawingAttributes();
        }

        IsInkVisible = inkVisible;
        _remoteEraser = false;
        UpdateEditingMode(activeTool);
        _canvas.EditingModeInverted = capturesInk ? InkCanvasEditingMode.EraseByStroke : InkCanvasEditingMode.None;
        _canvas.IsHitTestVisible = capturesInk;
        _canvas.Background = capturesInk ? InkHitSurface : Brushes.Transparent;
        _canvas.Visibility = inkVisible ? Visibility.Visible : Visibility.Hidden;
    }

    private void UpdateEditingMode(InkTool activeTool)
    {
        _canvas.EditingMode = activeTool switch
        {
            InkTool.Browse => InkCanvasEditingMode.None,
            InkTool.Eraser => InkCanvasEditingMode.EraseByStroke,
            _ when _remoteEraser => InkCanvasEditingMode.EraseByStroke,
            InkTool.StraightLine => InkCanvasEditingMode.None,
            _ => InkCanvasEditingMode.Ink,
        };
    }

    private bool CanDrawLine => IsInkVisible && _tool == InkTool.StraightLine && !_remoteEraser;

    private void OnLineStylusDown(object sender, StylusDownEventArgs e)
    {
        if (!CanDrawLine || e.StylusDevice.Inverted || _linePreview is not null)
            return;

        if (BeginLine(e.GetPosition(_canvas), usesMouse: false))
        {
            _lineStylus = e.StylusDevice;
            e.Handled = true;
        }
    }

    private void OnLineStylusMove(object sender, StylusEventArgs e)
    {
        if (_linePreview is null || _lineUsesMouse || _lineStylus != e.StylusDevice)
            return;

        MoveLine(e.GetPosition(_canvas));
        e.Handled = true;
    }

    private void OnLineStylusUp(object sender, StylusEventArgs e)
    {
        if (_linePreview is null || _lineUsesMouse || _lineStylus != e.StylusDevice)
            return;

        FinishLine(e.GetPosition(_canvas));
        e.Handled = true;
    }

    private void OnLineMouseDown(object sender, MouseButtonEventArgs e)
    {
        // WPF promotes stylus events to mouse events; only physical mouse input starts a second draft.
        if (!CanDrawLine || e.StylusDevice is not null || _linePreview is not null)
            return;

        if (BeginLine(e.GetPosition(_canvas), usesMouse: true))
            e.Handled = true;
    }

    private void OnLineMouseMove(object sender, MouseEventArgs e)
    {
        if (_linePreview is null || !_lineUsesMouse || e.StylusDevice is not null)
            return;

        if (e.LeftButton != MouseButtonState.Pressed)
            CancelLine();
        else
            MoveLine(e.GetPosition(_canvas));
        e.Handled = true;
    }

    private void OnLineMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_linePreview is null || !_lineUsesMouse || e.StylusDevice is not null)
            return;

        FinishLine(e.GetPosition(_canvas));
        e.Handled = true;
    }

    private bool BeginLine(Point start, bool usesMouse)
    {
        bool captured = usesMouse ? _canvas.CaptureMouse() : _canvas.CaptureStylus();
        if (!captured)
            return false;

        _lineStart = start;
        _lineUsesMouse = usesMouse;
        _lineAttributes = _canvas.DefaultDrawingAttributes.Clone();
        _linePreview = new Line
        {
            X1 = start.X,
            Y1 = start.Y,
            X2 = start.X,
            Y2 = start.Y,
            Stroke = new SolidColorBrush(_lineAttributes.Color),
            StrokeThickness = _lineAttributes.Width,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };
        InkCanvas.SetLeft(_linePreview, 0);
        InkCanvas.SetTop(_linePreview, 0);
        _canvas.Children.Add(_linePreview);
        return true;
    }

    private void MoveLine(Point end)
    {
        _linePreview!.X2 = end.X;
        _linePreview.Y2 = end.Y;
    }

    private void FinishLine(Point end)
    {
        Point start = _lineStart;
        DrawingAttributes attributes = _lineAttributes!;
        CancelLine();
        attributes.FitToCurve = false;
        _canvas.Strokes.Add(new Stroke(new StylusPointCollection
        {
            new StylusPoint(start.X, start.Y),
            new StylusPoint(end.X, end.Y),
        }, attributes));
    }

    private void CancelLine()
    {
        if (_linePreview is null)
            return;

        _canvas.Children.Remove(_linePreview);
        _linePreview = null;
        _lineAttributes = null;
        _lineStylus = null;
        if (_lineUsesMouse)
            _canvas.ReleaseMouseCapture();
        else
            _canvas.ReleaseStylusCapture();
    }

    private void OnStrokesChanged(object? sender, StrokeCollectionChangedEventArgs e)
    {
        if (_restoring)
            return;

        // Store stroke order, not cloned point data. The tools never edit existing strokes in place.
        if (_undo.Count == UndoLimit)
            _undo.RemoveFirst();

        _undo.AddLast(_previous);
        _previous = _canvas.Strokes.ToArray();
        InkChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateDrawingAttributes()
    {
        bool highlight = _tool == InkTool.Highlighter;
        double penWidth = (double)_penWidth;
        _canvas.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = _color,
            IsHighlighter = highlight,
            StylusTip = highlight ? StylusTip.Rectangle : StylusTip.Ellipse,
            Width = highlight ? HighlighterWidth : penWidth,
            Height = highlight ? HighlighterHeight : penWidth,
            FitToCurve = true,
        };
    }

    private static SolidColorBrush CreateInkHitSurface()
    {
        var surface = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        surface.Freeze();
        return surface;
    }
}
