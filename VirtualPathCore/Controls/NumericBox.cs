using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace VirtualPathCore.Controls;

/// <summary>Compact editable numeric field: type a value, arrow keys step, Enter/LostFocus commits.</summary>
public sealed class NumericBox : TextBox
{
    public static readonly StyledProperty<float> ValueProperty =
        AvaloniaProperty.Register<NumericBox, float>(nameof(Value), 0f, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<float> MinimumProperty =
        AvaloniaProperty.Register<NumericBox, float>(nameof(Minimum), -100000f);

    public static readonly StyledProperty<float> MaximumProperty =
        AvaloniaProperty.Register<NumericBox, float>(nameof(Maximum), 100000f);

    public static readonly StyledProperty<float> IncrementProperty =
        AvaloniaProperty.Register<NumericBox, float>(nameof(Increment), 0.1f);

    public static readonly StyledProperty<string> FormatProperty =
        AvaloniaProperty.Register<NumericBox, string>(nameof(Format), "0.00");

    public static readonly StyledProperty<string> SuffixProperty =
        AvaloniaProperty.Register<NumericBox, string>(nameof(Suffix), "");

    private bool _updating;

    static NumericBox()
    {
        ValueProperty.Changed.AddClassHandler<NumericBox>((box, _) => box.UpdateText());
        FormatProperty.Changed.AddClassHandler<NumericBox>((box, _) => box.UpdateText());
        SuffixProperty.Changed.AddClassHandler<NumericBox>((box, _) => box.UpdateText());
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    public NumericBox()
    {
        Classes.Add("numeric");
        TextAlignment = Avalonia.Media.TextAlignment.Right;
        GotFocus += (_, _) => SelectAll();
        LostFocus += (_, _) => Commit();
        UpdateText();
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

    private void UpdateText()
    {
        if (_updating) return;
        _updating = true;
        Text = Value.ToString(string.IsNullOrEmpty(Format) ? "0.00" : Format, CultureInfo.InvariantCulture) + Suffix;
        _updating = false;
    }

    /// <summary>Commit the typed text into <see cref="Value"/> (clamped to the range).</summary>
    public void CommitEdit() => Commit();

    private void Commit()
    {
        if (_updating) return;
        string raw = (Text ?? "").Trim();
        if (!string.IsNullOrEmpty(Suffix) && raw.EndsWith(Suffix, StringComparison.Ordinal))
            raw = raw[..^Suffix.Length].Trim();
        raw = raw.Replace("，", "").Replace(",", ".");
        if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
        {
            float clamped = Math.Clamp(parsed, Minimum, Maximum);
            _updating = true;
            Value = clamped;
            _updating = false;
        }
        UpdateText();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Commit();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            UpdateText();
            e.Handled = true;
            return;
        }
        if (e.Key is Key.Up or Key.Down)
        {
            float step = Increment * ((e.KeyModifiers & KeyModifiers.Shift) != 0 ? 10f : 1f);
            if ((e.KeyModifiers & KeyModifiers.Control) != 0) step *= 10f;
            float next = Math.Clamp(Value + (e.Key == Key.Up ? step : -step), Minimum, Maximum);
            _updating = true;
            Value = next;
            _updating = false;
            UpdateText();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }
}
