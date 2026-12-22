using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace UltraNote.App.Controls;

/// <summary>The edge between the sidebar and the note: dragged with the pointer, or moved with the arrow keys.</summary>
internal sealed partial class PaneSplitter : UserControl
{
    private const double Step = 16;

    private double _startValue;
    private double _startX;
    private bool _isDragging;
    private double _value;

    public PaneSplitter()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        Content = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += (_, e) => ReleasePointerCapture(e.Pointer);
        PointerCaptureLost += (_, _) => End();
        KeyDown += OnKeyDown;
    }

    public event EventHandler? ValueChanged;

    /// <summary>The drag, or the key press, is over: a good moment to store the width.</summary>
    public event EventHandler? Moved;

    public double Minimum { get; set; }

    public double Maximum { get; set; }

    /// <summary>The width of the pane.</summary>
    public double Value
    {
        get => _value;
        set
        {
            var next = Math.Clamp(value, Minimum, Maximum);
            if (next != _value)
            {
                _value = next;
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (CapturePointer(e.Pointer))
        {
            // Measured against the window: the control itself moves along.
            (_isDragging, _startValue, _startX) = (true, Value, e.GetCurrentPoint(null).Position.X);
            e.Handled = true;
        }
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging)
        {
            Value = _startValue + e.GetCurrentPoint(null).Position.X - _startX;
        }
    }

    private void End()
    {
        if (_isDragging)
        {
            _isDragging = false;
            Moved?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var step = e.Key switch { VirtualKey.Left => -Step, VirtualKey.Right => Step, _ => 0 };
        if (step != 0)
        {
            Value += step;
            Moved?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private sealed partial class Peer(PaneSplitter owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        public bool IsReadOnly => false;

        public double LargeChange => Step * 4;

        public double SmallChange => Step;

        public double Maximum => owner.Maximum;

        public double Minimum => owner.Minimum;

        public double Value => owner.Value;

        public void SetValue(double value)
        {
            owner.Value = value;
            owner.Moved?.Invoke(owner, EventArgs.Empty);
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string GetClassNameCore() => nameof(PaneSplitter);

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPatternCore(patternInterface);
    }
}
