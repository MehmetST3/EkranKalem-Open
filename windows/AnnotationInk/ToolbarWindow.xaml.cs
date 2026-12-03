using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace EkranKalem.Annotation;

internal partial class ToolbarWindow : Window
{
    private const double ScreenInset = 16;
    private const double KeyboardStep = 16;
    private const int EntryMilliseconds = 200;
    private const double EntryOffset = 8;

    private readonly InkOverlayWindow _ink;
    private readonly MonitorGeometry? _monitor;
    private readonly Action _closeSession;
    private readonly ToolbarCommand _undo;
    private readonly ToolbarCommand _clear;

    internal ToolbarWindow(InkOverlayWindow ink, Action closeSession, MonitorGeometry? monitor = null)
    {
        _ink = ink;
        _monitor = monitor;
        _closeSession = closeSession;
        _undo = new ToolbarCommand(ink.Undo, () => ink.CanUndo);
        _clear = new ToolbarCommand(ink.Clear, () => ink.HasInk);
    }

    internal void Prepare()
    {
        InitializeComponent();

        BrowseTool.Checked += (_, _) => SelectTool(InkTool.Browse);
        PenTool.Checked += (_, _) => SelectTool(InkTool.Pen);
        StraightLineTool.Checked += (_, _) => SelectTool(InkTool.StraightLine);
        HighlighterTool.Checked += (_, _) => SelectTool(InkTool.Highlighter);
        EraserTool.Checked += (_, _) => SelectTool(InkTool.Eraser);
        BrowseTool.IsChecked = true;
        BlackChoice.IsChecked = true;

        ThinWidth.Checked += (_, _) => _ink.SelectPenWidth(PenWidth.Thin);
        MediumWidth.Checked += (_, _) => _ink.SelectPenWidth(PenWidth.Medium);
        ThickWidth.Checked += (_, _) => _ink.SelectPenWidth(PenWidth.Thick);
        VeryThickWidth.Checked += (_, _) => _ink.SelectPenWidth(PenWidth.VeryThick);
        MediumWidth.IsChecked = true;

        InkVisibilityButton.Command = new ToolbarCommand(ToggleInkVisibility);
        RefreshInkVisibilityAction();
        UndoButton.Command = _undo;
        ClearButton.Command = _clear;
        CloseButton.Command = new ToolbarCommand(_closeSession);
        _ink.InkChanged += RefreshInkActions;

        Rect workArea = _monitor is { } selected
            ? new Rect(selected.WorkArea.Left, selected.WorkArea.Top, selected.WorkArea.Width, selected.WorkArea.Height)
            : SystemParameters.WorkArea;
        Left = Math.Max(workArea.Left, workArea.Right - Width - ScreenInset);
        Top = workArea.Top + ScreenInset;
        MaxHeight = Math.Max(1, workArea.Height - ScreenInset * 2);
        Loaded += PlayEntry;
    }

    internal void PlaceOnMonitor()
    {
        if (_monitor is not { } monitor)
            return;

        monitor.PlaceToolbar(this, startAtTopRight: true, ScreenInset);
        MaxHeight = Math.Max(1, monitor.WorkHeightInDips(this) - ScreenInset * 2);
        UpdateLayout();
        monitor.PlaceToolbar(this, startAtTopRight: true, ScreenInset);
    }

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= PlayEntry;
        _ink.InkChanged -= RefreshInkActions;
        base.OnClosed(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape || e.Handled)
            return;

        BrowseTool.IsChecked = true;
        e.Handled = true;
    }

    private void SelectTool(InkTool tool) => ChangeInkInput(() => _ink.SelectTool(tool));

    private void ToggleInkVisibility()
    {
        ChangeInkInput(() => _ink.SetInkVisible(!_ink.IsInkVisible));
        RefreshInkVisibilityAction();
    }

    private void RefreshInkVisibilityAction()
    {
        (string label, string name, string toolTip) = _ink.IsInkVisible
            ? ("Gizle", "Çizimleri gizle", "Çizimleri gizle. Tıklamalar alttaki uygulamaya gider.")
            : ("Göster", "Çizimleri göster", "Çizimleri yeniden göster.");
        InkVisibilityButton.Content = label;
        AutomationProperties.SetName(InkVisibilityButton, name);
        InkVisibilityButton.ToolTip = toolTip;
    }

    private void ChangeInkInput(Action change)
    {
        try
        {
            change();
        }
        catch (Win32Exception)
        {
            // Never leave a full-screen input layer behind if the native mode switch fails.
            _closeSession();
            throw;
        }
    }

    private void ColorChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Content: SolidColorBrush brush })
            _ink.SelectColor(brush.Color);
    }

    private void RefreshInkActions(object? sender, EventArgs e)
    {
        _undo.Refresh();
        _clear.Refresh();
    }

    private void DragHandlePressed(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        DragHandle.Focus();
        DragMove();
        if (IsVisible)
        {
            if (_monitor is { } monitor)
                monitor.PlaceToolbar(this, startAtTopRight: false, ScreenInset);
            else
                PlaceInWorkArea(Left, Top);
        }
    }

    private void MoveWithKeys(object sender, KeyEventArgs e)
    {
        Point? offset = e.Key switch
        {
            Key.Left => new Point(-KeyboardStep, 0),
            Key.Right => new Point(KeyboardStep, 0),
            Key.Up => new Point(0, -KeyboardStep),
            Key.Down => new Point(0, KeyboardStep),
            _ => null,
        };
        if (offset is not { } step)
            return;

        if (_monitor is { } monitor)
            monitor.PlaceToolbar(this, startAtTopRight: false, ScreenInset, step.X, step.Y);
        else
            PlaceInWorkArea(Left + step.X, Top + step.Y);
        e.Handled = true;
    }

    private void PlaceInWorkArea(double left, double top)
    {
        Rect workArea = SystemParameters.WorkArea;
        Left = Math.Clamp(left, workArea.Left, Math.Max(workArea.Left, workArea.Right - ActualWidth));
        Top = Math.Clamp(top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - ActualHeight));
    }

    private void PlayEntry(object sender, RoutedEventArgs e)
    {
        Loaded -= PlayEntry;
        if (!SystemParameters.ClientAreaAnimation)
            return;

        var slide = (TranslateTransform)Rail.RenderTransform;
        Rail.BeginAnimation(OpacityProperty, EntryAnimation(0, 1));
        slide.BeginAnimation(TranslateTransform.XProperty, EntryAnimation(EntryOffset, 0));
    }

    private static DoubleAnimation EntryAnimation(double from, double to) => new(from, to,
        TimeSpan.FromMilliseconds(EntryMilliseconds))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop,
    };

    private sealed class ToolbarCommand(Action execute, Func<bool>? canExecute = null) : ICommand
    {
        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

        public void Execute(object? parameter)
        {
            if (CanExecute(parameter))
                execute();
        }

        internal void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
