using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace VirtualPathCore.Controls;

/// <summary>Semantic colour for the label of a <see cref="SliderField"/> (X/Y/Z or R/G/B axis letters).</summary>
public enum SliderFieldTone
{
    Neutral,
    X,
    Y,
    Z
}

/// <summary>
/// Reusable inspector row: a label, an optional slider and a <see cref="NumericBox"/> that stay
/// in sync through a single two-way <see cref="Value"/> property. Set <see cref="ShowSlider"/> to
/// false for a plain label + numeric field row, and <see cref="StretchLabel"/> to let the label
/// fill the free space in front of a right-aligned field.
/// </summary>
public sealed partial class SliderField : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<SliderField, string?>(nameof(Label));

    public static readonly StyledProperty<SliderFieldTone> LabelToneProperty =
        AvaloniaProperty.Register<SliderField, SliderFieldTone>(nameof(LabelTone));

    public static readonly StyledProperty<double> LabelWidthProperty =
        AvaloniaProperty.Register<SliderField, double>(nameof(LabelWidth), 70d);

    public static readonly StyledProperty<double> FieldWidthProperty =
        AvaloniaProperty.Register<SliderField, double>(nameof(FieldWidth), 58d);

    public static readonly StyledProperty<bool> ShowSliderProperty =
        AvaloniaProperty.Register<SliderField, bool>(nameof(ShowSlider), true);

    public static readonly StyledProperty<bool> StretchLabelProperty =
        AvaloniaProperty.Register<SliderField, bool>(nameof(StretchLabel));

    public static readonly StyledProperty<float> ValueProperty =
        AvaloniaProperty.Register<SliderField, float>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<float> MinimumProperty =
        AvaloniaProperty.Register<SliderField, float>(nameof(Minimum), -100000f);

    public static readonly StyledProperty<float> MaximumProperty =
        AvaloniaProperty.Register<SliderField, float>(nameof(Maximum), 100000f);

    /// <summary>Optional lower bound for the numeric box only (defaults to <see cref="Minimum"/>).</summary>
    public static readonly StyledProperty<float> NumericMinimumProperty =
        AvaloniaProperty.Register<SliderField, float>(nameof(NumericMinimum), float.NaN);

    /// <summary>Optional upper bound for the numeric box only (defaults to <see cref="Maximum"/>).</summary>
    public static readonly StyledProperty<float> NumericMaximumProperty =
        AvaloniaProperty.Register<SliderField, float>(nameof(NumericMaximum), float.NaN);

    public static readonly StyledProperty<float> IncrementProperty =
        AvaloniaProperty.Register<SliderField, float>(nameof(Increment), 0.1f);

    public static readonly StyledProperty<string> FormatProperty =
        AvaloniaProperty.Register<SliderField, string>(nameof(Format), "0.00");

    public static readonly StyledProperty<string> SuffixProperty =
        AvaloniaProperty.Register<SliderField, string>(nameof(Suffix), "");

    private bool _initialized;
    private bool _syncing;

    public SliderField()
    {
        InitializeComponent();
        Slider.ValueChanged += OnSliderValueChanged;
        Box.PropertyChanged += OnBoxPropertyChanged;
        _initialized = true;
        SyncAll();
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public SliderFieldTone LabelTone
    {
        get => GetValue(LabelToneProperty);
        set => SetValue(LabelToneProperty, value);
    }

    public double LabelWidth
    {
        get => GetValue(LabelWidthProperty);
        set => SetValue(LabelWidthProperty, value);
    }

    public double FieldWidth
    {
        get => GetValue(FieldWidthProperty);
        set => SetValue(FieldWidthProperty, value);
    }

    public bool ShowSlider
    {
        get => GetValue(ShowSliderProperty);
        set => SetValue(ShowSliderProperty, value);
    }

    public bool StretchLabel
    {
        get => GetValue(StretchLabelProperty);
        set => SetValue(StretchLabelProperty, value);
    }

    public float Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public float Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public float Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public float NumericMinimum
    {
        get => GetValue(NumericMinimumProperty);
        set => SetValue(NumericMinimumProperty, value);
    }

    public float NumericMaximum
    {
        get => GetValue(NumericMaximumProperty);
        set => SetValue(NumericMaximumProperty, value);
    }

    public float Increment
    {
        get => GetValue(IncrementProperty);
        set => SetValue(IncrementProperty, value);
    }

    public string Format
    {
        get => GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    public string Suffix
    {
        get => GetValue(SuffixProperty);
        set => SetValue(SuffixProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (!_initialized)
            return;

        if (change.Property == LabelProperty)
            LabelText.Text = Label ?? "";
        else if (change.Property == LabelToneProperty)
            ApplyTone();
        else if (change.Property == LabelWidthProperty || change.Property == FieldWidthProperty ||
                 change.Property == ShowSliderProperty || change.Property == StretchLabelProperty)
            ApplyColumns();
        else if (change.Property == ValueProperty)
        {
            if (_syncing) return;
            _syncing = true;
            Slider.Value = Value;
            Box.Value = Value;
            _syncing = false;
        }
        else if (change.Property == MinimumProperty || change.Property == MaximumProperty ||
                 change.Property == NumericMinimumProperty || change.Property == NumericMaximumProperty)
            ApplyRanges();
        else if (change.Property == IncrementProperty)
            Box.Increment = Increment;
        else if (change.Property == FormatProperty)
            Box.Format = Format;
        else if (change.Property == SuffixProperty)
            Box.Suffix = Suffix;
    }

    private void SyncAll()
    {
        LabelText.Text = Label ?? "";
        ApplyTone();
        ApplyColumns();
        ApplyRanges();
        Box.Increment = Increment;
        Box.Format = Format;
        Box.Suffix = Suffix;
        _syncing = true;
        Slider.Value = Value;
        Box.Value = Value;
        _syncing = false;
    }

    private void ApplyTone()
    {
        LabelText.Classes.Set("axis", LabelTone != SliderFieldTone.Neutral);
        LabelText.Classes.Set("tone-x", LabelTone == SliderFieldTone.X);
        LabelText.Classes.Set("tone-y", LabelTone == SliderFieldTone.Y);
        LabelText.Classes.Set("tone-z", LabelTone == SliderFieldTone.Z);
    }

    private void ApplyColumns()
    {
        RootGrid.ColumnDefinitions[0].Width = StretchLabel ? new GridLength(1, GridUnitType.Star) : new GridLength(LabelWidth);
        RootGrid.ColumnDefinitions[1].Width = ShowSlider ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        RootGrid.ColumnDefinitions[2].Width = new GridLength(FieldWidth);
        Slider.IsVisible = ShowSlider;
    }

    private void ApplyRanges()
    {
        Slider.Minimum = Minimum;
        Slider.Maximum = Maximum;
        Box.Minimum = float.IsNaN(NumericMinimum) ? Minimum : NumericMinimum;
        Box.Maximum = float.IsNaN(NumericMaximum) ? Maximum : NumericMaximum;
    }

    private void OnSliderValueChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_syncing) return;
        var value = (float)Slider.Value;
        _syncing = true;
        SetCurrentValue(ValueProperty, value);
        Box.Value = value;
        _syncing = false;
    }

    private void OnBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != NumericBox.ValueProperty || _syncing) return;
        var value = Box.Value;
        _syncing = true;
        SetCurrentValue(ValueProperty, value);
        Slider.Value = value;
        _syncing = false;
    }
}
