using System.Windows;
using Wpflow.Core;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Wpflow.Wpf;

/// <summary>Zoom, fit and lock buttons (equivalent of <c>&lt;Controls&gt;</c>).</summary>
public sealed class FlowControls : Control
{
    private FlowView? _flow;
    private ToggleButton? _lock;
    private Button? _zoomIn, _zoomOut, _zoomLevel, _fit;
    private StackPanel? _panel;

    static FlowControls()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FlowControls), new FrameworkPropertyMetadata(typeof(FlowControls)));
    }

    public FlowControls()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(15);
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
    }

    /// <summary>The <see cref="FlowView" /> controlled; by default, the view that contains this control. To set for a control placed outside the view: <c>Flow="{Binding ElementName=Flow}"</c>.</summary>
    public static readonly DependencyProperty FlowProperty = DependencyProperty.Register(
        nameof(Flow), typeof(FlowView), typeof(FlowControls), new PropertyMetadata(null, (d, _) => ((FlowControls)d).Attach()));

    public static readonly DependencyProperty ShowZoomProperty = DependencyProperty.Register(
        nameof(ShowZoom), typeof(bool), typeof(FlowControls), new PropertyMetadata(true, (d, _) => ((FlowControls)d).ApplyOptions()));

    public static readonly DependencyProperty ShowFitViewProperty = DependencyProperty.Register(
        nameof(ShowFitView), typeof(bool), typeof(FlowControls), new PropertyMetadata(true, (d, _) => ((FlowControls)d).ApplyOptions()));

    /// <summary>Shows the lock button (<c>showInteractive</c>).</summary>
    public static readonly DependencyProperty ShowInteractiveProperty = DependencyProperty.Register(
        nameof(ShowInteractive), typeof(bool), typeof(FlowControls), new PropertyMetadata(true, (d, _) => ((FlowControls)d).ApplyOptions()));

    public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(
        nameof(Orientation), typeof(Orientation), typeof(FlowControls),
        new PropertyMetadata(Orientation.Vertical, (d, _) => ((FlowControls)d).ApplyOptions()));

    /// <summary>Additional buttons (<c>ControlButton</c>), placed before the lock.</summary>
    public static readonly DependencyProperty ExtraContentProperty = DependencyProperty.Register(
        nameof(ExtraContent), typeof(object), typeof(FlowControls), new PropertyMetadata(null));

    /// <summary>Duration of the zoom and fit transitions; zero = immediate.</summary>
    public static readonly DependencyProperty AnimationDurationProperty = DependencyProperty.Register(
        nameof(AnimationDuration), typeof(TimeSpan), typeof(FlowControls), new PropertyMetadata(TimeSpan.Zero));

    /// <summary>Options of the fit button; <c>null</c> = <see cref="FlowView.FitViewOptions" />.</summary>
    public static readonly DependencyProperty FitViewOptionsProperty = DependencyProperty.Register(
        nameof(FitViewOptions), typeof(FitViewOptions), typeof(FlowControls), new PropertyMetadata(null));

    /// <summary>Shows the zoom level of the view (for example "100%") between the zoom buttons; a click on it zooms to 100%.</summary>
    public static readonly DependencyProperty ShowZoomLevelProperty = DependencyProperty.Register(
        nameof(ShowZoomLevel), typeof(bool), typeof(FlowControls), new PropertyMetadata(false, (d, _) => ((FlowControls)d).ApplyOptions()));

    /// <summary>Composite format of the zoom level, given the zoom in percent (a <c>double</c>); default <c>{0:0}%</c>.</summary>
    public static readonly DependencyProperty ZoomLevelFormatProperty = DependencyProperty.Register(
        nameof(ZoomLevelFormat), typeof(string), typeof(FlowControls), new PropertyMetadata("{0:0}%", (d, _) => ((FlowControls)d).ShowLevel()));

    private static readonly DependencyPropertyKey ZoomLevelTextKey = DependencyProperty.RegisterReadOnly(
        nameof(ZoomLevelText), typeof(string), typeof(FlowControls), new PropertyMetadata(""));

    /// <summary>The zoom level as shown (<see cref="ZoomLevelFormat" /> applied with the culture of <see cref="FrameworkElement.Language" />).</summary>
    public static readonly DependencyProperty ZoomLevelTextProperty = ZoomLevelTextKey.DependencyProperty;

    // The texts of the buttons: tooltip and UI Automation name. To translate them, set them (or a Style) with the texts of the application.
    public static readonly DependencyProperty ZoomInLabelProperty = Label(nameof(ZoomInLabel), "Zoom in");
    public static readonly DependencyProperty ZoomOutLabelProperty = Label(nameof(ZoomOutLabel), "Zoom out");
    public static readonly DependencyProperty ZoomLevelLabelProperty = Label(nameof(ZoomLevelLabel), "Zoom to 100%");
    public static readonly DependencyProperty FitViewLabelProperty = Label(nameof(FitViewLabel), "Fit view");
    public static readonly DependencyProperty LockLabelProperty = Label(nameof(LockLabel), "Lock");
    public static readonly DependencyProperty UnlockLabelProperty = Label(nameof(UnlockLabel), "Unlock");

    private static readonly DependencyPropertyKey LockButtonLabelKey = DependencyProperty.RegisterReadOnly(
        nameof(LockButtonLabel), typeof(string), typeof(FlowControls), new PropertyMetadata("Lock"));

    /// <summary>Text of the lock button in its current state: <see cref="LockLabel" /> while unlocked, else <see cref="UnlockLabel" />.</summary>
    public static readonly DependencyProperty LockButtonLabelProperty = LockButtonLabelKey.DependencyProperty;

    private static DependencyProperty Label(string name, string text) => DependencyProperty.Register(
        name, typeof(string), typeof(FlowControls), new PropertyMetadata(text, (d, _) => ((FlowControls)d).ShowLockLabel()));

    public event EventHandler? ZoomedIn;
    public event EventHandler? ZoomedOut;
    public event EventHandler? FitViewClicked;

    /// <summary>The zoom level button was clicked: the view zooms to 100%.</summary>
    public event EventHandler? ZoomLevelClicked;

    /// <summary>The lock was toggled; the argument is the "interactive" state (true = unlocked).</summary>
    public event EventHandler<bool>? InteractiveChanged;

    public FlowView? Flow
    {
        get => (FlowView?)GetValue(FlowProperty);
        set => SetValue(FlowProperty, value);
    }

    public bool ShowZoom
    {
        get => (bool)GetValue(ShowZoomProperty);
        set => SetValue(ShowZoomProperty, value);
    }

    public bool ShowFitView
    {
        get => (bool)GetValue(ShowFitViewProperty);
        set => SetValue(ShowFitViewProperty, value);
    }

    public bool ShowInteractive
    {
        get => (bool)GetValue(ShowInteractiveProperty);
        set => SetValue(ShowInteractiveProperty, value);
    }

    public Orientation Orientation
    {
        get => (Orientation)GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public object? ExtraContent
    {
        get => GetValue(ExtraContentProperty);
        set => SetValue(ExtraContentProperty, value);
    }

    public TimeSpan AnimationDuration
    {
        get => (TimeSpan)GetValue(AnimationDurationProperty);
        set => SetValue(AnimationDurationProperty, value);
    }

    public FitViewOptions? FitViewOptions
    {
        get => (FitViewOptions?)GetValue(FitViewOptionsProperty);
        set => SetValue(FitViewOptionsProperty, value);
    }

    public bool ShowZoomLevel
    {
        get => (bool)GetValue(ShowZoomLevelProperty);
        set => SetValue(ShowZoomLevelProperty, value);
    }

    public string ZoomLevelFormat
    {
        get => (string)GetValue(ZoomLevelFormatProperty);
        set => SetValue(ZoomLevelFormatProperty, value);
    }

    public string ZoomLevelText => (string)GetValue(ZoomLevelTextProperty);

    public string ZoomInLabel
    {
        get => (string)GetValue(ZoomInLabelProperty);
        set => SetValue(ZoomInLabelProperty, value);
    }

    public string ZoomOutLabel
    {
        get => (string)GetValue(ZoomOutLabelProperty);
        set => SetValue(ZoomOutLabelProperty, value);
    }

    /// <summary>Text of the zoom level button (it zooms to 100%).</summary>
    public string ZoomLevelLabel
    {
        get => (string)GetValue(ZoomLevelLabelProperty);
        set => SetValue(ZoomLevelLabelProperty, value);
    }

    public string FitViewLabel
    {
        get => (string)GetValue(FitViewLabelProperty);
        set => SetValue(FitViewLabelProperty, value);
    }

    /// <summary>Text of the lock button while the view is unlocked (its click locks it).</summary>
    public string LockLabel
    {
        get => (string)GetValue(LockLabelProperty);
        set => SetValue(LockLabelProperty, value);
    }

    /// <summary>Text of the lock button while the view is locked (its click unlocks it).</summary>
    public string UnlockLabel
    {
        get => (string)GetValue(UnlockLabelProperty);
        set => SetValue(UnlockLabelProperty, value);
    }

    public string LockButtonLabel => (string)GetValue(LockButtonLabelProperty);

    private void Attach()
    {
        Detach();
        _flow = Flow ?? (IsLoaded ? FlowView.FindAncestor<FlowView>(this) : null);
        if (_flow != null) _flow.StateChanged += OnFlowChanged;
        OnFlowChanged(null, EventArgs.Empty);
    }

    private void Detach()
    {
        if (_flow != null) _flow.StateChanged -= OnFlowChanged;
        _flow = null;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _panel = GetTemplateChild("PART_Panel") as StackPanel;
        _zoomIn = GetTemplateChild("PART_ZoomIn") as Button;
        _zoomOut = GetTemplateChild("PART_ZoomOut") as Button;
        _zoomLevel = GetTemplateChild("PART_ZoomLevel") as Button;
        _fit = GetTemplateChild("PART_Fit") as Button;
        _lock = GetTemplateChild("PART_Lock") as ToggleButton;
        if (_zoomIn != null)
            _zoomIn.Click += (_, _) =>
            {
                _flow?.ZoomIn(AnimationDuration);
                ZoomedIn?.Invoke(this, EventArgs.Empty);
            };
        if (_zoomOut != null)
            _zoomOut.Click += (_, _) =>
            {
                _flow?.ZoomOut(AnimationDuration);
                ZoomedOut?.Invoke(this, EventArgs.Empty);
            };
        if (_zoomLevel != null)
            _zoomLevel.Click += (_, _) =>
            {
                _flow?.ZoomTo(1, AnimationDuration);
                ZoomLevelClicked?.Invoke(this, EventArgs.Empty);
            };
        if (_fit != null)
            _fit.Click += (_, _) =>
            {
                if (_flow != null)
                {
                    var options = FitViewOptions ?? _flow.FitViewOptions;
                    if (AnimationDuration > TimeSpan.Zero && options?.Duration == TimeSpan.Zero || options == null)
                        options = (options ?? new FitViewOptions()) with { Duration = AnimationDuration };
                    _flow.FitView(options);
                }

                FitViewClicked?.Invoke(this, EventArgs.Empty);
            };
        if (_lock != null)
        {
            _lock.Click += (_, _) =>
            {
                if (_flow != null) _flow.IsLocked = _lock.IsChecked == true;
                InteractiveChanged?.Invoke(this, _lock.IsChecked != true);
            };
        }

        ApplyOptions();
    }

    private void ApplyOptions()
    {
        if (_panel == null) return;
        _panel.Orientation = Orientation;
        var zoom = ShowZoom ? Visibility.Visible : Visibility.Collapsed;
        if (_zoomIn != null) _zoomIn.Visibility = zoom;
        if (_zoomOut != null) _zoomOut.Visibility = zoom;
        if (_zoomLevel != null) _zoomLevel.Visibility = ShowZoomLevel ? Visibility.Visible : Visibility.Collapsed;
        if (_fit != null) _fit.Visibility = ShowFitView ? Visibility.Visible : Visibility.Collapsed;
        if (_lock != null) _lock.Visibility = ShowInteractive ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFlowChanged(object? sender, EventArgs e)
    {
        if (_lock != null && _flow != null) _lock.IsChecked = _flow.IsLocked;
        ShowLevel();
        ShowLockLabel();
    }

    /// <summary>Writes <see cref="ZoomLevelText" /> (only when it changes: the view notifies at each step of a pan).</summary>
    private void ShowLevel()
    {
        var zoom = _flow?.Viewport.Zoom ?? 1;
        string text;
        try
        {
            text = string.Format(Language.GetSpecificCulture(), ZoomLevelFormat, zoom * 100);
        }
        catch (FormatException)
        {
            text = (zoom * 100).ToString("0", Language.GetSpecificCulture()) + "%";
        }

        if (text != ZoomLevelText) SetValue(ZoomLevelTextKey, text);
    }

    private void ShowLockLabel()
    {
        var label = _flow?.IsLocked == true ? UnlockLabel : LockLabel;
        if (label != LockButtonLabel) SetValue(LockButtonLabelKey, label);
    }
}
