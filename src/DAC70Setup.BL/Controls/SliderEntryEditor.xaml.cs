namespace DAC70Setup.BL.Controls;

public partial class SliderEntryEditor : ContentView
{
    public static readonly BindableProperty ValueProperty = BindableProperty.Create(
        nameof(Value), typeof(int), typeof(SliderEntryEditor), 0, BindingMode.TwoWay,
        propertyChanged: OnValueChanged, coerceValue: CoerceValue);

    public static readonly BindableProperty MinimumProperty = BindableProperty.Create(
        nameof(Minimum), typeof(int), typeof(SliderEntryEditor), 0, propertyChanged: OnRangeChanged);

    public static readonly BindableProperty MaximumProperty = BindableProperty.Create(
        nameof(Maximum), typeof(int), typeof(SliderEntryEditor), 100, propertyChanged: OnRangeChanged);

    public static readonly BindableProperty NameProperty = BindableProperty.Create(
        nameof(Name), typeof(string), typeof(SliderEntryEditor), string.Empty);

    public SliderEntryEditor()
    {
        InitializeComponent();

        UpdateEntryText();
    }

    /// <summary>
    /// Kept within <see cref="Minimum"/> and <see cref="Maximum"/>. The binding is two-way, so a clamped value is written back:
    /// set Minimum and Maximum before Value, or a value outside the default 0 to 100 range is lost.
    /// </summary>
    public int Value
    {
        get => (int)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public int Minimum
    {
        get => (int)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public int Maximum
    {
        get => (int)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public string Name
    {
        get => (string)GetValue(NameProperty);
        set => SetValue(NameProperty, value);
    }

    private static object CoerceValue(BindableObject bindable, object value)
    {
        var editor = (SliderEntryEditor)bindable;

        return Math.Min(editor.Maximum, Math.Max(editor.Minimum, (int)value));
    }

    private static void OnValueChanged(BindableObject bindable, object oldValue, object newValue)
    {
        ((SliderEntryEditor)bindable).UpdateEntryText();
    }

    private static void OnRangeChanged(BindableObject bindable, object oldValue, object newValue)
    {
        bindable.CoerceValue(ValueProperty);
    }

    private void OnValueEntryCompleted(object? sender, EventArgs e)
    {
        CommitEntryText();
        ValueEntry.Unfocus();
    }

    // A typed value that was not confirmed is dropped
    private void OnValueEntryUnfocused(object? sender, FocusEventArgs e)
    {
        UpdateEntryText();
    }

    private void CommitEntryText()
    {
        if (int.TryParse(ValueEntry.Text, out int typed))
        {
            Value = typed;
        }

        UpdateEntryText();
    }

    private void UpdateEntryText()
    {
        ValueEntry.Text = Value.ToString();
    }
}
